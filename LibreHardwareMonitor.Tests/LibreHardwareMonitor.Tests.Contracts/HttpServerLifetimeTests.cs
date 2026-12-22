// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using LibreHardwareMonitor.Windows.Forms.Utilities;
using Xunit;

namespace LibreHardwareMonitor.Tests;

public sealed class HttpServerLifetimeTests
{
    [Theory]
    [InlineData("+", "+")]
    [InlineData("*", "+")]
    [InlineData("0.0.0.0", "+")]
    [InlineData("127.0.0.1", "127.0.0.1")]
    [InlineData("192.168.2.2", "192.168.2.2")]
    public void ListenerHostResolution_AcceptsOnlyExplicitWildcardOrAssignedIpv4(
        string configuredHost,
        string expectedHost)
    {
        IPAddress[] assignedAddresses =
        [
            IPAddress.Loopback,
            IPAddress.Parse("192.168.2.2"),
            IPAddress.IPv6Loopback
        ];

        Assert.True(HttpListenerDispatchService.TryResolveListenerHost(
            configuredHost,
            assignedAddresses,
            out string effectiveHost));
        Assert.Equal(expectedHost, effectiveHost);
    }

    [Fact]
    public void ListenerHostResolution_AcceptsLoopbackWithoutInterfaceDiscovery()
    {
        Assert.True(HttpListenerDispatchService.TryResolveListenerHost(
            "127.0.0.1", [], out string effectiveHost));
        Assert.Equal("127.0.0.1", effectiveHost);
    }

    [Fact]
    public void ListenerHostResolution_UnsetSentinelResolvesToWildcard()
    {
        Assert.True(HttpListenerDispatchService.TryResolveListenerHost(
            "?",
            [],
            out string effectiveHost));
        Assert.Equal("+", effectiveHost);
    }

    [Theory]
    [InlineData("192.168.2.99")]
    [InlineData("not-an-address")]
    [InlineData("::1")]
    [InlineData("")]
    public void ListenerHostResolution_RejectsStaleMalformedAndIpv6SpecificHosts(string configuredHost)
    {
        IPAddress[] assignedAddresses =
        [
            IPAddress.Loopback,
            IPAddress.Parse("192.168.2.2"),
            IPAddress.IPv6Loopback
        ];

        Assert.False(HttpListenerDispatchService.TryResolveListenerHost(
            configuredHost,
            assignedAddresses,
            out string effectiveHost));
        Assert.Equal(configuredHost, effectiveHost);
    }

    [Fact]
    public async Task StopBeforeStart_IsIdempotentAndNonBlocking()
    {
        var server = new HttpServer(null, null, "127.0.0.1", 0);

        if (server.PlatformNotSupported)
            return;

        Assert.True(await server.StopHttpListenerAsync());
        Assert.True(await server.StopHttpListenerAsync());
        await server.QuitAsync();
    }

    [Fact]
    public async Task HandlerPool_BoundsConcurrencyAndTracksQueuedWorkUntilCompletion()
    {
        var pool = new BoundedRequestHandlerPool(2);
        var releaseHandlers = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int startedHandlers = 0;

        async Task SlowHandler(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref startedHandlers);
            await releaseHandlers.Task;
        }

        await pool.QueueAsync(SlowHandler, CancellationToken.None);
        await pool.QueueAsync(SlowHandler, CancellationToken.None);

        Task thirdQueue = pool.QueueAsync(SlowHandler, CancellationToken.None);
        await Task.Delay(50);

        Assert.False(thirdQueue.IsCompleted);
        Assert.Equal(2, Volatile.Read(ref startedHandlers));
        Assert.Equal(2, pool.ActiveCount);
        Assert.Equal(2, pool.PeakActiveCount);
        Assert.False(await pool.DrainAsync(TimeSpan.FromMilliseconds(25)));

        releaseHandlers.SetResult(true);
        await thirdQueue;

        Assert.True(await pool.DrainAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(3, Volatile.Read(ref startedHandlers));
        Assert.Equal(0, pool.ActiveCount);
        Assert.Equal(2, pool.PeakActiveCount);
    }

    [Fact]
    public async Task HandlerPool_CancellationIsObservedAndDrainWaitsForExit()
    {
        var pool = new BoundedRequestHandlerPool(1);
        using var cancellation = new CancellationTokenSource();

        await pool.QueueAsync(token => Task.Delay(Timeout.Infinite, token), cancellation.Token);
        Assert.Equal(1, pool.ActiveCount);
        Assert.False(await pool.DrainAsync(TimeSpan.FromMilliseconds(25)));

        cancellation.Cancel();

        // Only an upper bound: a busy runner can take over a second to give the canceled handler a thread.
        Assert.True(await pool.DrainAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(0, pool.ActiveCount);
    }

    [Fact]
    public void HandlerPool_RejectsInvalidConcurrency()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoundedRequestHandlerPool(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoundedRequestHandlerPool(-1));
    }
}

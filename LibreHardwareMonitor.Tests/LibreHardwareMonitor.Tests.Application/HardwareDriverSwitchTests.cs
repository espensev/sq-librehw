// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using LibreHardwareMonitor.KernelDriver;
using LibreHardwareMonitor.Windows.Forms.UI;
using Xunit;

namespace LibreHardwareMonitor.Tests;

public sealed class HardwareDriverSwitchTests
{
    private readonly List<string> _steps = new();
    private bool _exclusiveAccepted = true;
    private Exception _switchFailure;

    private HardwareDriverSwitch Create()
    {
        return new HardwareDriverSwitch(
            () => { _steps.Add("pause"); return Task.CompletedTask; },
            () => _steps.Add("resume"),
            action =>
            {
                if (_exclusiveAccepted)
                    action();

                return Task.FromResult(_exclusiveAccepted);
            },
            kind =>
            {
                _steps.Add("switch " + kind);
                if (_switchFailure != null)
                    throw _switchFailure;
            },
            () => _steps.Add("log"));
    }

    [Fact]
    public async Task Switch_StartsTheLogSessionAfterTheDriverAndBeforeRequestsResume()
    {
        HardwareDriverSwitch driverSwitch = Create();

        Assert.True(await driverSwitch.RunAsync(HardwareDriverKind.Hawk, () => Task.FromResult(true)));

        Assert.Equal(new[] { "pause", "switch Hawk", "log", "resume" }, _steps);
        Assert.False(driverSwitch.IsActive);
    }

    // Choosing PawnIO again while its installer still runs used to start a second installer, and its
    // early return resumed web requests while the first switch was closing the fan controllers.
    [Fact]
    public async Task SecondChoiceWhileTheFirstIsPreparing_IsIgnoredEntirely()
    {
        HardwareDriverSwitch driverSwitch = Create();
        var installer = new TaskCompletionSource<bool>();
        int installers = 0;

        Task<bool> first = driverSwitch.RunAsync(HardwareDriverKind.PawnIo, () => { installers++; return installer.Task; });
        Assert.True(driverSwitch.IsActive);

        Assert.False(await driverSwitch.RunAsync(HardwareDriverKind.PawnIo, () => { installers++; return Task.FromResult(true); }));
        Assert.Equal(1, installers);
        Assert.Empty(_steps);
        Assert.True(driverSwitch.IsActive);

        installer.SetResult(true);
        Assert.True(await first);
        Assert.Equal(new[] { "pause", "switch PawnIo", "log", "resume" }, _steps);
    }

    [Fact]
    public async Task SecondChoiceDuringTheSwitch_DoesNotResumeRequests()
    {
        var switching = new TaskCompletionSource<bool>();
        int resumed = 0;
        var driverSwitch = new HardwareDriverSwitch(
            () => Task.CompletedTask,
            () => resumed++,
            async action => { await switching.Task; action(); return true; },
            _ => { },
            () => { });

        Task<bool> first = driverSwitch.RunAsync(HardwareDriverKind.Hawk, () => Task.FromResult(true));
        Assert.False(await driverSwitch.RunAsync(HardwareDriverKind.PawnIo, () => Task.FromResult(true)));
        Assert.Equal(0, resumed);

        switching.SetResult(true);
        Assert.True(await first);
        Assert.Equal(1, resumed);
    }

    [Fact]
    public async Task DecliningLeavesRequestsAndTheDriverAlone()
    {
        HardwareDriverSwitch driverSwitch = Create();
        var states = new List<bool>();
        driverSwitch.StateChanged += () => states.Add(driverSwitch.IsActive);

        Assert.False(await driverSwitch.RunAsync(HardwareDriverKind.Hawk, () => Task.FromResult(false)));

        Assert.Empty(_steps);
        Assert.Equal(new[] { true, false }, states);
    }

    [Fact]
    public async Task FailureOrRefusal_ResumesRequestsAndAllowsAnotherChoice()
    {
        HardwareDriverSwitch driverSwitch = Create();

        _switchFailure = new InvalidOperationException("driver");
        await Assert.ThrowsAsync<InvalidOperationException>(() => driverSwitch.RunAsync(HardwareDriverKind.Hawk, () => Task.FromResult(true)));
        Assert.Equal(new[] { "pause", "switch Hawk", "resume" }, _steps);

        _steps.Clear();
        _switchFailure = null;
        _exclusiveAccepted = false; // closing
        Assert.False(await driverSwitch.RunAsync(HardwareDriverKind.Hawk, () => Task.FromResult(true)));
        Assert.Equal(new[] { "pause", "resume" }, _steps);

        await Assert.ThrowsAsync<InvalidOperationException>(() => driverSwitch.RunAsync(HardwareDriverKind.Hawk, () => throw new InvalidOperationException("installer")));
        Assert.False(driverSwitch.IsActive);

        _steps.Clear();
        _exclusiveAccepted = true;
        Assert.True(await driverSwitch.RunAsync(HardwareDriverKind.Hawk, () => Task.FromResult(true)));
    }
}

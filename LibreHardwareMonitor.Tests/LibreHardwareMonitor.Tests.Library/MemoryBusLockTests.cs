// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LibreHardwareMonitor.Hardware.Memory;
using Xunit;
using static LibreHardwareMonitor.Tests.SimulatedMemory;

namespace LibreHardwareMonitor.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MemoryBusLockCollection
{
    public const string Name = "Memory bus lock";
}

/// <summary>
/// Other programs read the memory modules over the same bus and take the same lock. In December 2026 one of them kept it for up to 56 minutes, and each update of all devices took
/// 8.7 instead of 0.8 seconds. These tests run the real memory package on a simulated bus with two DDR5 modules.
/// </summary>
[Collection(MemoryBusLockCollection.Name)]
public sealed class MemoryBusLockTests : IDisposable
{
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(10);

    private readonly SimulatedMemory _bus = new();

    public void Dispose() => _bus.Dispose();

    [Fact]
    public void BusUsedByAnotherProgram_HoldsUpNoUpdate()
    {
        MemoryGroup group = _bus.CreateGroup();
        try
        {
            DimmMemory[] modules = Modules(group.Hardware);
            Assert.Equal([33f, 33f], Update(modules));

            using (new OtherProgram(_bus))
            {
                int tries = _bus.Tries;
                var watch = Stopwatch.StartNew();
                for (int i = 0; i < 30; i++)
                    Assert.Equal([33f, 33f], Update(modules));

                // One try of the package costs two seconds on real hardware, and it makes 12 for each module. Even the shortest wait in every update would take 1.2 seconds.
                Assert.Equal(tries, _bus.Tries);
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"The updates took {watch.Elapsed}.");
            }
        }
        finally
        {
            group.Close();
        }
    }

    [Fact]
    public void ModuleIsReadOnceTheBusIsFree_WithoutAnUpdate()
    {
        MemoryGroup group = _bus.CreateGroup();
        try
        {
            DimmMemory[] modules = Modules(group.Hardware);
            using (new OtherProgram(_bus))
            {
                Assert.Equal([33f, 33f], Update(modules));
                _bus.Temperature = 35;
                _bus.TemperatureReads.Clear();
            }

            Assert.True(SpinWait.SpinUntil(() => _bus.TemperatureReads.Count == 2, _patience), "The modules were not read.");

            // The bus is in use again, so this reading can only be the one from between.
            using (new OtherProgram(_bus))
            {
                _bus.Temperature = 40;
                Assert.True(SpinWait.SpinUntil(() => Update(modules).SequenceEqual([35f, 35f]), _patience), "That reading was not published.");
            }

            Assert.True(SpinWait.SpinUntil(() => Update(modules).SequenceEqual([40f, 40f]), _patience), "The modules were not read again.");
            Assert.Equal(0, _bus.Refused);
        }
        finally
        {
            group.Close();
        }
    }

    /// <summary>
    /// A clock that a test puts forward. A reading holds for ten seconds, so a slow machine cannot make a new one expire.
    /// </summary>
    private static Func<TimeSpan> ClockThatIs(Func<TimeSpan> ahead)
    {
        var watch = Stopwatch.StartNew();
        return () => watch.Elapsed + ahead();
    }

    [Fact]
    public void BusKeptByAnotherProgram_MakesTheReadingsUnavailableAfterAWhile()
    {
        TimeSpan ahead = TimeSpan.Zero;
        MemoryGroup group = _bus.CreateGroup(clock: ClockThatIs(() => ahead));
        try
        {
            DimmMemory[] modules = Modules(group.Hardware);
            Assert.Equal([33f, 33f], Update(modules));

            using (new OtherProgram(_bus))
            {
                Assert.Equal([33f, 33f], Update(modules));

                ahead = TimeSpan.FromSeconds(11);
                Assert.Equal(new float?[] { null, null }, Update(modules));
                Assert.All(modules, module => Assert.Contains(module.Sensors, IsTemperature));
            }

            Assert.True(SpinWait.SpinUntil(() => Update(modules).SequenceEqual([33f, 33f]), _patience), "The readings did not come back.");
            Assert.Equal(0, _bus.Refused);
        }
        finally
        {
            group.Close();
        }
    }

    [Fact]
    public void UpdateWithoutAValidReading_WaitsForABusyBus()
    {
        TimeSpan ahead = TimeSpan.Zero;
        MemoryGroup group = _bus.CreateGroup(clock: ClockThatIs(() => ahead));
        try
        {
            DimmMemory[] modules = Modules(group.Hardware);
            ahead = TimeSpan.FromSeconds(11);

            // The bus comes free after a quarter of a second.
            var other = new OtherProgram(_bus);
            using var release = new Timer(_ => other.Dispose(), null, 250, Timeout.Infinite);
            Assert.Equal([33f, 33f], Update(modules));
        }
        finally
        {
            group.Close();
        }
    }

    [Fact]
    public void ClosingWhileWaitingForTheBus_NeitherWaitsNorTakesIt()
    {
        MemoryGroup group = _bus.CreateGroup();
        Update(Modules(group.Hardware));

        using (new OtherProgram(_bus))
        {
            Update(Modules(group.Hardware));
            int tries = _bus.Tries;
            var watch = Stopwatch.StartNew();

            group.Close();

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"Closing took {watch.Elapsed}.");
            Assert.Equal(tries, _bus.Tries);
        }

        Assert.True(_bus.CanBeTaken(_patience));
    }

    [Fact]
    public void Scan_IsNotInterruptedByAnotherProgram()
    {
        OtherProgram other = null;
        _bus.FirstTry = () => other = new OtherProgram(_bus, waitForLock: false);

        MemoryGroup group = _bus.CreateGroup();
        try
        {
            Assert.Equal(2, Modules(group.Hardware).Length);
            Assert.True(_bus.Tries > 1);
            Assert.Equal(0, _bus.Refused);
        }
        finally
        {
            other?.Dispose();
            group.Close();
        }
    }

    [Fact]
    public async Task ScanOfABusKeptByAnotherProgram_IsLeftForLater()
    {
        MemoryGroup group;
        var added = new CountdownEvent(2);

        using (new OtherProgram(_bus))
        {
            group = _bus.CreateGroup();
            group.HardwareAdded += _ => added.Signal();

            Assert.Empty(Modules(group.Hardware));
            Assert.Equal(0, _bus.Tries);
            Assert.Contains("The memory bus is in use", group.GetReport());
        }

        try
        {
            Assert.True(await Task.Run(() => added.Wait(TimeSpan.FromSeconds(10))), "The modules were never asked for again.");
            Assert.Equal([33f, 33f], Update(Modules(group.Hardware)));
        }
        finally
        {
            group.Close();
        }
    }
}

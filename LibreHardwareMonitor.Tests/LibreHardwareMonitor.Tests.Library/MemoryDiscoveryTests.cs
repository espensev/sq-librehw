// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BlackSharp.Driver.Models;
using BlackSharp.Hardware.Memory.Access;
using BlackSharp.Hardware.Memory.Enums;
using BlackSharp.Hardware.Memory.Models;
using BlackSharp.Hardware.Memory.Provider;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Memory;
using Xunit;
using MemoryType = BlackSharp.Hardware.Memory.Enums.MemoryType;

namespace LibreHardwareMonitor.Tests;

/// <summary>
/// Runs the real memory package against a simulated SMBus with modules in slots 1 and 3, as on SND-DESK. After its restart on 2026-12-22 three programs read the bus at once.
/// Only one module answered, and the application kept that half of the memory until its next start.
/// </summary>
[Collection(MemoryBusLockCollection.Name)]
public sealed class MemoryDiscoveryTests : IDisposable
{
    private const string FirstModule = "/memory/dimm/1";
    private const string SecondModule = "/memory/dimm/3";

    // A lock of our own, so that the tests never take the bus of the machine they run on
    public MemoryDiscoveryTests() => Mutexes.Open($@"Local\LibreHardwareMonitor.MemoryDiscoveryTests.PSU.{Guid.NewGuid():N}", $@"Local\LibreHardwareMonitor.MemoryDiscoveryTests.{Guid.NewGuid():N}");

    public void Dispose() => Mutexes.Close();

    [Fact]
    public async Task ModuleThatDidNotAnswerAtTheStart_IsAddedLater()
    {
        var bus = new SimulatedBus { [1] = Slot.Busy, [3] = Slot.Present };
        var group = CreateGroup(bus, installedModules: 2);
        try
        {
            Assert.Equal([SecondModule], Modules(group));

            var added = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            group.HardwareAdded += hardware => added.TrySetResult(hardware.Identifier.ToString());
            bus[1] = Slot.Present;

            Assert.True(await Task.WhenAny(added.Task, Task.Delay(TimeSpan.FromSeconds(10))) == added.Task, "The missing module was never asked for again.");
            Assert.Equal(FirstModule, await added.Task);
            Assert.Equal([FirstModule, SecondModule], Modules(group).OrderBy(id => id));
        }
        finally
        {
            group.Close();
        }
    }

    [Fact]
    public async Task ModuleThatALaterScanMisses_IsKept()
    {
        var bus = new SimulatedBus { [1] = Slot.Busy, [3] = Slot.Present };
        var group = CreateGroup(bus, installedModules: 2);
        try
        {
            var removed = new List<string>();
            var added = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            group.HardwareRemoved += hardware => removed.Add(hardware.Identifier.ToString());
            group.HardwareAdded += _ => added.TrySetResult(true);

            // Every slot answers this scan, so the package calls it complete and reports the module in slot 3 as removed.
            bus.Set((1, Slot.Present), (3, Slot.Empty));

            Assert.True(await Task.WhenAny(added.Task, Task.Delay(TimeSpan.FromSeconds(10))) == added.Task);
            Assert.Equal([FirstModule, SecondModule], Modules(group).OrderBy(id => id));
            Assert.Empty(removed);
        }
        finally
        {
            group.Close();
        }
    }

    [Theory]
    [InlineData(2, Slot.Present, 1)] // all installed modules answered
    [InlineData(0, Slot.Busy, 1)]    // the firmware does not say how many there are: the first module ends the search, as before
    [InlineData(2, Slot.Busy, 7)]    // one never answers: the first scan and a limited number of others
    public async Task Search_EndsWhenItIsCompleteOrTheTriesRunOut(int installedModules, object firstSlot, int expectedScans)
    {
        var bus = new SimulatedBus { [1] = (Slot)firstSlot, [3] = Slot.Present };
        var group = CreateGroup(bus, installedModules);
        try
        {
            for (int i = 0; i < 100 && bus.Scans < expectedScans; i++)
                await Task.Delay(50);

            await Task.Delay(200);
            Assert.Equal(expectedScans, bus.Scans);
        }
        finally
        {
            group.Close();
        }
    }

    [Fact]
    public void InstalledModules_AreTheSocketsWithASize()
    {
        Assert.Equal(0, MemoryGroup.CountInstalledModules(null));
        Assert.Equal(2, MemoryGroup.CountInstalledModules([Socket(0), Socket(0x7FFF), Socket(0), Socket(0xFFFF)]));

        static MemoryDevice Socket(ushort size)
        {
            byte[] data = new byte[0x28];
            BitConverter.GetBytes(size).CopyTo(data, 0x0C);
            BitConverter.GetBytes(32768u).CopyTo(data, 0x1C); // the extended size, used when the plain one is 0x7FFF
            return new MemoryDevice(data, []);
        }
    }

    private static MemoryGroup CreateGroup(SimulatedBus bus, int installedModules)
    {
        return new MemoryGroup(new TestSettings(), installedModules, () => new MemoryHardwareProvider(bus, MemoryGroup.CreateProviderOptions()), TimeSpan.FromMilliseconds(5));
    }

    private static IEnumerable<string> Modules(MemoryGroup group)
    {
        return group.Hardware.Select(hardware => hardware.Identifier.ToString()).Where(id => id.StartsWith("/memory/dimm/", StringComparison.Ordinal));
    }

    internal enum Slot
    {
        Empty,
        Present,
        Busy
    }

    private sealed class SimulatedBus : IMemorySMBusAccess
    {
        private const ushort FirstSpdAddress = 0x50;
        private const ushort MemoryTypeOffset = 2;
        private const byte Ddr5 = 0x12;

        private readonly object _lock = new();
        private readonly Slot[] _slots = new Slot[8];
        private Slot[] _scanned = new Slot[8];
        private int _scans;

        public int Scans => Volatile.Read(ref _scans);

        public Slot this[int slot]
        {
            set => Set((slot, value));
        }

        /// <summary>
        /// Changes slots for the next scan. A scan that is running keeps the state it started with.
        /// </summary>
        public void Set(params (int Slot, Slot State)[] changes)
        {
            lock (_lock)
            {
                foreach ((int slot, Slot state) in changes)
                    _slots[slot] = state;
            }
        }

        public MemoryType GetSystemMemoryType() => MemoryType.DDR5;

        public bool TryGetSMBusControllers(out IReadOnlyList<MemorySMBusController> controllers, out DriverIoctlFailure? failure)
        {
            lock (_lock)
            {
                _scanned = (Slot[])_slots.Clone();
            }

            Interlocked.Increment(ref _scans);
            controllers = [new MemorySMBusController { Type = MemorySMBusControllerType.AmdPiix4, Name = "Simulated", IsEnabled = true, MaximumTransferLength = 2 }];
            failure = null;
            return true;
        }

        public bool TryReadSMBus(uint controllerIndex, ushort address, ushort command, ushort length, MemorySMBusAccessKind accessKind, MemorySMBusTransferFlags flags, out byte[] data, out MemoryAccessError error)
        {
            Slot state = address >= FirstSpdAddress && address < FirstSpdAddress + _scanned.Length ? _scanned[address - FirstSpdAddress] : Slot.Empty;

            data = new byte[length];
            if (state == Slot.Present && command == MemoryTypeOffset)
                data[0] = Ddr5;

            error = state switch
            {
                Slot.Present => MemoryAccessError.None,
                Slot.Busy => new MemoryAccessError(MemoryAccessErrorKind.Busy),
                _ => new MemoryAccessError(MemoryAccessErrorKind.DeviceMissing)
            };

            return state == Slot.Present;
        }
    }

    private sealed class TestSettings : ISettings
    {
        public bool Contains(string name) => false;
        public string GetValue(string name, string value) => value;
        public void SetValue(string name, string value) { }
        public void Remove(string name) { }
    }
}

// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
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

    private readonly SimulatedBus _bus;
    private readonly string _lockName = $@"Local\LibreHardwareMonitor.MemoryBusLockTests.{Guid.NewGuid():N}";

    public MemoryBusLockTests()
    {
        Mutexes.Open(_lockName + ".PSU", _lockName);
        _bus = new SimulatedBus(_lockName);
    }

    public void Dispose()
    {
        _bus.Dispose();
        Mutexes.Close();
    }

    [Fact]
    public void BusUsedByAnotherProgram_HoldsUpNoUpdate()
    {
        MemoryGroup group = CreateGroup();
        try
        {
            DimmMemory[] modules = Modules(group);
            Assert.Equal([33f, 33f], Update(modules));

            using (new OtherProgram(_lockName))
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
        MemoryGroup group = CreateGroup();
        try
        {
            DimmMemory[] modules = Modules(group);
            using (new OtherProgram(_lockName))
            {
                Assert.Equal([33f, 33f], Update(modules));
                _bus.Temperature = 35;
                _bus.TemperatureReads.Clear();
            }

            Assert.True(SpinWait.SpinUntil(() => _bus.TemperatureReads.Count == 2, _patience), "The modules were not read.");

            // The bus is in use again, so this reading can only be the one from between.
            using (new OtherProgram(_lockName))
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

    [Fact]
    public void BusKeptByAnotherProgram_MakesTheReadingsUnavailableAfterAWhile()
    {
        MemoryGroup group = CreateGroup(TimeSpan.FromMilliseconds(200));
        try
        {
            DimmMemory[] modules = Modules(group);
            Assert.Equal([33f, 33f], Update(modules));

            using (new OtherProgram(_lockName))
            {
                Assert.True(SpinWait.SpinUntil(() => Update(modules).SequenceEqual([null, null]), _patience), "The old readings stayed.");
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
        MemoryGroup group = CreateGroup(TimeSpan.FromMilliseconds(1));
        try
        {
            DimmMemory[] modules = Modules(group);
            Thread.Sleep(50);

            // The bus comes free after a quarter of a second.
            var other = new OtherProgram(_lockName);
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
        MemoryGroup group = CreateGroup();
        Update(Modules(group));

        using (new OtherProgram(_lockName))
        {
            Update(Modules(group));
            int tries = _bus.Tries;
            var watch = Stopwatch.StartNew();

            group.Close();

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"Closing took {watch.Elapsed}.");
            Assert.Equal(tries, _bus.Tries);
        }

        // Taking a lock that a thread left behind throws.
        using var mutex = new Mutex(false, _lockName);
        Assert.True(mutex.WaitOne(_patience));
        mutex.ReleaseMutex();
    }

    [Fact]
    public void Scan_IsNotInterruptedByAnotherProgram()
    {
        OtherProgram other = null;
        _bus.FirstTry = () => other = new OtherProgram(_lockName, waitForLock: false);

        MemoryGroup group = CreateGroup();
        try
        {
            Assert.Equal(2, Modules(group).Length);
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

        using (new OtherProgram(_lockName))
        {
            group = CreateGroup();
            group.HardwareAdded += _ => added.Signal();

            Assert.Empty(Modules(group));
            Assert.Equal(0, _bus.Tries);
            Assert.Contains("Another program is using the memory bus.", group.GetReport());
        }

        try
        {
            Assert.True(await Task.Run(() => added.Wait(TimeSpan.FromSeconds(10))), "The modules were never asked for again.");
            Assert.Equal([33f, 33f], Update(Modules(group)));
        }
        finally
        {
            group.Close();
        }
    }

    private MemoryGroup CreateGroup(TimeSpan? maximumReadingAge = null)
    {
        return new MemoryGroup(new TestSettings(),
                               2,
                               () => new MemoryHardwareProvider(new SimulatedHardware(_bus), MemoryGroup.CreateProviderOptions()),
                               TimeSpan.FromMilliseconds(5),
                               maximumReadingAge);
    }

    private static DimmMemory[] Modules(MemoryGroup group) => group.Hardware.OfType<DimmMemory>().ToArray();

    private static float?[] Update(DimmMemory[] modules)
    {
        foreach (DimmMemory module in modules)
            module.Update();

        return modules.Select(module => module.Sensors.Single(IsTemperature).Value).ToArray();
    }

    private static bool IsTemperature(ISensor sensor) => sensor.SensorType == SensorType.Temperature && sensor.Index == 0;

    /// <summary>
    /// Holds the lock on a thread of its own until it is disposed.
    /// </summary>
    private sealed class OtherProgram : IDisposable
    {
        private readonly ManualResetEventSlim _done = new();
        private readonly Thread _thread;

        public OtherProgram(string lockName, bool waitForLock = true)
        {
            var taken = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                using var mutex = new Mutex(false, lockName);
                mutex.WaitOne();
                taken.Set();
                _done.Wait();
                mutex.ReleaseMutex();
            }) { IsBackground = true };

            _thread.Start();
            if (waitForLock)
                taken.Wait();
        }

        public void Dispose()
        {
            _done.Set();
            _thread.Join();
        }
    }

    private sealed class SimulatedHardware : IMemoryHardwareAccess
    {
        public SimulatedHardware(IMemorySMBusTransport bus) => SMBus = bus;

        public IMemorySMBusTransport SMBus { get; }

        public bool TryGetMemoryControllerAccess(out IMemoryControllerAccess access)
        {
            access = null;
            return false;
        }
    }

    /// <summary>
    /// Two modules, at 33 °C first. Its lock is the real one of the package under another name, but a busy lock refuses at once instead of after two seconds.
    /// </summary>
    private sealed class SimulatedBus : IMemorySMBusTransport, IDisposable
    {
        private const ushort PageRegister = 11;

        private readonly Mutex _lock;
        private readonly Dictionary<ushort, byte> _pages = new() { [0x51] = 0, [0x53] = 0 };

        public SimulatedBus(string lockName) => _lock = new Mutex(false, lockName);

        public Action FirstTry { get; set; }

        public int Refused { get; private set; }

        public int Temperature { get; set; } = 33;

        /// <summary>
        /// The modules whose temperature was read.
        /// </summary>
        public ConcurrentDictionary<ushort, bool> TemperatureReads { get; } = new();

        public int Tries { get; private set; }

        public void Dispose() => _lock.Dispose();

        public IDisposable AcquireExclusiveAccess()
        {
            if (Tries++ == 0)
                FirstTry?.Invoke();
            else if (FirstTry != null)
                Thread.Sleep(1); // gives the other program its chance

            if (_lock.WaitOne(0))
                return new Guard(_lock);

            Refused++;
            throw new TimeoutException();
        }

        public bool TryGetSMBusControllers(out IReadOnlyList<MemorySMBusController> controllers, out DriverIoctlFailure? failure)
        {
            controllers = [new MemorySMBusController { Type = MemorySMBusControllerType.AmdPiix4, Name = "Simulated", IsEnabled = true, MaximumTransferLength = 2 }];
            failure = null;
            return true;
        }

        public bool TryRead(uint controllerIndex, ushort address, ushort command, ushort length, MemorySMBusTransferFlags flags, out byte[] data, out MemoryAccessError error)
        {
            data = new byte[length];
            if (!IsPresent(address, out error))
                return false;

            if (command <= 49 && command + length > 49)
                TemperatureReads[address] = true;

            for (int i = 0; i < length; i++)
                data[i] = GetRegister(address, command + i);

            return true;
        }

        public bool TryWrite(uint controllerIndex, ushort address, ushort command, byte[] data, MemorySMBusTransferAccessKind accessKind, MemorySMBusTransferFlags flags, out MemoryAccessError error)
        {
            if (!IsPresent(address, out error))
                return false;

            if (command == PageRegister)
                _pages[address] = data[0];

            return true;
        }

        private bool IsPresent(ushort address, out MemoryAccessError error)
        {
            bool present = _pages.ContainsKey(address);
            error = present ? MemoryAccessError.None : new MemoryAccessError(MemoryAccessErrorKind.DeviceMissing);
            return present;
        }

        private byte GetRegister(ushort address, int register) => register switch
        {
            0 => 0x51, // device type of the hub on a DDR5 module
            1 => 0x18,
            5 => 0x02, // has a temperature sensor
            PageRegister => _pages[address],
            49 => (byte)(Temperature << 4), // sixteenths of a degree
            50 => (byte)(Temperature >> 4),
            130 when _pages[address] == 0 => 0x12, // the module says it is DDR5
            _ => 0
        };

        private sealed class Guard : IDisposable
        {
            private readonly Mutex _lock;

            public Guard(Mutex heldLock) => _lock = heldLock;

            public void Dispose() => _lock.ReleaseMutex();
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

// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using BlackSharp.Driver.Models;
using BlackSharp.Hardware.Memory.Access;
using BlackSharp.Hardware.Memory.Enums;
using BlackSharp.Hardware.Memory.Models;
using BlackSharp.Hardware.Memory.Provider;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Memory;

namespace LibreHardwareMonitor.Tests;

/// <summary>
/// Two DDR5 modules, at 33 °C first, for the real memory package. Its lock is the shared one under another name, so a test never touches the bus of the machine it runs on. A busy lock
/// refuses the package at once instead of after two seconds.
/// </summary>
internal sealed class SimulatedMemory : IMemorySMBusTransport, IMemoryHardwareAccess, IDisposable
{
    private const ushort PageRegister = 11;
    private const ushort TemperatureRegister = 49;

    private readonly Mutex _lock;
    private readonly Dictionary<ushort, byte> _pages = new() { [0x51] = 0, [0x53] = 0 };

    public SimulatedMemory()
    {
        Mutexes.Open(LockName + ".PSU", LockName);
        _lock = new Mutex(false, LockName);
    }

    public string LockName { get; } = $@"Local\LibreHardwareMonitor.SimulatedMemory.{Guid.NewGuid():N}";

    /// <summary>
    /// Runs before the package tries the lock for the first time.
    /// </summary>
    public Action FirstTry { get; set; }

    /// <summary>
    /// Runs inside every transfer that reads.
    /// </summary>
    public Action WhenReading { get; set; }

    /// <summary>
    /// Runs inside a transfer that reads a temperature. If it returns false, the module does not answer.
    /// </summary>
    public Func<bool> AnswersTemperature { get; set; } = () => true;

    public int Refused { get; private set; }

    public int Temperature { get; set; } = 33;

    /// <summary>
    /// The modules whose temperature was read.
    /// </summary>
    public ConcurrentDictionary<ushort, bool> TemperatureReads { get; } = new();

    public int Tries { get; private set; }

    public IMemorySMBusTransport SMBus => this;

    public void Dispose()
    {
        _lock.Dispose();
        Mutexes.Close();
    }

    public MemoryGroup CreateGroup(TimeSpan? maximumReadingAge = null, Func<TimeSpan> clock = null)
    {
        return new MemoryGroup(new TestSettings(),
                               2,
                               _ => new MemoryHardwareProvider((IMemoryHardwareAccess)this, MemoryGroup.CreateProviderOptions()),
                               TimeSpan.FromMilliseconds(5),
                               maximumReadingAge,
                               clock);
    }

    public static DimmMemory[] Modules(IEnumerable<IHardware> hardware) => hardware.OfType<DimmMemory>().ToArray();

    public static Sensor TemperatureOf(IHardware module) => (Sensor)module.Sensors.Single(IsTemperature);

    public static bool IsTemperature(ISensor sensor) => sensor.SensorType == SensorType.Temperature && sensor.Index == 0;

    public static float?[] Update(DimmMemory[] modules)
    {
        foreach (DimmMemory module in modules)
            module.Update();

        return modules.Select(module => TemperatureOf(module).Value).ToArray();
    }

    /// <summary>
    /// Takes the lock like another program and gives it back.
    /// </summary>
    /// <returns>Whether it was free in time.</returns>
    /// <exception cref="AbandonedMutexException">A thread ended without giving the lock back.</exception>
    public bool CanBeTaken(TimeSpan patience)
    {
        bool taken = false;
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var mutex = new Mutex(false, LockName);
                taken = mutex.WaitOne(patience);
                if (taken)
                    mutex.ReleaseMutex();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        thread.Start();
        thread.Join();

        return failure == null ? taken : throw failure;
    }

    public bool TryGetMemoryControllerAccess(out IMemoryControllerAccess access)
    {
        access = null;
        return false;
    }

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
        WhenReading?.Invoke();

        data = new byte[length];
        if (!IsPresent(address, out error))
            return false;

        if (command <= TemperatureRegister && command + length > TemperatureRegister)
        {
            TemperatureReads[address] = true;
            if (!AnswersTemperature())
            {
                error = new MemoryAccessError(MemoryAccessErrorKind.TransportFailure);
                return false;
            }
        }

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
        TemperatureRegister => (byte)(Temperature << 4), // sixteenths of a degree
        TemperatureRegister + 1 => (byte)(Temperature >> 4),
        130 when _pages[address] == 0 => 0x12, // the module says it is DDR5
        _ => 0
    };

    /// <summary>
    /// Another program that holds the lock on a thread of its own until it is disposed.
    /// </summary>
    public sealed class OtherProgram : IDisposable
    {
        private readonly ManualResetEventSlim _done = new();
        private readonly Thread _thread;

        public OtherProgram(SimulatedMemory memory, bool waitForLock = true)
        {
            var taken = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                using var mutex = new Mutex(false, memory.LockName);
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

    public sealed class TestSettings : ISettings
    {
        public bool Contains(string name) => false;
        public string GetValue(string name, string value) => value;
        public void SetValue(string name, string value) { }
        public void Remove(string name) { }
    }

    private sealed class Guard : IDisposable
    {
        private readonly Mutex _lock;

        public Guard(Mutex heldLock) => _lock = heldLock;

        public void Dispose() => _lock.ReleaseMutex();
    }
}

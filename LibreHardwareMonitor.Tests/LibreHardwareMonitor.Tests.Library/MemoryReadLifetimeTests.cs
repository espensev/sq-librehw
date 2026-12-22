// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using BlackSharp.Driver.Models;
using BlackSharp.Hardware.Memory.Access;
using BlackSharp.Hardware.Memory.Enums;
using BlackSharp.Hardware.Memory.Models;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Memory;
using LibreHardwareMonitor.KernelDriver;
using Xunit;
using static LibreHardwareMonitor.Tests.SimulatedMemory;

namespace LibreHardwareMonitor.Tests;

/// <summary>
/// A read that hangs in the driver outlives its group, and maybe its session. Nobody has seen that on real hardware. These tests hold a read inside the simulated bus, and use the real
/// session, group and package code around it.
/// </summary>
[Collection(MemoryBusLockCollection.Name)]
public sealed class MemoryReadLifetimeTests : IDisposable
{
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(10);

    // The limit, and what a slow machine may need on top. Two modules that each waited for their own thread would need two seconds.
    private static readonly TimeSpan _closeLimit = MemoryGroup.CloseTimeout + TimeSpan.FromMilliseconds(900);

    private readonly List<SimulatedDriver> _drivers = new();
    private readonly SimulatedMemory _memory = new();

    public MemoryReadLifetimeTests()
    {
        HardwareDriver.Kind = HardwareDriverKind.PawnIo;
        HardwareDriver.Factory = kind =>
        {
            var driver = new SimulatedDriver(kind, _memory);
            _drivers.Add(driver);
            return driver;
        };
    }

    public void Dispose()
    {
        HardwareDriver.Kind = HardwareDriverKind.PawnIo;
        HardwareDriver.Factory = HardwareDriver.CreateDriver;
        _memory.Dispose();
    }

    [Theory]
    [InlineData(false)] // The bus was busy, so another thread reads the module.
    [InlineData(true)]  // The bus was free, so the thread that updates the devices reads it.
    public void SessionThatClosesDuringARead_LeavesItsDriverAndTheLock(bool onTheUpdatingThread)
    {
        Computer computer = CreateComputer();
        computer.Open();
        DimmMemory[] modules = Modules(computer.Hardware);
        Thread updating = null;
        HangingRead read = onTheUpdatingThread ? StartHangingUpdate(modules, out updating) : StartHangingRead(modules);
        SimulatedDriver driver = Assert.Single(_drivers);

        var watch = Stopwatch.StartNew();
        computer.Close();

        Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(0.9), _closeLimit);
        Assert.False(driver.IsClosed);
        Assert.False(_memory.CanBeTaken(TimeSpan.Zero));

        _memory.Temperature = 99;
        read.LetGo();

        // Taking a lock that a thread left behind throws.
        Assert.True(_memory.CanBeTaken(_patience));
        Assert.True(SpinWait.SpinUntil(() => driver.IsClosed, _patience), "The last read did not close the driver.");
        Assert.Equal(0, driver.TransfersAfterClosing);

        Assert.True(updating?.Join(_patience) ?? true, "The update did not end.");
        Assert.All(modules, module => Assert.Equal(33f, TemperatureOf(module).Value));
    }

    [Fact]
    public void SessionThatClosesWithoutARead_ClosesItsDriverAtOnce()
    {
        Computer computer = CreateComputer();
        computer.Open();
        Assert.Equal([33f, 33f], Update(Modules(computer.Hardware)));

        // Both modules wait for the bus. A thread that waits leaves at once.
        using (new OtherProgram(_memory))
        {
            Update(Modules(computer.Hardware));

            var watch = Stopwatch.StartNew();
            computer.Close();

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(0.9), $"Closing took {watch.Elapsed}.");
            Assert.True(Assert.Single(_drivers).IsClosed);
        }

        Assert.True(_memory.CanBeTaken(_patience));
    }

    [Theory]
    [InlineData("reopen", 1)]
    [InlineData("reset", 1)]
    [InlineData("memory off and on", 1)]
    [InlineData("other driver and back", 2)]
    public void ComputerThatStartsAgainDuringARead_WaitsForItsEnd(string change, int expectedDrivers)
    {
        Computer computer = CreateComputer();
        computer.Open();
        HangingRead read = StartHangingRead(Modules(computer.Hardware));

        switch (change)
        {
            case "reopen":
                computer.Close();
                computer.Open();
                break;
            case "reset":
                computer.Reset();
                break;
            case "memory off and on":
                computer.IsMemoryEnabled = false;
                computer.IsMemoryEnabled = true;
                break;
            default:
                computer.SwitchHardwareDriver(HardwareDriverKind.Hawk);
                computer.SwitchHardwareDriver(HardwareDriverKind.PawnIo);
                break;
        }

        // The old read has the bus, so the new group has not asked for its modules.
        Assert.Empty(Modules(computer.Hardware));
        Assert.False(_drivers[0].IsClosed);

        read.LetGo();

        Assert.True(SpinWait.SpinUntil(() => Modules(computer.Hardware).Length == 2, _patience), "The modules did not come back.");
        Assert.Equal([33f, 33f], Update(Modules(computer.Hardware)));
        Assert.Equal(0, _memory.Refused);

        // HAWK opens only once in a process. So the same kind of driver is never open twice.
        Assert.Equal(expectedDrivers, _drivers.Count);

        computer.Close();
        Assert.All(_drivers, driver => Assert.True(driver.IsClosed));
        Assert.All(_drivers, driver => Assert.Equal(0, driver.TransfersAfterClosing));
        Assert.True(_memory.CanBeTaken(_patience));
    }

    [Fact]
    public void ScanDuringClosing_AddsNoModules()
    {
        MemoryGroup group;
        HangingRead scan;

        using (new OtherProgram(_memory))
        {
            // The first scan gives up. The next one gets the bus and hangs.
            group = _memory.CreateGroup();
            scan = new HangingRead(_memory);
        }

        scan.WaitUntilInside();
        int added = 0;
        group.HardwareAdded += _ => Interlocked.Increment(ref added);

        var watch = Stopwatch.StartNew();
        group.Close();

        Assert.True(watch.Elapsed < _closeLimit, $"Closing took {watch.Elapsed}.");
        Assert.False(_memory.CanBeTaken(TimeSpan.Zero));

        scan.LetGo();
        Assert.True(_memory.CanBeTaken(_patience));
        Thread.Sleep(100);
        Assert.Equal(0, added);
        Assert.Empty(group.Hardware);
    }

    [Fact]
    public void ClosedGroup_PublishesNothingAndStartsNoThread()
    {
        MemoryGroup group = _memory.CreateGroup();
        DimmMemory[] modules = Modules(group.Hardware);
        HangingRead read = StartHangingRead(modules);
        _memory.Temperature = 60;

        group.Close();
        read.LetGo();
        Assert.True(_memory.CanBeTaken(_patience));

        int tries = _memory.Tries;
        Assert.Equal([33f, 33f], Update(modules));

        // On a busy bus an open group starts a thread for each module, and those read when the bus comes free.
        using (new OtherProgram(_memory))
            Update(modules);

        Thread.Sleep(100);
        Assert.Equal([33f, 33f], Update(modules));
        Assert.Equal(tries, _memory.Tries);
    }

    [Fact]
    public void ClosedBus_RefusesEveryUse()
    {
        var bus = new MemoryBus(_patience);
        Assert.True(bus.TryUse(() => 1, 0, out int result));
        Assert.Equal(1, result);

        Assert.True(bus.Close(TimeSpan.Zero));

        Assert.False(bus.TryUse(() => 1, 0, out _));
        Assert.Null(bus.UseLater(() => 1));
        Assert.True(bus.Close(TimeSpan.Zero));
    }

    [Fact]
    public void LockThatCannotBeOpened_IsNoPermission()
    {
        string name = _memory.LockName + ".Denied";
        var security = new MutexSecurity();
        security.AddAccessRule(new MutexAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), MutexRights.FullControl, AccessControlType.Deny));
        using Mutex denied = MutexAcl.Create(false, name, out _, security);

        Mutexes.Close();
        Mutexes.Open(name + ".PSU", name);
        var bus = new MemoryBus(_patience);

        Assert.False(bus.TryUse(() => 1, 0, out _));
        Assert.True(bus.Close(TimeSpan.Zero));
    }

    [Fact]
    public void EndOfTheProcess_ClosesADriverThatAReadStillUses()
    {
        Computer computer = CreateComputer();
        computer.Open();
        HangingRead read = StartHangingRead(Modules(computer.Hardware));
        computer.Close();
        SimulatedDriver driver = Assert.Single(_drivers);
        Assert.False(driver.IsClosed);

        HardwareDriver.CloseLeftovers();

        Assert.True(driver.IsClosed);
        read.LetGo();
        Assert.True(_memory.CanBeTaken(_patience));
    }

    [Fact]
    public void EndOfTheProcess_LeavesTheDriverOfAnOpenSession()
    {
        Computer computer = CreateComputer();
        computer.Open();

        HardwareDriver.CloseLeftovers();

        Assert.False(Assert.Single(_drivers).IsClosed);
        computer.Close();
        Assert.True(_drivers[0].IsClosed);
    }

    /// <summary>
    /// Keeps the bus busy while the modules update, so that each starts a thread. The first of them that gets the bus hangs in its read.
    /// </summary>
    private HangingRead StartHangingRead(DimmMemory[] modules)
    {
        HangingRead read;

        Assert.Equal(2, modules.Length);
        using (new OtherProgram(_memory))
        {
            read = new HangingRead(_memory);
            Update(modules);
        }

        read.WaitUntilInside();
        return read;
    }

    /// <summary>
    /// Updates the modules on a thread of their own while the bus is free. The first read hangs there.
    /// </summary>
    private HangingRead StartHangingUpdate(DimmMemory[] modules, out Thread updating)
    {
        var read = new HangingRead(_memory);
        updating = new Thread(() =>
        {
            foreach (DimmMemory module in modules)
                module.Update();
        }) { IsBackground = true };

        updating.Start();
        read.WaitUntilInside();
        return read;
    }

    private Computer CreateComputer()
    {
        Computer computer = null;
        computer = new Computer(null, new Computer.OpenDependencies(
            () => null,
            session =>
            {
                HardwareDriver.OpenComputerSession(session);

                // The session opens the real locks of this machine. Use those of the test instead.
                Mutexes.Close();
                Mutexes.Open(_memory.LockName + ".PSU", _memory.LockName);
            },
            HardwareDriver.CloseComputerSession,
            add =>
            {
                if (computer.IsMemoryEnabled)
                    add(CreateGroup());
            },
            _ => CreateGroup())) { IsMemoryEnabled = true };

        return computer;

        static MemoryGroup CreateGroup() => new(new TestSettings(), 2, MemoryGroup.CreateProvider, TimeSpan.FromMilliseconds(5));
    }

    /// <summary>
    /// Holds the next transfer that reads inside the bus.
    /// </summary>
    private sealed class HangingRead
    {
        private readonly ManualResetEventSlim _inside = new();
        private readonly ManualResetEventSlim _letGo = new();
        private int _transfers;

        public HangingRead(SimulatedMemory memory)
        {
            memory.WhenReading = () =>
            {
                if (Interlocked.Increment(ref _transfers) != 1)
                    return;

                _inside.Set();
                _letGo.Wait();
            };
        }

        public void WaitUntilInside() => Assert.True(_inside.Wait(_patience), "No read started.");

        public void LetGo() => _letGo.Set();
    }

    private sealed class SimulatedDriver : IHardwareDriver, IMemoryHardwareAccess, IMemorySMBusTransport
    {
        private readonly SimulatedMemory _memory;
        private volatile bool _isClosed;
        private int _transfersAfterClosing;

        public SimulatedDriver(HardwareDriverKind kind, SimulatedMemory memory)
        {
            Name = kind.ToString();
            _memory = memory;
        }

        public bool IsClosed => _isClosed;

        public string Name { get; }

        public IMemorySMBusTransport SMBus => this;

        public int TransfersAfterClosing => _transfersAfterClosing;

        public IMemoryHardwareAccess CreateMemory() => this;

        public void Dispose() => _isClosed = true;

        public bool TryOpen() => !_isClosed;

        public IDisposable AcquireExclusiveAccess() => _memory.AcquireExclusiveAccess();

        public bool TryGetMemoryControllerAccess(out IMemoryControllerAccess access) => _memory.TryGetMemoryControllerAccess(out access);

        public bool TryGetSMBusControllers(out IReadOnlyList<MemorySMBusController> controllers, out DriverIoctlFailure? failure) => _memory.TryGetSMBusControllers(out controllers, out failure);

        public bool TryRead(uint controllerIndex, ushort address, ushort command, ushort length, MemorySMBusTransferFlags flags, out byte[] data, out MemoryAccessError error)
        {
            bool answered = _memory.TryRead(controllerIndex, address, command, length, flags, out data, out error);
            CheckState();
            return answered;
        }

        public bool TryWrite(uint controllerIndex, ushort address, ushort command, byte[] data, MemorySMBusTransferAccessKind accessKind, MemorySMBusTransferFlags flags, out MemoryAccessError error)
        {
            CheckState();
            return _memory.TryWrite(controllerIndex, address, command, data, accessKind, flags, out error);
        }

        public IAmdFamily0F CreateAmdFamily0F() => null;
        public IAmdFamily10 CreateAmdFamily10() => null;
        public IAmdFamily17 CreateAmdFamily17() => null;
        public IChromeOsEc CreateChromeOsEc() => null;
        public IGigabyteIteController CreateGigabyteIteController() => null;
        public IIntelMsr CreateIntelMsr() => null;
        public IIsaBridgeEc CreateIsaBridgeEc() => null;
        public ILpcAcpiEc CreateLpcAcpiEc() => null;
        public ILpcPort CreateLpcPort() => null;
        public INvidiaTemperatureAccess CreateNvidia() => null;
        public IRyzenSmu CreateRyzenSmu() => null;

        private void CheckState()
        {
            if (_isClosed)
                Interlocked.Increment(ref _transfersAfterClosing);
        }
    }
}

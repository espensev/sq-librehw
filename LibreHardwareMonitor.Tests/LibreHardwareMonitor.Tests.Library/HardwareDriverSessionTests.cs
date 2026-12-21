// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.KernelDriver;
using Xunit;

namespace LibreHardwareMonitor.Tests;

// HardwareDriver keeps the selected driver and the session count in process-wide state.
[CollectionDefinition(nameof(HardwareDriverSessionTests), DisableParallelization = true)]
public sealed class HardwareDriverSessionCollection;

/// <summary>
/// Covers the shared driver session and driver switching without opening a kernel driver: the test groups never ask for one.
/// </summary>
[Collection(nameof(HardwareDriverSessionTests))]
public sealed class HardwareDriverSessionTests : IDisposable
{
    public HardwareDriverSessionTests() => HardwareDriver.Kind = HardwareDriverKind.PawnIo;

    public void Dispose() => HardwareDriver.Kind = HardwareDriverKind.PawnIo;

    [Fact]
    public void TwoComputers_ShareProcessResourcesUntilBothClose()
    {
        Computer first = CreateComputer(out _);
        Computer second = CreateComputer(out _);

        first.Open();
        second.Open();
        second.Close();
        Assert.NotNull(OpCode.CpuId);
        Assert.Throws<InvalidOperationException>(() => HardwareDriver.Kind = HardwareDriverKind.Hawk);

        first.Close();
        Assert.Null(OpCode.CpuId);
        HardwareDriver.Kind = HardwareDriverKind.Hawk;
        Assert.Equal(HardwareDriverKind.Hawk, HardwareDriver.Kind);
    }

    [Fact]
    public void Switch_ReopensEveryGroupWithTheNewDriver()
    {
        Computer computer = CreateComputer(out List<TestGroup> groups);
        computer.Open();

        computer.SwitchHardwareDriver(HardwareDriverKind.Hawk);

        Assert.True(computer.IsOpen);
        Assert.Equal(HardwareDriverKind.Hawk, HardwareDriver.Kind);
        Assert.Equal([HardwareDriverKind.PawnIo, HardwareDriverKind.Hawk], groups.ConvertAll(group => group.CreatedWith));
        Assert.Equal(1, groups[0].CloseCount);
        Assert.Equal(0, groups[1].CloseCount);

        computer.Close();
        Assert.Equal(1, groups[1].CloseCount);
    }

    [Fact]
    public void Switch_WhenNewDriverIsUnavailable_RestoresThePreviousDriverAndSession()
    {
        var unavailable = new InvalidOperationException("Could not open the HAWK driver.");
        Computer computer = CreateComputer(out List<TestGroup> groups, () =>
        {
            if (HardwareDriver.Kind == HardwareDriverKind.Hawk)
                throw unavailable;
        });
        computer.Open();

        Assert.Same(unavailable, Assert.Throws<InvalidOperationException>(() => computer.SwitchHardwareDriver(HardwareDriverKind.Hawk)));

        Assert.True(computer.IsOpen);
        Assert.Equal(HardwareDriverKind.PawnIo, HardwareDriver.Kind);
        Assert.Equal([HardwareDriverKind.PawnIo, HardwareDriverKind.PawnIo], groups.ConvertAll(group => group.CreatedWith));
        computer.Close();
        Assert.All(groups, group => Assert.Equal(1, group.CloseCount));
    }

    [Fact]
    public void Switch_IsRefusedWhileClosedOrSharedAndLeavesTheSessionAlone()
    {
        Computer computer = CreateComputer(out List<TestGroup> groups);
        Assert.Throws<InvalidOperationException>(() => computer.SwitchHardwareDriver(HardwareDriverKind.Hawk));

        Computer other = CreateComputer(out _);
        computer.Open();
        other.Open();
        Assert.Throws<InvalidOperationException>(() => computer.SwitchHardwareDriver(HardwareDriverKind.Hawk));
        Assert.True(computer.IsOpen);
        Assert.Equal(0, Assert.Single(groups).CloseCount);
        Assert.Equal(HardwareDriverKind.PawnIo, HardwareDriver.Kind);

        other.Close();
        computer.SwitchHardwareDriver(HardwareDriverKind.Hawk);
        Assert.Equal(HardwareDriverKind.Hawk, HardwareDriver.Kind);
        computer.Close();
    }

    [Fact]
    public void LifecycleCallsDuringASwitch_AreIgnored()
    {
        Computer computer = CreateComputer(out List<TestGroup> groups);
        computer.Open();
        computer.HardwareRemoved += _ =>
        {
            computer.Open();
            computer.Reset();
        };
        computer.HardwareAdded += _ =>
        {
            computer.Close();
            computer.Reset();
            Assert.Throws<InvalidOperationException>(() => computer.SwitchHardwareDriver(HardwareDriverKind.PawnIo));
        };

        computer.SwitchHardwareDriver(HardwareDriverKind.Hawk);

        Assert.True(computer.IsOpen);
        Assert.Equal(2, groups.Count);
        Assert.Equal(0, groups[1].CloseCount);
        computer.Close();
        Assert.False(computer.IsOpen);
    }

    private static Computer CreateComputer(out List<TestGroup> groups, Action requireDriver = null)
    {
        var created = new List<TestGroup>();
        groups = created;

        return new Computer(null, new Computer.OpenDependencies(
            () => null,
            HardwareDriver.OpenComputerSession,
            HardwareDriver.CloseComputerSession,
            add =>
            {
                var group = new TestGroup();
                created.Add(group);
                add(group);
            },
            requireDriver: requireDriver ?? (() => { })));
    }

    private sealed class TestGroup : IGroup
    {
        public HardwareDriverKind CreatedWith { get; } = HardwareDriver.Kind;

        public int CloseCount { get; private set; }

        public IReadOnlyList<IHardware> Hardware { get; } = [new TestHardware()];

        public string GetReport() => null;

        public void Close() => CloseCount++;
    }

    private sealed class TestHardware() : LibreHardwareMonitor.Hardware.Hardware("Test", new Identifier("driver-session"), new TestSettings())
    {
        public override HardwareType HardwareType => HardwareType.Cpu;

        public override void Update() { }
    }

    private sealed class TestSettings : ISettings
    {
        public bool Contains(string name) => false;

        public string GetValue(string name, string value) => value;

        public void Remove(string name) { }

        public void SetValue(string name, string value) { }
    }
}

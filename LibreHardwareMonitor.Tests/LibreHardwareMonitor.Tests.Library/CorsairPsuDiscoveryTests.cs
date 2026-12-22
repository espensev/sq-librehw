// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using HidSharp;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Psu;
using LibreHardwareMonitor.Hardware.Psu.Corsair;
using Xunit;
using static LibreHardwareMonitor.Tests.CorsairPsuTestFixture;

namespace LibreHardwareMonitor.Tests;

[Collection("Corsair PSU mutex")]
public sealed class CorsairPsuDiscoveryTests : IDisposable
{
    public CorsairPsuDiscoveryTests() => Mutexes.Open($@"Local\LibreHardwareMonitor.CorsairPsuTests.{Guid.NewGuid():N}");

    public void Dispose() => Mutexes.Close();

    [Fact]
    public void FirmwareInfo_MismatchedVendorReply_ReproducesReportedError()
    {
        var device = new TestDevice("unresponsive-psu", Failure.VendorReply);
        using var psu = new UsbApi.Connection(device, 5000);

        ProtocolError error = Assert.Throws<ProtocolError>(() => UsbApi.FwInfo(psu));

        Assert.Contains("Can't read vendor string", error.Message);
        Assert.Contains(device.DevicePath, error.Message);
    }

    [Fact]
    public void FirmwareInfo_StaleReplies_UsesMatchingIdentityPayload()
    {
        var device = new TestDevice("stale-psu", Failure.StaleIdentityReply);
        using var psu = new UsbApi.Connection(device, 5000);

        UsbApi.FirmwareInfo info = UsbApi.FwInfo(psu);

        Assert.Equal("CORSAIR", info.Vendor);
        Assert.Equal("HX1500i", info.Product);
        Assert.Equal(4, Assert.Single(device.Streams).ReadCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(18)]
    public void FirmwareInfo_TruncatedReplies_ReportsBoundedProtocolFailure(int replyLength)
    {
        var device = new TestDevice("short-psu") { ReplyLength = replyLength };
        using var psu = new UsbApi.Connection(device, 5000);

        ProtocolError error = Assert.Throws<ProtocolError>(() => UsbApi.FwInfo(psu));

        Assert.Contains("Can't read vendor string", error.Message);
        Assert.Equal(3, Assert.Single(device.Streams).WriteCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void FirmwareInfo_OnlyMismatchedReplies_StopsAfterThreeTries(int waitingReplies)
    {
        var device = new TestDevice("stale-psu", Failure.VendorReply);
        using var psu = new UsbApi.Connection(device, 5000);
        for (int i = 0; i < waitingReplies; i++)
            device.Handle(3, UsbApi.Command.TOTAL_UPTIME);

        Assert.Throws<ProtocolError>(() => UsbApi.FwInfo(psu));

        TestStream used = Assert.Single(device.Streams);
        Assert.Equal(3, used.WriteCount);
        Assert.InRange(used.ReadCount, 3, 100);
    }

    /// <summary>
    /// The three ways in which a PSU says that it does not have a command. The live HX1500i shows the first two.
    /// </summary>
    [Theory]
    [InlineData("repeats its last reply")]
    [InlineData("says nothing")]
    [InlineData("answers for another command")]
    public void OptionalCommands_WithoutAnAnswer_AreNotThere(string refusal)
    {
        var device = new TestDevice("unsupported-psu", refusal == "repeats its last reply" ? Failure.UnsupportedInputCurrent : Failure.None);
        using var psu = new UsbApi.Connection(device, 5000);
        UsbApi.FwInfo(psu);
        TestStream used = Assert.Single(device.Streams);
        int writes = used.WriteCount;
        int reads = used.ReadCount;
        device.Loses = _ => refusal == "says nothing";
        device.RejectedCommand = refusal == "answers for another command" ? UsbApi.Command.IN_AMPS : null;

        Assert.Equal(UsbApi.OptionalCommands.None, UsbApi.GetOptionalCommands(psu));

        Assert.Equal(writes + 3, used.WriteCount);
        Assert.Equal(reads + (refusal == "says nothing" ? 3 : 6), used.ReadCount); // every try ends with a read that gets nothing
    }

    /// <summary>
    /// The input current is optional, and the PSU is asked for it at every start. Its answer must not decide what the identifier of another sensor means, because the saved labels and
    /// the columns of the daily log belong to the identifier.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Identifiers_KeepTheirMeaning_WhenTheInputCurrentComesOrGoes(bool firstStartHasIt)
    {
        var settings = new TestSettings();
        Dictionary<string, float?> first = Start(firstStartHasIt, sensor => sensor.Name = Meaning(sensor));
        Dictionary<string, float?> second = Start(!firstStartHasIt, sensor =>
        {
            if (first.ContainsKey(sensor.Identifier.ToString()))
                Assert.Equal(Meaning(sensor), sensor.Name);
        });

        string[] shared = [.. first.Keys.Intersect(second.Keys)];
        Assert.Equal(17, shared.Length);
        Assert.All(shared, id => Assert.Equal(first[id], second[id]));
        Assert.Equal(["/psu/corsair/0/current/17"], first.Keys.Union(second.Keys).Except(shared));
        // The installed HX1500i has no input current. These are its identifiers since the first logs.
        Assert.Equal(["current/7 20", "current/8 8", "current/9 4", "power/10 240", "power/11 40", "power/12 13", "power/14 293"],
                     shared.Where(id => id.Contains("/current/") || id.Contains("/power/")).Where(id => !id.EndsWith("/13"))
                           .Select(id => $"{id["/psu/corsair/0/".Length..]} {first[id]}"));

        Dictionary<string, float?> Start(bool hasInputCurrent, Action<ISensor> inspect)
        {
            var device = new TestDevice("psu", hasInputCurrent ? Failure.None : Failure.UnsupportedInputCurrent) { DistinctRails = true, NumericValue = 500 };
            var group = new CorsairPsuGroup(settings, [device]);
            try
            {
                IHardware hardware = Assert.Single(group.Hardware);
                hardware.Update();
                Assert.All(hardware.Sensors, inspect);
                return hardware.Sensors.OrderBy(sensor => sensor.Index).ToDictionary(sensor => sensor.Identifier.ToString(), sensor => sensor.Value);
            }
            finally { group.Close(); }
        }

        // What the sensor measures, told by its reading: every rail reads differently.
        static string Meaning(ISensor sensor) => $"{sensor.SensorType} that reads {sensor.Value}";
    }

    [Theory]
    [InlineData(Failure.VendorReply, "Can't read vendor string")]
    [InlineData(Failure.ProductReply, "Can't read product")]
    [InlineData(Failure.ReadIo, "device disconnected")]
    [InlineData(Failure.ReadTimeout, "does not answer")]
    [InlineData(Failure.OpenDenied, "device access denied")]
    public void Discovery_OneDeviceFails_KeepsWorkingDevicesAndReportsFailure(Failure failure, string message)
    {
        var first = new TestDevice("first");
        var failed = new TestDevice("failed", failure);
        var last = new TestDevice("last");

        var group = new CorsairPsuGroup(new TestSettings(), [first, failed, last]);
        try
        {
            Assert.Equal(2, group.Hardware.Count);
            Assert.All(group.Hardware, hardware => Assert.Equal("Corsair HX1500i", hardware.Name));
            Assert.All(group.Hardware, hardware => Assert.NotEmpty(hardware.Sensors));
            Assert.Equal(["/psu/corsair/0", "/psu/corsair/2"], group.Hardware.Select(hardware => hardware.Identifier.ToString()));
            Assert.Contains(failed.DevicePath, group.GetReport());
            Assert.Contains(message, group.GetReport());
            Assert.All(first.Streams.Concat(failed.Streams).Concat(last.Streams), stream => Assert.True(stream.IsDisposed));
        }
        finally
        {
            group.Close();
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void Discovery_FailureAndRecovery_PreserveSupportedSlotsAndSavedSensorLabels(int failedSlots)
    {
        var settings = new TestSettings();
        TestDevice[] supported = [new("first"), new("middle"), new("last")];
        var unsupported = new TestDevice("unsupported") { ProductId = 0xffff };
        HidDevice[] devices = [unsupported, supported[0], unsupported, supported[1], supported[2]];
        string[] identifiers = ["/psu/corsair/0", "/psu/corsair/1", "/psu/corsair/2"];
        string[] labels = ["First VRM", "Middle VRM", "Last VRM"];

        var healthy = new CorsairPsuGroup(settings, devices);
        try
        {
            Assert.Equal(identifiers, healthy.Hardware.Select(hardware => hardware.Identifier.ToString()));
            for (int index = 0; index < supported.Length; index++)
                VrmSensor(healthy.Hardware[index]).Name = labels[index];
        }
        finally { healthy.Close(); }

        for (int index = 0; index < supported.Length; index++)
            supported[index].Failure = (failedSlots & (1 << index)) != 0 ? Failure.VendorReply : Failure.None;

        var failed = new CorsairPsuGroup(settings, devices);
        try
        {
            int[] workingSlots = Enumerable.Range(0, supported.Length).Where(index => (failedSlots & (1 << index)) == 0).ToArray();
            Assert.Equal(workingSlots.Select(index => identifiers[index]), failed.Hardware.Select(hardware => hardware.Identifier.ToString()));
            Assert.Equal(workingSlots.Select(index => labels[index]), failed.Hardware.Select(hardware => VrmSensor(hardware).Name));
        }
        finally { failed.Close(); }

        foreach (TestDevice device in supported)
            device.Failure = Failure.None;

        var recovered = new CorsairPsuGroup(settings, devices);
        try
        {
            Assert.Equal(identifiers, recovered.Hardware.Select(hardware => hardware.Identifier.ToString()));
            Assert.Equal(labels, recovered.Hardware.Select(hardware => VrmSensor(hardware).Name));
            Assert.Empty(unsupported.Streams);
            Assert.All(supported.SelectMany(device => device.Streams), stream => Assert.True(stream.IsDisposed));
        }
        finally { recovered.Close(); }

        static ISensor VrmSensor(IHardware hardware) => Assert.Single(hardware.Sensors, sensor => sensor.SensorType == SensorType.Temperature && sensor.Index == 0);
    }

    [Fact]
    public void ComputerOpen_FailedCorsairDiscovery_KeepsOtherHardwareAndAllowsRetry()
    {
        var settings = new TestSettings();
        var device = new TestDevice("unresponsive-psu", Failure.VendorReply);
        var otherHardware = new TestHardware(settings);
        var dependencies = new Computer.OpenDependencies(
            () => null, _ => { }, () => { },
            add =>
            {
                add(new TestGroup(otherHardware));
                add(new CorsairPsuGroup(settings, [device]));
            });
        var computer = new Computer(settings, dependencies);
        try
        {
            computer.Open();

            Assert.Same(otherHardware, Assert.Single(computer.Hardware));
            Assert.All(device.Streams, stream => Assert.True(stream.IsDisposed));

            computer.Close();
            device.Failure = Failure.None;
            computer.Open();

            Assert.Equal(2, computer.Hardware.Count);
            Assert.Contains(computer.Hardware, hardware => hardware.HardwareType == HardwareType.Psu);
        }
        finally
        {
            computer.Close();
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Discovery_ContendedDevice_IsRetriedUntilItAnswers(int unanswered)
    {
        var device = new TestDevice("contended-psu");
        device.OnAccess = () => device.Failure = device.Streams.Count <= unanswered ? Failure.VendorReply : Failure.None;

        var group = new CorsairPsuGroup(new TestSettings(), [device]);
        try
        {
            Assert.Equal("/psu/corsair/0", Assert.Single(group.Hardware).Identifier.ToString());
            Assert.Equal(unanswered + 1, device.Streams.Count);
            Assert.All(device.Streams, stream => Assert.True(stream.IsDisposed));
            Assert.DoesNotContain("Failed to initialize", group.GetReport());
        }
        finally { group.Close(); }
    }

    [Theory]
    [InlineData(Failure.VendorReply, 4)]
    [InlineData(Failure.OpenDenied, 1)]
    public void Discovery_FailingDevice_IsGivenUpAfterABoundedNumberOfAttempts(Failure failure, int attempts)
    {
        int accesses = 0;
        var device = new TestDevice("silent-psu", failure) { OnAccess = () => accesses++ };

        var group = new CorsairPsuGroup(new TestSettings(), [device]);
        try
        {
            Assert.Empty(group.Hardware);
            // A refused open never yields a stream, so its attempts show as accesses.
            Assert.Equal(attempts, failure == Failure.OpenDenied ? accesses : device.Streams.Count);
        }
        finally { group.Close(); }
    }

    [Fact]
    public void Discovery_UnexpectedFailure_IsNotSuppressed()
    {
        var device = new TestDevice("unexpected", Failure.Unexpected);

        Assert.Throws<InvalidOperationException>(() => new CorsairPsuGroup(new TestSettings(), [device]));
        Assert.True(Assert.Single(device.Streams).IsDisposed);
    }

    private sealed class TestHardware(ISettings settings) : Hardware.Hardware("CPU", new Identifier("test-cpu"), settings)
    {
        public override HardwareType HardwareType => HardwareType.Cpu;
        public override void Update() { }
    }

    private sealed class TestGroup(IHardware hardware) : IGroup
    {
        public IReadOnlyList<IHardware> Hardware { get; } = [hardware];
        public void Close() { }
        public string GetReport() => "Test CPU";
    }

    private sealed class TestSettings : ISettings
    {
        private readonly Dictionary<string, string> _values = [];

        public bool Contains(string name) => _values.ContainsKey(name);
        public string GetValue(string name, string value) => _values.TryGetValue(name, out string stored) ? stored : value;
        public void SetValue(string name, string value) => _values[name] = value;
        public void Remove(string name) => _values.Remove(name);
    }
}

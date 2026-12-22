// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System.Net.NetworkInformation;
using LibreHardwareMonitor.Hardware;
using Xunit;
using NetworkAdapter = LibreHardwareMonitor.Hardware.Network.Network;

namespace LibreHardwareMonitor.Tests;

/// <summary>
/// Loads that cannot be. The logs of SND-DESK from 8 to 21 December 2026 hold engine loads from -1,217,622% to 38,024%, and 8.8 million utilizations that are not a number.
/// </summary>
public sealed class ImpossibleLoadTests
{
    [Theory]
    [InlineData(0, 1000, 0f)]
    [InlineData(250, 1000, 25f)]
    [InlineData(1000, 1000, 100f)]
    [InlineData(2000, 1000, 100f)]   // together with work from before the first read
    [InlineData(2001, 1000, null)]   // the counter jumped
    [InlineData(380000, 1000, null)]
    [InlineData(-1, 1000, null)]     // the counter fell
    [InlineData(0, 0, null)]
    [InlineData(5, 0, null)]
    [InlineData(5, -1, null)]
    public void EngineLoad_IsAPercentageOrUnavailable(long runningTime, long elapsedTime, float? expected)
    {
        Assert.Equal(expected, D3DDisplayDevice.GetNodeLoad(runningTime, elapsedTime));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 5000)]
    [InlineData(-1, 0)]
    [InlineData(-1, 5000)]
    public void AdapterWithoutALinkSpeed_HasNoUtilization(long speed, long traffic)
    {
        var adapter = new TestAdapter(speed);
        var network = new NetworkAdapter(adapter, new TestSettings());

        adapter.Received += traffic;
        network.Update();

        Assert.Null(Utilization(network));
    }

    [Fact]
    public void AdapterWithALinkSpeed_HasOne()
    {
        var adapter = new TestAdapter(1_000_000_000);
        var network = new NetworkAdapter(adapter, new TestSettings());

        network.Update();
        Assert.Equal(0f, Utilization(network));

        adapter.Received += 5_000_000;
        network.Update();
        Assert.InRange(Utilization(network).Value, float.Epsilon, 100f);
    }

    private static float? Utilization(NetworkAdapter network) => Assert.Single(network.Sensors, sensor => sensor.SensorType == SensorType.Load).Value;

    private sealed class TestAdapter : NetworkInterface
    {
        public TestAdapter(long speed) => Speed = speed;

        public long Received { get; set; }

        public override string Description => Name;
        public override string Id => "{TEST}";
        public override bool IsReceiveOnly => false;
        public override string Name => "Test adapter";
        public override NetworkInterfaceType NetworkInterfaceType => NetworkInterfaceType.Ethernet;
        public override OperationalStatus OperationalStatus => OperationalStatus.Up;
        public override long Speed { get; }
        public override bool SupportsMulticast => false;

        public override IPInterfaceProperties GetIPProperties() => null;
        public override IPInterfaceStatistics GetIPStatistics() => new Statistics(Received);
        public override IPv4InterfaceStatistics GetIPv4Statistics() => new Statistics4(Received);
        public override PhysicalAddress GetPhysicalAddress() => PhysicalAddress.None;
        public override bool Supports(NetworkInterfaceComponent networkInterfaceComponent) => true;
    }

    private sealed class Statistics : IPInterfaceStatistics
    {
        public Statistics(long received) => BytesReceived = received;

        public override long BytesReceived { get; }
        public override long BytesSent => 0;
        public override long IncomingPacketsDiscarded => 0;
        public override long IncomingPacketsWithErrors => 0;
        public override long IncomingUnknownProtocolPackets => 0;
        public override long NonUnicastPacketsReceived => 0;
        public override long NonUnicastPacketsSent => 0;
        public override long OutgoingPacketsDiscarded => 0;
        public override long OutgoingPacketsWithErrors => 0;
        public override long OutputQueueLength => 0;
        public override long UnicastPacketsReceived => 0;
        public override long UnicastPacketsSent => 0;
    }

    private sealed class Statistics4 : IPv4InterfaceStatistics
    {
        public Statistics4(long received) => BytesReceived = received;

        public override long BytesReceived { get; }
        public override long BytesSent => 0;
        public override long IncomingPacketsDiscarded => 0;
        public override long IncomingPacketsWithErrors => 0;
        public override long IncomingUnknownProtocolPackets => 0;
        public override long NonUnicastPacketsReceived => 0;
        public override long NonUnicastPacketsSent => 0;
        public override long OutgoingPacketsDiscarded => 0;
        public override long OutgoingPacketsWithErrors => 0;
        public override long OutputQueueLength => 0;
        public override long UnicastPacketsReceived => 0;
        public override long UnicastPacketsSent => 0;
    }

    private sealed class TestSettings : ISettings
    {
        public bool Contains(string name) => false;
        public string GetValue(string name, string value) => value;
        public void SetValue(string name, string value) { }
        public void Remove(string name) { }
    }
}

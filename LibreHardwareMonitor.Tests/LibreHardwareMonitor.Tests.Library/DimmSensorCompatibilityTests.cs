// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System.Linq;
using BlackSharp.Hardware.Memory.Reading;
using LibreHardwareMonitor.Hardware.Memory;
using Xunit;

namespace LibreHardwareMonitor.Tests;

public sealed class DimmSensorCompatibilityTests
{
    // Upstream index of each timing a DDR5 module reports, with the index and name published before the port.
    [Theory]
    [InlineData(20, 20, "tCKAVGmin (Minimum Cycle Time)")]
    [InlineData(26, 26, "tRC (Active to Active/Refresh Delay Time)")]
    [InlineData(34, 27, "tWR (Write Recovery Time)")]
    [InlineData(27, 28, "tRFC1 (Normal Refresh Recovery Time)")]
    [InlineData(28, 29, "tRFC2 (Fine Granularity Refresh Recovery Time)")]
    [InlineData(37, 30, "tRFCsb (Same Bank Refresh Recovery Time)")]
    [InlineData(38, 31, "tRFC1_dlr (Normal Refresh Recovery Time 3DS)")]
    [InlineData(39, 32, "tRFC2_dlr (Fine Granularity Refresh Recovery Time 3DS)")]
    [InlineData(40, 33, "tRFCsb_dlr (Same Bank Refresh Recovery Time 3DS)")]
    public void Ddr5Timing_KeepsItsIdentifierAndName(int upstreamIndex, int expectedIndex, string expectedName)
    {
        int index = DimmSensorCompatibility.GetTimingIndex(upstreamIndex, isDdr5: true);

        Assert.Equal(expectedIndex, index);
        Assert.Equal(expectedName, DimmSensorCompatibility.GetTimingName(index, isDdr5: true, "package name"));
    }

    [Theory]
    [InlineData(27, "tRFC1 (Refresh Recovery Delay Time)")]
    [InlineData(34, "tWR (Write Recovery Time)")]
    [InlineData(36, "tWTR_L (Write to Read Time)")]
    public void Ddr4Timing_KeepsItsIdentifierAndName(int index, string expectedName)
    {
        Assert.Equal(index, DimmSensorCompatibility.GetTimingIndex(index, isDdr5: false));
        Assert.Equal(expectedName, DimmSensorCompatibility.GetTimingName(index, isDdr5: false, "package name"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryUpstreamTiming_GetsADistinctIdentifier(bool isDdr5)
    {
        int[] indices = Enumerable.Range(20, 27)
                                  .Except([41, 42])
                                  .Select(index => DimmSensorCompatibility.GetTimingIndex(index, isDdr5))
                                  .ToArray();

        Assert.Equal(indices.Length, indices.Distinct().Count());
        Assert.DoesNotContain(-1, indices);
        Assert.Equal(-1, DimmSensorCompatibility.GetTimingIndex(-1, isDdr5));
        Assert.Equal(-1, DimmSensorCompatibility.GetTimingIndex(41, isDdr5)); // SPD medium time base
        Assert.Equal(-1, DimmSensorCompatibility.GetTimingIndex(42, isDdr5)); // SPD fine time base
        Assert.Equal("package name", DimmSensorCompatibility.GetTimingName(45, isDdr5, "package name"));
    }

    [Fact]
    public void ModuleProvider_NeverProbesOrWritesPowerChips()
    {
        Assert.Equal(MemoryPMICTelemetryAccessMode.Disabled, MemoryGroup.CreateProviderOptions().ReaderOptions.PMICTelemetryAccessMode);
    }

    [Fact]
    public void HardwareName_TellsIdenticalModulesApart()
    {
        Assert.Equal("Kingston - KF560C36-32 (#1)", DimmSensorCompatibility.GetHardwareName("Kingston", "KF560C36-32", 1));
        Assert.Equal("Kingston - KF560C36-32 (#3)", DimmSensorCompatibility.GetHardwareName("Kingston", "KF560C36-32", 3));
        Assert.Equal("DIMM #2", DimmSensorCompatibility.GetHardwareName(null, " ", 2));
    }
}

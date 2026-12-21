// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Globalization;
using LibreHardwareMonitor.Windows.Forms.UI;
using Xunit;

namespace LibreHardwareMonitor.Tests;

/// <summary>
/// The tree, tray, gadget and data.json share this text. Upstream also uses GB/s and TB/s, which this fork has not adopted.
/// </summary>
public sealed class ThroughputTextTests
{
    [Theory]
    [InlineData("Read Rate", null, "-")]
    [InlineData("Read Rate", 0f, "0.0 KB/s")]
    [InlineData("Read Rate", 1048575f, "1024.0 KB/s")]
    [InlineData("Read Rate", 1048576f, "1.0 MB/s")]
    [InlineData("Read Rate", 7516192768f, "7168.0 MB/s")]
    [InlineData("Connection Speed", 100000000f, "100Mbps")]
    [InlineData("Connection Speed", 1000000000f, "1Gbps")]
    [InlineData("Connection Speed", 512f, "512 bps")]
    [InlineData("Connection Speed", 2684354560f, "2.5 Gbps")]
    public void ThroughputToString(string sensorName, float? value, string expected)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            Assert.Equal(expected, UnitManager.ThroughputToString(sensorName, value));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}

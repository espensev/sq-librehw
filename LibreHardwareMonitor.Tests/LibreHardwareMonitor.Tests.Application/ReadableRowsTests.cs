// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Drawing;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Windows.Forms.UI;
using Xunit;

namespace LibreHardwareMonitor.Tests;

[Collection(WinFormsUiLifetimeCollection.Name)]
public sealed class ReadableRowsTests
{
    private const string GpuName = "NVIDIA GeForce RTX 5090 Founders Edition";

    [Fact]
    public void ToolTip_StartsWithTheFullNameOnlyWhenTheNameDoesNotFit()
    {
        SensorTreeViewFixture.Run(() =>
        {
            var sensors = new SensorTreeFixture();
            SimulatedHardware gpu = sensors.CreateHardware(GpuName, HardwareType.GpuNvidia, "gpu-nvidia", "0");
            gpu.Properties.Add("Driver", "620.10");
            Sensor core = gpu.Add("GPU Core Temperature Beside The Memory", SensorType.Temperature);
            HardwareNode gpuNode = sensors.Show(gpu);
            using var view = new SensorTreeViewFixture(sensors, 900, 400);

            view.Tree.Columns[0].Width = 800;
            Assert.Equal(gpuNode.ToolTip, view.Name.GetToolTip(view.Row(gpuNode)));
            Assert.Empty(view.Name.GetToolTip(view.Row(sensors.NodeOf(core))));

            view.Tree.Columns[0].Width = 200;
            Assert.Equal(GpuName + Environment.NewLine + gpuNode.ToolTip, view.Name.GetToolTip(view.Row(gpuNode)));
            Assert.Equal(core.Name, view.Name.GetToolTip(view.Row(sensors.NodeOf(core))));
        });
    }

    // The widest values seen on the operator's PC, in the comma format it uses.
    [Theory]
    [InlineData(1.0, 100)]
    [InlineData(1.0, 115)]
    [InlineData(1.5, 100)]
    [InlineData(1.5, 115)]
    [InlineData(2.0, 100)]
    [InlineData(2.0, 250)]
    public void CompactValueColumn_ShowsWholeValuesAtEveryDisplayScale(double displayScale, int textPercent)
    {
        const int NodeTextLeftMargin = 3;
        int standardWidth = UiScale.ScaledColumnWidth(100, textPercent);
        int width = UiScale.CompactValueColumnWidth(standardWidth, textPercent, displayScale);

        // 9 pt is 12 pixels at 100%.
        using var font = new Font("Segoe UI", (float)(12 * displayScale * textPercent / 100), GraphicsUnit.Pixel);
        Assert.All(new[] { "1589 RPM", "1000,000 A", "5725,0 MHz" }, value =>
            Assert.InRange(TextRenderer.MeasureText(value, font).Width + NodeTextLeftMargin, 1, width));
    }

    [Theory]
    [InlineData(100, 100, 1.0, 78)]
    [InlineData(100, 100, 1.5, 117)]
    [InlineData(100, 100, 2.0, 156)]
    [InlineData(115, 115, 1.0, 90)]
    [InlineData(60, 100, 1.0, 60)]   // a standard column made narrower still caps the compact one
    [InlineData(60, 100, 1.5, 90)]
    public void CompactValueColumnWidth_IsTheOldWidthScaledWithTheDisplay(int standardWidth, int textPercent, double displayScale, int expected)
    {
        Assert.Equal(expected, UiScale.CompactValueColumnWidth(standardWidth, textPercent, displayScale));
    }
}

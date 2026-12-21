// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using LibreHardwareMonitor.KernelDriver;
using LibreHardwareMonitor.Windows.Forms.UI;
using LibreHardwareMonitor.Windows.Forms.Utilities;
using Xunit;

namespace LibreHardwareMonitor.Tests;

public sealed class HardwareDriverSettingTests
{
    // HAWK installs another kernel driver, so nothing but an explicit choice may select it.
    [Theory]
    [InlineData(null, HardwareDriverKind.PawnIo)]
    [InlineData("", HardwareDriverKind.PawnIo)]
    [InlineData("0", HardwareDriverKind.PawnIo)]
    [InlineData("unknown", HardwareDriverKind.PawnIo)]
    [InlineData("PawnIo", HardwareDriverKind.PawnIo)]
    [InlineData("Hawk", HardwareDriverKind.Hawk)]
    [InlineData("hawk", HardwareDriverKind.Hawk)]
    public void ConfiguredDriver_IsHawkOnlyWhenChosen(string value, HardwareDriverKind expected)
    {
        var settings = new PersistentSettings();
        if (value != null)
            settings.SetValue("hardwareDriver", value);

        Assert.Equal(expected, MainForm.GetConfiguredHardwareDriver(settings));
    }
}

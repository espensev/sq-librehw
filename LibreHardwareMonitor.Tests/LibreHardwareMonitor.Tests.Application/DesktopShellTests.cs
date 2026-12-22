// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Diagnostics;
using System.IO;
using LibreHardwareMonitor.Windows.Forms.Utilities;
using Xunit;

namespace LibreHardwareMonitor.Tests;

public sealed class DesktopShellTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("?")]
    [InlineData("+")]
    [InlineData("*")]
    [InlineData("0.0.0.0")]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.5")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("fe80::1%4")]
    [InlineData("localhost")]
    [InlineData("192.0.2.7/\" /select,C:\\")]
    [InlineData("192.0.2.7 & calc.exe")]
    public void LocalUrl_IsLoopbackUnlessTheListenerHasOneAddress(string listenerIp)
    {
        Assert.Equal("http://127.0.0.1:8085/", HttpServer.GetLocalUrl(listenerIp, 8085));
    }

    [Theory]
    [InlineData("192.0.2.7", 8085, "http://192.0.2.7:8085/")]
    [InlineData("10.1", 80, "http://10.0.0.1:80/")]
    public void LocalUrl_UsesTheParsedAddressOfTheListener(string listenerIp, int port, string expected)
    {
        Assert.Equal(expected, HttpServer.GetLocalUrl(listenerIp, port));
    }

    [Theory]
    [InlineData("http://127.0.0.1:8085/")]
    [InlineData("C:\\Program Files\\Libre Hardware Monitor\\logs")]
    public void StartInfo_HandsOneQuotedTargetToExplorerInTheWindowsFolder(string target)
    {
        ProcessStartInfo startInfo = DesktopShell.CreateStartInfo(target);

        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), startInfo.FileName, ignoreCase: true);
        Assert.True(File.Exists(startInfo.FileName));
        Assert.Equal("\"" + target + "\"", startInfo.Arguments);
        Assert.False(startInfo.UseShellExecute);
    }
}

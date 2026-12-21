// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Diagnostics;
using System.IO;

namespace LibreHardwareMonitor.Windows.Forms.Utilities;

/// <summary>
/// Opens a folder or a local web page on the user's desktop. This application runs as administrator, and so would a
/// program it starts itself. Explorer passes the request on to the desktop, which runs without those rights.
/// </summary>
internal static class DesktopShell
{
    /// <param name="target">A folder of this application or an address it built itself, never text from elsewhere.</param>
    internal static void Open(string target)
    {
        Process.Start(CreateStartInfo(target))?.Dispose();
    }

    internal static ProcessStartInfo CreateStartInfo(string target)
    {
        if (Software.OperatingSystem.IsUnix)
            return new ProcessStartInfo(target) { UseShellExecute = true };

        // The full path keeps another explorer.exe from running with this application's rights.
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        return new ProcessStartInfo(explorer, "\"" + target + "\"") { UseShellExecute = false };
    }
}

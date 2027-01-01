// This Source Code Form is subject to the terms of the GNU Public License, v. 2.0.
// Copyright(C) 2020 Wilken Gottwalt<wilken.gottwalt@posteo.net>
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.
// Implemented after the Linuix kernel driver corsair_psu by Wilken Gottwalt and contributers

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using HidSharp;

namespace LibreHardwareMonitor.Hardware.Psu.Corsair;

public class CorsairPsuGroup : IGroup
{
    private static readonly int[] _productIds =
    {
        0x1c03, // HX550i
        0x1c04, // HX650i
        0x1c05, // HX750i
        0x1c06, // HX850i
        0x1c07, // HX1000i
        0x1c1e, // HX1000i REV2
        0x1c08, // HX1200i
        0x1c1f, // HX1500i

        0x1c09, // RM550i
        0x1c0a, // RM650i
        0x1c0b, // RM750i
        0x1c0c, // RM850i
        0x1c0d, // RM1000i

        // 0x1c11, // AX1600i
    };

    private static readonly ushort _vendorId = 0x1b1c;

    // Another monitor can hold the shared lock, or its replies can arrive in place of ours. A short
    // retry keeps one unlucky start from hiding the PSU until the next one.
    private const int DiscoveryAttempts = 4;
    private const int DiscoveryRetryDelayMilliseconds = 250;

    private readonly List<IHardware> _hardware;
    private readonly StringBuilder _report;

    public CorsairPsuGroup(ISettings settings)
        : this(settings, DeviceList.Local.GetHidDevices(_vendorId))
    {
    }

    /// <param name="settings">The settings of the sensors.</param>
    /// <param name="devices">The devices to look through.</param>
    /// <param name="lockWait">How long a PSU waits for the shared lock, in milliseconds. Tests shorten it.</param>
    /// <param name="lockWaitAfterMiss">How long it waits after a try that got nothing.</param>
    internal CorsairPsuGroup(ISettings settings, IEnumerable<HidDevice> devices, int lockWait = CorsairPsu.LockWait.Usual, int lockWaitAfterMiss = CorsairPsu.LockWait.AfterMiss)
    {
        _report = new StringBuilder();
        _report.AppendLine("Corsair HXi/RMi series PSU Hardware");
        _report.AppendLine();

        _hardware = new List<IHardware>();
        int index = 0;
        foreach (HidDevice dev in devices)
        {
            if (_productIds.Contains(dev.ProductID))
            {
                try
                {
                    CorsairPsu device = Discover(dev, settings, index++, new CorsairPsu.LockWait(lockWait, lockWaitAfterMiss));
                    _hardware.Add(device);
                    _report.AppendLine($"Device name: {device.Name}");
                }
                catch (Exception ex) when (ex is ProtocolError or IOException or TimeoutException or UnauthorizedAccessException)
                {
                    // An unavailable PSU must not abort discovery of the remaining hardware.
                    _report.AppendLine($"Failed to initialize Corsair PSU at {dev.DevicePath}: {ex.Message}");
                }

                _report.AppendLine();
            }
        }
    }

    // All tries share one wait for the lock. So a lock that another program keeps costs the first try its long wait and the later ones a short one.
    private static CorsairPsu Discover(HidDevice device, ISettings settings, int index, CorsairPsu.LockWait lockWait)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return new CorsairPsu(device, settings, index, lockWait: lockWait);
            }
            catch (Exception ex) when (attempt < DiscoveryAttempts && ex is ProtocolError or IOException or TimeoutException)
            {
                Thread.Sleep(DiscoveryRetryDelayMilliseconds);
            }
        }
    }

    public IReadOnlyList<IHardware> Hardware => _hardware;

    public void Close()
    {
        foreach (IHardware iHardware in _hardware)
        {
            if (iHardware is Hardware hardware)
                hardware.Close();
        }
    }

    public string GetReport()
    {
        return _report.ToString();
    }
}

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

    internal CorsairPsuGroup(ISettings settings, IEnumerable<HidDevice> devices)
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
                    CorsairPsu device = Discover(dev, settings, index++);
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

    private static CorsairPsu Discover(HidDevice device, ISettings settings, int index)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return new CorsairPsu(device, settings, index);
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

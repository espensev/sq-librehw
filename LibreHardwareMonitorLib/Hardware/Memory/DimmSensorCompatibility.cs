// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System.Collections.Generic;

namespace LibreHardwareMonitor.Hardware.Memory;

/// <summary>
/// Keeps the memory module names and sensor identifiers that saved layouts, CSV columns and data.json readers already use.
/// Upstream's BlackSharp.Hardware.Memory port gives DDR4 and DDR5 one shared timing table, which reassigns the DDR5 timing indices 27 to 33,
/// and drops the slot number that tells two identical modules apart.
/// </summary>
internal static class DimmSensorCompatibility
{
    // Keeps upstream indices that DDR5 modules did not use before away from the fork's DDR5 indices 27 to 33.
    private const int AdditionalDdr5TimingOffset = 100;

    private static readonly Dictionary<int, string> _sharedTimingNames = new()
    {
        [20] = "tCKAVGmin (Minimum Cycle Time)",
        [21] = "tCKAVGmax (Maximum Cycle Time)",
        [22] = "tAA (CAS Latency Time)",
        [23] = "tRCD (RAS to CAS Delay Time)",
        [24] = "tRP (Row Precharge Delay Time)",
        [25] = "tRAS (Active to Precharge Delay Time)",
        [26] = "tRC (Active to Active/Refresh Delay Time)"
    };

    private static readonly Dictionary<int, string> _ddr4TimingNames = new()
    {
        [27] = "tRFC1 (Refresh Recovery Delay Time)",
        [28] = "tRFC2 (Refresh Recovery Delay Time)",
        [29] = "tRFC4 (Refresh Recovery Delay Time)",
        [30] = "tFAW (Four Activate Window Time)",
        [31] = "tRRD_S (Activate to Activate Delay Time)",
        [32] = "tRRD_L (Activate to Activate Delay Time)",
        [33] = "tCCD_L (CAS to CAS Delay Time)",
        [34] = "tWR (Write Recovery Time)",
        [35] = "tWTR_S (Write to Read Time)",
        [36] = "tWTR_L (Write to Read Time)"
    };

    private static readonly Dictionary<int, string> _ddr5TimingNames = new()
    {
        [27] = "tWR (Write Recovery Time)",
        [28] = "tRFC1 (Normal Refresh Recovery Time)",
        [29] = "tRFC2 (Fine Granularity Refresh Recovery Time)",
        [30] = "tRFCsb (Same Bank Refresh Recovery Time)",
        [31] = "tRFC1_dlr (Normal Refresh Recovery Time 3DS)",
        [32] = "tRFC2_dlr (Fine Granularity Refresh Recovery Time 3DS)",
        [33] = "tRFCsb_dlr (Same Bank Refresh Recovery Time 3DS)"
    };

    // The SMBus address of the module in slot 0 on every controller.
    private const int FirstSpdAddress = 0x50;

    /// <summary>
    /// Gets the slot number for a module's name and identifier. It has always been the slot on the module's own SMBus controller. The package counts eight slots for every
    /// controller before it, which would rename the modules of a board whose first controller has none. That number is only used when another module already has the slot.
    /// </summary>
    internal static int GetSlot(int spdAddress, int packageSlot, IEnumerable<int> usedSlots)
    {
        var used = new HashSet<int>(usedSlots);
        int slot = spdAddress - FirstSpdAddress;

        if (slot >= 0 && !used.Contains(slot))
            return slot;

        slot = packageSlot;
        while (used.Contains(slot))
            slot += 8;

        return slot;
    }

    internal static string GetHardwareName(string manufacturer, string model, int slot)
    {
        return string.IsNullOrWhiteSpace(model)
            ? GetTemperatureName(slot)
            : $"{manufacturer} - {model} (#{slot})";
    }

    internal static string GetTemperatureName(int slot) => $"DIMM #{slot}";

    /// <summary>
    /// Translates upstream's shared timing index to the index this fork uses for the module's memory type, or -1 for values that are not timings.
    /// </summary>
    internal static int GetTimingIndex(int upstreamIndex, bool isDdr5)
    {
        // The SPD medium and fine time bases are the units the timings are encoded in, the same constants for every module.
        if (upstreamIndex is 41 or 42)
            return -1;

        if (!isDdr5)
            return upstreamIndex;

        return upstreamIndex switch
        {
            34 => 27, // tWR
            27 => 28, // tRFC1
            28 => 29, // tRFC2
            37 => 30, // tRFCsb
            38 => 31, // tRFC1_dlr
            39 => 32, // tRFC2_dlr
            40 => 33, // tRFCsb_dlr
            >= 29 and <= 33 => upstreamIndex + AdditionalDdr5TimingOffset,
            _ => upstreamIndex
        };
    }

    internal static string GetTimingName(int index, bool isDdr5, string packageName)
    {
        return _sharedTimingNames.TryGetValue(index, out string name) || (isDdr5 ? _ddr5TimingNames : _ddr4TimingNames).TryGetValue(index, out name)
            ? name
            : packageName;
    }
}

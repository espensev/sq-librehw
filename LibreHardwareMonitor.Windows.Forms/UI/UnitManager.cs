// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using LibreHardwareMonitor.Windows.Forms.Utilities;

namespace LibreHardwareMonitor.Windows.Forms.UI;

public enum TemperatureUnit
{
    Celsius = 0,
    Fahrenheit = 1
}

public class UnitManager
{

    private readonly PersistentSettings _settings;
    private TemperatureUnit _temperatureUnit;

    public UnitManager(PersistentSettings settings)
    {
        _settings = settings;
        _temperatureUnit = (TemperatureUnit)settings.GetValue("TemperatureUnit", (int)TemperatureUnit.Celsius);
    }

    public TemperatureUnit TemperatureUnit
    {
        get { return _temperatureUnit; }
        set
        {
            _temperatureUnit = value;
            _settings.SetValue("TemperatureUnit", (int)_temperatureUnit);
        }
    }

    public static float? CelsiusToFahrenheit(float? valueInCelsius)
    {
        return valueInCelsius * 1.8f + 32;
    }

    public static float? CelsiusRateToFahrenheit(float? rateInCelsiusPerSecond)
    {
        return rateInCelsiusPerSecond * 1.8f;
    }

    /// <summary>
    /// Formats a throughput sensor value. Connection Speed is reported in bits per second, all other throughput sensors in bytes per second.
    /// </summary>
    public static string ThroughputToString(string sensorName, float? value)
    {
        if (!value.HasValue)
            return "-";

        // data.json and saved views depend on throughput staying in KB/s and MB/s.
        if (sensorName != "Connection Speed")
            return value < 1048576 ? $"{value / 1024:F1} KB/s" : $"{value / 1048576:F1} MB/s";

        switch (value)
        {
            case 100000000:
                return "100Mbps";
            case 1000000000:
                return "1Gbps";
        }

        if (value < 1024)
            return $"{value:F0} bps";

        if (value < 1048576)
            return $"{value / 1024:F1} Kbps";

        if (value < 1073741824)
            return $"{value / 1048576:F1} Mbps";

        return $"{value / 1073741824:F1} Gbps";
    }
}

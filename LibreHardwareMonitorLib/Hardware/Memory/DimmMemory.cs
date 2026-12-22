// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using BlackSharp.Hardware.Abstractions.Enums;
using BlackSharp.Hardware.Localization;
using BlackSharp.Hardware.Memory.Hardware;
using BlackSharp.Hardware.Memory.Models;
using BlackSharpMemoryType = BlackSharp.Hardware.Memory.Enums.MemoryType;
using BlackSharpSensorType = BlackSharp.Hardware.Abstractions.Enums.SensorType;

namespace LibreHardwareMonitor.Hardware.Memory;

internal sealed class DimmMemory : Hardware, IReadingStatus
{
    private const int FirstPmicSensorIndex = 200;
    private const int ReservedSensorIndicesPerPmic = 16;

    private readonly MemoryBus _bus;
    private readonly Dictionary<string, Sensor> _dynamicSensors = new();
    private readonly object _publishing = new();
    private readonly MemoryHardware _source;
    private readonly Dictionary<string, Sensor> _staticSensors = new();
    private volatile bool _isClosed;
    private volatile bool _isPublishedReadingNew;
    private volatile Reading _lastReading;
    private Task<Reading> _laterReading;
    private int _nextDynamicSensorIndex = 100;
    private int _nextAdditionalTemperatureSensorIndex = 6;
    private Reading _publishedReading;

    /// <param name="source">The module. A scan of the bus has just read it.</param>
    /// <param name="slot">The slot number for its name and identifier.</param>
    /// <param name="settings">The settings of its sensors.</param>
    /// <param name="bus">The bus that every later reading uses.</param>
    /// <param name="scannedAt">When that scan started.</param>
    public DimmMemory(MemoryHardware source, int slot, ISettings settings, MemoryBus bus, TimeSpan scannedAt) : base(DimmSensorCompatibility.GetHardwareName(source.Manufacturer, source.Model, slot),
                                                                                                                     new Identifier("memory", "dimm", slot.ToString(CultureInfo.InvariantCulture)),
                                                                                                                     settings)
    {
        _source = source;
        _bus = bus;
        Slot = slot;

        // A scan can hang too, so even the first reading can be too old to count.
        var reading = new Reading(source, scannedAt);
        SynchronizeDynamicSensors(reading, _bus.IsExpired(scannedAt));
        if (HasAnswered(source))
        {
            _lastReading = _publishedReading = reading;
            _isPublishedReadingNew = true;
        }

        AddStaticSensors();
    }

    public override HardwareType HardwareType => HardwareType.Memory;

    /// <summary>
    /// Gets the slot number in this module's name and identifier.
    /// </summary>
    internal int Slot { get; }

    public override IDictionary<string, string> Properties => new SortedDictionary<string, string>
    {
        ["Manufacturer"] = _source.Manufacturer ?? string.Empty,
        ["Model"] = _source.Model ?? string.Empty,
        ["Serial Number"] = _source.SerialNumber ?? string.Empty,
        ["Memory Type"] = _source.Snapshot.MemoryType.ToString(),
        ["SMBus Controller"] = _source.Snapshot.Location.SMBusControllerIndex.ToString(),
        ["SPD Address"] = $"0x{_source.Snapshot.Location.SPDAddress:X2}"
    };

    /// <summary>
    /// Gets whether another thread waits for the bus or reads this module.
    /// </summary>
    internal bool IsReadingElsewhere => _laterReading is { IsCompleted: false };

    /// <inheritdoc />
    public TimeSpan? ReadingAge => _bus.Now - _lastReading?.StartedAt;

    /// <inheritdoc />
    public ReadingState ReadingState
    {
        get
        {
            if (_bus.IsExpired(_lastReading?.StartedAt))
                return ReadingState.Expired;

            return _isPublishedReadingNew ? ReadingState.Fresh : ReadingState.Held;
        }
    }

    public override string GetReport() => _source.GetReport();

    public override void Update()
    {
        // Another program can keep the memory bus for seconds, and one has kept it for an hour. Every other device would wait with this module. So if the bus is not free soon,
        // another thread waits for it and reads the module, and a later update publishes that reading. The module belongs to that thread until it is done.
        Task<Reading> laterReading = _laterReading;
        if (laterReading == null || laterReading.IsCompleted)
        {
            _laterReading = null;
            _lastReading = laterReading?.GetAwaiter().GetResult() ?? _lastReading;

            if (_bus.TryRead(Read, _bus.IsExpired(_lastReading?.StartedAt), out Reading reading))
                _lastReading = reading ?? _lastReading;
            else
                _laterReading = _bus.UseLater(Read);
        }

        Publish();
    }

    /// <summary>
    /// Stops publishing. A read that is still running ends on its own thread, and nobody uses its result.
    /// </summary>
    public override void Close()
    {
        lock (_publishing)
        {
            if (_isClosed)
                return;

            _isClosed = true;
        }

        base.Close();
    }

    /// <summary>
    /// Reads the module while this thread has the bus.
    /// </summary>
    /// <returns>The reading, or null if the module did not answer.</returns>
    private Reading Read()
    {
        if (_isClosed)
            return null;

        // Its age counts from the start, so no value is older than that.
        TimeSpan startedAt = _bus.Now;
        _source.Refresh();

        return HasAnswered(_source) ? new Reading(_source, startedAt) : null;
    }

    /// <summary>
    /// Tells whether the last refresh of the module got an answer. The package reports a failure only for an exception in its reader. If the module or the bus does not answer, it reports
    /// success and leaves the temperature empty.
    /// </summary>
    private static bool HasAnswered(MemoryHardware source)
    {
        MemoryVolatileData data = source.Snapshot.VolatileData;
        bool hasTemperature = data.HasThermalSensor == true && data.ThermalSensorEnabled != false;

        return source.LastRefreshSucceeded && (data.TemperatureCelsius != null || !hasTemperature);
    }

    /// <summary>
    /// Shows the last reading if it is new. Memory warms up and cools down slowly, so a reading holds for a while. After that the measurements have no value.
    /// </summary>
    private void Publish()
    {
        lock (_publishing)
        {
            if (_isClosed)
                return;

            // The update may have waited for the bus, and may not have run for a while. So the age counts now, whether the reading is new or not.
            Reading reading = _lastReading;
            bool isExpired = _bus.IsExpired(reading?.StartedAt);
            bool isNew = !isExpired && reading != _publishedReading;

            if (isExpired)
            {
                ClearMeasurements();
            }
            else if (isNew)
            {
                SynchronizeDynamicSensors(reading);
                _publishedReading = reading;
            }

            _isPublishedReadingNew = isNew;
        }
    }

    /// <summary>
    /// Makes the module's measurements unavailable and keeps the limits it is set to.
    /// </summary>
    private void ClearMeasurements()
    {
        foreach (Sensor sensor in _dynamicSensors.Values)
        {
            if (IsMeasurement(sensor))
                sensor.InvalidateValue();
        }
    }

    /// <summary>
    /// Tells a measurement from a limit that the module is set to.
    /// </summary>
    private static bool IsMeasurement(Sensor sensor) => sensor.Index is 0 or >= FirstPmicSensorIndex;

    /// <param name="reading">What the module said.</param>
    /// <param name="isExpired">Whether that was too long ago. Then only the limits get a value.</param>
    private void SynchronizeDynamicSensors(Reading reading, bool isExpired = false)
    {
        var seen = new HashSet<string>();

        foreach ((string id, string sourceName, BlackSharpSensorType sourceType, float? value) in reading.Sensors)
        {
            if (!TryMapSensorType(sourceType, out SensorType sensorType))
            {
                continue;
            }

            if (!_dynamicSensors.TryGetValue(id, out Sensor sensor))
            {
                int index = GetSensorIndex(id, sourceType);
                if (index < 0)
                {
                    continue;
                }

                string name = sourceName;
                if (sensorType == SensorType.Voltage)
                {
                    name = name.Replace(" VOUT ", " VOut ");
                }
                else if (sensorType == SensorType.Temperature && index == 0)
                {
                    name = DimmSensorCompatibility.GetTemperatureName(Slot);
                }

                sensor = new Sensor(name, index, sensorType, this, _settings);

                _dynamicSensors.Add(id, sensor);
            }

            seen.Add(id);
            if (value.HasValue && !(isExpired && IsMeasurement(sensor)))
                sensor.Value = value;
            else
                sensor.InvalidateValue();

            ActivateSensor(sensor);
        }

        foreach (KeyValuePair<string, Sensor> item in _dynamicSensors)
        {
            if (!seen.Contains(item.Key))
            {
                item.Value.InvalidateValue();
                DeactivateSensor(item.Value);
            }
        }
    }

    private void AddStaticSensors()
    {
        foreach (var sourceInformation in _source.Information)
        {
            if (sourceInformation.InformationKind is not (HardwareInformationKind.Integer or HardwareInformationKind.Number))
            {
                continue;
            }

            string key = sourceInformation.ID.Substring(sourceInformation.ID.LastIndexOf('/') + 1);
            bool isCapacity = key == nameof(MemoryStaticData.CapacityGB);

            bool isDdr5 = _source.Snapshot.MemoryType == BlackSharpMemoryType.DDR5;
            int index = isCapacity ? 50 : DimmSensorCompatibility.GetTimingIndex(GetTimingSensorIndex(key), isDdr5);
            if (index < 0)
            {
                continue;
            }

            if (!_staticSensors.TryGetValue(sourceInformation.ID, out Sensor sensor))
            {
                SensorType sensorType = isCapacity ? SensorType.Data : SensorType.Timing;
                string name = isCapacity ? sourceInformation.Name : DimmSensorCompatibility.GetTimingName(index, isDdr5, sourceInformation.Name);
                sensor = new Sensor(name, index, sensorType, this, _settings);

                _staticSensors.Add(sourceInformation.ID, sensor);
                ActivateSensor(sensor);
            }

            if (isCapacity)
            {
                // The package reports whole GiB, the unit this fork keeps for Data sensors.
                sensor.Value = (float?)_source.Snapshot.StaticData.CapacityGB;
            }
            else if (float.TryParse(sourceInformation.RawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
            {
                sensor.Value = value;
            }
        }
    }

    private static int GetTimingSensorIndex(string key)
    {
        return key switch
        {
            nameof(HardwareTextKey.MinimumCycleTime) => 20,
            nameof(HardwareTextKey.MaximumCycleTime) => 21,
            nameof(HardwareTextKey.MinimumCASLatencyTime) => 22,
            nameof(HardwareTextKey.MinimumRASToCASDelayTime) => 23,
            nameof(HardwareTextKey.MinimumRowPrechargeDelayTime) => 24,
            nameof(HardwareTextKey.MinimumActiveToPrechargeDelayTime) => 25,
            nameof(HardwareTextKey.MinimumActiveToActiveRefreshDelayTime) => 26,
            nameof(HardwareTextKey.MinimumRefreshRecoveryDelayTime1) => 27,
            nameof(HardwareTextKey.MinimumRefreshRecoveryDelayTime2) => 28,
            nameof(HardwareTextKey.MinimumRefreshRecoveryDelayTime4) => 29,
            nameof(HardwareTextKey.MinimumFourActivateWindowTime) => 30,
            nameof(HardwareTextKey.MinimumActivateToActivateDelayDifferentBankGroup) => 31,
            nameof(HardwareTextKey.MinimumActivateToActivateDelaySameBankGroup) => 32,
            nameof(HardwareTextKey.MinimumCASToCASDelaySameBankGroup) => 33,
            nameof(HardwareTextKey.MinimumWriteRecoveryTime) => 34,
            nameof(HardwareTextKey.MinimumWriteToReadTimeDifferentBankGroup) => 35,
            nameof(HardwareTextKey.MinimumWriteToReadTimeSameBankGroup) => 36,
            nameof(HardwareTextKey.SameBankRefreshRecoveryTime) => 37,
            nameof(HardwareTextKey.NormalRefreshRecoveryTime3DSDifferentLogicalRank) => 38,
            nameof(HardwareTextKey.FineGranularityRefreshRecoveryTime3DSDifferentLogicalRank) => 39,
            nameof(HardwareTextKey.SameBankRefreshRecoveryTime3DSDifferentLogicalRank) => 40,
            nameof(HardwareTextKey.MediumTimeBase) => 41,
            nameof(HardwareTextKey.FineTimeBase) => 42,
            nameof(HardwareTextKey.MinimumActivateToActivateDelayTime) => 43,
            nameof(HardwareTextKey.MinimumRefreshRecoveryDelayTime) => 44,
            nameof(HardwareTextKey.MinimumWriteToReadTime) => 45,
            nameof(HardwareTextKey.MinimumReadToPrechargeTime) => 46,
            _ => -1
        };
    }

    private int GetSensorIndex(string id, BlackSharpSensorType sensorType)
    {
        const string pmicPrefix = "/PMIC/";
        int pmicPrefixIndex = id.LastIndexOf(pmicPrefix, StringComparison.Ordinal);

        if (pmicPrefixIndex >= 0)
        {
            return GetPmicSensorIndex(id.Substring(pmicPrefixIndex + pmicPrefix.Length));
        }

        if (sensorType == BlackSharpSensorType.Temperature && id.EndsWith("/Temperature", StringComparison.OrdinalIgnoreCase))
            return 0;

        if (sensorType != BlackSharpSensorType.Temperature)
            return _nextDynamicSensorIndex++;

        const string temperaturePrefix = "/Temperature/";
        int prefixIndex = id.LastIndexOf(temperaturePrefix, StringComparison.Ordinal);

        if (prefixIndex < 0)
            return _nextAdditionalTemperatureSensorIndex++;

        return id.Substring(prefixIndex + temperaturePrefix.Length) switch
        {
            "Resolution" => 1,
            "LowLimit" => 2,
            "HighLimit" => 3,
            "CriticalLimit" when _source.Snapshot.MemoryType != BlackSharpMemoryType.DDR5 => 4,
            "CriticalLowLimit" when _source.Snapshot.MemoryType == BlackSharpMemoryType.DDR5 => 4,
            "CriticalHighLimit" => 5,
            _ => _nextAdditionalTemperatureSensorIndex++
        };
    }

    private int GetPmicSensorIndex(string idSuffix)
    {
        var segments = idSuffix.Split('/');
        if (segments.Length != 3 || !ushort.TryParse(segments[0], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort address))
        {
            return -1;
        }

        int channelIndex = (segments[1], segments[2]) switch
        {
            ("31", "00") => 0, // VDD (SWA)
            ("31", "02") => 1, // VDDQ (SWB)
            ("31", "03") => 2, // VPP (SWC)
            ("31", "05") => 3, // VIN
            ("31", "08") => 4, // 1.8V VOUT
            ("31", "09") => 5, // 1.0V VOUT
            ("0C", "None") => 6, // Total power
            _ => -1
        };

        if (channelIndex < 0)
        {
            return -1;
        }

        foreach (var pmic in _source.Snapshot.Location.PMICLocations)
        {
            if (pmic.Address == address)
            {
                return FirstPmicSensorIndex + pmic.Index * ReservedSensorIndicesPerPmic + channelIndex;
            }
        }

        return -1;
    }

    private static bool TryMapSensorType(BlackSharpSensorType source, out SensorType target)
    {
        switch (source)
        {
            case BlackSharpSensorType.Voltage:
                target = SensorType.Voltage;
                return true;
            case BlackSharpSensorType.Current:
                target = SensorType.Current;
                return true;
            case BlackSharpSensorType.Power:
                target = SensorType.Power;
                return true;
            case BlackSharpSensorType.Temperature:
                target = SensorType.Temperature;
                return true;
            case BlackSharpSensorType.Clock:
                target = SensorType.Clock;
                return true;
            case BlackSharpSensorType.Load:
                target = SensorType.Load;
                return true;
            case BlackSharpSensorType.Data:
            case BlackSharpSensorType.Capacity:
                target = SensorType.Data;
                return true;
            case BlackSharpSensorType.Throughput:
                target = SensorType.Throughput;
                return true;
            case BlackSharpSensorType.Time:
                target = SensorType.TimeSpan;
                return true;
            case BlackSharpSensorType.Energy:
                target = SensorType.Energy;
                return true;
            default:
                target = default;
                return false;
        }
    }

    /// <summary>
    /// What the module said in one read. The package changes its own list of sensors with every read, so the thread that has the bus copies it.
    /// </summary>
    private sealed class Reading
    {
        public Reading(MemoryHardware source, TimeSpan startedAt)
        {
            StartedAt = startedAt;
            Sensors = source.Sensors.Select(sensor => (sensor.ID, sensor.Name, sensor.SensorType, (float?)sensor.Value)).ToArray();
        }

        public (string Id, string Name, BlackSharpSensorType Type, float? Value)[] Sensors { get; }

        public TimeSpan StartedAt { get; }
    }
}

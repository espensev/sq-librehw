// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) 2020 Wilken Gottwalt<wilken.gottwalt@posteo.net>
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.
// Implemented after the Linux kernel driver corsair_psu by Wilken Gottwalt and contributers

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HidSharp;

namespace LibreHardwareMonitor.Hardware.Psu.Corsair;

internal sealed class CorsairPsu : Hardware
{
    // The window asks for the properties, so they must not wait long.
    private const int PropertiesLockTimeout = 500;

    // A sweep normally takes 70 ms. The other hardware waits for it, and so do other programs.
    private const int SweepTimeout = 500;

    // A start normally takes less than half a second. Each command that a PSU lacks takes 150 ms more, and one may lack twelve of them.
    private const int DiscoveryTimeout = 5000;

    private readonly Func<TimeSpan> _clock;
    private readonly List<CompositeSensor> _compositeSensors = [];
    private readonly HidDevice _device;
    private readonly LockWait _lockWait;
    private readonly List<PsuSensor> _sensors = [];

    /// <param name="device">The PSU.</param>
    /// <param name="settings">The settings of its sensors.</param>
    /// <param name="index">Its number for the identifier.</param>
    /// <param name="clock">A time that never goes back. Tests replace it.</param>
    /// <param name="lockWait">How long the start and the polls wait for the shared lock. The tries of one start share it.</param>
    public CorsairPsu(HidDevice device, ISettings settings, int index, Func<TimeSpan> clock = null, LockWait lockWait = null)
        : base("Corsair PSU", new Identifier("psu", "corsair", index.ToString()), settings)
    {
        _device = device;
        _clock = clock;
        _lockWait = lockWait ?? new LockWait();

        if (!_lockWait.Take())
            throw new TimeoutException("Timed out waiting for Corsair PSU access.");

        try
        {
            using var psu = new UsbApi.Connection(device, DiscoveryTimeout, clock);

            UsbApi.Init(psu);
            UsbApi.FirmwareInfo fwInfo = UsbApi.FwInfo(psu);
            Name = $"{CultureInfo.InvariantCulture.TextInfo.ToTitleCase(fwInfo.Vendor.ToLowerInvariant())} {fwInfo.Product}";

            AddSensors(UsbApi.GetOptionalCommands(psu), UsbApi.GetCriticals(psu), settings);
        }
        finally
        {
            Mutexes.ReleaseCorsairLink();
        }
    }

    public override HardwareType HardwareType => HardwareType.Psu;

    public override IDictionary<string, string> Properties
    {
        get
        {
            SortedDictionary<string, string> properties = new();

            if (!Mutexes.WaitCorsairLink(PropertiesLockTimeout))
                return properties;

            try
            {
                using var psu = new UsbApi.Connection(_device, SweepTimeout, _clock);

                float? mode = UsbApi.GetValue(psu, UsbApi.Command.OCPMODE, optional: true);
                if (mode.HasValue)
                    properties.Add("Over-current protection", mode > 1.0 ? "multi-rail" : "single-rail");

                return properties;
            }
            finally
            {
                Mutexes.ReleaseCorsairLink();
            }
        }
    }

    public override void Update()
    {
        Dictionary<PsuSensor, float?> values = null;
        try
        {
            values = Sweep();
        }
        finally
        {
            // Nothing changes before the whole sweep is there. Without one, or without a value, a sensor drops its unfinished average. Its history and extrema stay.
            foreach (PsuSensor sensor in _sensors)
            {
                if (values?[sensor] is { } value)
                    sensor.Value = value;
                else
                    sensor.InvalidateValue();
            }

            foreach (CompositeSensor sensor in _compositeSensors)
                sensor.Record();
        }
    }

    /// <summary>
    /// Reads all sensors while no program that knows the shared lock uses the PSU.
    /// </summary>
    /// <returns>The values, or null if another program kept the lock for longer than <see cref="LockWait" /> allows.</returns>
    /// <exception cref="TimeoutException">The PSU did not answer, or not all of it in time.</exception>
    private Dictionary<PsuSensor, float?> Sweep()
    {
        if (!_lockWait.Take())
            return null;

        try
        {
            // Hold the shared lock across rail selection and all dependent reads.
            // Opening inside the lock also avoids queueing another monitor's reports.
            using var psu = new UsbApi.Connection(_device, SweepTimeout, _clock);

            Dictionary<PsuSensor, float?> values = _sensors.Where(sensor => sensor.Rail == null).ToDictionary(sensor => sensor, sensor => UsbApi.GetValue(psu, sensor.Command));

            foreach (IGrouping<Rail?, PsuSensor> rail in _sensors.Where(sensor => sensor.Rail != null).GroupBy(sensor => sensor.Rail))
            {
                float?[] railValues = UsbApi.GetRail(psu, (byte)rail.Key);
                foreach (PsuSensor sensor in rail)
                    values.Add(sensor, railValues[sensor.Command switch { UsbApi.Command.RAIL_VOLTS => 0, UsbApi.Command.RAIL_AMPS => 1, _ => 2 }]);
            }

            psu.ThrowIfLate();
            return values;
        }
        finally
        {
            Mutexes.ReleaseCorsairLink();
        }
    }

    private void AddSensors(UsbApi.OptionalCommands optionalCommands, UsbApi.Criticals criticals, ISettings settings)
    {
        int sensorIndex = 0;

        _sensors.Add(new PsuSensorWithLimits("VRM",
                                             sensorIndex++,
                                             SensorType.Temperature,
                                             this,
                                             settings,
                                             UsbApi.Command.TEMP0,
                                             null,
                                             criticals.TempMax[0]));

        _sensors.Add(new PsuSensorWithLimits("Case",
                                             sensorIndex++,
                                             SensorType.Temperature,
                                             this,
                                             settings,
                                             UsbApi.Command.TEMP1,
                                             null,
                                             criticals.TempMax[1]));

        _sensors.Add(new PsuSensor("Case", sensorIndex++, SensorType.Fan, this, settings, UsbApi.Command.FAN_RPM));

        _sensors.Add(new PsuSensor("Input", sensorIndex++, SensorType.Voltage, this, settings, UsbApi.Command.IN_VOLTS));
        _sensors.Add(new PsuSensorWithLimits("+12V",
                                             sensorIndex++,
                                             SensorType.Voltage,
                                             this,
                                             settings,
                                             UsbApi.Command.RAIL_VOLTS,
                                             criticals.VoltageMin[(byte)Rail._12V],
                                             criticals.VoltageMax[(byte)Rail._12V],
                                             Rail._12V));

        _sensors.Add(new PsuSensorWithLimits("+5V",
                                             sensorIndex++,
                                             SensorType.Voltage,
                                             this,
                                             settings,
                                             UsbApi.Command.RAIL_VOLTS,
                                             criticals.VoltageMin[(byte)Rail._5V],
                                             criticals.VoltageMax[(byte)Rail._5V],
                                             Rail._5V));

        _sensors.Add(new PsuSensorWithLimits("+3.3V",
                                             sensorIndex++,
                                             SensorType.Voltage,
                                             this,
                                             settings,
                                             UsbApi.Command.RAIL_VOLTS,
                                             criticals.VoltageMin[(byte)Rail._3V],
                                             criticals.VoltageMax[(byte)Rail._3V],
                                             Rail._3V));

        _sensors.Add(new PsuSensorWithLimits("+12V",
                                             sensorIndex++,
                                             SensorType.Current,
                                             this,
                                             settings,
                                             UsbApi.Command.RAIL_AMPS,
                                             null,
                                             criticals.CurrentMax[(byte)Rail._12V],
                                             Rail._12V));

        _sensors.Add(new PsuSensorWithLimits("+5V",
                                             sensorIndex++,
                                             SensorType.Current,
                                             this,
                                             settings,
                                             UsbApi.Command.RAIL_AMPS,
                                             null,
                                             criticals.CurrentMax[(byte)Rail._5V],
                                             Rail._5V));

        _sensors.Add(new PsuSensorWithLimits("+3.3V",
                                             sensorIndex++,
                                             SensorType.Current,
                                             this,
                                             settings,
                                             UsbApi.Command.RAIL_AMPS,
                                             null,
                                             criticals.CurrentMax[(byte)Rail._3V],
                                             Rail._3V));

        PsuSensor[] powerRails =
        [
            new("+12V", sensorIndex++, SensorType.Power, this, settings, UsbApi.Command.RAIL_WATTS, Rail._12V),
            new("+5V", sensorIndex++, SensorType.Power, this, settings, UsbApi.Command.RAIL_WATTS, Rail._5V),
            new("+3.3V", sensorIndex++, SensorType.Power, this, settings, UsbApi.Command.RAIL_WATTS, Rail._3V)
        ];

        _sensors.AddRange(powerRails);
        _sensors.Add(new PsuSensor("Total watts", sensorIndex++, SensorType.Power, this, settings, UsbApi.Command.TOTAL_WATTS));
        _compositeSensors.Add(new CompositeSensor("Total Output",
                                                  sensorIndex++,
                                                  SensorType.Power,
                                                  this,
                                                  settings,
                                                  powerRails,
                                                  (acc, sensor) => acc + sensor.Value));

        ActivateSensor(_compositeSensors[_compositeSensors.Count - 1]);

        _sensors.Add(new PsuSensor("Uptime", sensorIndex++, SensorType.TimeSpan, this, settings, UsbApi.Command.UPTIME, trackMinMax: false));
        _sensors.Add(new PsuSensor("Total uptime", sensorIndex++, SensorType.TimeSpan, this, settings, UsbApi.Command.TOTAL_UPTIME, trackMinMax: false));

        // Last, because not every PSU has it: the identifiers of the other sensors, and with them their settings and log columns, must not depend on it.
        if (optionalCommands.HasFlag(UsbApi.OptionalCommands.InputCurrent))
            _sensors.Add(new PsuSensor("Input", sensorIndex, SensorType.Current, this, settings, UsbApi.Command.IN_AMPS));
    }

    /// <summary>
    /// How long the start and the polls of one PSU wait for the lock that programs share.
    /// </summary>
    /// <remarks>
    /// Another program keeps the lock for longer while the processor is busy. On SND-DESK the Corsair service kept it for 0.4 s at a time when idle, for 1.0 to 1.2 s at 70% processor load and
    /// for 2.0 s at 90%. A wait of 500 ms then got no lock in 14% and 71% of the polls, and each of them left a row without PSU values. The usual wait covers those holds, and the short ones
    /// of two other programs that can be in line before.
    /// All other hardware waits with a poll, and so does whoever needs the computer meanwhile: the window when it saves, and the end of the Windows session. So the wait is no longer than
    /// that, and a wait that got nothing is not repeated at that length: a program that keeps the lock for longer costs one long wait, and short ones until the lock was free again.
    /// </remarks>
    /// <param name="milliseconds">The wait while the lock was free at the last try.</param>
    /// <param name="millisecondsAfterMiss">The wait after a try that got nothing.</param>
    internal sealed class LockWait(int milliseconds = LockWait.Usual, int millisecondsAfterMiss = LockWait.AfterMiss)
    {
        public const int Usual = 2500;
        public const int AfterMiss = 500;

        private bool _missed;

        /// <summary>Waits for the lock. The caller releases it with <see cref="Mutexes.ReleaseCorsairLink" />.</summary>
        /// <returns>Whether this thread has the lock now.</returns>
        public bool Take()
        {
            _missed = !Mutexes.WaitCorsairLink(_missed ? millisecondsAfterMiss : milliseconds);
            return !_missed;
        }
    }

    private class PsuSensor : Sensor
    {
        public PsuSensor(string name, int index, SensorType type, CorsairPsu hardware, ISettings settings, UsbApi.Command cmd, Rail? rail = null, bool trackMinMax = true)
            : base(name, index, false, type, hardware, null, settings, trackMinMax: trackMinMax)
        {
            Command = cmd;
            Rail = rail;

            hardware.ActivateSensor(this);
        }

        public UsbApi.Command Command { get; }

        /// <summary>The rail that the value is from, or null for a value of the whole PSU.</summary>
        public Rail? Rail { get; }
    }

    private class PsuSensorWithLimits
    (
        string name,
        int index,
        SensorType type,
        CorsairPsu hardware,
        ISettings settings,
        UsbApi.Command cmd,
        float? lowCritical,
        float? highCritical,
        Rail? rail = null)
        : PsuSensor(name, index, type, hardware, settings, cmd, rail), ICriticalSensorLimits
    {
        public float? CriticalHighLimit { get; } = highCritical;

        public float? CriticalLowLimit { get; } = lowCritical;
    }

    private enum Rail : byte
    {
        _12V = 0,
        _5V = 1,
        _3V = 2
    }
}

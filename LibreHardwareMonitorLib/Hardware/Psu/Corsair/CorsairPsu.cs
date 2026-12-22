// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) 2020 Wilken Gottwalt<wilken.gottwalt@posteo.net>
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.
// Implemented after the Linux kernel driver corsair_psu by Wilken Gottwalt and contributers

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using HidSharp;

namespace LibreHardwareMonitor.Hardware.Psu.Corsair;

internal sealed class CorsairPsu : Hardware
{
    private const int MutexTimeout = 500;
    private const int WriteTimeout = 250;

    // A sweep normally takes 70 ms. The other hardware waits for it, and so do other programs.
    private const int SweepTimeout = 500;

    private readonly List<CompositeSensor> _compositeSensors = [];
    private readonly HidDevice _device;
    private readonly List<PsuSensor> _sensors = [];

    public CorsairPsu(HidDevice device, ISettings settings, int index)
        : base("Corsair PSU", new Identifier("psu", "corsair", index.ToString()), settings)
    {
        _device = device;

        if (!Mutexes.WaitCorsairLink(MutexTimeout))
            throw new TimeoutException("Timed out waiting for Corsair PSU access.");

        try
        {
            using HidStream stream = OpenStream();

            UsbApi.Init(stream);
            UsbApi.FirmwareInfo fwInfo = UsbApi.FwInfo(stream);
            Name = $"{CultureInfo.InvariantCulture.TextInfo.ToTitleCase(fwInfo.Vendor.ToLowerInvariant())} {fwInfo.Product}";

            AddSensors(UsbApi.GetOptionalCommands(stream), UsbApi.GetCriticals(stream), settings);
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

            if (!Mutexes.WaitCorsairLink(MutexTimeout))
                return properties;

            try
            {
                using HidStream stream = OpenStream();

                float? mode = UsbApi.GetValue(stream, UsbApi.Command.OCPMODE, optional: true);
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
        if (!Mutexes.WaitCorsairLink(MutexTimeout))
        {
            _sensors.ForEach(s => s.Value = null);
            return;
        }

        try
        {
            // Hold the shared lock across rail selection and all dependent reads.
            // Opening inside the lock also avoids queueing another monitor's reports.
            using HidStream stream = OpenStream();
            var sweep = Stopwatch.StartNew();

            foreach (PsuSensor sensor in _sensors.Where(sensor => sensor.Rail == null))
            {
                ThrowIfLate();
                sensor.Value = UsbApi.GetValue(stream, sensor.Command);
            }

            foreach (IGrouping<Rail?, PsuSensor> rail in _sensors.Where(sensor => sensor.Rail != null).GroupBy(sensor => sensor.Rail))
            {
                ThrowIfLate();
                float?[] values = UsbApi.GetRailValues(stream, (byte)rail.Key, UsbApi.Command.RAIL_AMPS, UsbApi.Command.RAIL_WATTS);
                foreach (PsuSensor sensor in rail)
                    sensor.Value = values[sensor.Command switch { UsbApi.Command.RAIL_VOLTS => 0, UsbApi.Command.RAIL_AMPS => 1, _ => 2 }];
            }

            void ThrowIfLate()
            {
                if (sweep.ElapsedMilliseconds > SweepTimeout)
                    throw new TimeoutException("The Corsair PSU takes too long to answer.");
            }
        }
        catch
        {
            _sensors.ForEach(s => s.Value = null);
            throw;
        }
        finally
        {
            Mutexes.ReleaseCorsairLink();
        }
    }

    private HidStream OpenStream()
    {
        HidStream stream = _device.Open();
        stream.ReadTimeout = UsbApi.ReplyTimeout;
        stream.WriteTimeout = WriteTimeout;

        return stream;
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

        _sensors.Add(new PsuSensor("Uptime", sensorIndex++, SensorType.TimeSpan, this, settings, UsbApi.Command.UPTIME, null, true));
        _sensors.Add(new PsuSensor("Total uptime", sensorIndex++, SensorType.TimeSpan, this, settings, UsbApi.Command.TOTAL_UPTIME, null, true));

        // Last, because not every PSU has it: the identifiers of the other sensors, and with them their settings and log columns, must not depend on it.
        if (optionalCommands.HasFlag(UsbApi.OptionalCommands.InputCurrent))
            _sensors.Add(new PsuSensor("Input", sensorIndex, SensorType.Current, this, settings, UsbApi.Command.IN_AMPS));
    }

    private class PsuSensor : Sensor
    {
        public PsuSensor(string name, int index, SensorType type, CorsairPsu hardware, ISettings settings, UsbApi.Command cmd, Rail? rail = null, bool noHistory = false)
            : base(name, index, false, type, hardware, null, settings, noHistory)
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

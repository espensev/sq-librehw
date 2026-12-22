// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Psu.Corsair;
using Xunit;
using static LibreHardwareMonitor.Tests.CorsairPsuTestFixture;

namespace LibreHardwareMonitor.Tests;

/// <summary>
/// Another program reads the same PSU without taking the shared lock, as on SND-DESK. Its rail selection holds for us, its replies arrive in our queue, and it can displace a
/// request of ours. From October to December 2026 that put 11,436 voltages of one rail under the name of another, and left a sixth of the log rows without some or all values.
/// </summary>
[Collection("Corsair PSU mutex")]
public sealed class CorsairPsuSharedUseTests : IDisposable
{
    private const ushort WholePsuValue = 500;
    private static readonly string[] _rails = ["+12V", "+5V", "+3.3V"];

    public CorsairPsuSharedUseTests() => Mutexes.Open($@"Local\LibreHardwareMonitor.CorsairPsuSharedUseTests.{Guid.NewGuid():N}");

    public void Dispose() => Mutexes.Close();

    // Amps of the rails. If they or the watts are alike, those of another rail fit too, and only the order of the replies tells them apart.
    private static readonly Dictionary<string, float[]> _loads = new() { ["usual"] = RailCurrents, ["alike in amps"] = [5.25f, 5, 4], ["alike in watts"] = [2, 4.5f, 7] };

    public static IEnumerable<object[]> Disturbances => from disturbance in _disturbances.Keys
                                                        from load in _loads.Keys
                                                        select new object[] { disturbance, load };

    public static TheoryData<string> Loads => new(_loads.Keys);

    // What the other program does right before one command of ours.
    private static readonly Dictionary<string, Action<TestDevice>> _disturbances = new()
    {
        ["reads a temperature"] = psu => psu.Handle(3, UsbApi.Command.TEMP1),
        ["selects another rail"] = psu => psu.Handle(2, UsbApi.Command.SELECT_RAIL, 2),
        ["reads the voltage of the selected rail"] = psu => psu.Handle(3, UsbApi.Command.RAIL_VOLTS),
        ["reads a rail like we do"] = psu => ReadRail(psu, 1),
        ["reads all rails"] = psu => { ReadRail(psu, 0); ReadRail(psu, 1); ReadRail(psu, 2); },
        ["gets a late current of another rail"] = psu => psu.SendLate(UsbApi.Command.RAIL_AMPS, 1),
        ["gets a late power of another rail"] = psu => psu.SendLate(UsbApi.Command.RAIL_WATTS, 2),
        ["gets a late voltage of another rail"] = psu => psu.SendLate(UsbApi.Command.RAIL_VOLTS, 0)
    };

    [Theory]
    [MemberData(nameof(Disturbances))]
    public void AnotherProgram_AtAnyPointOfASweep_ChangesNoReading(string disturbance, string load)
    {
        int commands = CountCommands();
        for (int position = 1; position <= commands; position++)
            AssertSweep(device => { int count = 0; device.BeforeCommand = _ => { if (++count == position) _disturbances[disturbance](device); }; }, $"{disturbance} before command {position}", load);
    }

    [Theory]
    [MemberData(nameof(Loads))]
    public void AnotherSweep_BetweenOurCommands_ChangesNoReading(string load)
    {
        // The other program works through its own sweep while ours runs, and starts at any point of it.
        Action<TestDevice>[] sweep = Enumerable.Range(0, 3).SelectMany(rail => new Action<TestDevice>[]
        {
            psu => psu.Handle(2, UsbApi.Command.SELECT_RAIL, (byte)rail), psu => psu.Handle(3, UsbApi.Command.RAIL_VOLTS),
            psu => psu.Handle(3, UsbApi.Command.RAIL_AMPS), psu => psu.Handle(3, UsbApi.Command.RAIL_WATTS)
        }).Append(psu => psu.Handle(3, UsbApi.Command.TOTAL_UPTIME)).ToArray();

        for (int start = 0; start < CountCommands(); start++)
        for (int pace = 1; pace <= 3; pace++)
            AssertSweep(device =>
            {
                int count = 0, next = 0;
                device.BeforeCommand = _ =>
                {
                    if (count++ < start)
                        return;

                    for (int i = 0; i < pace && next < sweep.Length; i++)
                        sweep[next++](device);
                };
            }, $"another sweep from command {start}, {pace} at a time", load);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void DisplacedRequest_IsSentAgain(int times)
    {
        int commands = CountCommands();
        for (int position = 1; position <= commands; position++)
            AssertSweep(device => { int count = 0; device.Loses = _ => ++count >= position && count < position + times; }, $"command {position} lost {times}x");
    }

    public static IEnumerable<object[]> MixUps => from rail in Enumerable.Range(0, 3)
                                                  from other in Enumerable.Range(0, 3)
                                                  where other != rail
                                                  from what in new[] { "volts", "amps", "watts", "amps and watts" }
                                                  select new object[] { rail, other, what };

    /// <summary>
    /// The PSU loses our request, and a late reply to the same command about another rail takes its place. It looks like ours: it echoes the command, and nothing else arrives.
    /// </summary>
    [Theory]
    [MemberData(nameof(MixUps))]
    public void LostRequest_AndALateReplyOfAnotherRail_ChangeNoReading(int rail, int other, string what)
    {
        AssertSweep(device => MixUp(device, rail, other, what, times: 1), $"{what} of rail {other} once on rail {rail}");

        // If it happens each time, there is no reading, and never a wrong one.
        var psu = new TestDevice("shared") { DistinctRails = true, NumericValue = WholePsuValue };
        var hardware = new CorsairPsu(psu, new Settings(), 0);
        try
        {
            hardware.Update();
            MixUp(psu, rail, other, what, times: int.MaxValue);
            hardware.Update();

            string name = _rails[rail];
            Assert.All(hardware.Sensors.Where(sensor => sensor.Name == name && sensor.SensorType != SensorType.Voltage), sensor => Assert.Null(sensor.Value));
            Assert.Null(hardware.Sensors.Single(sensor => sensor.Name == "Total Output").Value);
            Assert.Equal(what == "volts" ? null : RailVoltages[rail], hardware.Sensors.Single(sensor => sensor.Name == name && sensor.SensorType == SensorType.Voltage).Value);
            AssertOwnReadings(hardware, $"{what} of rail {other} always on rail {rail}", exceptOf: name);

            psu.Loses = null;
            hardware.Update();
            AssertOwnReadings(hardware, "after the mix-up");
        }
        finally { hardware.Close(); }
    }

    /// <summary>
    /// Volts x amps and watts are two readings, and the load can change in between. The limits come from the logs of SND-DESK. A reading outside them is taken once more.
    /// </summary>
    [Theory]
    [InlineData(0, 0.55f, true)]
    [InlineData(0, 1.8f, true)]
    [InlineData(0, 0.45f, false)]
    [InlineData(0, 2.2f, false)]
    [InlineData(1, 0.8f, true)]
    [InlineData(1, 1.3f, true)]
    [InlineData(1, 0.7f, false)]
    [InlineData(1, 1.4f, false)]
    [InlineData(2, 0.8f, true)]
    [InlineData(2, 0.7f, false)]
    public void LoadThatChangesBetweenAmpsAndWatts_IsReadAgainOnlyOutsideTheMeasuredRange(int rail, float factor, bool fits)
    {
        var device = new TestDevice("load") { DistinctRails = true, NumericValue = WholePsuValue };
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            ISensor power = hardware.Sensors.Single(sensor => sensor.Name == _rails[rail] && sensor.SensorType == SensorType.Power);
            float steady = RailValue(UsbApi.Command.RAIL_WATTS, (byte)rail);
            int calls = 0;
            device.WattsFactor = asked => asked == rail && ++calls == 1 ? factor : 1;

            hardware.Update();

            Assert.Equal(fits ? 1 : 2, calls);
            Assert.InRange(power.Value.GetValueOrDefault(), (fits ? factor : 1) * steady - 1, (fits ? factor : 1) * steady);

            device.WattsFactor = asked => asked == rail ? factor : 1;
            hardware.Update();
            Assert.Equal(fits, power.Value.HasValue);
        }
        finally { hardware.Close(); }
    }

    /// <summary>
    /// What the check cannot tell: a value of another rail that is close enough to fit. The spec lists it.
    /// </summary>
    [Fact]
    public void MixUpWithinTheLimits_IsNotNoticed()
    {
        var device = new TestDevice("shared") { DistinctRails = true, NumericValue = WholePsuValue, Currents = [20, 5, 4] };
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            MixUp(device, rail: 2, other: 1, "amps", times: 1);
            hardware.Update();

            ISensor current = hardware.Sensors.Single(sensor => sensor.Name == "+3.3V" && sensor.SensorType == SensorType.Current);
            Assert.Equal(5f, current.Value); // 4 A is right
        }
        finally { hardware.Close(); }
    }

    [Fact]
    public void WaitingReplies_AreSkipped()
    {
        AssertSweep(device => device.BeforeCommand = _ =>
        {
            device.BeforeCommand = null;
            for (int i = 0; i < 7; i++) // 28 replies; the most that one real sweep met was 25
                ReadRail(device, (byte)(i % 3));
        }, "28 waiting replies");
    }

    [Fact]
    public void Limits_ComeFromTheirOwnRail_WhateverElseReadsThePsu()
    {
        var expected = Limits(new TestDevice("alone") { DistinctRails = true });
        Assert.Equal(["+12V 0 40", "+5V 1 41", "+3.3V 2 42"], expected.Where(limit => !limit.EndsWith(' ')));

        for (int position = 1; position <= 60; position++)
        {
            int count = 0;
            var device = new TestDevice("shared") { DistinctRails = true };
            device.BeforeCommand = _ => { if (++count == position) ReadRail(device, 2); };
            Assert.Equal(expected, Limits(device));
        }

        static string[] Limits(TestDevice device)
        {
            var hardware = new CorsairPsu(device, new Settings(), 0);
            try
            {
                return hardware.Sensors.Where(sensor => sensor.Name.StartsWith('+')).OfType<ICriticalSensorLimits>()
                               .Select(limit => $"{((ISensor)limit).Name} {limit.CriticalHighLimit % 60} {limit.CriticalLowLimit}").ToArray();
            }
            finally { hardware.Close(); }
        }
    }

    [Fact]
    public void SilentPsu_EndsTheSweepAfterAFewTries_AndRecovers()
    {
        var device = new TestDevice("silent") { DistinctRails = true, NumericValue = WholePsuValue };
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            hardware.Update();
            for (int silentFrom = 1; silentFrom <= CountCommands(); silentFrom++)
            {
                int count = 0;
                device.Loses = _ => ++count >= silentFrom;

                Assert.Throws<TimeoutException>(hardware.Update);
                Assert.All(hardware.Sensors, sensor => Assert.Null(sensor.Value));
                Assert.InRange(count - silentFrom + 1, 3, 9); // at most two values of a rail that a PSU may lack, and one that it must have

                device.Loses = null;
                hardware.Update();
                AssertOwnReadings(hardware, $"after silence from command {silentFrom}");
            }
        }
        finally { hardware.Close(); }
    }

    [Fact]
    public void StoppedFan_ReadsZero_AndAnUnreadableFanReadsNothing()
    {
        var device = new TestDevice("fan");
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            ISensor fan = Assert.Single(hardware.Sensors, sensor => sensor.SensorType == SensorType.Fan);
            hardware.Update();
            Assert.Equal(0f, fan.Value);

            device.RejectedCommand = UsbApi.Command.FAN_RPM;
            hardware.Update();
            Assert.Null(fan.Value);

            device.RejectedCommand = null;
            hardware.Update();
            Assert.Equal(0f, fan.Value);
        }
        finally { hardware.Close(); }
    }

    // A PSU whose rails all read differently, disturbed during one sweep.
    private static void AssertSweep(Action<TestDevice> disturb, string what, string load = "usual")
    {
        var device = new TestDevice("shared") { DistinctRails = true, NumericValue = WholePsuValue, Currents = _loads[load] };
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            disturb(device);
            hardware.Update();
            AssertOwnReadings(hardware, what, load);
        }
        finally { hardware.Close(); }
    }

    private static void AssertOwnReadings(CorsairPsu hardware, string what, string load = "usual", string exceptOf = null)
    {
        foreach (ISensor sensor in hardware.Sensors.Where(sensor => sensor.Name != "Total Output" && sensor.Name != exceptOf))
        {
            int rail = Array.IndexOf(_rails, sensor.Name);
            float expected = sensor.SensorType switch
            {
                _ when rail < 0 => WholePsuValue,
                SensorType.Voltage => RailVoltages[rail],
                SensorType.Current => _loads[load][rail],
                _ => RailVoltages[rail] * _loads[load][rail]
            };
            Assert.True(sensor.Value == expected, $"{what}: {sensor.Identifier} ({sensor.Name}) reads {sensor.Value?.ToString() ?? "nothing"} instead of {expected}.");
        }
    }

    // On this rail the PSU loses the first requests for these values, and a late reply about the other rail arrives in place of each.
    private static void MixUp(TestDevice psu, int rail, int other, string what, int times)
    {
        var left = new Dictionary<UsbApi.Command, int>();
        if (what == "volts")
            left[UsbApi.Command.RAIL_VOLTS] = times;
        if (what.Contains("amps"))
            left[UsbApi.Command.RAIL_AMPS] = times;
        if (what.Contains("watts"))
            left[UsbApi.Command.RAIL_WATTS] = times;

        psu.Loses = command =>
        {
            if (psu.SelectedRail != rail || !left.TryGetValue(command, out int count) || count == 0)
                return false;

            left[command] = count - 1;
            psu.SendLate(command, (byte)other);
            return true;
        };
    }

    private static int CountCommands()
    {
        var device = new TestDevice("alone");
        var hardware = new CorsairPsu(device, new Settings(), 0);
        hardware.Update();
        hardware.Close();
        return device.Streams[^1].WriteCount;
    }

    private static void ReadRail(TestDevice psu, byte rail)
    {
        psu.Handle(2, UsbApi.Command.SELECT_RAIL, rail);
        psu.Handle(3, UsbApi.Command.RAIL_VOLTS);
        psu.Handle(3, UsbApi.Command.RAIL_AMPS);
        psu.Handle(3, UsbApi.Command.RAIL_WATTS);
    }

    private sealed class Settings : ISettings
    {
        public bool Contains(string name) => false;
        public string GetValue(string name, string value) => value;
        public void SetValue(string name, string value) { }
        public void Remove(string name) { }
    }
}

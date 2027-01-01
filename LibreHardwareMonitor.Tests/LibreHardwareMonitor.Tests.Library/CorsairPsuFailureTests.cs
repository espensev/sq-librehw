// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Psu.Corsair;
using Xunit;
using static LibreHardwareMonitor.Tests.CorsairPsuTestFixture;

namespace LibreHardwareMonitor.Tests;

[Collection("Corsair PSU mutex")]
public sealed class CorsairPsuFailureTests : IDisposable
{
    private readonly string _mutexName = $@"Local\LibreHardwareMonitor.CorsairPsuFailureTests.{Guid.NewGuid():N}";

    public CorsairPsuFailureTests() => Mutexes.Open(_mutexName);

    public void Dispose() => Mutexes.Close();

    [Fact]
    public void BusyUpdate_InvalidatesImmediatelyAndRepeatedly_ThenRecoversWithoutResettingExtrema()
    {
        var device = new TestDevice("busy-poll") { NumericValue = 21 };
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            hardware.Update();
            AssertReadings(hardware, 21);
            var extrema = RawSensors(hardware).Select(sensor => new { Sensor = sensor, sensor.Min, sensor.Max }).ToArray();
            int streamCount = device.Streams.Count;

            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var otherMonitor = new Thread(() =>
            {
                using var mutex = new Mutex(false, _mutexName);
                try { mutex.WaitOne(); }
                catch (AbandonedMutexException) { }
                entered.Set();
                try { release.Wait(); }
                finally { mutex.ReleaseMutex(); }
            }) { IsBackground = true };
            otherMonitor.Start();
            try
            {
                Assert.True(entered.Wait(5000));
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    hardware.Update();

                    Assert.All(hardware.Sensors, sensor => Assert.Null(sensor.Value));
                    Assert.Equal(streamCount, device.Streams.Count);
                    Assert.All(extrema, original =>
                    {
                        Assert.Equal(original.Min, original.Sensor.Min);
                        Assert.Equal(original.Max, original.Sensor.Max);
                    });
                }
            }
            finally
            {
                release.Set();
                Assert.True(otherMonitor.Join(5000));
            }

            device.NumericValue = 14;
            hardware.Update();

            AssertReadings(hardware, 14);
            Assert.All(extrema.Where(original => original.Min.HasValue), original =>
            {
                Assert.Equal(Expected(original.Sensor, 14), original.Sensor.Min);
                Assert.Equal(Expected(original.Sensor, 21), original.Sensor.Max);
            });
            Assert.All(device.Streams, stream => Assert.True(stream.IsDisposed));
        }
        finally
        {
            hardware.Close();
        }
    }

    [Theory]
    [InlineData(1)] // Opening the stream.
    [InlineData(3)] // The first read.
    [InlineData(7)] // The third read, after two values have come in.
    public void FailedUpdate_InvalidatesEveryReading_PreservesExceptionAndExtrema_ThenRecovers(int failureAccess)
    {
        var device = new TestDevice("failed-poll") { NumericValue = 14 };
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            hardware.Update();
            device.NumericValue = 28;
            hardware.Update();
            AssertReadings(hardware, 28);
            var extrema = RawSensors(hardware).Select(sensor => new { Sensor = sensor, sensor.Min, sensor.Max }).ToArray();
            var failure = new IOException("injected poll failure");
            int accesses = 0;
            device.NumericValue = 21;
            device.OnAccess = () =>
            {
                if (++accesses != failureAccess)
                    return;

                AssertReadings(hardware, 28); // Nothing changes before the sweep is complete.
                throw failure;
            };

            Assert.Same(failure, Assert.Throws<IOException>(() => hardware.Update()));
            Assert.All(hardware.Sensors, sensor => Assert.Null(sensor.Value));
            Assert.All(extrema, original =>
            {
                Assert.Equal(original.Min, original.Sensor.Min);
                Assert.Equal(original.Max, original.Sensor.Max);
            });
            Assert.All(device.Streams, stream => Assert.True(stream.IsDisposed));

            device.OnAccess = null;
            device.NumericValue = 7;
            hardware.Update();

            AssertReadings(hardware, 7);
            Assert.All(extrema.Where(original => original.Min.HasValue), original =>
            {
                Assert.Equal(Expected(original.Sensor, 7), original.Sensor.Min);
                Assert.Equal(Expected(original.Sensor, 28), original.Sensor.Max);
            });
            Assert.All(device.Streams, stream => Assert.True(stream.IsDisposed));
        }
        finally
        {
            hardware.Close();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TotalOutput_AnyMissingPowerRail_IsUnavailableAndRecovers(int missingRail)
    {
        var device = new TestDevice("missing-rail") { NumericValue = 21 };
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            hardware.Update();
            AssertReadings(hardware, 21);
            Sensor[] powerRails = RawSensors(hardware)
                .Where(sensor => sensor.SensorType == SensorType.Power && sensor.Name.StartsWith("+", StringComparison.Ordinal))
                .OrderBy(sensor => sensor.Index)
                .ToArray();
            Assert.Equal(3, powerRails.Length);
            powerRails[missingRail].Value = null;

            Assert.Null(TotalOutput(hardware).Value);
            Assert.Equal(2, powerRails.Count(sensor => sensor.Value == Expected(sensor, 21)));

            hardware.Update();

            AssertReadings(hardware, 21);
        }
        finally
        {
            hardware.Close();
        }
    }

    [Fact]
    public void TotalOutput_AllUnavailableIsNull_ValidZeroRemainsZero()
    {
        var device = new TestDevice("zero-rail");
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            Assert.All(RawSensors(hardware), sensor => Assert.Null(sensor.Value));
            Assert.Null(TotalOutput(hardware).Value);

            hardware.Update();

            AssertReadings(hardware, 0);
        }
        finally
        {
            hardware.Close();
        }
    }

    /// <summary>
    /// The value is computed from the power of the rails, and nothing sets it. The graph, the minimum and the maximum need it all the same.
    /// </summary>
    [Fact]
    public void TotalOutput_HasHistoryAndExtrema_OnePointForFourSweepsInARow()
    {
        float watts = RailVoltages.Sum();
        var device = new TestDevice("total-output");
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            ISensor total = TotalOutput(hardware);
            Assert.Null(total.Min);
            Assert.Null(total.Max);

            Sweep(10, times: 3);
            for (int i = 0; i < 10; i++)
                Assert.Equal(10 * watts, total.Value); // Only a sweep counts, however often somebody reads the value.
            Assert.Empty(History());
            Sweep(10, times: 1);
            Assert.Equal([10 * watts], History());

            Sweep(30, times: 2);
            device.OnAccess = () => throw new IOException("injected poll failure");
            Assert.Throws<IOException>(hardware.Update);
            device.OnAccess = null;
            Assert.Null(total.Value);
            Assert.Equal((10 * watts, 30 * watts), (total.Min, total.Max));

            Sweep(20, times: 3);
            Assert.Equal([10 * watts], History()); // The sweeps before the failure do not count towards the next point.
            Sweep(20, times: 1);
            Assert.Equal([10 * watts, 20 * watts], History());
            Assert.Equal((10 * watts, 30 * watts), (total.Min, total.Max));

            float[] History() => [.. total.Values.Where(point => !float.IsNaN(point.Value)).Select(point => point.Value)];
        }
        finally
        {
            hardware.Close();
        }

        void Sweep(ushort value, int times)
        {
            device.NumericValue = value;
            for (int i = 0; i < times; i++)
                hardware.Update();
        }
    }

    [Fact]
    public void RejectedCommand_InvalidatesOnlyItsReading_ThenRecovers()
    {
        var device = new TestDevice("rejected-current") { NumericValue = 21 };
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            hardware.Update();
            AssertReadings(hardware, 21);
            ISensor inputCurrent = Assert.Single(hardware.Sensors, sensor => sensor.Name == "Input" && sensor.SensorType == SensorType.Current);
            device.RejectedCommand = UsbApi.Command.IN_AMPS;

            hardware.Update();

            Assert.Null(inputCurrent.Value);
            Assert.Equal(21f, inputCurrent.Min);
            Assert.Equal(21f, inputCurrent.Max);
            Assert.All(RawSensors(hardware).Where(sensor => sensor != inputCurrent), sensor => Assert.Equal(Expected(sensor, 21), sensor.Value));
            Assert.Equal(RailVoltages.Sum() * 21, TotalOutput(hardware).Value);

            device.RejectedCommand = null;
            hardware.Update();

            AssertReadings(hardware, 21);
        }
        finally
        {
            hardware.Close();
        }
    }

    /// <summary>
    /// The sweep has 500 milliseconds for everything. The driver can already wait for its last reply when they end.
    /// </summary>
    [Theory]
    [InlineData(499, true)]
    [InlineData(500, false)]
    public void Sweep_CountsOnlyIfItsLastReplyIsInTime(int milliseconds, bool isInTime)
    {
        var device = new TestDevice("last-reply") { NumericValue = 14 };
        var hardware = new CorsairPsu(device, new Settings(), 0, () => device.Now);
        try
        {
            hardware.Update();
            int commands = device.Streams[^1].WriteCount;
            TimeSpan start = device.Now;
            int count = 0;
            device.NumericValue = 21;
            device.BeforeCommand = _ => count++;
            device.BeforeReply = () => { if (count == commands) device.Now = start + TimeSpan.FromMilliseconds(milliseconds); };

            if (isInTime)
            {
                hardware.Update();
                AssertReadings(hardware, 21);
            }
            else
            {
                Assert.Throws<TimeoutException>(hardware.Update);
                AssertNothingBut(hardware, 14);
            }
        }
        finally { hardware.Close(); }
    }

    /// <summary>
    /// Each command here stays within its own limits. Only the limit for all of them together can end the sweep.
    /// </summary>
    [Theory]
    [InlineData("slow writes on the last rail")]
    [InlineData("lost requests")]
    [InlineData("foreign replies")]
    [InlineData("amps and watts that never fit")]
    public void Sweep_HasOneDeadlineForSendsRepliesAndRepeats(string burden)
    {
        var device = new TestDevice("slow") { NumericValue = 14 };
        var hardware = new CorsairPsu(device, new Settings(), 0, () => device.Now);
        try
        {
            hardware.Update();
            int count = 0;
            TimeSpan start = device.Now;
            device.NumericValue = 21;
            device.LatestWait = start;
            switch (burden)
            {
                case "slow writes on the last rail":
                    device.BeforeCommand = _ => Pass(device.SelectedRail == 2 ? 150 : 3);
                    break;
                case "lost requests":
                    device.Loses = _ => ++count % 3 != 0;
                    break;
                case "foreign replies":
                    device.BeforeCommand = _ => { Pass(5); device.Handle(3, UsbApi.Command.TEMP1); };
                    break;
                default:
                    device.BeforeCommand = _ => Pass(10);
                    device.WattsFactor = _ => 0.1f;
                    break;
            }

            Assert.Throws<TimeoutException>(hardware.Update);

            Assert.InRange((device.Now - start).TotalMilliseconds, 500, 650); // a slow write can end after the deadline
            Assert.True(device.LatestWait <= start + TimeSpan.FromMilliseconds(500), "The driver was ready to wait beyond the deadline.");
            AssertNothingBut(hardware, 14);

            device.BeforeCommand = null;
            device.Loses = null;
            device.WattsFactor = _ => 1;
            hardware.Update();
            AssertReadings(hardware, 21);
        }
        finally { hardware.Close(); }

        void Pass(int milliseconds) => device.Now += TimeSpan.FromMilliseconds(milliseconds);
    }

    [Theory]
    [InlineData("busy lock")]
    [InlineData("error")]
    [InlineData("late sweep")]
    [InlineData("refused command")]
    public void HistoryPointAfterADropout_NeedsFourNewReadings(string dropout)
    {
        var device = new TestDevice("history");
        var hardware = new CorsairPsu(device, new Settings(), 0, () => device.Now);
        try
        {
            Sensor temperature = RawSensors(hardware).Single(sensor => sensor.Name == "VRM");
            temperature.ValuesTimeWindow = TimeSpan.FromHours(1);

            ReadAt(40, times: 7);
            Assert.Equal([40f], History());

            switch (dropout)
            {
                case "busy lock":
                    Mutexes.Close(); // Without the lock there is no access, as while another program has it.
                    hardware.Update();
                    Mutexes.Open(_mutexName);
                    break;
                case "error":
                    device.OnAccess = () => throw new IOException("injected poll failure");
                    Assert.Throws<IOException>(hardware.Update);
                    device.OnAccess = null;
                    break;
                case "late sweep":
                    device.BeforeCommand = _ => device.Now += TimeSpan.FromMilliseconds(100);
                    Assert.Throws<TimeoutException>(hardware.Update);
                    device.BeforeCommand = null;
                    break;
                default:
                    device.RejectedCommand = UsbApi.Command.TEMP0;
                    hardware.Update();
                    device.RejectedCommand = null;
                    break;
            }

            Assert.Null(temperature.Value);
            ReadAt(60, times: 3);
            Assert.Equal([40f], History());
            ReadAt(60, times: 1);
            Assert.Equal([40f, 60f], History());
            Assert.Equal(40f, temperature.Min);
            Assert.Equal(60f, temperature.Max);

            float[] History() => [.. temperature.Values.Where(point => !float.IsNaN(point.Value)).Select(point => point.Value)];
        }
        finally { hardware.Close(); }

        void ReadAt(ushort value, int times)
        {
            device.NumericValue = value;
            for (int i = 0; i < times; i++)
                hardware.Update();
        }
    }

    // No reading, and extrema as if there had been nothing but this value.
    private static void AssertNothingBut(CorsairPsu hardware, float value)
    {
        Assert.All(hardware.Sensors, sensor => Assert.Null(sensor.Value));
        Assert.All(RawSensors(hardware), sensor =>
        {
            Assert.Equal(sensor.SensorType == SensorType.TimeSpan ? null : Expected(sensor, value), sensor.Min);
            Assert.Equal(sensor.Min, sensor.Max);
        });
        Assert.Equal((RailVoltages.Sum() * value, RailVoltages.Sum() * value), (TotalOutput(hardware).Min, TotalOutput(hardware).Max));
    }

    private static Sensor[] RawSensors(CorsairPsu hardware) => hardware.Sensors.OfType<Sensor>().Where(sensor => sensor is not CompositeSensor).ToArray();

    private static ISensor TotalOutput(CorsairPsu hardware) => Assert.Single(hardware.Sensors, sensor => sensor.Name == "Total Output");

    private static void AssertReadings(CorsairPsu hardware, float value)
    {
        Assert.NotEmpty(RawSensors(hardware));
        Assert.All(RawSensors(hardware), sensor => Assert.Equal(Expected(sensor, value), sensor.Value));
        Assert.Equal(RailVoltages.Sum() * value, TotalOutput(hardware).Value);
    }

    private sealed class Settings : ISettings
    {
        public bool Contains(string name) => false;
        public string GetValue(string name, string value) => value;
        public void SetValue(string name, string value) { }
        public void Remove(string name) { }
    }
}

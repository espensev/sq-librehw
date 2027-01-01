// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Windows.Forms.UI;
using LibreHardwareMonitor.Windows.Forms.Utilities;
using Xunit;
using HardwareBase = LibreHardwareMonitor.Hardware.Hardware;

namespace LibreHardwareMonitor.Tests;

/// <summary>
/// A process saves its graph history at a checkpoint, goes on logging and is stopped. The next one reads the rest from the log.
/// </summary>
public sealed class GraphHistoryRecoveryTests : IDisposable
{
    private static readonly DateTime Checkpoint = new(2030, 1, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Start = Checkpoint.AddMinutes(4);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), nameof(GraphHistoryRecoveryTests), Guid.NewGuid().ToString("N"));
    private readonly RuntimePaths _paths;

    public GraphHistoryRecoveryTests()
    {
        Directory.CreateDirectory(_directory);
        _paths = RuntimePaths.Resolve(Path.Combine(_directory, "Monitor.exe"), _ => null);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    /// <summary>
    /// The second sensor is a drive. The application asks it once a minute and keeps one point for four answers, so its last point is four minutes older than the checkpoint.
    /// </summary>
    [Fact]
    public void StoppedProcess_GetsItsReadingsBack_AndASensorThatRecordsSeldomHasNoBreakBeforeThem()
    {
        WriteLog(from: -5, to: 120, second => $"{50 + (second % 3)},31");

        TestHardware hardware = Restore(cleanExit: false);

        Assert.Equal(["-1:50", .. Enumerable.Range(1, 120).Select(second => $"{second}:{50 + (second % 3)}"), "240:break"], Points(hardware.Fast));
        Assert.Equal(["-240:30", "1:31"], Points(hardware.Slow).Take(2));
        Assert.Equal(["120:31", "240:break"], Points(hardware.Slow).Skip(Points(hardware.Slow).Length - 2));
        Assert.Equal("240:break", Assert.Single(Points(hardware.Slow), point => point.EndsWith("break", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(1, true, true)] // The process that saved the checkpoint closed then. What follows is from another one.
    [InlineData(60, false, false)]
    [InlineData(61, false, true)] // The log begins again more than a minute after the checkpoint.
    public void ReadingsOfAnInterruptedLog_StandApart(int firstRow, bool cleanExit, bool isApart)
    {
        WriteLog(from: firstRow, to: 120, _ => "50,31");

        TestHardware hardware = Restore(cleanExit);

        string[] between = isApart ? [$"{firstRow}:break"] : [];
        Assert.Equal(["-1:50", .. between, $"{firstRow}:50"], Points(hardware.Fast).Take(2 + between.Length));
        Assert.Equal(["-240:30", .. between, $"{firstRow}:31"], Points(hardware.Slow).Take(2 + between.Length));
    }

    [Fact]
    public void SensorWithoutReadingsAfterTheCheckpoint_KeepsItsBreak()
    {
        WriteLog(from: -5, to: 120, second => $"{50 + (second % 3)},{(second < 10 ? "" : "31")}");

        TestHardware hardware = Restore(cleanExit: false);

        Assert.Equal(["-1:50", "1:51"], Points(hardware.Fast).Take(2));
        Assert.Equal(["-240:30", "10:break", "10:31"], Points(hardware.Slow).Take(3));
    }

    private TestHardware Restore(bool cleanExit)
    {
        var hardware = new TestHardware();
        var computer = new Computer(new PersistentSettings(), new Computer.OpenDependencies(() => null, _ => { }, () => { }, add => add(new TestGroup(hardware))));
        computer.Open();
        try
        {
            GraphHistoryRecovery.Restore(computer, _paths, Checkpoint.ToString("O", CultureInfo.InvariantCulture), Start, TimeSpan.FromDays(1), boundary: cleanExit);
        }
        finally
        {
            computer.Close();
        }

        return hardware;
    }

    private void WriteLog(int from, int to, Func<int, string> values)
    {
        var log = new StringBuilder(",/fixture/temperature/0,/fixture/temperature/1\r\nTime,\"Fast, often\",\"Slow\"\r\n");
        for (int second = from; second <= to; second++)
            log.Append(Checkpoint.AddSeconds(second).ToLocalTime().ToString(Logger.RowTimestampFormat, CultureInfo.InvariantCulture)).Append(',').Append(values(second)).Append("\r\n");

        string file = Path.Combine(_paths.LogDirectory, "LibreHardwareMonitorLog-2030-01-10.csv");
        File.WriteAllText(file, log.ToString());
        File.SetLastWriteTimeUtc(file, Checkpoint.AddSeconds(to));
    }

    // "Seconds from the checkpoint: value". Equal readings keep only their ends and one a minute.
    private static string[] Points(Sensor sensor) =>
    [
        .. sensor.Values.Select(point => FormattableString.Invariant($"{(point.Time - Checkpoint).TotalSeconds}:") + (float.IsNaN(point.Value) ? "break" : FormattableString.Invariant($"{point.Value}")))
    ];

    private sealed class TestGroup(IHardware hardware) : IGroup
    {
        public IReadOnlyList<IHardware> Hardware { get; } = [hardware];
        public string GetReport() => null;
        public void Close() { }
    }

    private sealed class TestHardware : HardwareBase
    {
        public TestHardware() : base("Fixture", new Identifier("fixture"), new PersistentSettings())
        {
            Fast = Create(0, lastPoint: new SensorValue(50, Checkpoint.AddSeconds(-1)));
            Slow = Create(1, lastPoint: new SensorValue(30, Checkpoint.AddMinutes(-4)));
        }

        public Sensor Fast { get; }
        public Sensor Slow { get; }
        public override HardwareType HardwareType => HardwareType.Storage;
        public override void Update() { }

        private Sensor Create(int index, SensorValue lastPoint)
        {
            _settings.SetValue($"/fixture/temperature/{index}/values", Sensor.EncodeValuesBounded([lastPoint], Sensor.MaxPersistedValuesLength));
            var sensor = new Sensor($"Sensor {index}", index, false, SensorType.Temperature, this, null, _settings, false, () => Start);
            ActivateSensor(sensor);
            return sensor;
        }
    }
}

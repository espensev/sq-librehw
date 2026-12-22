// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Psu.Corsair;
using LibreHardwareMonitor.Windows.Forms.UI;
using LibreHardwareMonitor.Windows.Forms.Utilities;
using Xunit;
using static LibreHardwareMonitor.Tests.CorsairPsuTestFixture;

namespace LibreHardwareMonitor.Tests;

[CollectionDefinition("Corsair export mutex", DisableParallelization = true)]
public sealed class CorsairExportMutexCollection;

[Collection("Corsair export mutex")]
public sealed class CorsairPsuExportTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedPoll_ExportsUnavailableReadingsAndRecoversInSameColumns(bool throwDuringRead)
    {
        string mutexName = $@"Local\LibreHardwareMonitor.CorsairExportTests.{Guid.NewGuid():N}";
        string directory = Path.Combine(Path.GetTempPath(), "LhmCorsairExport-" + Guid.NewGuid().ToString("N"));
        var settings = new PersistentSettings();
        var device = new TestDevice("export-psu") { NumericValue = 12 };
        var dependencies = new Computer.OpenDependencies(
            () => null, _ => { }, () => { },
            add => add(new CorsairPsuGroup(settings, [device])));
        var computer = new Computer(settings, dependencies);
        HardwareNode hardwareNode = null;
        HttpServer server = null;
        Mutexes.Open(mutexName);
        try
        {
            computer.Open();
            var hardware = Assert.IsType<CorsairPsu>(Assert.Single(computer.Hardware));
            var visitor = new UpdateVisitor();
            computer.Accept(visitor);
            ISensor[] sensors = hardware.Sensors;
            Assert.All(sensors, sensor => Assert.True(sensor.Value > 0));
            var extrema = sensors.ToDictionary(sensor => sensor.Identifier.ToString(), sensor => (sensor.Min, sensor.Max));

            hardwareNode = new HardwareNode(hardware, settings, new UnitManager(settings));
            var root = new Node("CORSAIR-TEST");
            root.Nodes.Add(hardwareNode);
            server = new HttpServer(root, computer, "127.0.0.1", 18085);
            var logger = new Logger(computer, directory) { LoggingInterval = TimeSpan.Zero };
            AssertJsonReadings(server, sensors, available: true);
            logger.Log();

            int streamsBeforeFailure = device.Streams.Count;
            if (throwDuringRead)
            {
                int accesses = 0;
                device.OnAccess = () =>
                {
                    if (++accesses == 7)
                        throw new IOException("fixture failure after partial sensor update");
                };
            }
            else
            {
                Mutexes.Close();
            }
            computer.Accept(visitor);

            Assert.Equal(streamsBeforeFailure + (throwDuringRead ? 1 : 0), device.Streams.Count);
            AssertJsonReadings(server, sensors, available: false);
            Assert.All(sensors, sensor => Assert.Equal(extrema[sensor.Identifier.ToString()], (sensor.Min, sensor.Max)));
            logger.Log();

            device.OnAccess = null;
            if (!throwDuringRead)
                Mutexes.Open(mutexName);
            computer.Accept(visitor);
            AssertJsonReadings(server, sensors, available: true);
            logger.Log();

            string[] rows = File.ReadAllLines(Assert.Single(Directory.GetFiles(directory, "*.csv")));
            Assert.Equal(5, rows.Length);
            string[] columns = rows[0].Split(',');
            Assert.Equal(sensors.Length + 1, columns.Length);
            string[][] values = rows.Skip(2).Select(row => row.Split(',')).ToArray();
            Assert.All(values, row => Assert.Equal(columns.Length, row.Length));
            foreach (ISensor sensor in sensors)
            {
                int column = Array.IndexOf(columns, sensor.Identifier.ToString());
                Assert.InRange(column, 1, columns.Length - 1);
                Assert.NotEmpty(values[0][column]);
                Assert.Equal(string.Empty, values[1][column]);
                Assert.NotEmpty(values[2][column]);
            }
        }
        finally
        {
            server?.Quit();
            hardwareNode?.Dispose();
            computer.Close();
            Mutexes.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// The logger finds the columns of today's file by identifier. The PSU is asked at every start whether it has an input current, and that answer must not move a column.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DailyFile_KeepsTheMeaningOfItsColumns_WhenTheInputCurrentComesOrGoes(bool firstStartHasIt)
    {
        string directory = Path.Combine(Path.GetTempPath(), "LhmCorsairExport-" + Guid.NewGuid().ToString("N"));
        var settings = new PersistentSettings();
        Mutexes.Open($@"Local\LibreHardwareMonitor.CorsairExportTests.{Guid.NewGuid():N}");
        try
        {
            LogOneRow(firstStartHasIt);
            LogOneRow(!firstStartHasIt);

            string[][] rows = File.ReadAllLines(Assert.Single(Directory.GetFiles(directory, "*.csv"))).Select(line => line.Split(',')).ToArray();
            Assert.Equal(4, rows.Length);
            Assert.Equal(firstStartHasIt ? 19 : 18, rows[0].Length);
            for (int column = 1; column < rows[0].Length; column++)
            {
                Assert.NotEmpty(rows[2][column]);
                // The rails all read differently, so an equal value is the same reading. The input current has none in the start without it.
                Assert.Equal(rows[0][column] == "/psu/corsair/0/current/17" ? string.Empty : rows[2][column], rows[3][column]);
            }
        }
        finally
        {
            Mutexes.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }

        void LogOneRow(bool hasInputCurrent)
        {
            var device = new TestDevice("export-psu", hasInputCurrent ? Failure.None : Failure.UnsupportedInputCurrent) { DistinctRails = true, NumericValue = 500 };
            var computer = new Computer(settings, new Computer.OpenDependencies(() => null, _ => { }, () => { }, add => add(new CorsairPsuGroup(settings, [device]))));
            computer.Open();
            try
            {
                computer.Accept(new UpdateVisitor());
                new Logger(computer, directory) { LoggingInterval = TimeSpan.Zero, FileRotationMethod = LoggerFileRotation.Daily }.Log();
            }
            finally { computer.Close(); }
        }
    }

    /// <summary>
    /// A fan that stands still is a reading, and a fan that cannot be read is none. Both the log and the web server must keep them apart.
    /// </summary>
    [Fact]
    public void StoppedFan_IsExportedAsZero_AndAnUnreadableOneAsNothing()
    {
        string directory = Path.Combine(Path.GetTempPath(), "LhmCorsairExport-" + Guid.NewGuid().ToString("N"));
        var settings = new PersistentSettings();
        var device = new TestDevice("export-psu");
        var computer = new Computer(settings, new Computer.OpenDependencies(() => null, _ => { }, () => { }, add => add(new CorsairPsuGroup(settings, [device]))));
        HardwareNode hardwareNode = null;
        HttpServer server = null;
        Mutexes.Open($@"Local\LibreHardwareMonitor.CorsairExportTests.{Guid.NewGuid():N}");
        try
        {
            computer.Open();
            IHardware hardware = Assert.Single(computer.Hardware);
            ISensor fan = Assert.Single(hardware.Sensors, sensor => sensor.SensorType == SensorType.Fan);
            hardwareNode = new HardwareNode(hardware, settings, new UnitManager(settings));
            var root = new Node("CORSAIR-TEST");
            root.Nodes.Add(hardwareNode);
            server = new HttpServer(root, computer, "127.0.0.1", 18085);
            var logger = new Logger(computer, directory) { LoggingInterval = TimeSpan.Zero };

            computer.Accept(new UpdateVisitor());
            AssertJsonReadings(server, hardware.Sensors, available: true);
            logger.Log();
            device.RejectedCommand = UsbApi.Command.FAN_RPM;
            computer.Accept(new UpdateVisitor());
            using (var stream = new MemoryStream())
            {
                server.WriteDataJson(stream);
                using JsonDocument document = JsonDocument.Parse(stream.ToArray());
                JsonElement reading = SensorNodes(document.RootElement).Single(node => node.GetProperty("SensorId").GetString() == fan.Identifier.ToString());
                Assert.Equal(JsonValueKind.Null, reading.GetProperty("RawValue").ValueKind);
            }
            logger.Log();

            string[][] rows = File.ReadAllLines(Assert.Single(Directory.GetFiles(directory, "*.csv"))).Select(line => line.Split(',')).ToArray();
            int column = Array.IndexOf(rows[0], fan.Identifier.ToString());
            Assert.Equal(["0", ""], [rows[2][column], rows[3][column]]);
        }
        finally
        {
            server?.Quit();
            hardwareNode?.Dispose();
            computer.Close();
            Mutexes.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void AssertJsonReadings(HttpServer server, ISensor[] sensors, bool available)
    {
        using var stream = new MemoryStream();
        server.WriteDataJson(stream);
        using JsonDocument document = JsonDocument.Parse(stream.ToArray());
        Dictionary<string, JsonElement> readings = SensorNodes(document.RootElement)
            .ToDictionary(node => node.GetProperty("SensorId").GetString());
        Assert.Equal(sensors.Length, readings.Count);
        foreach (ISensor sensor in sensors)
        {
            JsonElement reading = readings[sensor.Identifier.ToString()];
            JsonElement raw = reading.GetProperty("RawValue");
            if (available)
            {
                Assert.Equal(JsonValueKind.Number, raw.ValueKind);
                Assert.Equal(sensor.Value.Value, raw.GetSingle());
            }
            else
            {
                Assert.Equal(JsonValueKind.Null, raw.ValueKind);
                Assert.Equal("-", reading.GetProperty("Value").GetString());
            }
        }
    }

    private static IEnumerable<JsonElement> SensorNodes(JsonElement node)
    {
        if (node.TryGetProperty("SensorId", out _))
            yield return node;
        foreach (JsonElement child in node.GetProperty("Children").EnumerateArray())
        foreach (JsonElement sensor in SensorNodes(child))
            yield return sensor;
    }
}

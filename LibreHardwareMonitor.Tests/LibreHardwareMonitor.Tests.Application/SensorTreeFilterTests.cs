// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aga.Controls.Tree;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Windows.Forms.UI;
using LibreHardwareMonitor.Windows.Forms.Utilities;
using Xunit;
using Node = LibreHardwareMonitor.Windows.Forms.UI.Node;
using TreeModel = LibreHardwareMonitor.Windows.Forms.UI.TreeModel;

namespace LibreHardwareMonitor.Tests;

/// <summary>
/// Matching, counting, and what the filtered tree model lists. No controls are involved, but the nodes share an icon
/// cache that the application only uses from its UI thread, so these tests do not run in parallel.
/// </summary>
[Collection(WinFormsUiLifetimeCollection.Name)]
public sealed class SensorTreeFilterTests
{
    [Theory]
    [InlineData("5090 temp", "/gpu-nvidia/0/temperature/0", "/gpu-nvidia/0/temperature/1")]
    [InlineData("temp 5090", "/gpu-nvidia/0/temperature/0", "/gpu-nvidia/0/temperature/1")]
    [InlineData("  TEMP\t5090 ", "/gpu-nvidia/0/temperature/0", "/gpu-nvidia/0/temperature/1")]
    [InlineData("gpunvidia fan", "/gpu-nvidia/0/fan/0")]                       // hardware type and sensor type
    [InlineData("capacities", "/battery/1/energy/0")]                          // the group name the tree shows
    [InlineData("energy battery", "/battery/1/energy/0")]                      // the sensor type behind it
    [InlineData("package", "/cpu/0/temperature/0")]                            // the name the user gave the sensor
    [InlineData("tctl", "/cpu/0/temperature/0")]                               // the name the sensor came with
    [InlineData("/gpu-nvidia/0/temperature/1", "/gpu-nvidia/0/temperature/1")] // the identifier
    [InlineData("hot nvidia/0", "/gpu-nvidia/0/temperature/1")]
    [InlineData("rog pump", "/lpc/nct6799d/0/fan/0")]                          // the board above a sensor chip
    [InlineData("motherboard fan", "/lpc/nct6799d/0/fan/0")]
    [InlineData("5090 tctl")]                                                  // each word matches, but never in one path
    [InlineData("TEST-PC")]                                                    // the computer is not part of the path
    public void EveryWordMustMatchSomewhereInTheSensorsPath(string text, params string[] expected)
    {
        SensorTreeFixture fixture = CreateComputer();

        fixture.Model.SetFilter(SensorTreeFilter.Parse(text));

        Assert.Equal(expected, ListedSensors(fixture));
        Assert.Equal(expected.Length, fixture.Model.Matches.Shown);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void TextWithoutWords_IsNoFilter(string text)
    {
        SensorTreeFixture fixture = CreateComputer();
        string[] everything = ListedSensors(fixture);

        Assert.Null(SensorTreeFilter.Parse(text));
        fixture.Model.SetFilter(SensorTreeFilter.Parse(text));

        Assert.Null(fixture.Model.Matches);
        Assert.Equal(everything, ListedSensors(fixture));
    }

    [Fact]
    public void Matches_StayUnderTheirHardwareAndTypeInTheUsualOrder()
    {
        SensorTreeFixture fixture = CreateComputer();

        fixture.Model.SetFilter(SensorTreeFilter.Parse("temp"));

        Assert.Equal(new[]
        {
            "TEST-PC",
            "  AMD Ryzen 9 9950X3D",
            "    Temperatures",
            "      CPU Package",
            "  NVIDIA GeForce RTX 5090",
            "    Temperatures",
            "      GPU Core",
            "      GPU Hot Spot"
        }, Listing(fixture));
    }

    [Fact]
    public void Counts_SeparateListedAndHiddenMatches()
    {
        SensorTreeFixture fixture = CreateComputer();
        int sensors = fixture.AllNodes().OfType<SensorNode>().Count();

        fixture.Model.SetFilter(SensorTreeFilter.Parse("5090 clock"));
        AssertCounts(fixture, shown: 1, hidden: 1, total: sensors - 1);
        Assert.Equal(new[] { "/gpu-nvidia/0/clock/0" }, ListedSensors(fixture));

        // The group menu acts on both, so Unhide All reaches the hidden one.
        Assert.Equal(new[] { "/gpu-nvidia/0/clock/0", "/gpu-nvidia/0/clock/1" },
            fixture.Model.Matches.Sensors.Select(node => node.Sensor.Identifier.ToString()).OrderBy(id => id, StringComparer.Ordinal));

        // Show Hidden Sensors lists the hidden match, so there is nothing left to point out.
        fixture.Model.ForceVisible = true;
        AssertCounts(fixture, shown: 2, hidden: 0, total: sensors);
        Assert.Equal(new[] { "/gpu-nvidia/0/clock/0", "/gpu-nvidia/0/clock/1" }, ListedSensors(fixture));

        fixture.Model.ForceVisible = false;
        AssertCounts(fixture, shown: 1, hidden: 1, total: sensors - 1);
    }

    [Fact]
    public void HidingAndShowingSensorsWhileFiltering_UpdatesTheListAndTheCounts()
    {
        SensorTreeFixture fixture = CreateComputer();
        SensorNode core = Find(fixture, "/gpu-nvidia/0/temperature/0");
        SensorNode hotSpot = Find(fixture, "/gpu-nvidia/0/temperature/1");
        int listed = fixture.AllNodes().OfType<SensorNode>().Count(node => node.IsVisible);
        fixture.Model.SetFilter(SensorTreeFilter.Parse("5090 temp"));

        core.IsVisible = false;
        Assert.Equal(new[] { "/gpu-nvidia/0/temperature/1" }, ListedSensors(fixture));
        AssertCounts(fixture, shown: 1, hidden: 1, total: listed - 1);

        // Hiding the last match takes its group and hardware out of the list, and showing it brings them back.
        hotSpot.IsVisible = false;
        Assert.Empty(ListedSensors(fixture));
        AssertCounts(fixture, shown: 0, hidden: 2, total: listed - 2);

        core.IsVisible = true;
        Assert.Equal(new[] { "/gpu-nvidia/0/temperature/0" }, ListedSensors(fixture));
        AssertCounts(fixture, shown: 1, hidden: 1, total: listed - 1);
    }

    [Fact]
    public void SensorsAndHardwareThatArriveOrLeaveWhileFiltering_AreFilteredLikeTheRest()
    {
        SensorTreeFixture fixture = CreateComputer();
        var gpu = (SimulatedHardware)fixture.Root.Nodes.OfType<HardwareNode>().Single(node => node.Text.Contains("5090")).Hardware;
        int total = fixture.AllNodes().OfType<SensorNode>().Count(node => node.IsVisible);
        fixture.Model.SetFilter(SensorTreeFilter.Parse("temp"));
        string[] before = ListedSensors(fixture);

        Sensor memory = gpu.Add("GPU Memory Junction", SensorType.Temperature);
        gpu.Add("GPU Package", SensorType.Power);
        Assert.Equal(before.Append("/gpu-nvidia/0/temperature/2"), ListedSensors(fixture));
        AssertCounts(fixture, shown: before.Length + 1, hidden: 0, total: total + 2);

        gpu.Remove(memory);
        Assert.Equal(before, ListedSensors(fixture));

        SimulatedHardware drive = fixture.CreateHardware("Samsung SSD 990 PRO", HardwareType.Storage, "nvme", "0");
        drive.Add("Composite", SensorType.Temperature);
        HardwareNode driveNode = fixture.Show(drive);
        Assert.Equal(before.Append("/nvme/0/temperature/0"), ListedSensors(fixture));

        fixture.Root.Nodes.Remove(driveNode);
        Assert.Equal(before, ListedSensors(fixture));
        AssertCounts(fixture, shown: before.Length, hidden: 0, total: total + 1);
    }

    [Fact]
    public void WhileFiltering_TheModelNeverRaisesPositionsThatIgnoreTheFilter()
    {
        SensorTreeFixture fixture = CreateComputer();
        SensorNode hotSpot = Find(fixture, "/gpu-nvidia/0/temperature/1");
        SensorNode fan = Find(fixture, "/gpu-nvidia/0/fan/0");
        fixture.Model.SetFilter(SensorTreeFilter.Parse("5090 hot"));
        var positions = new List<string>();
        int structureChanges = 0;
        fixture.Model.NodesInserted += (_, _) => positions.Add("inserted");
        fixture.Model.NodesRemoved += (_, _) => positions.Add("removed");
        fixture.Model.NodesChanged += (_, e) => { if (e.Indices != null) positions.Add("changed"); };
        fixture.Model.StructureChanged += (_, _) => structureChanges++;

        hotSpot.IsVisible = false;
        hotSpot.IsVisible = true;
        Assert.True(structureChanges >= 2);

        // Nothing in the list changes here, so the tree keeps its rows, selection, and scroll position.
        structureChanges = 0;
        fan.IsVisible = false;
        fan.IsVisible = true;
        Assert.Equal(0, structureChanges);

        fixture.Model.ForceVisible = true;
        hotSpot.IsVisible = false;
        Assert.Empty(positions);
    }

    [Fact]
    public void Filtering_ChangesNothingBehindTheView()
    {
        SensorTreeFixture fixture = CreateComputer();
        fixture.SaveSettings();
        string state = State(fixture);
        byte[] json = DataJson(fixture);

        foreach (string text in new[] { "5090", "5090 temp", "nothing like this" })
        {
            fixture.Model.SetFilter(SensorTreeFilter.Parse(text));
            Assert.Equal(state, State(fixture));
            Assert.Equal(json, DataJson(fixture));
        }

        fixture.Model.SetFilter(null);
        Assert.Equal(state, State(fixture));
        Assert.Equal(json, DataJson(fixture));
        Assert.False(fixture.Settings.Modified);
    }

    [Fact]
    public void OpeningAndClosingNodesWhileFiltering_IsNeverSaved()
    {
        SensorTreeFixture fixture = CreateComputer();
        IExpandPersistNode[] nodes = fixture.AllNodes().OfType<IExpandPersistNode>().ToArray();
        nodes[1].Expanded = false;
        bool[] saved = nodes.Select(node => node.Expanded).ToArray();
        fixture.SaveSettings();

        fixture.Model.SetFilter(SensorTreeFilter.Parse("temp"));
        foreach (IExpandPersistNode node in nodes)
            node.Expanded = !node.Expanded;

        Assert.Equal(saved, nodes.Select(node => node.Expanded));
        Assert.False(fixture.Settings.Modified);

        // Without a filter the state is saved as before.
        fixture.Model.SetFilter(null);
        nodes[0].Expanded = false;
        Assert.False(nodes[0].Expanded);
        Assert.True(fixture.Settings.Modified);
    }

    private static SensorTreeFixture CreateComputer()
    {
        var fixture = new SensorTreeFixture();

        SimulatedHardware board = fixture.CreateHardware("ASUS ROG CROSSHAIR X870E", HardwareType.Motherboard, "motherboard");
        SimulatedHardware chip = fixture.CreateHardware("Nuvoton NCT6799D", HardwareType.SuperIO, "lpc", "nct6799d", "0");
        chip.Add("Pump", SensorType.Fan);
        fixture.Show(chip, fixture.Show(board));

        SimulatedHardware cpu = fixture.CreateHardware("AMD Ryzen 9 9950X3D", HardwareType.Cpu, "cpu", "0");
        cpu.Add("Core (Tctl/Tdie)", SensorType.Temperature).Name = "CPU Package";
        cpu.Add("CPU Total", SensorType.Load);
        fixture.Show(cpu);

        SimulatedHardware gpu = fixture.CreateHardware("NVIDIA GeForce RTX 5090", HardwareType.GpuNvidia, "gpu-nvidia", "0");
        gpu.Add("GPU Core", SensorType.Clock);
        gpu.Add("GPU Video", SensorType.Clock, hidden: true);
        gpu.Add("GPU Core", SensorType.Temperature);
        gpu.Add("GPU Hot Spot", SensorType.Temperature);
        gpu.Add("GPU Fan 1", SensorType.Fan);
        fixture.Show(gpu);

        SimulatedHardware battery = fixture.CreateHardware("DELL 0NYFVD", HardwareType.Battery, "battery", "1");
        battery.Add("Remaining Capacity", SensorType.Energy);
        fixture.Show(battery);
        return fixture;
    }

    private static SensorNode Find(SensorTreeFixture fixture, string identifier) =>
        fixture.AllNodes().OfType<SensorNode>().Single(node => node.Sensor.Identifier.ToString() == identifier);

    private static void AssertCounts(SensorTreeFixture fixture, int shown, int hidden, int total) =>
        Assert.Equal((shown, hidden, total), (fixture.Model.Matches.Shown, fixture.Model.Matches.Hidden, fixture.Model.Matches.Total));

    /// <summary>The model as the tree control reads it.</summary>
    private static IEnumerable<(int Level, Node Node)> Listed(TreeModel model, params object[] path)
    {
        foreach (Node node in model.GetChildren(new TreePath(path)))
        {
            yield return (path.Length, node);
            foreach ((int, Node) child in Listed(model, path.Append(node).ToArray()))
                yield return child;
        }
    }

    private static string[] ListedSensors(SensorTreeFixture fixture) =>
        Listed(fixture.Model).Select(row => row.Node).OfType<SensorNode>().Select(node => node.Sensor.Identifier.ToString()).ToArray();

    private static string[] Listing(SensorTreeFixture fixture) =>
        Listed(fixture.Model).Select(row => new string(' ', row.Level * 2) + row.Node.Text).ToArray();

    /// <summary>Order, parents, and the hidden and graph choices of every node.</summary>
    private static string State(SensorTreeFixture fixture) =>
        string.Join("\n", fixture.AllNodes().Select(node =>
            $"{node.Parent?.Text}/{node.Text} {node.IsVisible} {(node as SensorNode)?.Plot} {(node as IExpandPersistNode)?.Expanded}"));

    private static byte[] DataJson(SensorTreeFixture fixture)
    {
        using var stream = new MemoryStream();
        new HttpServer(fixture.Root, null, "?", 8085).WriteDataJson(stream);
        return stream.ToArray();
    }
}

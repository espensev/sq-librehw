// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Windows.Forms.UI;
using LibreHardwareMonitor.Windows.Forms.Utilities;
using HardwareBase = LibreHardwareMonitor.Hardware.Hardware;

namespace LibreHardwareMonitor.Tests;

/// <summary>A sensor tree over the library's own sensor class and the application's own nodes, without hardware access.</summary>
internal sealed class SensorTreeFixture
{
    internal SensorTreeFixture()
    {
        Units = new UnitManager(Settings);
        Model.Nodes.Add(Root);
    }

    internal PersistentSettings Settings { get; } = new((_, _) => { });

    internal UnitManager Units { get; }

    internal TreeModel Model { get; } = new();

    internal Node Root { get; } = new("TEST-PC");

    internal SimulatedHardware CreateHardware(string name, HardwareType type, params string[] identifier) =>
        new(name, type, new Identifier(identifier), Settings);

    internal HardwareNode Show(SimulatedHardware hardware, Node parent = null)
    {
        var node = new HardwareNode(hardware, Settings, Units);
        (parent ?? Root).Nodes.Add(node);
        return node;
    }

    /// <summary>Marks everything set so far as saved, so <c>Settings.Modified</c> shows the next write.</summary>
    internal void SaveSettings() => Settings.Save("unused");

    internal SensorNode NodeOf(ISensor sensor) => AllNodes().OfType<SensorNode>().Single(node => node.Sensor == sensor);

    internal IEnumerable<Node> AllNodes() => Descendants(Root);

    private static IEnumerable<Node> Descendants(Node node) =>
        new[] { node }.Concat(node.Nodes.SelectMany(Descendants));
}

internal sealed class SimulatedHardware : HardwareBase
{
    private readonly IDictionary<string, string> _properties = new SortedDictionary<string, string>();

    internal SimulatedHardware(string name, HardwareType type, Identifier identifier, ISettings settings)
        : base(name, identifier, settings)
    {
        HardwareType = type;
    }

    public override HardwareType HardwareType { get; }

    public override IDictionary<string, string> Properties => _properties;

    internal Sensor Add(string name, SensorType type, bool hidden = false, float? value = null)
    {
        int index = Sensors.Count(sensor => sensor.SensorType == type);
        var sensor = new Sensor(name, index, hidden, type, this, Array.Empty<ParameterDescription>(), _settings) { Value = value };
        ActivateSensor(sensor);
        return sensor;
    }

    internal void Remove(ISensor sensor) => DeactivateSensor(sensor);

    public override void Update()
    { }
}

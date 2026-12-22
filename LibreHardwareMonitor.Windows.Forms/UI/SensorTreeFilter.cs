// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using LibreHardwareMonitor.Hardware;

namespace LibreHardwareMonitor.Windows.Forms.UI;

/// <summary>
/// Finds the sensors whose path contains every typed word: hardware name and type, sensor type, displayed name,
/// original name, or identifier. It reads the node tree and changes nothing.
/// </summary>
internal sealed class SensorTreeFilter
{
    // The library keeps the name a renamed sensor came with to itself.
    private static readonly FieldInfo OriginalNameField = typeof(Computer).Assembly
        .GetType("LibreHardwareMonitor.Hardware.Sensor")?
        .GetField("_defaultName", BindingFlags.Instance | BindingFlags.NonPublic);

    private readonly string[] _words;

    private SensorTreeFilter(string[] words)
    {
        _words = words;
    }

    /// <returns>The filter, or null when the text has no words and every sensor stays listed.</returns>
    internal static SensorTreeFilter Parse(string text)
    {
        string[] words = (text ?? string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? null : new SensorTreeFilter(words);
    }

    internal SensorTreeMatches Apply(Node root, bool showHidden)
    {
        var matches = new SensorTreeMatches();
        Visit(root, string.Empty, true);
        return matches;

        bool Visit(Node parent, string parentPath, bool parentListed)
        {
            bool found = false;
            foreach (Node node in parent.Nodes)
            {
                string path = parentPath + Describe(node);
                bool listed = parentListed && (showHidden || node.IsVisible);
                bool keep = node is SensorNode sensor
                    ? matches.Count(sensor, _words.All(word => path.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0), listed)
                    : Visit(node, path, listed);

                if (keep)
                    matches.Nodes.Add(node);
                found |= keep;
            }

            return found;
        }
    }

    // Words contain no white space, so a line break keeps one word from matching across two parts.
    private static string Describe(Node node) => node switch
    {
        HardwareNode hardware => $"{node.Text}\n{hardware.Hardware.HardwareType}\n",
        TypeNode type => $"{node.Text}\n{type.SensorType}\n",
        SensorNode sensor => $"{node.Text}\n{GetOriginalName(sensor.Sensor)}\n{sensor.Sensor.Identifier}",
        _ => string.Empty
    };

    private static string GetOriginalName(ISensor sensor) =>
        OriginalNameField?.DeclaringType.IsInstanceOfType(sensor) == true ? (string)OriginalNameField.GetValue(sensor) : null;
}

/// <summary>The rows a filter keeps, and how many sensors it found.</summary>
internal sealed class SensorTreeMatches
{
    /// <summary>The listed matches and all their parents.</summary>
    internal HashSet<Node> Nodes { get; } = new();

    /// <summary>All matches, also those the tree does not list because the user hid them.</summary>
    internal HashSet<SensorNode> Sensors { get; } = new();

    /// <summary>Matches the tree lists.</summary>
    internal int Shown { get; private set; }

    /// <summary>Matches the tree does not list.</summary>
    internal int Hidden => Sensors.Count - Shown;

    /// <summary>Sensors the tree lists without a filter.</summary>
    internal int Total { get; private set; }

    /// <returns>Whether the sensor is a match the tree lists.</returns>
    internal bool Count(SensorNode sensor, bool isMatch, bool isListed)
    {
        if (isListed)
            Total++;

        if (isMatch)
            Sensors.Add(sensor);

        if (!isMatch || !isListed)
            return false;

        Shown++;
        return true;
    }
}

// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using LibreHardwareMonitor.Windows.Forms.UI;

namespace LibreHardwareMonitor.Windows.Forms.Utilities;

internal sealed class GraphLayoutStore
{
    private const string Key = "graphLayouts.v1";
    private const int MaxLength = 1024 * 1024;
    internal const int MaxNameLength = 64;
    internal const int MaxLayouts = 24;
    private readonly PersistentSettings _settings;
    private readonly Dictionary<string, Dictionary<string, string>> _layouts = new(StringComparer.OrdinalIgnoreCase);

    internal GraphLayoutStore(PersistentSettings settings)
    {
        _settings = settings;
        string json = settings.GetValue(Key, (string)null);
        if (json == null)
            return;

        if (json.Length <= MaxLength)
        {
            try
            {
                var layouts = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(json);
                if (layouts != null && layouts.Count <= MaxLayouts && layouts.All(pair =>
                    ValidName(pair.Key) && IsComplete(pair.Value)) &&
                    layouts.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == layouts.Count)
                {
                    foreach (var pair in layouts)
                        _layouts.Add(pair.Key, pair.Value);

                    return;
                }
            }
            catch (JsonException) { }
        }

        IsUnreadable = true;
    }

    internal bool IsUnreadable { get; }
    internal IEnumerable<string> Names => _layouts.Keys.OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase);
    internal bool Contains(string name) => _layouts.ContainsKey(name);
    internal static bool ValidName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MaxNameLength && !name.Any(char.IsControl);

    private static bool IsComplete(Dictionary<string, string> snapshot)
    {
        if (snapshot == null || !snapshot.TryGetValue("plotPanel.restoreFixedRanges", out string restore) || restore != "true" ||
            !snapshot.TryGetValue("plotPanel.temperatureRangeUnit", out string unit) || unit is not ("0" or "1"))
            return false;

        foreach (KeyValuePair<string, string> entry in snapshot)
        {
            string key = entry.Key;
            string value = entry.Value;
            if (string.IsNullOrEmpty(value) || !IsGraphKey(key))
                return false;

            if (key.EndsWith("/penColor", StringComparison.Ordinal))
            {
                if (value.Length != 8 || !int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
                    return false;
            }
            else if (key.EndsWith("/graphLane", StringComparison.Ordinal))
            {
                // A disconnected sensor can still reference a lane that has been removed.
                if (value.Length > 128 || value.Any(char.IsControl))
                    return false;
            }
            else if (key == "plotPanel.lanes")
            {
                if (new PlotLanes(value).Serialize() != value)
                    return false;
            }
            else if (key.StartsWith("plotPanel.laneTime.", StringComparison.Ordinal))
            {
                string[] ages = value.Split(':');
                if (ages.Length != 2 || !Number(ages[0], out double min) || !Number(ages[1], out double max) ||
                    min < 0 || max <= min || max > 86400)
                    return false;
            }
            else if (key.StartsWith("plotPanel.Min", StringComparison.Ordinal) || key.StartsWith("plotPanel.Max", StringComparison.Ordinal))
            {
                string suffix = key.Substring("plotPanel.Min".Length);
                if (!snapshot.TryGetValue("plotPanel.Min" + suffix, out string lo) ||
                    !snapshot.TryGetValue("plotPanel.Max" + suffix, out string hi) ||
                    !Number(lo, out double min) || !Number(hi, out double max) || (float)min >= (float)max ||
                    (suffix == "TimeSpan" && (min < 0 || max > TimeSpan.FromDays(1).TotalSeconds)))
                    return false;
            }
            else if (key.StartsWith("plotPanel.laneNext.", StringComparison.Ordinal))
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int next) || next < 2 || next == int.MaxValue)
                    return false;
            }
            else if (key is "plotTimeAxisLabelMode" or "plotPanel.temperatureRangeUnit")
            {
                if (value is not ("0" or "1"))
                    return false;
            }
            else if (key.StartsWith("plotPanel.laneWeight.", StringComparison.Ordinal))
            {
                if (value is not ("1" or "2" or "3"))
                    return false;
            }
            else if (key == "plotGridDensity")
            {
                if (value is not ("0" or "1" or "2" or "3"))
                    return false;
            }
            else if (value is not ("true" or "false"))
                return false;
        }

        return true;
    }

    private static bool Number(string text, out double number) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && Math.Abs(number) <= float.MaxValue;

    // Keep the allowlist independent of the host settings file. A layout can never
    // restore hardware, logging, credentials, sample blobs or the layout catalogue.
    internal static bool IsGraphKey(string key)
    {
        if (key.StartsWith("/", StringComparison.Ordinal))
            return key.EndsWith("/plot", StringComparison.Ordinal) ||
                   key.EndsWith("/penColor", StringComparison.Ordinal) ||
                   key.EndsWith("/graphLane", StringComparison.Ordinal);

        return key is "stackedAxes" or "showAxesLabels" or "plotGridDensity" or "plotTimeAxisLabelMode"
                     or "timeAxisEnableZoom" or "yAxesEnableZoom" or "plotPanel.lanes" or "plotPanel.showLegend"
                     or "plotPanel.temperatureRangeUnit" or "plotPanel.restoreFixedRanges" ||
               key.StartsWith("plotPanel.Min", StringComparison.Ordinal) ||
               key.StartsWith("plotPanel.Max", StringComparison.Ordinal) ||
               key.StartsWith("plotPanel.laneTime.", StringComparison.Ordinal) ||
               key.StartsWith("plotPanel.laneNext.", StringComparison.Ordinal) ||
               key.StartsWith("plotPanel.laneWeight.", StringComparison.Ordinal);
    }

    internal bool Save(string name)
    {
        if (IsUnreadable || !ValidName(name) || (!Contains(name) && _layouts.Count >= MaxLayouts))
            return false;

        Dictionary<string, string> snapshot = _settings.CaptureGraphSettings();
        snapshot["plotPanel.restoreFixedRanges"] = "true";
        if (!IsComplete(snapshot))
            return false;
        var updated = new Dictionary<string, Dictionary<string, string>>(_layouts, StringComparer.OrdinalIgnoreCase)
        {
            [name] = snapshot
        };
        string json = JsonSerializer.Serialize(updated);
        if (json.Length > MaxLength)
            return false;

        _settings.SetValue(Key, json);
        _layouts[name] = snapshot;
        return true;
    }

    internal void Delete(string name)
    {
        if (!_layouts.Remove(name))
            return;

        if (_layouts.Count == 0)
            _settings.Remove(Key);
        else
            _settings.SetValue(Key, JsonSerializer.Serialize(_layouts));
    }

    internal void Restore(string name)
    {
        Dictionary<string, string> snapshot = _layouts[name];
        foreach (string key in _settings.CaptureGraphSettings().Keys)
        {
            if (!snapshot.ContainsKey(key))
                _settings.Remove(key);
        }

        foreach (KeyValuePair<string, string> item in snapshot)
            _settings.SetValue(item.Key, item.Value);
    }
}

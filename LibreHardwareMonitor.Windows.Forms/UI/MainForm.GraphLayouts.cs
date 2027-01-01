// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Windows.Forms.UI.Themes;
using LibreHardwareMonitor.Windows.Forms.Utilities;

namespace LibreHardwareMonitor.Windows.Forms.UI;

public sealed partial class MainForm
{
    private readonly Dictionary<ISensor, SensorNode> _legendNodes = new();

    private ToolStripMenuItem CreateSavedLayoutsMenu()
    {
        var menu = new ToolStripMenuItem { Name = "savedGraphLayouts" };
        var layouts = new GraphLayoutStore(_settings);
        var save = new ToolStripMenuItem("&Save Current Layout...", null, (_, _) => SaveGraphLayout(layouts));
        menu.DropDownItems.Add(save);
        menu.DropDownOpening += (_, _) =>
        {
            while (menu.DropDownItems.Count > 1)
                menu.DropDownItems[1].Dispose();

            save.Enabled = !layouts.IsUnreadable;
            if (layouts.IsUnreadable)
            {
                menu.DropDownItems.Add(new ToolStripMenuItem("Saved layouts could not be read") { Enabled = false });
                return;
            }

            if (!layouts.Names.Any())
                return;

            menu.DropDownItems.Add(new ToolStripSeparator());
            var delete = new ToolStripMenuItem("&Delete Layout");
            foreach (string name in layouts.Names)
            {
                string label = name.Replace("&", "&&");
                menu.DropDownItems.Add(label, null, (_, _) => LoadGraphLayout(layouts, name));
                delete.DropDownItems.Add(label, null, (_, _) =>
                {
                    if (MessageBox.Show(this, $"Delete the saved layout “{name}”? The current graph will stay open.",
                            "Delete Graph Layout", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                            MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                        return;

                    layouts.Delete(name);
                    SaveConfiguration();
                });
            }

            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(delete);
        };
        return menu;
    }

    private void SaveGraphLayout(GraphLayoutStore layouts)
    {
        using var dialog = new PlotPromptDialog(this, "Save Graph Layout");
        TextBox field = dialog.AddInput("Layout name", "layoutName", string.Empty);
        field.MaxLength = GraphLayoutStore.MaxNameLength;
        Label validation = dialog.AddValidation();
        Button ok = dialog.AddButtons();
        ok.Text = "Save";
        ok.Click += (_, _) =>
        {
            string name = field.Text.Trim();
            if (!GraphLayoutStore.ValidName(name))
            {
                validation.Text = "Enter a layout name.";
                return;
            }

            if (layouts.Contains(name) && MessageBox.Show(dialog, $"Replace the saved layout “{name}”?",
                    dialog.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            _presentation.ApplyPlotCurrentSettings();
            if (!layouts.Save(name))
            {
                validation.Text = $"Layout storage is full (up to {GraphLayoutStore.MaxLayouts} layouts). Delete a saved layout first.";
                return;
            }

            dialog.DialogResult = DialogResult.OK;
        };
        Theme.Current.Apply(dialog);
        if (dialog.ShowDialog(this) == DialogResult.OK)
            SaveConfiguration();
    }

    private void LoadGraphLayout(GraphLayoutStore layouts, string name)
    {
        _presentation.ApplyPlotCurrentSettings();
        layouts.Restore(name);
        ((PlotPanel)_presentation.PlotControl).ReloadLayout();
        // Axis-only changes need one rebuild even if every checkbox remains unchanged.
        _plotRebuildPending = true;
        RunBatchedPlotChange(GetAllSensorNodes(), node =>
        {
            string id = node.Sensor.Identifier.ToString();
            node.GraphLaneKey = _settings.GetValue(id + "/graphLane", (string)null);
            node.PenColor = _settings.Contains(id + "/penColor") ? _settings.GetValue(id + "/penColor", Color.Black) : null;
            node.Plot = _settings.GetValue(id + "/plot", false);
        });
        _showPlot.Value = true;
        SaveConfiguration();
    }
}

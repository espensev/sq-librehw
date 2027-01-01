// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace LibreHardwareMonitor.Windows.Forms.UI;

/// <summary>
/// Groups the main menu by task at run time. It moves and renames the existing items, so their handlers, settings,
/// shortcuts, and visibility rules stay with them, and MainForm.Designer.cs stays as upstream has it.
/// </summary>
internal static class MainMenuLayout
{
    // The text size sliders add the percentage to their title themselves.
    internal const string TextSizeTitle = "Te&xt Size";
    internal const string PlotTextSizeTitle = "Graph Te&xt Size";

    private static readonly Entry Bar = Item(null);

    // By item name, as the designer and MainForm set it. An access key is unique in its menu.
    private static readonly Entry[] Menus =
    {
        Menu("fileMenuItem", "&File",
            Item("saveReportMenuItem", "&Save Report..."),
            Bar,
            Item("exitMenuItem", "E&xit")),
        Menu("viewMenuItem", "&View",
            Item("findSensorMenuItem", "&Find Sensor..."),
            Bar,
            Item("expandAllNodesMenuItem", "&Expand All"),
            Item("collpaseAllNodesMenuItem", "&Collapse All"),
            Item("hiddenMenuItem", "Show &Hidden Sensors"),
            Bar,
            Item("columnsMenuItem", "Co&lumns"),
            Item("autoFitColumnsMenuItem", "&Auto-Fit Columns"),
            Item("compactModeMenuItem", "Compact &Mode"),
            Item("textSizeMenuItem"),
            Bar,
            Item("temperatureUnitsMenuItem", "Temperature &Unit"),
            Item("themeMenuItem", "&Theme"),
            Bar,
            Item("gadgetMenuItem", "Show &Gadget"),
            Item("openWebDashboardMenuItem", "Open &Web Dashboard"),
            Bar,
            Item("resetMinMaxMenuItem", "&Reset Min/Max")),
        Menu("graphMenuItem", "&Graph",
            Item("plotMenuItem", "&Show Graph"),
            Item("graphInputsMenuItem", "Graph &Inputs..."),
            Item("savedGraphLayouts", "Saved La&youts"),
            Item("togglePlotSelectionMenuItem", "Toggle &Plot for Selected Sensors"),
            Item("clearGraphInputsMenuItem", "&Clear Graph Inputs"),
            Item("lanes", "La&nes"),
            Item("resetPlotMenuItem", "Clear Graph &History..."),
            Bar,
            Item("sensorValuesTimeWindowMenuItem", "His&tory to Keep"),
            Item("plotLocationMenuItem", "Graph &Location"),
            Item("strokeThicknessMenuItem", "Stroke Thic&kness"),
            Item("plotTextSizeMenuItem"),
            Item("attachedPlotPanelScalingMenuItem", "Panel &Resizing")),
        Menu("hardwareMenuItem", "Hard&ware",
            Item("mainboardMenuItem", "&Motherboard"),
            Item("cpuMenuItem", "&CPU"),
            Item("ramMenuItem", "&RAM"),
            Item("gpuMenuItem", "&GPU"),
            Item("powerMonitorMenuItem", "&Power Monitors"),
            Item("fanControllerMenuItem", "&Fan Controllers"),
            Item("hddMenuItem", "&Storage Devices"),
            Item("nicMenuItem", "&Network"),
            Item("psuMenuItem", "Po&wer Supplies"),
            Item("batteryMenuItem", "&Batteries"),
            Bar,
            Item("updateIntervalMenuItem", "&Update Interval"),
            Menu("storageMenuItem", "St&orage Options",
                Item("forceDriveWakeupItem", "&Force Drive Wakeup"),
                Item("excludeUsbDevicesItem", "&Exclude USB Devices"),
                Item("throttleSmartUpdateMenuItem", "&Throttle Disk S.M.A.R.T. Updates")),
            Item("hardwareDriverMenuItem", "Hardware &Driver"),
            Bar,
            Item("resetMenuItem", "Rescan &Hardware")),
        Menu("optionsMenuItem", "&Options",
            Item("startMinMenuItem", "Start &Minimized"),
            Item("minTrayMenuItem", "Minimize To &Tray"),
            Item("minCloseMenuItem", "Minimize On &Close"),
            Item("startupMenuItem", "&Run On Windows Startup"),
            Bar,
            Item("logSensorsMenuItem", "&Log Sensors to CSV File"),
            Item("loggingIntervalMenuItem", "Logging &Interval"),
            Menu("fileRotationMethod", "&New Log File",
                Item("perSessionFileRotationMenuItem", "&Per Session"),
                Item("dailyFileRotationMenuItem", "&Daily")),
            Item("openLogFolderMenuItem", "Open Log &Folder"),
            Item("webMenuItemSeparator"), // hidden together with the web dashboard menu
            Menu("webMenuItem", "&Web Dashboard",
                Item("runWebServerMenuItem", "&Run Web Server"),
                Item("serverInterfacePortMenuItem", "Address and &Port..."),
                Item("authWebServerMenuItem", "&Authentication..."))),
        Menu("helpMenuItem", "&Help",
            Item("aboutMenuItem", "&About"))
    };

    /// <summary>Call this after every item exists. A command it does not know stays at the end of its menu.</summary>
    internal static void Apply(MenuStrip mainMenu)
    {
        List<ToolStripItem> oldItems = GetItems(mainMenu.Items).ToList();
        var oldMenus = new HashSet<ToolStripItem>(oldItems.Where(HasItems));
        var itemsByName = new Dictionary<string, ToolStripItem>();
        foreach (ToolStripItem item in oldItems)
            itemsByName[item.Name ?? string.Empty] = item;

        var placed = new HashSet<ToolStripItem>();
        var arranged = new List<ToolStripItemCollection>();
        Place(mainMenu.Items, Menus);

        foreach (ToolStripItemCollection menu in arranged)
        {
            List<ToolStripItem> rest = menu.Cast<ToolStripItem>().Where(item => !placed.Contains(item)).ToList();
            rest.ForEach(menu.Remove);

            // Old separators and submenus that are empty now have served their purpose.
            rest.RemoveAll(item => item is ToolStripSeparator || (oldMenus.Contains(item) && !HasItems(item)));
            if (rest.Count > 0 && menu != mainMenu.Items)
                menu.Add(new ToolStripSeparator());
            menu.AddRange(rest.ToArray());
        }

        void Place(ToolStripItemCollection menu, IEnumerable<Entry> entries)
        {
            arranged.Add(menu);
            foreach (Entry entry in entries)
            {
                ToolStripItem item = null;
                if (entry == Bar)
                    item = new ToolStripSeparator();
                else if (!itemsByName.TryGetValue(entry.Name, out item) && entry.Items.Length > 0)
                    item = new ToolStripMenuItem { Name = entry.Name };

                if (item == null)
                    continue;

                if (entry.Text != null)
                    item.Text = entry.Text;

                menu.Add(item); // also takes it out of its old menu
                placed.Add(item);
                if (entry.Items.Length > 0)
                    Place(((ToolStripMenuItem)item).DropDownItems, entry.Items);
            }
        }
    }

    private static IEnumerable<ToolStripItem> GetItems(ToolStripItemCollection menu)
    {
        foreach (ToolStripItem item in menu)
        {
            yield return item;
            if (item is not ToolStripDropDownItem submenu)
                continue;

            foreach (ToolStripItem child in GetItems(submenu.DropDownItems))
                yield return child;
        }
    }

    private static bool HasItems(ToolStripItem item) => item is ToolStripDropDownItem { HasDropDownItems: true };

    private static Entry Item(string name, string text = null) => new(name, text);

    private static Entry Menu(string name, string text, params Entry[] items) => new(name, text, items);

    private sealed class Entry
    {
        internal Entry(string name, string text, params Entry[] items)
        {
            Name = name;
            Text = text;
            Items = items;
        }

        internal string Name { get; }

        internal string Text { get; }

        internal Entry[] Items { get; }
    }
}

/// <summary>
/// The sensor categories at the top of the Hardware menu. The menu stays open while they are ticked and closes for
/// its other items.
/// </summary>
internal sealed class HardwareCategoryItems
{
    private readonly ToolStripItem[] _items;
    private ToolStripItem _clicked;
    private bool _isBusy;
    private bool _isMenuOpen;

    internal HardwareCategoryItems(params ToolStripItem[] items)
    {
        _items = items;

        var menu = (ToolStripDropDown)items[0].Owner;
        menu.Opened += delegate { _isMenuOpen = true; };
        menu.ItemClicked += (_, e) => _clicked = e.ClickedItem;
        menu.Closing += Menu_Closing;
        menu.Closed += delegate
        {
            _isMenuOpen = false;
            UpdateItems();
        };
    }

    /// <summary>
    /// Whether a hardware operation runs. The categories are not available meanwhile. Ticking one starts an operation,
    /// though, and the open menu goes on accepting the others.
    /// </summary>
    internal bool IsBusy
    {
        set
        {
            _isBusy = value;
            UpdateItems();
        }
    }

    private void UpdateItems()
    {
        if (_isBusy && _isMenuOpen)
            return;

        foreach (ToolStripItem item in _items)
            item.Enabled = !_isBusy;
    }

    private void Menu_Closing(object sender, ToolStripDropDownClosingEventArgs e)
    {
        // A click in a submenu closes this menu too, without a click of its own.
        if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && _items.Contains(_clicked))
            e.Cancel = true;

        _clicked = null;
    }
}

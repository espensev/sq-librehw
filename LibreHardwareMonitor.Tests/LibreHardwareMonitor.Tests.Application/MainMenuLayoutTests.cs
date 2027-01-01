// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using LibreHardwareMonitor.Windows.Forms.UI;
using Xunit;

namespace LibreHardwareMonitor.Tests;

/// <summary>The menu regroup on a menu strip of its own. No menu is opened and no window exists.</summary>
[Collection(WinFormsUiLifetimeCollection.Name)]
public sealed class MainMenuLayoutTests
{
    // The menus before the regroup, by item name: the designer's items and those MainForm's constructor adds.
    // "-" marks a separator.
    private const string OldMenus = @"
fileMenuItem
  saveReportMenuItem
  MenuItem2 -
  resetMenuItem
  menuItem5
    mainboardMenuItem
    cpuMenuItem
    ramMenuItem
    gpuMenuItem
    powerMonitorMenuItem
    fanControllerMenuItem
    hddMenuItem
    nicMenuItem
    psuMenuItem
    batteryMenuItem
  menuItem6 -
  exitMenuItem
viewMenuItem
  resetMinMaxMenuItem
  expandAllNodesMenuItem
  collpaseAllNodesMenuItem
  MenuItem3 -
  compactModeMenuItem
  textSizeMenuItem
  autoFitColumnsMenuItem
  hiddenMenuItem
  gadgetMenuItem
  MenuItem1 -
  columnsMenuItem
    valueMenuItem
    minMenuItem
    maxMenuItem
  findSensorMenuItem
  openWebDashboardMenuItem
  openLogFolderMenuItem
graphMenuItem
  plotMenuItem
  graphInputsMenuItem
  savedGraphLayouts
  togglePlotSelectionMenuItem
  clearGraphInputsMenuItem
  lanes
    noVisibleLanes
  resetPlotMenuItem
  graphSeparator -
  sensorValuesTimeWindowMenuItem
    timeWindow30sMenuItem
    timeWindow1minMenuItem
    timeWindow2minMenuItem
    timeWindow5minMenuItem
    timeWindow10minMenuItem
    timeWindow30minMenuItem
    timeWindow1hMenuItem
    timeWindow2hMenuItem
    timeWindow6hMenuItem
    timeWindow12hMenuItem
    timeWindow24hMenuItem
  plotLocationMenuItem
    plotRightMenuItem
    plotBottomMenuItem
    plotWindowMenuItem
  strokeThicknessMenuItem
    strokeThickness1ptMenuItem
    strokeThickness2ptMenuItem
    strokeThickness3ptMenuItem
    strokeThickness4ptMenuItem
  plotTextSizeMenuItem
optionsMenuItem
  startMinMenuItem
  minTrayMenuItem
  minCloseMenuItem
  startupMenuItem
  separatorMenuItem -
  hardwareDriverMenuItem
    pawnIo
    hawk
  temperatureUnitsMenuItem
    celsiusMenuItem
    fahrenheitMenuItem
  themeMenuItem
  attachedPlotPanelScalingMenuItem
    attachedPlotPanelPercentageScalingMenuItem
    attachedBottomMenuItem
    attachedRightMenuItem
  logSeparatorMenuItem -
  logSensorsMenuItem
  storageMenuItem
    forceDriveWakeupItem
    excludeUsbDevicesItem
  loggingIntervalMenuItem
    log1sMenuItem
    log2sMenuItem
    log5sMenuItem
    log10sMenuItem
    log30sMenuItem
    log1minMenuItem
    log2minMenuItem
    log5minMenuItem
    log10minMenuItem
    log30minMenuItem
    log1hMenuItem
    log2hMenuItem
    log6hMenuItem
  updateIntervalMenuItem
    updateInterval250msMenuItem
    updateInterval500msMenuItem
    updateInterval1sMenuItem
    updateInterval2sMenuItem
    updateInterval5sMenuItem
    updateInterval10sMenuItem
    throttleSmartUpdateMenuItem
      smartUpdateFollowUpdateIntervalMenuItem
      smartUpdate10CyclesMenuItem
      smartUpdate25CyclesMenuItem
      smartUpdate50CyclesMenuItem
      smartUpdate100CyclesMenuItem
  fileRotationMethod
    perSessionFileRotationMenuItem
    dailyFileRotationMenuItem
  webMenuItemSeparator -
  webMenuItem
    runWebServerMenuItem
    serverInterfacePortMenuItem
    authWebServerMenuItem
helpMenuItem
  aboutMenuItem";

    // The table in the specification, in order.
    private const string NewMenus = @"
File
  Save Report...
  -
  Exit
View
  Find Sensor...
  -
  Expand All
  Collapse All
  Show Hidden Sensors
  -
  Columns
  Auto-Fit Columns
  Compact Mode
  Text Size (100%)
  -
  Temperature Unit
  Theme
  -
  Show Gadget
  Open Web Dashboard
  -
  Reset Min/Max
Graph
  Show Graph
  Graph Inputs...
  Saved Layouts
  Toggle Plot for Selected Sensors
  Clear Graph Inputs
  Lanes
  Clear Graph History...
  -
  History to Keep
  Graph Location
  Stroke Thickness
  Graph Text Size (100%)
  Panel Resizing
Hardware
  Motherboard
  CPU
  RAM
  GPU
  Power Monitors
  Fan Controllers
  Storage Devices
  Network
  Power Supplies
  Batteries
  -
  Update Interval
  Storage Options
  Hardware Driver
  -
  Rescan Hardware
Options
  Start Minimized
  Minimize To Tray
  Minimize On Close
  Run On Windows Startup
  -
  Log Sensors to CSV File
  Logging Interval
  New Log File
  Open Log Folder
  -
  Web Dashboard
Help
  About";

    [Fact]
    public void EveryCommandOfTheOldMenus_IsReachableExactlyOnce()
    {
        using var menus = new Menus();
        ToolStripItem[] oldCommands = Descendants(menus.Strip.Items).Where(IsCommand).ToArray();
        Assert.True(oldCommands.Length > 90);

        MainMenuLayout.Apply(menus.Strip);

        // The same items, so their handlers, settings, shortcuts, and visibility rules came along.
        ToolStripItem[] newCommands = Descendants(menus.Strip.Items).Where(IsCommand).ToArray();
        Assert.Equal(oldCommands.OrderBy(item => item.Name), newCommands.OrderBy(item => item.Name));
        Assert.All(newCommands, item => Assert.False(string.IsNullOrEmpty(item.Text)));
    }

    [Fact]
    public void OldMenus_AreCompleteAgainstTheDesigner()
    {
        var renamed = new Dictionary<string, string>
        {
            ["menuItemFileHardware"] = "menuItem5",
            ["splitPlotPanelScalingMenuItem"] = "attachedPlotPanelScalingMenuItem",
            ["splitPanelPercentageScalingMenuItem"] = "attachedPlotPanelPercentageScalingMenuItem",
            ["splitPanelFixedPlotScalingMenuItem"] = "attachedBottomMenuItem",
            ["splitPanelFixedSensorScalingMenuItem"] = "attachedRightMenuItem"
        };
        string[] known = OldMenus.Split('\n').Select(line => line.Trim()).ToArray();

        // Fields with an underscore belong to MainForm.cs, the others to the designer.
        string[] designer = typeof(MainForm).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(field => typeof(ToolStripMenuItem).IsAssignableFrom(field.FieldType) && field.Name[0] != '_')
            .Select(field => renamed.TryGetValue(field.Name, out string name) ? name : field.Name)
            .ToArray();

        Assert.True(designer.Length > 80);
        Assert.Empty(designer.Except(known));
    }

    [Fact]
    public void Menus_FollowTheSpecification()
    {
        using var menus = new Menus();

        MainMenuLayout.Apply(menus.Strip);

        Assert.Equal(NewMenus.Trim().Replace("\r", string.Empty), string.Join("\n", Render(menus.Strip.Items, 2)));
        Assert.Equal(new[] { "Force Drive Wakeup", "Exclude USB Devices", "Throttle Disk S.M.A.R.T. Updates" }, menus.Texts("storageMenuItem"));
        Assert.Equal(new[] { "Per Session", "Daily" }, menus.Texts("fileRotationMethod"));
        Assert.Equal(new[] { "Run Web Server", "Address and Port...", "Authentication..." }, menus.Texts("webMenuItem"));
        Assert.DoesNotContain("throttleSmartUpdateMenuItem", menus.Menu("updateIntervalMenuItem").DropDownItems.Cast<ToolStripItem>().Select(item => item.Name));
    }

    [Fact]
    public void EveryTopLevelMenuAndItem_HasAnAccessKeyThatIsUniqueInItsMenu()
    {
        using var menus = new Menus();

        MainMenuLayout.Apply(menus.Strip);

        AssertUniqueAccessKeys("menu bar", menus.Strip.Items);
        foreach (ToolStripMenuItem menu in menus.Strip.Items)
        {
            AssertUniqueAccessKeys(menu.Text, menu.DropDownItems);
            foreach (string submenu in new[] { "storageMenuItem", "fileRotationMethod", "webMenuItem" })
                AssertUniqueAccessKeys(submenu, menus.Menu(submenu).DropDownItems);
        }
    }

    [Fact]
    public void WebServerSeparator_StaysWithTheWebDashboardItsVisibilityRuleBelongsTo()
    {
        using var menus = new Menus();
        ToolStripItem separator = menus.Item("webMenuItemSeparator");

        MainMenuLayout.Apply(menus.Strip);

        ToolStripItemCollection options = menus.Menu("optionsMenuItem").DropDownItems;
        Assert.Equal(options.IndexOf(menus.Item("webMenuItem")) - 1, options.IndexOf(separator));
    }

    [Fact]
    public void CommandsTheLayoutDoesNotKnow_StayInTheirMenu()
    {
        using var menus = new Menus();
        var added = new ToolStripMenuItem("New Upstream Option") { Name = "newUpstreamOption" };
        var category = new ToolStripMenuItem("NPU") { Name = "npuMenuItem" };
        menus.Menu("optionsMenuItem").DropDownItems.Insert(2, added);
        menus.Menu("menuItem5").DropDownItems.Add(category);

        MainMenuLayout.Apply(menus.Strip);

        ToolStripItem[] options = menus.Menu("optionsMenuItem").DropDownItems.Cast<ToolStripItem>().ToArray();
        Assert.Same(added, options[options.Length - 1]);
        Assert.IsType<ToolStripSeparator>(options[options.Length - 2]);
        Assert.Same(category, Assert.Single(menus.Menu("menuItem5").DropDownItems.Cast<ToolStripItem>()));
        Assert.Contains(menus.Item("menuItem5"), menus.Menu("fileMenuItem").DropDownItems.Cast<ToolStripItem>());
    }

    [Fact]
    public void HardwareMenu_StaysOpenForCategoriesOnly()
    {
        using var menus = new Menus();
        MainMenuLayout.Apply(menus.Strip);
        ToolStripMenuItem hardware = menus.Menu("hardwareMenuItem");
        ToolStripItem cpu = menus.Item("cpuMenuItem");
        _ = new HardwareCategoryItems(cpu, menus.Item("gpuMenuItem"));

        Assert.True(StaysOpenAfterClick(hardware.DropDown, cpu));
        Assert.True(StaysOpenAfterClick(hardware.DropDown, menus.Item("gpuMenuItem")));
        Assert.False(StaysOpenAfterClick(hardware.DropDown, menus.Item("resetMenuItem")));

        // An item in a submenu closes the whole chain, whatever was ticked before it.
        Assert.True(StaysOpenAfterClick(hardware.DropDown, cpu));
        Assert.False(StaysOpenAfterClick(hardware.DropDown, null));
        Assert.False(Closing(hardware.DropDown, ToolStripDropDownCloseReason.AppClicked).Cancel);
    }

    [Fact]
    public void HardwareCategories_AreDisabledDuringAnOperationButNotInTheOpenMenu()
    {
        using var menus = new Menus();
        MainMenuLayout.Apply(menus.Strip);
        ToolStripDropDown menu = menus.Menu("hardwareMenuItem").DropDown;
        ToolStripItem cpu = menus.Item("cpuMenuItem");
        ToolStripItem rescan = menus.Item("resetMenuItem");
        var categories = new HardwareCategoryItems(cpu, menus.Item("gpuMenuItem"));

        categories.IsBusy = true;
        Assert.False(cpu.Enabled);
        Assert.True(rescan.Enabled);

        // An operation that ends while the menu is open makes the categories available again.
        Raise(menu, "OnOpened", EventArgs.Empty);
        Assert.False(cpu.Enabled);
        categories.IsBusy = false;
        Assert.True(cpu.Enabled);

        // Ticking one starts an operation. The others stay available until the menu closes, as in the old submenu.
        categories.IsBusy = true;
        Assert.True(cpu.Enabled);
        Raise(menu, "OnClosed", new ToolStripDropDownClosedEventArgs(ToolStripDropDownCloseReason.AppClicked));
        Assert.False(cpu.Enabled);
    }

    private static bool StaysOpenAfterClick(ToolStripDropDown menu, ToolStripItem clicked)
    {
        if (clicked != null)
            Raise(menu, "OnItemClicked", new ToolStripItemClickedEventArgs(clicked));
        return Closing(menu, ToolStripDropDownCloseReason.ItemClicked).Cancel;
    }

    private static ToolStripDropDownClosingEventArgs Closing(ToolStripDropDown menu, ToolStripDropDownCloseReason reason)
    {
        var e = new ToolStripDropDownClosingEventArgs(reason);
        Raise(menu, "OnClosing", e);
        return e;
    }

    // Raises the events of a menu without opening it.
    private static void Raise(ToolStripDropDown menu, string method, EventArgs e) =>
        typeof(ToolStripDropDown).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { e.GetType() }, null)
            .Invoke(menu, new object[] { e });

    private static void AssertUniqueAccessKeys(string menu, ToolStripItemCollection items)
    {
        char[] keys = items.Cast<ToolStripItem>().Where(item => item is not ToolStripSeparator).Select(item =>
        {
            int index = item.Text.Replace("&&", "  ").IndexOf('&');
            Assert.True(index >= 0, $"{menu}: \"{item.Text}\" has no access key.");
            return char.ToUpperInvariant(item.Text[index + 1]);
        }).ToArray();
        Assert.True(keys.Length == keys.Distinct().Count(), $"{menu}: {new string(keys)}");
    }

    private static bool IsCommand(ToolStripItem item) =>
        item is ToolStripMenuItem { HasDropDownItems: false };

    private static IEnumerable<ToolStripItem> Descendants(ToolStripItemCollection items) =>
        items.Cast<ToolStripItem>().SelectMany(item =>
            item is ToolStripDropDownItem menu ? new[] { item }.Concat(Descendants(menu.DropDownItems)) : new[] { item });

    private static IEnumerable<string> Render(ToolStripItemCollection items, int levels, string indent = "")
    {
        foreach (ToolStripItem item in items)
        {
            yield return indent + (item is ToolStripSeparator ? "-" : item.Text.Replace("&", string.Empty));
            if (levels > 1 && item is ToolStripMenuItem menu)
                foreach (string line in Render(menu.DropDownItems, levels - 1, indent + "  "))
                    yield return line;
        }
    }

    /// <summary>The old menus with the real text size sliders.</summary>
    private sealed class Menus : IDisposable
    {
        private readonly Dictionary<string, ToolStripItem> _items = new();
        private readonly TextScaleSliderMenu _textSize = new(MainMenuLayout.TextSizeTitle, 100, 1, SystemFonts.MenuFont, Color.Black);
        private readonly TextScaleSliderMenu _plotTextSize = new(MainMenuLayout.PlotTextSizeTitle, 100, 1, SystemFonts.MenuFont, Color.Black);

        internal Menus()
        {
            _textSize.MenuItem.Name = "textSizeMenuItem";
            _plotTextSize.MenuItem.Name = "plotTextSizeMenuItem";

            var parents = new Stack<ToolStripItemCollection>(new[] { Strip.Items });
            foreach (string line in OldMenus.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string name = line.Trim();
                int level = (line.Length - line.TrimStart().Length) / 2;
                while (parents.Count > level + 1)
                    parents.Pop();

                ToolStripItem item = name.EndsWith(" -", StringComparison.Ordinal) ? new ToolStripSeparator { Name = name.Substring(0, name.Length - 2) }
                    : name == "textSizeMenuItem" ? _textSize.MenuItem
                    : name == "plotTextSizeMenuItem" ? _plotTextSize.MenuItem
                    : new ToolStripMenuItem(name) { Name = name };
                parents.Peek().Add(item);
                _items.Add(item.Name, item);
                if (item is ToolStripMenuItem menu)
                    parents.Push(menu.DropDownItems);
            }
        }

        internal MenuStrip Strip { get; } = new();

        internal ToolStripItem Item(string name) =>
            _items.TryGetValue(name, out ToolStripItem item) ? item : Strip.Items[name];

        internal ToolStripMenuItem Menu(string name) => (ToolStripMenuItem)Item(name);

        internal string[] Texts(string menu) =>
            Menu(menu).DropDownItems.Cast<ToolStripItem>().Select(item => item.Text.Replace("&", string.Empty)).ToArray();

        public void Dispose()
        {
            _textSize.Dispose();
            _plotTextSize.Dispose();
            Strip.Dispose();
        }
    }
}

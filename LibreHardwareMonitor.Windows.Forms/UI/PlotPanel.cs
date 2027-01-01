// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Windows.Forms.Utilities;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.WindowsForms;
using OxyPlot.Series;
using LibreHardwareMonitor.Windows.Forms.UI.Themes;

namespace LibreHardwareMonitor.Windows.Forms.UI;

public class PlotPanel : UserControl
{
    private const double FineGridMajorDivisions = 20;
    private const int DefaultGridDensity = 3;
    private const int TimeAxisLabelModeLocalTime = 0;
    private const int TimeAxisLabelModeElapsed = 1;
    private const double MaxTimeWindowSeconds = 24 * 60 * 60;
    private const string LaneTimeSettingPrefix = "plotPanel.laneTime.";
    private const double MenuZoomFactor = 1.25;
    private const double LineHitTolerance = 8;

    // Shared by the Time Axis menu and each pane's Time Scale menu.
    private static readonly (string Text, double Seconds)[] TimeWindowPresets =
    {
        ("30 sec", 30),
        ("1 min", 60),
        ("2 min", 2 * 60),
        ("5 min", 5 * 60),
        ("10 min", 10 * 60),
        ("20 min", 20 * 60),
        ("30 min", 30 * 60),
        ("45 min", 45 * 60),
        ("1 h", 60 * 60),
        ("1.5 h", 1.5 * 60 * 60),
        ("2 h", 2 * 60 * 60),
        ("3 h", 3 * 60 * 60),
        ("6 h", 6 * 60 * 60),
        ("12 h", 12 * 60 * 60),
        ("24 h", 24 * 60 * 60)
    };

    private static readonly Dictionary<SensorType, string> AxisUnits = new()
    {
        { SensorType.Voltage, "V" },
        { SensorType.Current, "A" },
        { SensorType.Clock, "MHz" },
        { SensorType.Temperature, "°C" },
        { SensorType.TemperatureRate, "°C/s" },
        { SensorType.Load, "%" },
        { SensorType.Fan, "RPM" },
        { SensorType.Flow, "L/h" },
        { SensorType.Control, "%" },
        { SensorType.Level, "%" },
        { SensorType.Factor, "1" },
        { SensorType.Power, "W" },
        { SensorType.Data, "GB" },
        { SensorType.TimeSpan, "s" },
        { SensorType.Frequency, "Hz" },
        { SensorType.Energy, "mWh" },
        { SensorType.Noise, "dBA" },
        { SensorType.Conductivity, "µS/cm" },
        { SensorType.Humidity, "%" }
    };

    private readonly PersistentSettings _settings;
    private readonly UnitManager _unitManager;
    private readonly PlotView _plot;
    private readonly PlotModel _model;
    private ContextMenuStrip _menu;
    private Button _optionsButton;
    private ToolStripMenuItem _zoomScopeMenu;
    private readonly ToolStripMenuItem _graphOptionsMenu = new("Graph Options") { Name = "graphOptions" };
    private readonly ToolStripSeparator _scopeSeparator = new();
    private ToolStripItem[] _graphMenuItems;
    private ToolStripMenuItem _gridDensityMenu;
    private ToolStripMenuItem _sharedTimeMenu;
    private ToolStripMenuItem _timeLabelModeMenu;
    private bool _zoomAllPanes;
    private string _focusedLaneKey;
    private bool _menuFromKeyboard;
    private readonly ToolTip _toolTip = new ToolTip();
    private readonly PlotTimeAxis _timeAxis = new PlotTimeAxis();
    private PlotLanes _lanes;
    private readonly Dictionary<string, LinearAxis> _axes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LineAnnotation> _annotations = new(StringComparer.Ordinal);
    private readonly HashSet<string> _autoRangeLaneKeys = new(StringComparer.Ordinal);

    // Per-lane time-window overrides in age semantics (seconds before "now"). An override is applied
    // through a pane axis only while stacked and its lane is visible; otherwise it stays dormant.
    private readonly Dictionary<string, (double AgeMin, double AgeMax)> _laneTimeWindows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PlotPaneTimeAxis> _paneTimeAxes = new(StringComparer.Ordinal);
    private readonly List<ToolStripItem> _paneMenuItems = new();
    private bool _menuFromOptionsButton;
    private readonly Dictionary<ISensor, string> _sensorLaneKeys = new();
    private List<ISensor> _currentSensors = new();
    private IDictionary<ISensor, Color> _currentColors = new Dictionary<ISensor, Color>();
    private double _currentStrokeThickness = 2;
    private bool _suppressLaneAxisChange;
    private UserOption _stackedAxes;
    private UserOption _showAxesLabels;
    private UserOption _showLegend;
    private DataGridView _legend;
    internal Func<ISensor, SensorNode> LegendSensorNode { get; set; }
    private UserOption _timeAxisEnableZoom;
    private UserOption _yAxesEnableZoom;
    private UserRadioGroup _gridDensity;
    private UserRadioGroup _timeAxisLabelMode;
    private float _dpiX;
    private float _dpiY;
    private double _dpiXScale = 1;
    private double _dpiYScale = 1;
    private int _axisTextScalePercent = UiScale.DefaultPercent;
    private Font _trackerBaseFont;   // captured lazily on first apply (MainForm sets _plot.Font first)
    private Font _scaledTrackerFont;  // owned; disposed on replacement
    private Point _rightClickEnter;
    private bool _cancelContextMenu = false;

    // Series X values are seconds since this fixed session origin, so a point's coordinates never
    // change after creation. The visible window pans toward "now" each tick instead of every point
    // being re-aged, which lets OxyPlot reuse the materialized point lists (and render only the
    // visible window, since X is monotonic).
    private readonly DateTime _timeOrigin;
    private readonly PlotPanelHistoryStore _historyStore;
    private double _windowAgeMin;
    private double _windowAgeMax;
    private double _lastNowX;
    private bool _updatingTimeAxis;
    private TemperatureUnit _lastTemperatureUnit;
    private TemperatureUnit _rangeUnit;
    private readonly bool _autoFitYOnStart;
    private bool _didAutoFitYAxesOnStart;

    public PlotPanel(PersistentSettings settings, UnitManager unitManager)
    {
        _settings = settings;
        _unitManager = unitManager;
        _timeOrigin = DateTime.UtcNow;
        _historyStore = new PlotPanelHistoryStore(_timeOrigin);
        _lastTemperatureUnit = unitManager.TemperatureUnit;

        ReadLanes();

        // One-time legacy startup auto-fit (see InvalidatePlot). Customized lane layouts
        // retain their restored zoom; later manual/menu-driven zoom is never reset here.
        _autoFitYOnStart = _settings.GetValue("plotPanel.AutoFitYOnStart", true);

        SetDpi();
        _model = CreatePlotModel();

        _plot = new PanePlotView
        {
            Dock = DockStyle.Fill, Model = _model, BackColor = Color.Black,
            ContextMenuStrip = CreateMenu(), OpenKeyboardMenu = OpenFocusedPaneMenu
        };
        var controller = new PlotController();
        // Install only reviewed bindings. Inherited rectangle, keyboard, touch, auxiliary-button
        // zoom and reset commands bypass the dimension/scope contract.
        controller.UnbindAll();
        for (int combination = 0; combination < 8; combination++)
        {
            OxyModifierKeys gesture = (OxyModifierKeys)combination;
            controller.BindMouseWheel(gesture,
                new DelegatePlotCommand<OxyMouseWheelEventArgs>((view, _, args) => ZoomAtPointer(args, gesture)));
        }

        var pan = new DelegatePlotCommand<OxyMouseDownEventArgs>((view, plotController, args) =>
            plotController.AddMouseManipulator(view, new PlotPanePanManipulator(view, ResolveTimeAxisAt), args));
        controller.BindMouseDown(OxyMouseButton.Right, pan);
        controller.BindMouseDown(OxyMouseButton.Left, OxyModifierKeys.Alt, pan);
        controller.BindMouseDown(OxyMouseButton.Left, PlotCommands.SnapTrack);
        controller.BindMouseDown(OxyMouseButton.Left, OxyModifierKeys.Control, PlotCommands.Track);
        controller.BindMouseDown(OxyMouseButton.Left, OxyModifierKeys.Shift, PlotCommands.PointsOnlyTrack);
        _plot.Controller = controller;
        ConfirmRemoval = message => MessageBox.Show(
            FindForm(), message, "Remove from Graph", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        _plot.MouseDown += (sender, e) =>
        {
            _focusedLaneKey = GetZoomLaneKeyAt(new ScreenPoint(e.X, e.Y));
            if (e.Button == MouseButtons.Right)
            {
                _rightClickEnter = e.Location;
            }
        };
        _plot.MouseMove += (sender, e) =>
        {
            if (e.Button == MouseButtons.Right)
            {
                if (!_cancelContextMenu && e.Location.DistanceTo(_rightClickEnter) > 10.0f)
                {
                    _cancelContextMenu = true;
                }
            }
        };

        UpdateAxesPosition();

        SuspendLayout();
        Controls.Add(_plot);
        SizeChanged += (sender, args) => SizeLegend();
        RefreshLegend();
        ResumeLayout(true);
        CreateOptionsButton();
        _plot.ShowTracker(new TrackerHitResult());
        _plot.HideTracker();
        foreach (Control plotControl in _plot.Controls)
        {
            plotControl.BackColor = Theme.Current.PlotBackgroundColor;
            plotControl.ForeColor = Theme.Current.PlotTextColor;
        }
        ApplyTheme();
    }

    private void ReadLanes()
    {
        var nextNumbers = new Dictionary<SensorType, int>();
        var defaultWeights = new Dictionary<SensorType, int>();
        foreach (SensorType type in Enum.GetValues(typeof(SensorType)))
        {
            nextNumbers[type] = _settings.GetValue("plotPanel.laneNext." + type, 2);
            defaultWeights[type] = _settings.GetValue("plotPanel.laneWeight." + type, 1);
        }

        _lanes = new PlotLanes(_settings.GetValue("plotPanel.lanes", string.Empty), nextNumbers, defaultWeights);
        _rangeUnit = (TemperatureUnit)_settings.GetValue("plotPanel.temperatureRangeUnit", (int)_unitManager.TemperatureUnit);
    }

    // The owner supplies the new selection immediately afterwards. Keep the session origin,
    // cached histories, global zoom scope and the plot view (including its controller).
    internal void ReloadLayout()
    {
        _focusedLaneKey = null;
        _didAutoFitYAxesOnStart = true;
        _model.Series.Clear();
        _model.Annotations.Clear();
        _model.Axes.Clear();
        _axes.Clear();
        _annotations.Clear();
        _autoRangeLaneKeys.Clear();
        _paneTimeAxes.Clear();
        _laneTimeWindows.Clear();
        ReadLanes();
        ReadSharedTimeWindow();
        foreach (PlotLane lane in _lanes.Lanes)
        {
            CreateAxis(lane);
            _axes[lane.Key].IsAxisVisible = false;
        }

        ReorderValueAxes();
        _stackedAxes.Value = _settings.GetValue("stackedAxes", true);
        _showAxesLabels.Value = _settings.GetValue("showAxesLabels", true);
        _timeAxisEnableZoom.Value = _settings.GetValue("timeAxisEnableZoom", true);
        _yAxesEnableZoom.Value = _settings.GetValue("yAxesEnableZoom", true);
        _gridDensity.Value = Math.Max(0, Math.Min(3, _settings.GetValue("plotGridDensity", DefaultGridDensity)));
        _timeAxisLabelMode.Value = Math.Max(0, Math.Min(1, _settings.GetValue("plotTimeAxisLabelMode", TimeAxisLabelModeLocalTime)));
        _showLegend.Value = _settings.GetValue("plotPanel.showLegend", false);
        SyncTemperatureRanges();
        ApplyTheme();
        SetAxisTextScale(_axisTextScalePercent);
    }

    /// <summary>
    /// Shared command wired by the owner (MainForm) so the graph-local menu can offer the same
    /// confirmed "Clear Graph History" command as the main Graph menu without duplicating its logic.
    /// </summary>
    public Action ResetGraphView { get; set; }

    public Action<string> LaneRemoved { get; set; }

    /// <summary>
    /// Raised when the graph menu asks to un-plot sensors. The owner (MainForm) clears their plot
    /// selection through the same path as the sensor tree; this panel never removes series itself.
    /// </summary>
    public Action<IReadOnlyList<ISensor>> SensorsRemoveRequested { get; set; }

    /// <summary>Asks before removing every sensor of a pane; replaceable so tests never show UI.</summary>
    internal Func<string, bool> ConfirmRemoval { get; set; }

    public IReadOnlyList<PlotLane> GetLanes(SensorType type) => _lanes.GetLanes(type);

    public string GetSuggestedLaneName(SensorType type) =>
        type + " " + _lanes.GetNextNumber(type).ToString(CultureInfo.InvariantCulture);

    public string ResolveLaneKey(SensorType type, string persistedKey) =>
        _lanes.ResolveLane(type, persistedKey).Key;

    public PlotLane CreateLane(SensorType type, string name)
    {
        PlotLane lane = _lanes.CreateLane(type, name);
        CreateAxis(lane);
        ReorderValueAxes();
        ApplyTheme();
        SetAxisTextScale(_axisTextScalePercent);
        PersistLaneSettings();
        RebuildCurrentSensors();
        return lane;
    }

    public bool RenameLane(string key, string name)
    {
        if (!_lanes.TryGetLane(key, out PlotLane lane) || !_lanes.RenameLane(key, name))
            return false;

        _axes[key].Title = lane.Name;
        PersistLaneSettings();
        InvalidatePlotCosmetic();
        return true;
    }

    public bool RemoveLane(string key)
    {
        if (!_lanes.TryGetLane(key, out PlotLane lane) || lane.IsDefault || !_lanes.RemoveLane(key))
            return false;

        LinearAxis axis = _axes[key];
        LineAnnotation annotation = _annotations[key];
        RemovePaneTimeAxis(key);
        _laneTimeWindows.Remove(key);
        _settings.Remove(LaneTimeSettingPrefix + key);
        _model.Axes.Remove(axis);
        _model.Annotations.Remove(annotation);
        _axes.Remove(key);
        _annotations.Remove(key);
        _autoRangeLaneKeys.Remove(key);
        _settings.Remove("plotPanel.Min" + key);
        _settings.Remove("plotPanel.Max" + key);

        foreach (ISensor sensor in _sensorLaneKeys.Where(pair => pair.Value == key).Select(pair => pair.Key).ToList())
            _sensorLaneKeys[sensor] = null;

        PersistLaneSettings();
        LaneRemoved?.Invoke(key);
        ReorderValueAxes();
        RebuildCurrentSensors();
        return true;
    }

    public bool SetLaneWeight(string key, int weight)
    {
        if (!_lanes.SetWeight(key, weight))
            return false;

        PersistLaneSettings();
        UpdateAxesPosition();
        InvalidatePlotCosmetic();
        return true;
    }

    public bool AutoRangeLane(string key)
    {
        if (!SetLaneAutoRange(key))
            return false;

        InvalidatePlotCosmetic();
        return true;
    }

    private bool SetLaneAutoRange(string key)
    {
        if (!_axes.TryGetValue(key ?? string.Empty, out LinearAxis axis))
            return false;

        bool zoomEnabled = axis.IsZoomEnabled;
        _suppressLaneAxisChange = true;
        axis.IsZoomEnabled = true;
        try
        {
            axis.Reset();
        }
        finally
        {
            axis.IsZoomEnabled = zoomEnabled;
            _suppressLaneAxisChange = false;
        }

        _autoRangeLaneKeys.Add(key);
        _settings.Remove("plotPanel.Min" + ValueKey(key));
        _settings.Remove("plotPanel.Max" + ValueKey(key));

        return true;
    }

    /// <summary>
    /// The original Min/MaxTimeSpan pair belongs exclusively to the shared horizontal axis.
    /// </summary>
    private static string ValueKey(string key) => key == nameof(SensorType.TimeSpan) ? "TimeSpanValue" : key;

    public ToolStripMenuItem CreateLanesMenu()
    {
        var menu = new ToolStripMenuItem("Lanes") { Name = "lanes" };
        // A placeholder gives WinForms an arrow before the first lazy population.
        menu.DropDownItems.Add(new ToolStripMenuItem("No visible lanes") { Enabled = false });
        menu.DropDownOpening += (sender, args) => PopulateLanesMenu(menu.DropDownItems);
        return menu;
    }

    internal void PopulateLanesMenu(ToolStripItemCollection items)
    {
        ClearMenuItems(items);
        List<PlotLane> lanes = _lanes.Lanes
            .Where(lane => _axes[lane.Key].IsAxisVisible)
            .ToList();
        if (lanes.Count == 0)
        {
            items.Add(new ToolStripMenuItem("No visible lanes") { Enabled = false });
            return;
        }

        foreach (PlotLane lane in lanes)
        {
            var laneItem = new ToolStripMenuItem(EscapeMenuText(lane.Name));
            laneItem.DropDownItems.AddRange(CreateLaneControls(lane).ToArray());
            items.Add(laneItem);
        }
    }

    /// <summary>
    /// The pane section for <paramref name="point" />: a header, optional hit-line removal,
    /// and the pane's controls. Empty for the ⚙ button
    /// (no point), outside every lane, and in the overlay plot area unless a line is hit.
    /// </summary>
    internal IReadOnlyList<ToolStripItem> CreatePaneMenuItems(ScreenPoint? point)
    {
        var items = new List<ToolStripItem>();
        if (point == null)
            return items;

        string laneKey = GetZoomLaneKeyAt(point.Value);
        PlotLane lane = null;
        if (laneKey != null && _lanes.TryGetLane(laneKey, out lane))
        {
            string unit = _axes[lane.Key].Unit;
            items.Add(new MenuHeader(EscapeMenuText(lane.Name) + (string.IsNullOrEmpty(unit) ? string.Empty : " · " + unit)) { Name = "paneHeader" });
        }

        ISensor hitSensor = GetSensorAt(point.Value);
        if (hitSensor != null)
        {
            var removeLine = new ToolStripMenuItem("Remove \"" + EscapeMenuText(GetSensorTitle(hitSensor)) + "\" from Graph") { Name = "removeLine" };
            removeLine.Click += (sender, args) => RequestSensorRemoval(new[] { hitSensor });
            items.Add(removeLine);
        }

        if (lane != null)
        {
            items.Add(new ToolStripSeparator());
            items.AddRange(CreateLaneControls(lane));
        }

        if (items.Count > 0)
            items.Add(new ToolStripSeparator());

        return items;
    }

    internal void RebuildPaneMenuSection(ScreenPoint? point)
    {
        // Disposed here rather than on Closed, which can run before a chosen item's Click.
        foreach (ToolStripItem item in _paneMenuItems)
        {
            _menu.Items.Remove(item);
            item.Dispose();
        }

        _paneMenuItems.Clear();
        _paneMenuItems.AddRange(CreatePaneMenuItems(point));
        bool hasPane = _paneMenuItems.Any(item => item is MenuHeader);

        // Clear detaches, without disposing the one set of persistent UserOption/UserRadioGroup items.
        _menu.SuspendLayout();
        _graphOptionsMenu.DropDownItems.Clear();
        _menu.Items.Clear();
        _menu.Items.AddRange(_paneMenuItems.ToArray());
        _menu.Items.Add(_zoomScopeMenu);
        if (hasPane)
        {
            _graphOptionsMenu.DropDownItems.AddRange(_graphMenuItems);
            _menu.Items.Add(_graphOptionsMenu);
        }
        else
        {
            _menu.Items.Add(_scopeSeparator);
            _menu.Items.AddRange(_graphMenuItems);
        }
        RefreshGraphMenuState();
        _menu.ResumeLayout();
    }

    private List<ToolStripItem> CreateLaneControls(PlotLane lane)
    {
        var items = new List<ToolStripItem> { CreateValueScaleMenu(lane), CreateTimeScaleMenu(lane) };
        if (_stackedAxes.Value)
            items.Add(CreateHeightMenu(lane));
        items.Add(CreateRemoveFromGraphMenu(lane));
        if (!lane.IsDefault)
        {
            items.Add(CreateRenameLaneItem(lane));
            items.Add(CreateRemoveLaneItem(lane));
        }
        return items;
    }

    private ToolStripMenuItem CreateRenameLaneItem(PlotLane lane)
    {
        var rename = new ToolStripMenuItem("Rename Lane...") { Name = "renameLane" };
        rename.Click += (sender, args) =>
        {
            if (PlotLaneNamePrompt.TryShow(FindForm(), "Rename Graph Lane", lane.Name, out string name))
                RenameLane(lane.Key, name);
        };
        return rename;
    }

    private ToolStripMenuItem CreateRemoveLaneItem(PlotLane lane)
    {
        var remove = new ToolStripMenuItem("Remove Lane...") { Name = "removeLane" };
        remove.Click += (sender, args) =>
        {
            if (MessageBox.Show(
                    FindForm(),
                    "Remove lane '" + lane.Name + "' and return its sensors to " + lane.SensorType + "?",
                    "Remove Graph Lane",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) == DialogResult.Yes)
            {
                RemoveLane(lane.Key);
            }
        };
        return remove;
    }

    private ToolStripMenuItem CreateHeightMenu(PlotLane lane)
    {
        var height = new ToolStripMenuItem("Height") { Name = "paneHeight" };
        ThemedMenuRenderer.SetState(height, lane.Weight + "×");
        for (int weight = 1; weight <= 3; weight++)
        {
            int selectedWeight = weight;
            var weightItem = ThemedMenuRenderer.Choice(weight + "×", lane.Weight == weight);
            weightItem.Click += (sender, args) => SetLaneWeight(lane.Key, selectedWeight);
            height.DropDownItems.Add(weightItem);
        }

        return height;
    }

    private ToolStripMenuItem CreateValueScaleMenu(PlotLane lane)
    {
        LinearAxis axis = _axes[lane.Key];
        var menu = new ToolStripMenuItem("Values") { Name = "paneValues" };
        bool auto = _autoRangeLaneKeys.Contains(lane.Key);
        (string minimumText, string maximumText) = PlotRangePrompt.FormatState(axis.ActualMinimum, axis.ActualMaximum, CultureInfo.CurrentCulture);
        string bounds = minimumText + " – " + maximumText + (string.IsNullOrEmpty(axis.Unit) ? string.Empty : " " + axis.Unit);
        ThemedMenuRenderer.SetState(menu, auto ? "Auto" : bounds);

        var zoomIn = CreateScopedZoomItem(lane, false, true);
        var zoomOut = CreateScopedZoomItem(lane, false, false);
        var autoRange = ThemedMenuRenderer.Choice("Auto Range", auto);
        autoRange.Name = "autoRange";
        autoRange.Click += (sender, args) => AutoRangeLane(lane.Key);
        var setRange = ThemedMenuRenderer.Choice("Fixed Range...", !auto);
        setRange.Name = "setRange";
        if (!auto)
            ThemedMenuRenderer.SetState(setRange, bounds);
        setRange.Click += (sender, args) =>
        {
            if (PlotRangePrompt.TryShow(FindForm(), lane.Name + " Range", axis.Unit, axis.ActualMinimum, axis.ActualMaximum,
                    out double minimum, out double maximum))
            {
                SetLaneValueRange(lane.Key, minimum, maximum);
            }
        };

        menu.DropDownItems.AddRange(new ToolStripItem[] { autoRange, setRange, new ToolStripSeparator(), zoomIn, zoomOut });
        return menu;
    }

    /// <summary>
    /// Follow Shared, a disabled checked Custom entry for an override no preset matches, the presets,
    /// and Zoom In / Zoom Out. Stacked mode only; like the shared Time Axis presets, only the zoom
    /// entries depend on Time Axis > Enable Zoom.
    /// </summary>
    private ToolStripMenuItem CreateTimeScaleMenu(PlotLane lane)
    {
        bool hasOverride = _laneTimeWindows.TryGetValue(lane.Key, out (double AgeMin, double AgeMax) window);
        var menu = new ToolStripMenuItem("Time") { Name = "paneTime", Enabled = _stackedAxes.Value };
        ThemedMenuRenderer.SetState(menu, hasOverride ? TimeWindowText(window.AgeMin, window.AgeMax) : "Shared");

        var follow = ThemedMenuRenderer.Choice("Follow Shared", !hasOverride);
        follow.Name = "followShared";
        ThemedMenuRenderer.SetState(follow, SharedTimeText);
        follow.Click += (sender, args) => ClearLaneTimeWindow(lane.Key);
        menu.DropDownItems.Add(follow);
        if (hasOverride && !TimeWindowPresets.Any(preset => window.AgeMin == 0 && window.AgeMax == preset.Seconds))
        {
            string text = "Custom (" + FormatDuration(window.AgeMax - window.AgeMin) +
                          (window.AgeMin >= 1 ? ", ending " + FormatDuration(window.AgeMin) + " ago" : string.Empty) + ")";
            var custom = ThemedMenuRenderer.Choice(text, true);
            custom.Name = "customTime";
            custom.Enabled = false;
            menu.DropDownItems.Add(custom);
        }

        menu.DropDownItems.Add(new ToolStripSeparator());

        foreach ((string text, double seconds) in TimeWindowPresets)
        {
            var preset = ThemedMenuRenderer.Choice(text, hasOverride && window.AgeMin == 0 && window.AgeMax == seconds);
            preset.Click += (sender, args) => SetLaneTimeWindow(lane.Key, 0, seconds);
            menu.DropDownItems.Add(preset);
        }

        menu.DropDownItems.Add(new ToolStripSeparator());
        var zoomIn = CreateScopedZoomItem(lane, true, true);
        menu.DropDownItems.Add(zoomIn);
        var zoomOut = CreateScopedZoomItem(lane, true, false);
        menu.DropDownItems.Add(zoomOut);
        return menu;
    }

    private string ZoomScopeText => _zoomAllPanes ? "All panes" : "This pane";

    private ToolStripMenuItem CreateScopedZoomItem(PlotLane lane, bool time, bool zoomIn)
    {
        var item = new ToolStripMenuItem(zoomIn ? "Zoom In" : "Zoom Out")
        {
            Name = zoomIn ? "zoomIn" : "zoomOut",
            Enabled = time ? _timeAxis.IsZoomEnabled : _axes[lane.Key].IsZoomEnabled
        };
        ThemedMenuRenderer.SetState(item, ZoomScopeText);
        item.Click += (sender, args) =>
        {
            double factor = zoomIn ? MenuZoomFactor : 1 / MenuZoomFactor;
            if (_zoomAllPanes)
                ZoomTargets(lane.Key, time, factor, time ? 1 : 0.5);
            else if (time)
                ZoomLaneTime(lane.Key, factor);
            else
                ZoomLaneValue(lane.Key, factor);
        };
        return item;
    }

    /// <summary>Compact invariant duration for menu text: "45 s", "4 min 10 s", "1 h 5 min".</summary>
    private static string FormatDuration(double seconds)
    {
        long wholeSeconds = (long)Math.Round(seconds);
        if (wholeSeconds < 60)
            return wholeSeconds.ToString(CultureInfo.InvariantCulture) + " s";

        if (wholeSeconds < 3600)
            return JoinDuration(wholeSeconds / 60, "min", wholeSeconds % 60, "s");

        long wholeMinutes = (long)Math.Round(seconds / 60);
        return JoinDuration(wholeMinutes / 60, "h", wholeMinutes % 60, "min");
    }

    private static string TimeWindowText(double ageMin, double ageMax)
    {
        foreach (var preset in TimeWindowPresets)
            if (ageMin == 0 && ageMax == preset.Seconds)
                return preset.Text;
        double span = ageMax - ageMin;
        return double.IsNaN(span) || double.IsInfinity(span) ? "Auto" : FormatDuration(span);
    }

    private string SharedTimeText => double.IsNaN(_windowAgeMax)
        ? "Auto"
        : TimeWindowText(_windowAgeMin, _windowAgeMax);

    private void RefreshGraphMenuState()
    {
        ThemedMenuRenderer.SetState(_gridDensityMenu, _gridDensityMenu.DropDownItems[_gridDensity.Value].Text);
        ThemedMenuRenderer.SetState(_timeLabelModeMenu, _timeLabelModeMenu.DropDownItems[_timeAxisLabelMode.Value].Text);
        ThemedMenuRenderer.SetState(_sharedTimeMenu, SharedTimeText);
        foreach (ToolStripMenuItem item in _sharedTimeMenu.DropDownItems.OfType<ToolStripMenuItem>())
        {
            if (item.Name == "timeAuto")
                item.Checked = double.IsNaN(_windowAgeMax);
            else if (item.Tag is double seconds)
                item.Checked = _windowAgeMin == 0 && _windowAgeMax == seconds;
            else if (item.Name == "allPanesFollowShared")
                item.Enabled = _laneTimeWindows.Count > 0;
        }
    }

    private static string JoinDuration(long major, string majorUnit, long minor, string minorUnit)
    {
        string text = major.ToString(CultureInfo.InvariantCulture) + " " + majorUnit;
        return minor == 0 ? text : text + " " + minor.ToString(CultureInfo.InvariantCulture) + " " + minorUnit;
    }

    private ToolStripMenuItem CreateRemoveFromGraphMenu(PlotLane lane)
    {
        var menu = new ToolStripMenuItem("Remove from Graph") { Name = "paneRemove" };
        IReadOnlyList<ISensor> sensors = GetLaneSensors(lane.Key);
        if (sensors.Count == 0)
        {
            menu.Enabled = false;
            return menu;
        }

        foreach (ISensor sensor in sensors)
        {
            var item = new ToolStripMenuItem(EscapeMenuText(GetSensorTitle(sensor)));
            item.Click += (sender, args) => RequestSensorRemoval(new[] { sensor });
            menu.DropDownItems.Add(item);
        }

        menu.DropDownItems.Add(new ToolStripSeparator());
        var all = new ToolStripMenuItem("All " + sensors.Count.ToString(CultureInfo.CurrentCulture) + " in This Pane...") { Name = "removeAllInPane" };
        all.Click += (sender, args) =>
        {
            string question = "Remove all " + sensors.Count.ToString(CultureInfo.CurrentCulture) + " sensors in '" + lane.Name +
                              "' from the graph? Re-checking a sensor in the tree plots it again.";
            if (ConfirmRemoval?.Invoke(question) == true)
                RequestSensorRemoval(sensors);
        };
        menu.DropDownItems.Add(all);
        return menu;
    }

    private void RequestSensorRemoval(IReadOnlyList<ISensor> sensors)
    {
        SensorsRemoveRequested?.Invoke(sensors);
    }

    private static string GetSensorTitle(ISensor sensor) => sensor.Hardware.Name + " " + sensor.Name;

    private static string EscapeMenuText(string text) => text.Replace("&", "&&");

    /// <summary>The sensors currently plotted in the lane, in plot order.</summary>
    internal IReadOnlyList<ISensor> GetLaneSensors(string key)
    {
        return _currentSensors
            .Where(sensor =>
            {
                _sensorLaneKeys.TryGetValue(sensor, out string persistedKey);
                return string.Equals(_lanes.ResolveLane(sensor.SensorType, persistedKey).Key, key, StringComparison.Ordinal);
            })
            .ToList();
    }

    /// <summary>
    /// The lane owning <paramref name="point" />: in the stacked plot area the visible band containing
    /// it; over the value-axis labels the lane whose label tier contains it; otherwise none.
    /// </summary>
    internal string GetLaneKeyAt(ScreenPoint point)
    {
        if (!_model.PlotAndAxisArea.Contains(point))
            return null;

        if (_model.PlotArea.Contains(point))
        {
            if (!_stackedAxes.Value)
                return null;

            foreach (PlotLane lane in _lanes.Lanes)
            {
                LinearAxis axis = _axes[lane.Key];
                double top = Math.Min(axis.ScreenMin.Y, axis.ScreenMax.Y);
                double bottom = Math.Max(axis.ScreenMin.Y, axis.ScreenMax.Y);
                if (axis.IsAxisVisible && bottom > top && point.Y >= top && point.Y <= bottom)
                    return lane.Key;
            }

            return null;
        }

        _model.GetAxesFromPoint(point, out _, out Axis valueAxis);
        return valueAxis != null && valueAxis.IsAxisVisible && valueAxis.Key != null && _axes.ContainsKey(valueAxis.Key)
            ? valueAxis.Key
            : null;
    }

    /// <summary>
    /// The plotted sensor whose line passes within 8 px (DPI scaled) of <paramref name="point" />,
    /// searching the hit pane's lines when stacked and every line when overlaid.
    /// </summary>
    internal ISensor GetSensorAt(ScreenPoint point)
    {
        if (!_model.PlotArea.Contains(point))
            return null;

        string laneKey = null;
        if (_stackedAxes.Value && (laneKey = GetLaneKeyAt(point)) == null)
            return null;

        double tolerance = LineHitTolerance * _dpiXScale;
        ISensor nearest = null;
        foreach (LineSeries series in _model.Series.OfType<LineSeries>())
        {
            if (series.Tag is not ISensor sensor || (laneKey != null && series.YAxisKey != laneKey))
                continue;

            TrackerHitResult hit = series.GetNearestPoint(point, true);
            if (hit == null || !_model.PlotArea.Contains(hit.Position))
                continue;

            double distance = hit.Position.DistanceTo(point);
            if (distance <= tolerance)
            {
                tolerance = distance;
                nearest = sensor;
            }
        }

        return nearest;
    }

    private static void ClearMenuItems(ToolStripItemCollection items)
    {
        while (items.Count > 0)
        {
            ToolStripItem item = items[0];
            items.RemoveAt(0);
            item.Dispose();
        }
    }

    private void ReorderValueAxes()
    {
        _model.Axes.Clear();
        _model.Axes.Add(_timeAxis);
        foreach (PlotLane lane in _lanes.Lanes)
            _model.Axes.Add(_axes[lane.Key]);

        // Pane axes always follow the shared and lane axes so the shared axis stays DefaultXAxis.
        foreach (PlotLane lane in _lanes.Lanes)
        {
            if (_paneTimeAxes.TryGetValue(lane.Key, out PlotPaneTimeAxis pane))
                _model.Axes.Add(pane);
        }
    }

    private void RebuildCurrentSensors()
    {
        SetSensors(_currentSensors, _currentColors, _sensorLaneKeys, _currentStrokeThickness);
    }

    public void ApplyTheme()
    {
        _model.Background = Theme.Current.PlotBackgroundColor.ToOxyColor();
        _model.PlotAreaBorderColor = Theme.Current.PlotBorderColor.ToOxyColor();

        if (_optionsButton != null)
        {
            _optionsButton.BackColor = Theme.Current.PlotBackgroundColor;
            _optionsButton.ForeColor = Theme.Current.PlotTextColor;
            _optionsButton.FlatAppearance.BorderColor = Theme.Current.PlotBorderColor;
        }
        if (_legend != null)
            ApplyLegendTheme();

        foreach (Axis axis in _model.Axes)
        {
            axis.AxislineColor = Theme.Current.PlotBorderColor.ToOxyColor();
            axis.MajorGridlineColor = Theme.Current.PlotGridMajorColor.ToOxyColor();
            axis.MinorGridlineColor = Theme.Current.PlotGridMinorColor.ToOxyColor();
            axis.TextColor = Theme.Current.PlotTextColor.ToOxyColor();
            axis.TitleColor = Theme.Current.PlotTextColor.ToOxyColor();
            axis.MinorTicklineColor = Theme.Current.PlotBorderColor.ToOxyColor();
            axis.TicklineColor = Theme.Current.PlotBorderColor.ToOxyColor();
        }
        foreach (LineAnnotation annotation in _model.Annotations.Select(x => x as LineAnnotation).Where(x => x != null))
        {
            annotation.Color = Theme.Current.PlotBorderColor.ToOxyColor();
        }

        ApplyGridDensity();
    }

    public void SetCurrentSettings()
    {
        PersistLaneSettings();
        SyncTemperatureRanges();
        _settings.SetValue("plotPanel.temperatureRangeUnit", (int)_rangeUnit);

        foreach (KeyValuePair<string, LinearAxis> pair in _axes)
        {
            string minKey = "plotPanel.Min" + ValueKey(pair.Key);
            string maxKey = "plotPanel.Max" + ValueKey(pair.Key);
            if (_autoRangeLaneKeys.Contains(pair.Key))
            {
                _settings.Remove(minKey);
                _settings.Remove(maxKey);
            }
            else
            {
                _settings.SetValue(minKey, (float)pair.Value.ActualMinimum);
                _settings.SetValue(maxKey, (float)pair.Value.ActualMaximum);
            }

            // Active and dormant overrides persist; lanes following the shared window (including
            // any whose stored value was malformed) have no key.
            string laneTimeKey = LaneTimeSettingPrefix + pair.Key;
            if (_laneTimeWindows.TryGetValue(pair.Key, out (double AgeMin, double AgeMax) window))
                _settings.SetValue(laneTimeKey, FormatLaneTimeWindow(window.AgeMin, window.AgeMax));
            else
                _settings.Remove(laneTimeKey);
        }

        // Persist the window in age semantics (seconds before "now"), matching what the
        // age-valued axis used to store under the same keys.
        double ageMin = _windowAgeMin;
        double ageMax = _windowAgeMax;
        if (double.IsNaN(ageMax))
        {
            // Every plotted history contributes to Auto, including detached panes. With no
            // plotted samples the empty-axis fallback must not replace the saved window.
            if (!_model.Series.OfType<LineSeries>().Any(series => series.IsVisible && !double.IsNaN(series.MinX)))
                return;

            ageMax = Math.Max(0, _lastNowX - _timeAxis.ActualMinimum);
            ageMin = Math.Max(0, _lastNowX - _timeAxis.ActualMaximum);
        }

        _settings.SetValue("plotPanel.MinTimeSpan", (float)ageMin);
        _settings.SetValue("plotPanel.MaxTimeSpan", (float)ageMax);
    }

    private ContextMenuStrip CreateMenu()
    {
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Renderer = new ThemedMenuRenderer();
        menu.Opening += (sender, e) =>
        {
            bool fromOptionsButton = _menuFromOptionsButton;
            _menuFromOptionsButton = false;
            bool fromKeyboard = _menuFromKeyboard;
            _menuFromKeyboard = false;
            if (_cancelContextMenu)
            {
                e.Cancel = true;
                _cancelContextMenu = false;
                return;
            }

            // A right-click targets the pane under the pointer; the ⚙ button targets no pane.
            ScreenPoint? point = null;
            if (fromKeyboard)
            {
                point = FocusedPanePoint();
            }
            else if (!fromOptionsButton)
            {
                Point client = _plot.PointToClient(MousePosition);
                point = new ScreenPoint(client.X, client.Y);
            }

            RebuildPaneMenuSection(point);
        };

        _zoomScopeMenu = new ToolStripMenuItem("Zoom Scope") { Name = "zoomScope" };
        ThemedMenuRenderer.SetState(_zoomScopeMenu, ZoomScopeText);
        var thisPane = ThemedMenuRenderer.Choice("This pane", true);
        thisPane.Name = "scopeThisPane";
        var allPanes = ThemedMenuRenderer.Choice("All panes");
        allPanes.Name = "scopeAllPanes";
        thisPane.Click += (sender, e) => SetZoomScope(false);
        allPanes.Click += (sender, e) => SetZoomScope(true);
        _zoomScopeMenu.DropDownItems.AddRange(new ToolStripItem[] { thisPane, allPanes });
        menu.Items.Add(_zoomScopeMenu);
        menu.Items.Add(_scopeSeparator);

        ToolStripMenuItem stackedAxesMenuItem = new ToolStripMenuItem("Stacked Axes") { Name = "stackedAxes" };
        _stackedAxes = new UserOption("stackedAxes", true, stackedAxesMenuItem, _settings);
        _stackedAxes.Changed += (sender, e) =>
        {
            UpdateAxesPosition();
            InvalidatePlotCosmetic();
        };
        menu.Items.Add(stackedAxesMenuItem);

        ToolStripMenuItem showAxesLabelsMenuItem = new ToolStripMenuItem("Show Axes Labels") { Name = "showAxesLabels" };
        _showAxesLabels = new UserOption("showAxesLabels", true, showAxesLabelsMenuItem, _settings);
        _showAxesLabels.Changed += (sender, e) =>
        {
            if (_showAxesLabels.Value)
                _model.PlotMargins = new OxyThickness(double.NaN);
            else
                _model.PlotMargins = new OxyThickness(0);

            // Pane axes can exist before this option (stacked-option subscription above).
            foreach (PlotPaneTimeAxis pane in _paneTimeAxes.Values)
                pane.ShowLabels = _showAxesLabels.Value;
            InvalidatePlotCosmetic();
        };
        menu.Items.Add(showAxesLabelsMenuItem);

        var showLegend = new ToolStripMenuItem("Show Legend") { Name = "showLegend" };
        _showLegend = new UserOption("plotPanel.showLegend", false, showLegend, _settings);
        _showLegend.Changed += (sender, args) => RefreshLegend();
        menu.Items.Add(showLegend);

        ToolStripMenuItem gridDensityMenuItem = new ToolStripMenuItem("Grid Density") { Name = "gridDensity" };
        _gridDensityMenu = gridDensityMenuItem;
        ToolStripMenuItem[] gridDensityMenuItems =
        {
            new ToolStripMenuItem("Off"),
            new ToolStripMenuItem("Major"),
            new ToolStripMenuItem("Normal"),
            new ToolStripMenuItem("Fine")
        };

        foreach (ToolStripItem mi in gridDensityMenuItems)
            gridDensityMenuItem.DropDownItems.Add(mi);
        menu.Items.Add(gridDensityMenuItem);

        _gridDensity = new UserRadioGroup("plotGridDensity", DefaultGridDensity, gridDensityMenuItems, _settings);
        _gridDensity.Changed += (sender, e) =>
        {
            ThemedMenuRenderer.SetState(gridDensityMenuItem, gridDensityMenuItems[_gridDensity.Value].Text);
            InvalidatePlotCosmetic();
        };

        ToolStripMenuItem timeAxisMenuItem = new ToolStripMenuItem("Time Axis") { Name = "timeAxis" };
        _sharedTimeMenu = timeAxisMenuItem;
        var timeAxisMenuItems = new List<ToolStripMenuItem>
        { new ToolStripMenuItem("Enable Zoom") { Name = "enableZoom" },
            new ToolStripMenuItem("Auto", null, (s, e) => { TimeAxisZoom(0, double.NaN); }) { Name = "timeAuto" } };
        foreach ((string text, double seconds) in TimeWindowPresets)
            timeAxisMenuItems.Add(new ToolStripMenuItem(text, null, (s, e) => { TimeAxisZoom(0, seconds); }) { Tag = seconds });

        foreach (ToolStripItem mi in timeAxisMenuItems)
        {
            timeAxisMenuItem.DropDownItems.Add(mi);
            if (mi == timeAxisMenuItems[0])
                timeAxisMenuItem.DropDownItems.Add(new ToolStripSeparator());
            else
                ThemedMenuRenderer.MarkChoice((ToolStripMenuItem)mi);
        }
        menu.Items.Add(timeAxisMenuItem);

        ToolStripMenuItem allPanesFollowSharedMenuItem = new ToolStripMenuItem("All Panes Follow Shared", null, (s, e) => ClearAllLaneTimeWindows()) { Name = "allPanesFollowShared" };
        timeAxisMenuItem.DropDownOpening += (s, e) => RefreshGraphMenuState();

        ToolStripMenuItem timeAxisLabelModeMenuItem = new ToolStripMenuItem("Label Mode") { Name = "labelMode" };
        _timeLabelModeMenu = timeAxisLabelModeMenuItem;
        ToolStripMenuItem[] timeAxisLabelModeMenuItems =
        {
            new ToolStripMenuItem("Local Time"),
            new ToolStripMenuItem("Elapsed")
        };

        foreach (ToolStripItem mi in timeAxisLabelModeMenuItems)
            timeAxisLabelModeMenuItem.DropDownItems.Add(mi);
        timeAxisMenuItem.DropDownItems.Add(new ToolStripSeparator());
        timeAxisMenuItem.DropDownItems.Add(allPanesFollowSharedMenuItem);
        timeAxisMenuItem.DropDownItems.Add(timeAxisLabelModeMenuItem);

        _timeAxisLabelMode = new UserRadioGroup("plotTimeAxisLabelMode", TimeAxisLabelModeLocalTime, timeAxisLabelModeMenuItems, _settings);
        _timeAxisLabelMode.Changed += (sender, e) =>
        {
            ThemedMenuRenderer.SetState(timeAxisLabelModeMenuItem, timeAxisLabelModeMenuItems[_timeAxisLabelMode.Value].Text);
            ApplyTimeAxisLabelMode();
            InvalidatePlotCosmetic();
        };

        _timeAxisEnableZoom = new UserOption("timeAxisEnableZoom", true, timeAxisMenuItems[0], _settings);
        _timeAxisEnableZoom.Changed += (sender, e) =>
        {
            _timeAxis.IsZoomEnabled = _timeAxisEnableZoom.Value;
            foreach (PlotPaneTimeAxis pane in _paneTimeAxes.Values)
                pane.IsZoomEnabled = _timeAxisEnableZoom.Value;
        };

        ToolStripMenuItem yAxesMenuItem = new ToolStripMenuItem("Value Axes") { Name = "valueAxes" };
        ToolStripMenuItem[] yAxesMenuItems =
        { new ToolStripMenuItem("Enable Zoom") { Name = "enableZoom" },
            new ToolStripMenuItem("Autoscale All", null, (s, e) => { AutoscaleAllYAxes(); }) { Name = "autoscaleAll" } };

        foreach (ToolStripItem mi in yAxesMenuItems)
            yAxesMenuItem.DropDownItems.Add(mi);
        menu.Items.Add(yAxesMenuItem);

        _yAxesEnableZoom = new UserOption("yAxesEnableZoom", true, yAxesMenuItems[0], _settings);
        _yAxesEnableZoom.Changed += (sender, e) =>
        {
            foreach (LinearAxis axis in _axes.Values)
                axis.IsZoomEnabled = _yAxesEnableZoom.Value;
        };

        menu.Items.Add(CreateLanesMenu());

        menu.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem resetGraphViewMenuItem = new ToolStripMenuItem("Clear Graph History...") { Name = "resetGraphView" };
        resetGraphViewMenuItem.Click += (sender, e) => ResetGraphView?.Invoke();
        menu.Items.Add(resetGraphViewMenuItem);

        _menu = menu;
        _graphMenuItems = menu.Items.Cast<ToolStripItem>().Skip(2).ToArray();
        RefreshGraphMenuState();
        return menu;
    }

    private void CreateOptionsButton()
    {
        // Graph-local entry point to the same option set as the plot right-click menu.
        // Overlay the button so the plot keeps its footprint; size it to the scope label.
        int size = (int)Math.Round(24 * _dpiYScale);
        int margin = (int)Math.Round(6 * _dpiXScale);

        _optionsButton = new Button
        {
            Text = "Zoom: " + ZoomScopeText + "  ⚙",
            AccessibleName = "Graph options",
            FlatStyle = FlatStyle.Flat,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(size, size),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            UseVisualStyleBackColor = false,
            TabStop = true
        };
        _optionsButton.FlatAppearance.BorderSize = 1;
        _optionsButton.Location = new Point(ClientSize.Width - size - margin, margin);
        _optionsButton.Click += (sender, e) =>
        {
            // A preceding right-drag sets the suppression flag that the shared menu's Opening
            // handler honors; a deliberate button click must not be eaten by it.
            _cancelContextMenu = false;
            _menuFromOptionsButton = true;
            _menu?.Show(_optionsButton, new Point(0, _optionsButton.Height));
        };
        _toolTip.SetToolTip(_optionsButton, "Graph options");

        Controls.Add(_optionsButton);
        UpdateZoomScopeLabel();
        _optionsButton.BringToFront();
    }

    // Virtual cells ask the tree for the same formatted readings only for visible rows.
    // Keep the grid outside PlotView so the wheel scrolls it without changing any ranges.
    private void RefreshLegend()
    {
        if (_plot == null)
            return;

        bool show = _showLegend.Value && _currentSensors.Count > 0;
        if (show && _legend == null)
        {
            _legend = new DataGridView
            {
                AccessibleName = "Graph legend",
                Dock = DockStyle.Bottom,
                VirtualMode = true,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                EnableHeadersVisualStyles = false,
                RowHeadersVisible = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
            };
            int swatch = (int)Math.Round(18 * _dpiXScale);
            foreach (string heading in new[] { "Sensor", "Current", "Min", "Max", "Status" })
            {
                var column = new DataGridViewTextBoxColumn
                {
                    HeaderText = heading,
                    SortMode = DataGridViewColumnSortMode.NotSortable,
                    AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                    FillWeight = heading == "Sensor" ? 220 : 100,
                    MinimumWidth = (int)Math.Round((heading == "Sensor" ? 135 : 90) * _dpiXScale)
                };
                if (heading == "Sensor")
                    column.DefaultCellStyle.Padding = new Padding(swatch, 0, 0, 0);
                else if (heading != "Status")
                    column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                _legend.Columns.Add(column);
            }

            _legend.CellValueNeeded += LegendCellValueNeeded;
            _legend.CellPainting += (sender, e) =>
            {
                if (e.ColumnIndex != 0 || e.RowIndex < 0 || e.RowIndex >= _currentSensors.Count)
                    return;

                e.Paint(e.ClipBounds, e.PaintParts);
                using var brush = new SolidBrush(_currentColors[_currentSensors[e.RowIndex]]);
                int size = Math.Min(swatch - 6, e.CellBounds.Height - 4);
                e.Graphics.FillRectangle(brush, e.CellBounds.Left + 3,
                    e.CellBounds.Top + (e.CellBounds.Height - size) / 2, size, size);
                e.Handled = true;
            };
            ApplyLegendTheme();
            Controls.Add(_legend);
            _legend.SendToBack();
        }

        if (_legend == null)
            return;

        int count = show ? _currentSensors.Count : 0;
        if (_legend.RowCount != count)
            _legend.RowCount = count;
        _legend.Visible = show;
        SizeLegend();
    }

    private void SizeLegend()
    {
        if (_legend == null || _legend.RowCount == 0)
            return;

        int rows = Math.Min(4, _legend.RowCount);
        int scroll = _legend.Columns.GetColumnsWidth(DataGridViewElementStates.Visible) > ClientSize.Width - System.Windows.Forms.SystemInformation.VerticalScrollBarWidth
            ? System.Windows.Forms.SystemInformation.HorizontalScrollBarHeight : 0;
        int header = _legend.ColumnHeadersHeight + scroll + 2;
        int row = _legend.RowTemplate.Height;
        _legend.Height = Math.Min(header + rows * row, Math.Max(header + row, ClientSize.Height / 3));
    }

    private void ApplyLegendTheme()
    {
        _legend.BackgroundColor = Theme.Current.PlotBackgroundColor;
        _legend.GridColor = Theme.Current.PlotBorderColor;
        _legend.DefaultCellStyle.BackColor = Theme.Current.PlotBackgroundColor;
        _legend.DefaultCellStyle.ForeColor = Theme.Current.PlotTextColor;
        _legend.DefaultCellStyle.SelectionBackColor = Theme.Current.TreeSelectedBackgroundColor;
        _legend.DefaultCellStyle.SelectionForeColor = Theme.Current.TreeSelectedTextColor;
        _legend.ColumnHeadersDefaultCellStyle.BackColor = Theme.Current.BackgroundColor;
        _legend.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Current.ForegroundColor;
    }

    private void LegendCellValueNeeded(object sender, DataGridViewCellValueEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _currentSensors.Count)
            return;

        ISensor sensor = _currentSensors[e.RowIndex];
        if (e.ColumnIndex == 0)
        {
            e.Value = GetSensorTitle(sensor);
            return;
        }

        float? value = e.ColumnIndex == 2 ? sensor.Min : e.ColumnIndex == 3 ? sensor.Max : sensor.Value;
        if (!value.HasValue || float.IsNaN(value.Value) || float.IsInfinity(value.Value))
        {
            e.Value = e.ColumnIndex == 4 ? "Unavailable" : "—";
            return;
        }

        if (e.ColumnIndex != 4)
        {
            e.Value = LegendSensorNode?.Invoke(sensor)?.ValueToString(value) ?? value.Value.ToString("G5");
            return;
        }

        _sensorLaneKeys.TryGetValue(sensor, out string assigned);
        string key = _lanes.ResolveLane(sensor.SensorType, assigned).Key;
        LinearAxis axis = _axes[key];
        double current = PlotPanelSeriesState.DisplayValue(value.Value, sensor.SensorType, _unitManager.TemperatureUnit);
        if (!_autoRangeLaneKeys.Contains(key) && (current < axis.ActualMinimum || current > axis.ActualMaximum))
            e.Value = current < axis.ActualMinimum ? "Below range" : "Above range";
    }

    private void SetZoomScope(bool allPanes)
    {
        _zoomAllPanes = allPanes;
        ThemedMenuRenderer.SetState(_zoomScopeMenu, ZoomScopeText);
        ((ToolStripMenuItem)_zoomScopeMenu.DropDownItems[0]).Checked = !allPanes;
        ((ToolStripMenuItem)_zoomScopeMenu.DropDownItems[1]).Checked = allPanes;
        UpdateZoomScopeLabel();
    }

    private void UpdateZoomScopeLabel()
    {
        if (_optionsButton == null)
            return;

        _optionsButton.Text = "Zoom: " + ZoomScopeText + "  ⚙";
        _optionsButton.AccessibleName = "Graph options. Zoom scope: " + ZoomScopeText;
        _toolTip.SetToolTip(_optionsButton, "Zoom scope: " + ZoomScopeText + ". Wheel: values; Shift+wheel: time. Graph options.");
        _optionsButton.Size = _optionsButton.PreferredSize;
        _optionsButton.Left = ClientSize.Width - _optionsButton.Width - (int)Math.Round(6 * _dpiXScale);
    }

    internal ScreenPoint? FocusedPanePoint()
    {
        if (!_stackedAxes.Value || _focusedLaneKey == null || !_axes.TryGetValue(_focusedLaneKey, out LinearAxis axis) || !axis.IsAxisVisible)
            return null;

        return new ScreenPoint(_model.PlotArea.Center.X, (axis.ScreenMin.Y + axis.ScreenMax.Y) / 2);
    }

    private void OpenFocusedPaneMenu()
    {
        _cancelContextMenu = false;
        _menuFromKeyboard = true;
        ScreenPoint point = FocusedPanePoint() ?? _model.PlotArea.Center;
        _menu.Show(_plot, new Point((int)point.X, (int)point.Y));
    }

    private sealed class PanePlotView : PlotView
    {
        internal Action OpenKeyboardMenu { get; set; }

        protected override void WndProc(ref Message message)
        {
            // WM_CONTEXTMENU with (-1, -1) is keyboard invocation (Apps / Shift+F10).
            if (message.Msg == 0x007B && message.LParam == new IntPtr(-1))
            {
                OpenKeyboardMenu?.Invoke();
                return;
            }

            base.WndProc(ref message);
        }
    }

    private void ReadSharedTimeWindow()
    {
        _windowAgeMin = _settings.GetValue("plotPanel.MinTimeSpan", 0.0f);
        _windowAgeMax = _settings.GetValue("plotPanel.MaxTimeSpan", 10.0f * 60);
        if (!IsValidLaneTimeWindow(_windowAgeMin, _windowAgeMax))
        {
            _windowAgeMin = 0;
            _windowAgeMax = 10.0 * 60;
        }

        UpdateTimeAxisWindow(_lastNowX);
    }

    private PlotModel CreatePlotModel()
    {
        _timeAxis.Position = AxisPosition.Bottom;
        _timeAxis.MajorGridlineStyle = LineStyle.Solid;
        _timeAxis.MajorGridlineThickness = 1;
        _timeAxis.MajorGridlineColor = OxyColor.FromRgb(192, 192, 192);
        _timeAxis.MinorGridlineStyle = LineStyle.Solid;
        _timeAxis.MinorGridlineThickness = 1;
        _timeAxis.MinorGridlineColor = OxyColor.FromRgb(232, 232, 232);
        _timeAxis.StartPosition = 0;
        _timeAxis.EndPosition = 1;
        _timeAxis.MinimumPadding = 0;
        _timeAxis.MaximumPadding = 0;
        _timeAxis.MinimumRange = 1;
        _timeAxis.StringFormat = "h:mm";
        _timeAxis.ExcludedBands = () => _paneTimeAxes.Values.Select(pane => pane.BandAxis);
        _timeAxis.TrackerValue = x =>
        {
            if (_timeAxisLabelMode?.Value == TimeAxisLabelModeElapsed)
                return TimeSpan.FromSeconds(Math.Max(0, _lastNowX - x));

            try
            {
                return _timeOrigin.AddSeconds(x).ToLocalTime();
            }
            catch (ArgumentOutOfRangeException)
            {
                return TimeSpan.FromSeconds(x);
            }
        };

        // The persisted window is stored in age semantics (seconds before "now"), exactly as the
        // previous age-valued axis persisted it, so existing configs keep their meaning.
        ReadSharedTimeWindow();

#pragma warning disable CS0618 //obsolete warning

        _timeAxis.AxisChanged += (sender, args) =>
        {
            // Track user pan/zoom as an age window so the per-tick update keeps the same
            // distance from "now". Programmatic updates set _updatingTimeAxis to avoid feedback.
            if (_updatingTimeAxis)
                return;

            double minimum = _timeAxis.ActualMinimum;
            double maximum = _timeAxis.ActualMaximum;
            if (double.IsNaN(minimum) || double.IsNaN(maximum))
                return;

            _windowAgeMin = Math.Max(0, _lastNowX - maximum);
            _windowAgeMax = Math.Max(_windowAgeMin + 1e-3, _lastNowX - minimum);
        };

#pragma warning restore CS0618 //obsolete warning

        foreach (PlotLane lane in _lanes.Lanes)
            CreateAxis(lane);
        SyncTemperatureRanges();

        var model = new ScaledPlotModel(_dpiXScale, _dpiYScale);
        model.Axes.Add(_timeAxis);
        foreach (PlotLane lane in _lanes.Lanes)
            model.Axes.Add(_axes[lane.Key]);
        model.IsLegendVisible = false;

        return model;
    }

    private void CreateAxis(PlotLane lane)
    {
        var axis = new LinearAxis
        {
            Position = AxisPosition.Left,
            MajorGridlineStyle = LineStyle.Solid,
            MajorGridlineThickness = 1,
            MajorGridlineColor = _timeAxis.MajorGridlineColor,
            MinorGridlineStyle = LineStyle.Solid,
            MinorGridlineThickness = 1,
            MinorGridlineColor = _timeAxis.MinorGridlineColor,
            AxislineStyle = LineStyle.Solid,
            Title = lane.Name,
            Key = lane.Key,
            IsZoomEnabled = true
        };

        if (AxisUnits.TryGetValue(lane.SensorType, out string unit))
            axis.Unit = unit;

        var annotation = new LineAnnotation
        {
            Type = LineAnnotationType.Horizontal,
            ClipByXAxis = false,
            ClipByYAxis = false,
            LineStyle = LineStyle.Solid,
            Color = Theme.Current.PlotBorderColor.ToOxyColor(),
            YAxisKey = lane.Key,
            StrokeThickness = 2
        };

#pragma warning disable CS0618 // obsolete warning

        axis.AxisChanged += (sender, args) =>
        {
            annotation.Y = axis.ActualMinimum;
            if (!_suppressLaneAxisChange &&
                (args.ChangeType == AxisChangeTypes.Zoom || args.ChangeType == AxisChangeTypes.Pan))
            {
                _autoRangeLaneKeys.Remove(lane.Key);
            }
        };
        axis.TransformChanged += (sender, args) => annotation.Y = axis.ActualMinimum;

#pragma warning restore CS0618 // obsolete warning

        string minKey = "plotPanel.Min" + ValueKey(lane.Key);
        string maxKey = "plotPanel.Max" + ValueKey(lane.Key);
        float minimum = _settings.GetValue(minKey, float.NaN);
        float maximum = _settings.GetValue(maxKey, float.NaN);
        bool fixedRange = _settings.Contains(minKey) &&
                          _settings.Contains(maxKey) &&
                          !float.IsNaN(minimum) &&
                          !float.IsInfinity(minimum) &&
                          !float.IsNaN(maximum) &&
                          !float.IsInfinity(maximum) &&
                          maximum > minimum;
        if (fixedRange)
        {
            _suppressLaneAxisChange = true;
            try
            {
                axis.Zoom(minimum, maximum);
            }
            finally
            {
                _suppressLaneAxisChange = false;
            }
        }
        else
        {
            _autoRangeLaneKeys.Add(lane.Key);
        }

        // Only parsed here; the pane axis exists while the override is active (see SyncPaneTimeAxes).
        if (TryParseLaneTimeWindow(_settings.GetValue(LaneTimeSettingPrefix + lane.Key, (string)null), out double ageMin, out double ageMax))
            _laneTimeWindows[lane.Key] = (ageMin, ageMax);

        axis.IsZoomEnabled = _yAxesEnableZoom?.Value ?? true;
        _axes.Add(lane.Key, axis);
        _annotations.Add(lane.Key, annotation);
    }

    private void PersistLaneSettings()
    {
        string serialized = _lanes.Serialize();
        if (serialized.Length == 0)
            _settings.Remove("plotPanel.lanes");
        else
            _settings.SetValue("plotPanel.lanes", serialized);

        foreach (SensorType type in Enum.GetValues(typeof(SensorType)))
        {
            PlotLane lane = _lanes.GetDefaultLane(type);
            string weightKey = "plotPanel.laneWeight." + lane.Key;
            if (lane.Weight == 1)
                _settings.Remove(weightKey);
            else
                _settings.SetValue(weightKey, lane.Weight);

            string nextKey = "plotPanel.laneNext." + lane.Key;
            int nextNumber = _lanes.GetNextNumber(type);
            if (nextNumber == 2)
                _settings.Remove(nextKey);
            else
                _settings.SetValue(nextKey, nextNumber);
        }
    }

    private void ApplyTimeAxisLabelMode()
    {
        ApplyTimeAxisLabelMode(_timeAxis);
        foreach (PlotPaneTimeAxis pane in _paneTimeAxes.Values)
            ApplyTimeAxisLabelMode(pane);
    }

    private void ApplyTimeAxisLabelMode(Axis axis)
    {
        if (_timeAxisLabelMode?.Value == TimeAxisLabelModeElapsed)
        {
            axis.LabelFormatter = FormatElapsedTimeAxisLabel;
            return;
        }

        // Local-time precision follows the range and tick step of the axis being labelled.
        axis.LabelFormatter = elapsedSeconds => FormatLocalTimeAxisLabel(axis, elapsedSeconds);
    }

    private string FormatElapsedTimeAxisLabel(double elapsedSeconds)
    {
        if (double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds))
            return string.Empty;

        // Elapsed mode keeps the historical display semantics: the label is the sample's age
        // relative to "now" (h:mm), even though the axis value is now seconds since session start.
        TimeSpan age = TimeSpan.FromSeconds(Math.Max(0, _lastNowX - elapsedSeconds));
        return string.Format(CultureInfo.CurrentCulture, "{0}:{1:00}", (int)age.TotalHours, age.Minutes);
    }

    private string FormatLocalTimeAxisLabel(Axis axis, double elapsedSeconds)
    {
        if (double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds))
            return string.Empty;

        DateTime labelTime;
        try
        {
            labelTime = _timeOrigin.AddSeconds(elapsedSeconds).ToLocalTime();
        }
        catch (ArgumentOutOfRangeException)
        {
            return string.Empty;
        }

        double range = GetVisibleTimeAxisRange(axis);

        // Use second resolution when gridlines are spaced under a minute apart; otherwise adjacent
        // labels repeat the same HH:mm (the Fine grid default targets ~20 divisions, which is
        // sub-minute at common zooms). ActualMajorStep is the rendered tick spacing in seconds.
        double majorStep = axis.ActualMajorStep;
        bool subMinuteSteps = !double.IsNaN(majorStep) && majorStep > 0 && majorStep < 60;

        if (range <= 2 * 60 || subMinuteSteps)
            return labelTime.ToString("HH:mm:ss", CultureInfo.CurrentCulture);

        if (VisibleTimeAxisCrossesLocalDate(axis))
            return labelTime.ToString("M/d HH:mm", CultureInfo.CurrentCulture);

        return labelTime.ToString("HH:mm", CultureInfo.CurrentCulture);
    }

    private static double GetVisibleTimeAxisRange(Axis axis)
    {
        double minimum = !double.IsNaN(axis.ActualMinimum) ? axis.ActualMinimum : axis.Minimum;
        double maximum = !double.IsNaN(axis.ActualMaximum) ? axis.ActualMaximum : axis.Maximum;
        double range = Math.Abs(maximum - minimum);
        return double.IsNaN(range) || double.IsInfinity(range) ? 0 : range;
    }

    private bool VisibleTimeAxisCrossesLocalDate(Axis axis)
    {
        double minimum = !double.IsNaN(axis.ActualMinimum) ? axis.ActualMinimum : axis.Minimum;
        double maximum = !double.IsNaN(axis.ActualMaximum) ? axis.ActualMaximum : axis.Maximum;
        if (double.IsNaN(minimum) || double.IsNaN(maximum) || double.IsInfinity(minimum) || double.IsInfinity(maximum))
            return false;

        try
        {
            DateTime first = _timeOrigin.AddSeconds(minimum).ToLocalTime();
            DateTime second = _timeOrigin.AddSeconds(maximum).ToLocalTime();
            return first.Date != second.Date;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private void SetDpi()
    {
        // https://msdn.microsoft.com/en-us/library/windows/desktop/dn469266(v=vs.85).aspx
        const int defaultDpi = 96;
        Graphics g = CreateGraphics();

        try
        {
            _dpiX = g.DpiX;
            _dpiY = g.DpiY;
        }
        finally
        {
            g.Dispose();
        }

        if (_dpiX > 0)
            _dpiXScale = _dpiX / defaultDpi;
        if (_dpiY > 0)
            _dpiYScale = _dpiY / defaultDpi;
    }

    public void SetSensors(
        List<ISensor> sensors,
        IDictionary<ISensor, Color> colors,
        IDictionary<ISensor, string> laneKeys,
        double strokeThickness)
    {
        _currentSensors = sensors?.ToList() ?? new List<ISensor>();
        _currentColors = colors != null
            ? new Dictionary<ISensor, Color>(colors)
            : new Dictionary<ISensor, Color>();
        _currentStrokeThickness = strokeThickness;
        // RebuildCurrentSensors passes our own dictionary after a lane change.
        if (!ReferenceEquals(laneKeys, _sensorLaneKeys))
        {
            _sensorLaneKeys.Clear();
            if (laneKeys != null)
            {
                foreach (KeyValuePair<ISensor, string> pair in laneKeys)
                    _sensorLaneKeys[pair.Key] = pair.Value;
            }
        }

        _model.Series.Clear();
        var visibleLaneKeys = new HashSet<string>(StringComparer.Ordinal);

        _historyStore.RetainSensors(_currentSensors);

        foreach (ISensor sensor in _currentSensors)
        {
            PlotPanelSeriesState state = _historyStore.GetOrCreateState(sensor);
            _sensorLaneKeys.TryGetValue(sensor, out string persistedLaneKey);
            PlotLane lane = _lanes.ResolveLane(sensor.SensorType, persistedLaneKey);

            var series = new PlotLineSeries(_timeAxis)
            {
                // A List<DataPoint> ItemsSource takes OxyPlot's zero-copy fast path; the list is
                // owned by PlotPanelSeriesState and refreshed in SyncSeriesPoints only when the sensor's
                // history snapshot actually changed.
                ItemsSource = state.Points,
                Decimator = DecimateIfDense,
                Color = _currentColors[sensor].ToOxyColor(),
                StrokeThickness = strokeThickness,
                YAxisKey = lane.Key,
                Title = GetSensorTitle(sensor),
                Tag = sensor
            };

            _model.Series.Add(series);

            visibleLaneKeys.Add(lane.Key);
        }

        foreach (KeyValuePair<string, LinearAxis> pair in _axes)
            pair.Value.IsAxisVisible = visibleLaneKeys.Contains(pair.Key);

        RefreshLegend();
        UpdateAxesPosition();
        InvalidatePlot();
    }

    private void SyncSeriesPoints()
    {
        SyncTemperatureRanges();
        bool temperatureUnitChanged = _unitManager.TemperatureUnit != _lastTemperatureUnit;
        if (temperatureUnitChanged)
            _lastTemperatureUnit = _unitManager.TemperatureUnit;

        _historyStore.Synchronize(_unitManager.TemperatureUnit, temperatureUnitChanged);
    }

    private void DecimateIfDense(List<ScreenPoint> input, List<ScreenPoint> output)
    {
        // Decimator.Decimate snaps every vertex to the integer pixel grid, so only engage it when
        // the rendered segment is dense enough that sub-pixel placement is invisible anyway
        // (spec threshold: max(2 * plot pixel width, 2000) points).
        int width = _plot?.Width ?? 0;
        if (input.Count > Math.Max(2 * width, 2000))
            Decimator.Decimate(input, output);
        else
            output.AddRange(input);
    }

    public void UpdateStrokeThickness(double strokeThickness)
    {
        foreach (LineSeries series in _model.Series)
        {
            series.StrokeThickness = strokeThickness;
        }
        InvalidatePlotCosmetic();
    }

    /// <summary>
    /// Wheel changes values; Shift+wheel changes time. All other combinations are consumed.
    /// A normalized anchor and a snapshot of targets keep each pane independent, even between paints.
    /// </summary>
    private void ZoomAtPointer(OxyMouseWheelEventArgs args, OxyModifierKeys modifiers)
    {
        args.Handled = true;
        ScreenPoint point = args.Position;
        if (args.Delta == 0 || !_model.PlotAndAxisArea.Contains(point) ||
            (modifiers != OxyModifierKeys.None && modifiers != OxyModifierKeys.Shift))
            return;

        string laneKey = GetZoomLaneKeyAt(point);
        _focusedLaneKey = laneKey;
        bool time = modifiers == OxyModifierKeys.Shift;
        double fraction = 0.5;
        if (time && _model.PlotArea.Width > 0)
            fraction = (point.X - _model.PlotArea.Left) / _model.PlotArea.Width;
        else if (laneKey != null)
        {
            Axis axis = _axes[laneKey];
            double height = axis.ScreenMax.Y - axis.ScreenMin.Y;
            if (height != 0)
                fraction = (axis.ScreenMax.Y - point.Y) / height;
        }

        ZoomTargets(laneKey, time, Math.Pow(1.2, args.Delta / 120.0), Math.Max(0, Math.Min(1, fraction)));
    }

    private string GetZoomLaneKeyAt(ScreenPoint point)
    {
        string key = GetLaneKeyAt(point);
        if (key != null || !_stackedAxes.Value || !_model.PlotAndAxisArea.Contains(point) || _model.PlotArea.Contains(point))
            return key;

        _model.GetAxesFromPoint(point, out Axis timeAxis, out _);
        if (timeAxis != _timeAxis)
            return null;

        // A shared label is ambiguous while more than one pane follows it.
        List<string> followers = _axes.Where(pair => pair.Value.IsAxisVisible && !_paneTimeAxes.ContainsKey(pair.Key))
            .Select(pair => pair.Key).Take(2).ToList();
        return followers.Count == 1 ? followers[0] : null;
    }

    /// <summary>
    /// Applies one dimension to the selected scope. Every range is captured before mutation;
    /// shared time is deduplicated, and hidden overrides are never targets.
    /// </summary>
    private void ZoomTargets(string laneKey, bool time, double factor, double fraction)
    {
        if (!(factor > 0) || double.IsInfinity(factor) || double.IsNaN(fraction) ||
            (!_zoomAllPanes && (laneKey == null || !_axes.TryGetValue(laneKey, out LinearAxis lane) || !lane.IsAxisVisible)) ||
            (time && (!_timeAxis.IsZoomEnabled || (!_zoomAllPanes && !_stackedAxes.Value))))
            return;

        var targets = new List<(string Key, Axis Axis, double Min, double Max)>();
        var seen = new HashSet<Axis>();
        foreach (KeyValuePair<string, LinearAxis> pair in _axes)
        {
            if (!pair.Value.IsAxisVisible || (!_zoomAllPanes && pair.Key != laneKey))
                continue;

            Axis axis = time
                ? (_paneTimeAxes.TryGetValue(pair.Key, out PlotPaneTimeAxis pane) ? pane : _timeAxis)
                : pair.Value;
            if (!axis.IsZoomEnabled || !seen.Add(axis) || !(axis.ActualMaximum > axis.ActualMinimum))
                continue;

            if (!time)
                targets.Add((pair.Key, axis, axis.ActualMinimum, axis.ActualMaximum));
            else if (axis == _timeAxis && !double.IsNaN(_windowAgeMax))
                targets.Add((pair.Key, axis, _windowAgeMin, _windowAgeMax));
            else if (axis != _timeAxis && _laneTimeWindows.TryGetValue(pair.Key, out var window))
                targets.Add((pair.Key, axis, window.AgeMin, window.AgeMax));
            else
                targets.Add((pair.Key, axis, Math.Max(0, _lastNowX - axis.ActualMaximum), _lastNowX - axis.ActualMinimum));
        }

        foreach ((string key, Axis axis, double min, double max) in targets)
        {
            // Age runs opposite to screen X. Computing in age space preserves an exact live edge.
            double anchor = time ? max - fraction * (max - min) : min + fraction * (max - min);
            if (double.IsNaN(anchor) || double.IsInfinity(anchor))
                continue;

            if (!time)
            {
                axis.ZoomAt(factor, anchor);
                continue;
            }

            (double ageMin, double ageMax) = ClampLaneTimeWindow(
                anchor + (min - anchor) / factor,
                anchor + (max - anchor) / factor);
            if (_zoomAllPanes && axis == _timeAxis)
                TimeAxisZoom(ageMin, ageMax);
            else
                SetLaneTimeWindow(key, ageMin, ageMax);
        }

        InvalidatePlotCosmetic();
    }

    /// <summary>
    /// Keeps an age window within 0 to 24 h and at least the shared axis's minimum range, growing
    /// the oldest edge first.
    /// </summary>
    private (double AgeMin, double AgeMax) ClampLaneTimeWindow(double ageMin, double ageMax)
    {
        double minimumRange = _timeAxis.MinimumRange;
        ageMin = Math.Max(0, ageMin);
        ageMax = Math.Min(MaxTimeWindowSeconds, Math.Max(ageMax, ageMin + minimumRange));
        return (Math.Max(0, Math.Min(ageMin, ageMax - minimumRange)), ageMax);
    }

    /// <summary>
    /// The time axis of the pane under <paramref name="point" />: its own axis inside an overriding
    /// band of the plot area, otherwise the shared axis. Resolved by geometry because OxyPlot's
    /// GetAxesFromPoint always returns the first horizontal axis.
    /// </summary>
    private Axis ResolveTimeAxisAt(ScreenPoint point)
    {
        if (_paneTimeAxes.Count > 0 && _model.PlotArea.Contains(point))
        {
            string laneKey = GetLaneKeyAt(point);
            if (laneKey != null && _paneTimeAxes.TryGetValue(laneKey, out PlotPaneTimeAxis pane))
                return pane;
        }

        return _timeAxis;
    }

    internal bool TryGetLaneTimeWindow(string key, out double ageMin, out double ageMax)
    {
        if (key != null && _laneTimeWindows.TryGetValue(key, out (double AgeMin, double AgeMax) window))
        {
            ageMin = window.AgeMin;
            ageMax = window.AgeMax;
            return true;
        }

        ageMin = double.NaN;
        ageMax = double.NaN;
        return false;
    }

    /// <summary>
    /// Gives the lane its own time window ending <paramref name="ageMin" /> seconds before "now".
    /// Applied while stacked and the lane is visible; persisted immediately either way.
    /// </summary>
    internal bool SetLaneTimeWindow(string key, double ageMin, double ageMax)
    {
        if (key == null || !_axes.ContainsKey(key) || !IsValidLaneTimeWindow(ageMin, ageMax))
            return false;

        _laneTimeWindows[key] = (ageMin, ageMax);
        _settings.SetValue(LaneTimeSettingPrefix + key, FormatLaneTimeWindow(ageMin, ageMax));
        if (_paneTimeAxes.TryGetValue(key, out PlotPaneTimeAxis pane))
            pane.WindowLabel = "Detached · " + TimeWindowText(ageMin, ageMax);
        SyncPaneTimeAxes();
        UpdateTimeAxisWindow(_lastNowX);
        InvalidatePlotCosmetic();
        return true;
    }

    /// <summary>Returns the lane to the shared time window and removes its setting.</summary>
    internal bool ClearLaneTimeWindow(string key)
    {
        if (key == null || !_laneTimeWindows.Remove(key))
            return false;

        _settings.Remove(LaneTimeSettingPrefix + key);
        SyncPaneTimeAxes();
        InvalidatePlotCosmetic();
        return true;
    }

    internal void ClearAllLaneTimeWindows()
    {
        foreach (string key in _laneTimeWindows.Keys)
            _settings.Remove(LaneTimeSettingPrefix + key);

        _laneTimeWindows.Clear();
        SyncPaneTimeAxes();
        InvalidatePlotCosmetic();
    }

    /// <summary>
    /// Scales the lane's own time window with its newest edge fixed, so a live window stays live. A
    /// following lane is seeded from the shared window and so detaches; the shared window is never
    /// zoomed. Auto still includes every plotted history. Requires stacked mode and Time Axis > Enable Zoom.
    /// </summary>
    internal bool ZoomLaneTime(string key, double factor)
    {
        if (key == null || !_axes.ContainsKey(key) || !_stackedAxes.Value || !_timeAxis.IsZoomEnabled ||
            !(factor > 0) || double.IsInfinity(factor))
        {
            return false;
        }

        if (!_laneTimeWindows.TryGetValue(key, out (double AgeMin, double AgeMax) window))
            window = (Math.Max(0, _lastNowX - _timeAxis.ActualMaximum), _lastNowX - _timeAxis.ActualMinimum);

        (double ageMin, double ageMax) = ClampLaneTimeWindow(window.AgeMin, window.AgeMin + (window.AgeMax - window.AgeMin) / factor);
        return SetLaneTimeWindow(key, ageMin, ageMax);
    }

    /// <summary>Scales the lane's value range about its centre; respects Value Axes > Enable Zoom.</summary>
    internal bool ZoomLaneValue(string key, double factor)
    {
        if (key == null || !_axes.TryGetValue(key, out LinearAxis axis) || !axis.IsZoomEnabled ||
            !TryScaleRange(axis.ActualMinimum, axis.ActualMaximum, factor, out double minimum, out double maximum))
        {
            return false;
        }

        // Not suppressed: like a wheel zoom, this leaves Auto Range.
        axis.Zoom(minimum, maximum);
        InvalidatePlotCosmetic();
        return true;
    }

    /// <summary>
    /// Fixes the lane's value range. An explicit range applies even when wheel zoom is disabled and
    /// leaves Auto Range; SetCurrentSettings persists it through plotPanel.Min/Max.
    /// </summary>
    internal bool SetLaneValueRange(string key, double minimum, double maximum)
    {
        if (key == null || !_axes.TryGetValue(key, out LinearAxis axis) || !PlotRangePrompt.CanStoreRange(minimum, maximum))
            return false;

        ZoomValueAxis(axis, minimum, maximum);
        _autoRangeLaneKeys.Remove(key);
        InvalidatePlotCosmetic();
        return true;
    }

    private void SyncTemperatureRanges()
    {
        TemperatureUnit target = _unitManager.TemperatureUnit;
        if (_rangeUnit == target)
            return;

        // The graph can be hidden through a unit change and a save. Convert every fixed
        // lane independently of history refresh, including lanes without a plotted sensor.
        foreach (PlotLane lane in _lanes.Lanes)
        {
            if ((lane.SensorType != SensorType.Temperature && lane.SensorType != SensorType.TemperatureRate) ||
                _autoRangeLaneKeys.Contains(lane.Key))
                continue;

            LinearAxis axis = _axes[lane.Key];
            double offset = lane.SensorType == SensorType.Temperature ? 32 : 0;
            double ConvertBound(double value) => target == TemperatureUnit.Fahrenheit
                ? value * 1.8 + offset
                : (value - offset) / 1.8;
            double lower = ConvertBound(axis.ActualMinimum);
            double upper = ConvertBound(axis.ActualMaximum);
            if (PlotRangePrompt.CanStoreRange(lower, upper))
                ZoomValueAxis(axis, lower, upper);
            else
                SetLaneAutoRange(lane.Key);
        }

        _rangeUnit = target;
    }

    private static void ZoomValueAxis(LinearAxis axis, double minimum, double maximum)
    {
        bool zoomEnabled = axis.IsZoomEnabled;
        axis.IsZoomEnabled = true;
        try
        {
            axis.Zoom(minimum, maximum);
        }
        finally
        {
            axis.IsZoomEnabled = zoomEnabled;
        }
    }

    private static bool TryScaleRange(double minimum, double maximum, double factor, out double scaledMinimum, out double scaledMaximum)
    {
        scaledMinimum = double.NaN;
        scaledMaximum = double.NaN;
        if (double.IsNaN(minimum) || double.IsInfinity(minimum) || double.IsNaN(maximum) || double.IsInfinity(maximum) ||
            !(maximum > minimum) || !(factor > 0) || double.IsInfinity(factor))
        {
            return false;
        }

        double center = (minimum + maximum) / 2;
        double halfRange = (maximum - minimum) / 2 / factor;
        scaledMinimum = center - halfRange;
        scaledMaximum = center + halfRange;
        return true;
    }

    /// <summary>Finite, increasing, and no older than the 24 h the time axes can show.</summary>
    private static bool IsValidLaneTimeWindow(double ageMin, double ageMax)
    {
        return !double.IsNaN(ageMin) && !double.IsInfinity(ageMin) &&
               !double.IsNaN(ageMax) && !double.IsInfinity(ageMax) &&
               ageMin >= 0 && ageMax > ageMin && ageMax <= MaxTimeWindowSeconds;
    }

    private static string FormatLaneTimeWindow(double ageMin, double ageMax)
    {
        return ageMin.ToString("R", CultureInfo.InvariantCulture) + ":" + ageMax.ToString("R", CultureInfo.InvariantCulture);
    }

    private static bool TryParseLaneTimeWindow(string text, out double ageMin, out double ageMax)
    {
        ageMin = double.NaN;
        ageMax = double.NaN;
        string[] parts = text?.Split(':');
        return parts != null && parts.Length == 2 &&
               double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out ageMin) &&
               double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out ageMax) &&
               IsValidLaneTimeWindow(ageMin, ageMax);
    }

    private bool IsLaneTimeWindowActive(string key)
    {
        return _stackedAxes?.Value == true &&
               _laneTimeWindows.ContainsKey(key) &&
               _axes.TryGetValue(key, out LinearAxis axis) &&
               axis.IsAxisVisible;
    }

    /// <summary>
    /// Brings the pane axes in line with the overrides: one axis and label annotation per active
    /// override, appended after the shared and lane axes, with only that lane's series bound to it.
    /// With no active override the model holds no pane element and every series uses the shared axis.
    /// </summary>
    private void SyncPaneTimeAxes()
    {
        foreach (string key in _paneTimeAxes.Keys.ToList())
        {
            if (!IsLaneTimeWindowActive(key))
                RemovePaneTimeAxis(key);
        }

        foreach (PlotLane lane in _lanes.Lanes)
        {
            if (!IsLaneTimeWindowActive(lane.Key))
                continue;

            bool created = !_paneTimeAxes.TryGetValue(lane.Key, out PlotPaneTimeAxis pane);
            if (created)
            {
                pane = CreatePaneTimeAxis(lane.Key);
                _paneTimeAxes.Add(lane.Key, pane);
            }

            if (!_model.Axes.Contains(pane))
                _model.Axes.Add(pane);
            if (!_model.Annotations.Contains(pane.Labels))
                _model.Annotations.Add(pane.Labels);

            // In the model first, so applying the window lays the new axis out over the plot area.
            if (created)
                ApplyLaneTimeWindow(pane, _laneTimeWindows[lane.Key], _lastNowX);
        }

        _timeAxis.AllPanesDetached = _paneTimeAxes.Count > 0 && _paneTimeAxes.Count == _axes.Values.Count(axis => axis.IsAxisVisible);
        foreach (LineSeries series in _model.Series.OfType<LineSeries>())
        {
            series.XAxisKey = series.YAxisKey != null && _paneTimeAxes.TryGetValue(series.YAxisKey, out PlotPaneTimeAxis pane)
                ? pane.Key
                : null;
        }
    }

    private void RemovePaneTimeAxis(string key)
    {
        if (!_paneTimeAxes.TryGetValue(key, out PlotPaneTimeAxis pane))
            return;

        _model.Axes.Remove(pane);
        _model.Annotations.Remove(pane.Labels);
        _paneTimeAxes.Remove(key);
    }

    /// <summary>A pane axis with the shared axis's current presentation, label mode, and zoom option.</summary>
    private PlotPaneTimeAxis CreatePaneTimeAxis(string laneKey)
    {
        var window = _laneTimeWindows[laneKey];
        var pane = new PlotPaneTimeAxis(_axes[laneKey])
        {
            WindowLabel = "Detached · " + TimeWindowText(window.AgeMin, window.AgeMax),
            MinimumRange = _timeAxis.MinimumRange,
            StringFormat = _timeAxis.StringFormat,
            TrackerValue = _timeAxis.TrackerValue,
            IsZoomEnabled = _timeAxis.IsZoomEnabled,
            IsPanEnabled = _timeAxis.IsPanEnabled,
            AxislineColor = _timeAxis.AxislineColor,
            MajorGridlineColor = _timeAxis.MajorGridlineColor,
            MinorGridlineColor = _timeAxis.MinorGridlineColor,
            TextColor = _timeAxis.TextColor,
            TitleColor = _timeAxis.TitleColor,
            TicklineColor = _timeAxis.TicklineColor,
            MinorTicklineColor = _timeAxis.MinorTicklineColor,
            FontSize = _timeAxis.FontSize,
            TitleFontSize = _timeAxis.TitleFontSize,
            IntervalLength = _timeAxis.IntervalLength,
            // Null while the menu is being built; its Changed handler then updates this axis.
            ShowLabels = _showAxesLabels?.Value ?? true
        };
        ApplyTimeAxisLabelMode(pane);
        ApplyAxisGrid(pane, _gridDensity?.Value ?? DefaultGridDensity, true, _axisTextScalePercent);

#pragma warning disable CS0618 // obsolete warning

        pane.AxisChanged += (sender, args) =>
        {
            // Mirror of the shared handler: user pan/zoom becomes this lane's age window.
            if (_updatingTimeAxis || !_laneTimeWindows.ContainsKey(laneKey))
                return;

            double minimum = pane.ActualMinimum;
            double maximum = pane.ActualMaximum;
            if (double.IsNaN(minimum) || double.IsNaN(maximum))
                return;

            double ageMin = Math.Max(0, _lastNowX - maximum);
            _laneTimeWindows[laneKey] = (ageMin, Math.Max(ageMin + 1e-3, _lastNowX - minimum));
            pane.WindowLabel = "Detached · " + FormatDuration(maximum - minimum);
        };

#pragma warning restore CS0618 // obsolete warning

        return pane;
    }

    private void ApplyGridDensity()
    {
        int density = _gridDensity?.Value ?? DefaultGridDensity;
        int textScalePercent = _axisTextScalePercent;

        ApplyAxisGrid(_timeAxis, density, true, textScalePercent);
        foreach (PlotPaneTimeAxis pane in _paneTimeAxes.Values)
            ApplyAxisGrid(pane, density, true, textScalePercent);

        bool showValueGrid = _stackedAxes?.Value == true;
        foreach (LinearAxis axis in _axes.Values)
            ApplyAxisGrid(axis, density, showValueGrid, textScalePercent);
    }

    private static void ApplyAxisGrid(Axis axis, int density, bool enabled, int textScalePercent)
    {
        // ApplyGridDensity runs on every plot refresh. Assign only when a value actually
        // changes: re-assigning identical MajorStep/MinorStep each frame forces OxyPlot to
        // re-tick and makes the gridlines "pop" during live updates.
        if (axis.MajorGridlineThickness != 1)
            axis.MajorGridlineThickness = 1;

        double minorThickness = density == 3 ? 0.5 : 1;
        if (axis.MinorGridlineThickness != minorThickness)
            axis.MinorGridlineThickness = minorThickness;

        if (!enabled || density == 0)
        {
            SetGridlineStyle(axis, LineStyle.None, LineStyle.None);
            ResetAxisSteps(axis);
            return;
        }

        SetGridlineStyle(axis, LineStyle.Solid, density >= 2 ? LineStyle.Solid : LineStyle.None);

        // Let OxyPlot fit value ticks to each lane's rendered height and font spacing.
        // Fixed fine divisions pack twenty labels into even a very short lane.
        if (density == 3 && axis.IsHorizontal())
            ApplyFineAxisSteps(axis, textScalePercent);
        else
            ResetAxisSteps(axis);
    }

    private static void SetGridlineStyle(Axis axis, LineStyle major, LineStyle minor)
    {
        if (axis.MajorGridlineStyle != major)
            axis.MajorGridlineStyle = major;
        if (axis.MinorGridlineStyle != minor)
            axis.MinorGridlineStyle = minor;
    }

    private static void ResetAxisSteps(Axis axis)
    {
        if (!double.IsNaN(axis.MajorStep))
            axis.MajorStep = double.NaN;
        if (!double.IsNaN(axis.MinorStep))
            axis.MinorStep = double.NaN;
    }

    private static void ApplyFineAxisSteps(Axis axis, int textScalePercent)
    {
        double minimum = !double.IsNaN(axis.ActualMinimum) ? axis.ActualMinimum : axis.Minimum;
        double maximum = !double.IsNaN(axis.ActualMaximum) ? axis.ActualMaximum : axis.Maximum;
        double range = Math.Abs(maximum - minimum);
        if (double.IsNaN(range) || double.IsInfinity(range) || range <= 0)
            return;

        // Fewer divisions (larger step) as text scale grows past 100%, so bigger tick labels
        // don't crowd; at/below 100% this is unchanged (divisions == FineGridMajorDivisions).
        double divisions = FineGridMajorDivisions * 100.0 / Math.Max(100, textScalePercent);
        double majorStep = GetNiceAxisStep(range, divisions);
        if (double.IsNaN(majorStep) || majorStep <= 0)
            return;

        // The nice-step is piecewise-constant across a band of ranges, so within a band these
        // assignments are no-ops and the grid only changes at genuine band crossings.
        if (axis.MajorStep != majorStep)
            axis.MajorStep = majorStep;

        double minorStep = majorStep / 4;
        if (axis.MinorStep != minorStep)
            axis.MinorStep = minorStep;
    }

    private static readonly double[] NiceFactors = { 1, 2, 2.5, 5, 10 };

    private static double GetNiceAxisStep(double range, double targetDivisions)
    {
        if (double.IsNaN(range) || double.IsInfinity(range) || range <= 0 || targetDivisions <= 0)
            return double.NaN;

        double rawStep = range / targetDivisions;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(rawStep)));
        double bestStep = double.NaN;
        double bestScore = double.PositiveInfinity;
        const double scoreTolerance = 1e-9;

        for (int powerOffset = -1; powerOffset <= 1; powerOffset++)
        {
            double power = magnitude * Math.Pow(10, powerOffset);
            foreach (double factor in NiceFactors)
            {
                double step = factor * power;
                double divisions = range / step;
                double score = Math.Abs(divisions - targetDivisions);

                // Prefer the smaller step on a genuine near-tie. The previous condition used
                // double.Epsilon (smallest denormal) as the tolerance, so that branch was dead;
                // a real tolerance is needed for it to fire. First iteration still initialises
                // because score < (+Infinity - tolerance) is true.
                if (score < bestScore - scoreTolerance || (Math.Abs(score - bestScore) <= scoreTolerance && step < bestStep))
                {
                    bestStep = step;
                    bestScore = score;
                }
            }
        }

        return bestStep;
    }

    private void UpdateAxesPosition()
    {
        if (_stackedAxes.Value)
        {
            double start = 0.0;
            IDictionary<string, double> shares = _lanes.CalculateStackedShares(
                _axes.Where(pair => pair.Value.IsAxisVisible).Select(pair => pair.Key));
            foreach (PlotLane lane in _lanes.Lanes.Reverse())
            {
                LinearAxis axis = _axes[lane.Key];
                axis.StartPosition = start;
                double delta = axis.IsAxisVisible ? shares[lane.Key] : 0;
                start += delta;
                axis.EndPosition = start;
                axis.PositionTier = 0;
                LineAnnotation annotation = _annotations[lane.Key];
                annotation.Y = axis.ActualMinimum;
                if (!_model.Annotations.Contains(annotation)) 
                    _model.Annotations.Add(annotation);
            }
        }
        else
        {
            int tier = 0;

            foreach (PlotLane lane in _lanes.Lanes.Reverse())
            {
                LinearAxis axis = _axes[lane.Key];

                if (axis.IsAxisVisible)
                {
                    axis.StartPosition = 0;
                    axis.EndPosition = 1;
                    axis.PositionTier = tier;
                    tier++;
                }
                else
                {
                    axis.StartPosition = 0;
                    axis.EndPosition = 0;
                    axis.PositionTier = 0;
                }
                LineAnnotation annotation = _annotations[lane.Key];
                if (_model.Annotations.Contains(annotation))
                    _model.Annotations.Remove(annotation);
            }
        }

        // Every stacked toggle, lane visibility change, and lane add/remove passes through here.
        SyncPaneTimeAxes();
    }

    public void InvalidatePlot()
    {
        double nowX = (DateTime.UtcNow - _timeOrigin).TotalSeconds;
        _lastNowX = nowX;

        SyncSeriesPoints();

        // Consume the startup decision once real data exists, even for a customized layout,
        // so removing its final user lane later cannot trigger a delayed zoom reset.
        if (_autoFitYOnStart && !_didAutoFitYAxesOnStart && _historyStore.States.Any(state => state.Points.Count > 0))
        {
            _didAutoFitYAxesOnStart = true;
            if (!_settings.GetValue("plotPanel.restoreFixedRanges", false) &&
                _lanes.Lanes.All(lane => lane.IsDefault && lane.Weight == 1))
                AutoscaleAllYAxes();
        }

        UpdateTimeAxisWindow(nowX);
        ApplyGridDensity();

        if (_axes != null)
        {
            foreach (PlotLane lane in _lanes.Lanes)
            {
                LinearAxis axis = _axes[lane.Key];
                SensorType type = lane.SensorType;
                if (type == SensorType.Temperature)
                    axis.Unit = _unitManager.TemperatureUnit == TemperatureUnit.Celsius ? "°C" : "°F";
                else if (type == SensorType.TemperatureRate)
                    axis.Unit = _unitManager.TemperatureUnit == TemperatureUnit.Celsius ? "°C/s" : "°F/s";

                if (!_stackedAxes.Value)
                    continue;

                var annotation = _annotations[lane.Key];
                annotation.Y = axis.ActualMaximum;
            }
        }

        _plot?.InvalidatePlot(true);
        _legend?.Invalidate();
    }

    private void InvalidatePlotCosmetic()
    {
        // Re-render without re-running the series data update: none of the cosmetic call sites
        // (stroke width, grid density, label mode, axis layout, window pan) change point data.
        ApplyGridDensity();
        _plot?.InvalidatePlot(false);
        _legend?.Invalidate();
    }

    private void UpdateTimeAxisWindow(double nowX)
    {
        _updatingTimeAxis = true;
        bool zoomEnabled = _timeAxis.IsZoomEnabled;
        _timeAxis.IsZoomEnabled = true;

        try
        {
            _timeAxis.AbsoluteMaximum = nowX;
            _timeAxis.AbsoluteMinimum = nowX - MaxTimeWindowSeconds;

            // NaN ageMax means "Auto": leave the range to OxyPlot's data-driven autoscale.
            if (!double.IsNaN(_windowAgeMax))
                _timeAxis.Zoom(nowX - _windowAgeMax, nowX - _windowAgeMin);
        }
        finally
        {
            _timeAxis.IsZoomEnabled = zoomEnabled;
            _updatingTimeAxis = false;
        }

        foreach (KeyValuePair<string, PlotPaneTimeAxis> pair in _paneTimeAxes)
            ApplyLaneTimeWindow(pair.Value, _laneTimeWindows[pair.Key], nowX);
    }

    /// <summary>Keeps a pane window at its age distance from "now", whatever the zoom option.</summary>
    private void ApplyLaneTimeWindow(PlotPaneTimeAxis pane, (double AgeMin, double AgeMax) window, double nowX)
    {
        _updatingTimeAxis = true;
        bool zoomEnabled = pane.IsZoomEnabled;
        pane.IsZoomEnabled = true;

        try
        {
            pane.AbsoluteMaximum = nowX;
            pane.AbsoluteMinimum = nowX - MaxTimeWindowSeconds;
            pane.Zoom(nowX - window.AgeMax, nowX - window.AgeMin);
        }
        finally
        {
            pane.IsZoomEnabled = zoomEnabled;
            _updatingTimeAxis = false;
        }
    }

    public void TimeAxisZoom(double ageMin, double ageMax)
    {
        _windowAgeMin = ageMin;
        _windowAgeMax = ageMax;

        if (double.IsNaN(ageMax))
        {
            _updatingTimeAxis = true;
            bool zoomEnabled = _timeAxis.IsZoomEnabled;
            _timeAxis.IsZoomEnabled = true;

            try
            {
                _timeAxis.Reset();
            }
            finally
            {
                _timeAxis.IsZoomEnabled = zoomEnabled;
                _updatingTimeAxis = false;
            }
        }

        UpdateTimeAxisWindow(_lastNowX);
        InvalidatePlotCosmetic();
    }

    public void AutoscaleAllYAxes()
    {
        foreach (string key in _axes.Keys.ToList())
            SetLaneAutoRange(key);

        // Refresh now instead of waiting for the next update tick, so the rescale is visible
        // immediately after the menu action.
        InvalidatePlotCosmetic();
    }

    /// <summary>
    /// Scales all axis tick-label and title fonts (plotTextScale; the hover tracker follows
    /// <see cref="SetTrackerTextScale"/> instead). DPI-independent on purpose: today's axis fonts are
    /// NOT DPI-scaled (ScaledPlotModel scales only the NaN/auto margins, a no-op), so 100% reproduces
    /// the current look at every DPI. Auto-margins absorb larger labels, so no clipping math is needed.
    /// </summary>
    public void SetAxisTextScale(int percent)
    {
        _axisTextScalePercent = UiScale.ClampPercent(percent);
        double fontSize = UiScale.PlotAxisFontSize(_model.DefaultFontSize, _axisTextScalePercent);

        foreach (Axis axis in _model.Axes)
        {
            axis.FontSize = fontSize;        // tick labels
            axis.TitleFontSize = fontSize;   // axis titles (set explicitly; don't rely on the fallback)

            // Grow tick spacing with the font so larger labels don't pack tighter than they render
            // (OxyPlot's default IntervalLength is 60; at percent=100 this is exactly 60.0, so the
            // 100% case is byte-identical to today's tick density).
            axis.IntervalLength = 60.0 * (_axisTextScalePercent / 100.0);
        }

        InvalidatePlotCosmetic();
    }

    /// <summary>Scales the hover tracker/tooltip font (follows the UI text scale, not plotTextScale).</summary>
    public void SetTrackerTextScale(int percent)
    {
        int clamped = UiScale.ClampPercent(percent);

        // Tracker/tooltip is a WinForms Label that inherits PlotView.Font ambiently.
        _trackerBaseFont ??= (Font)_plot.Font.Clone();
        // OwnedFont: a repeat commit at the same percent must not dispose the font PlotView holds.
        OwnedFont.Apply(_plot, new Font(
            _trackerBaseFont.FontFamily,
            UiScale.ScaledFontSize(_trackerBaseFont.Size, clamped),
            _trackerBaseFont.Style), ref _scaledTrackerFont);

        InvalidatePlotCosmetic();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _historyStore.RetainSensors(Array.Empty<ISensor>());
            _toolTip.Dispose();

            if (_plot != null)
                _plot.ContextMenuStrip = null;

            _menu?.Dispose();
            _menu = null;
            // Either of these can be detached from the root in the current menu layout.
            _graphOptionsMenu.Dispose();
            _scopeSeparator.Dispose();

            _scaledTrackerFont?.Dispose();
            _scaledTrackerFont = null;
            _trackerBaseFont?.Dispose();
            _trackerBaseFont = null;
        }

        base.Dispose(disposing);
    }
}

/// <summary>
/// Owns the materialized plot histories separately from the WinForms control so history updates
/// can be verified without constructing a window. A state exists only while its sensor is plotted.
/// </summary>
internal sealed class PlotPanelHistoryStore
{
    // Sensor currently caps its retained history at this value. Keeping the consumer request
    // explicit also bounds reset, decimation, expiry, and temperature-unit rebuilds for other
    // implementations of the optional history-reader contract.
    internal const int MaxPlotHistoryValues = 10_000;

    private readonly Dictionary<ISensor, PlotPanelSeriesState> _states = new();
    private readonly DateTime _timeOrigin;

    internal PlotPanelHistoryStore(DateTime timeOrigin)
    {
        _timeOrigin = timeOrigin;
    }

    internal IEnumerable<PlotPanelSeriesState> States => _states.Values;

    internal PlotPanelSeriesState GetOrCreateState(ISensor sensor)
    {
        if (!_states.TryGetValue(sensor, out PlotPanelSeriesState state))
        {
            state = new PlotPanelSeriesState();
            _states.Add(sensor, state);
        }

        return state;
    }

    internal bool TryGetState(ISensor sensor, out PlotPanelSeriesState state)
    {
        return _states.TryGetValue(sensor, out state);
    }

    internal void RetainSensors(IEnumerable<ISensor> sensors)
    {
        if (sensors == null)
            throw new ArgumentNullException(nameof(sensors));

        HashSet<ISensor> retained = sensors as HashSet<ISensor> ?? new HashSet<ISensor>(sensors);
        List<ISensor> stale = _states.Keys.Where(sensor => !retained.Contains(sensor)).ToList();
        foreach (ISensor sensor in stale)
            _states.Remove(sensor);
    }

    internal void Synchronize(TemperatureUnit temperatureUnit, bool temperatureUnitChanged)
    {
        foreach (KeyValuePair<ISensor, PlotPanelSeriesState> pair in _states)
        {
            bool rebuildForUnit = temperatureUnitChanged &&
                                  (pair.Key.SensorType == SensorType.Temperature ||
                                   pair.Key.SensorType == SensorType.TemperatureRate);
            pair.Value.Synchronize(pair.Key, _timeOrigin, temperatureUnit, rebuildForUnit);
        }
    }
}

internal sealed class PlotPanelSeriesState
{
    private IEnumerable<SensorValue> _lastValues;

    internal List<DataPoint> Points { get; } = new();

    internal long LastHistoryVersion { get; private set; }

    internal void Synchronize
    (
        ISensor sensor,
        DateTime timeOrigin,
        TemperatureUnit temperatureUnit,
        bool rebuildForTemperatureUnit)
    {
        if (sensor is ISensorHistoryReader reader)
        {
            SynchronizeReader(sensor.SensorType, reader, timeOrigin, temperatureUnit, rebuildForTemperatureUnit);
            return;
        }

        SynchronizeFallback(sensor, timeOrigin, temperatureUnit, rebuildForTemperatureUnit);
    }

    private void SynchronizeReader
    (
        SensorType sensorType,
        ISensorHistoryReader reader,
        DateTime timeOrigin,
        TemperatureUnit temperatureUnit,
        bool rebuildForTemperatureUnit)
    {
        // HistoryVersion is an allocation-free dirty check. Expiry can advance it without a new
        // sample; ReadHistory then returns ResetRequired and replaces the plotted tail once.
        long currentVersion = reader.HistoryVersion;
        if (!rebuildForTemperatureUnit && currentVersion == LastHistoryVersion)
            return;

        // Version zero is the documented initial-read request. It also gives a temperature-unit
        // change one bounded current tail even when the reader reports ResetRequired == false.
        long sinceVersion = rebuildForTemperatureUnit ? 0 : LastHistoryVersion;
        SensorHistorySlice history = reader.ReadHistory(sinceVersion, PlotPanelHistoryStore.MaxPlotHistoryValues);
        bool rebuild = rebuildForTemperatureUnit || history.ResetRequired;

        if (rebuild)
            Points.Clear();

        AppendBoundedPoints(history.Values, sensorType, timeOrigin, temperatureUnit);
        LastHistoryVersion = history.Version;
        _lastValues = null;
    }

    private void SynchronizeFallback
    (
        ISensor sensor,
        DateTime timeOrigin,
        TemperatureUnit temperatureUnit,
        bool rebuildForTemperatureUnit)
    {
        IEnumerable<SensorValue> values = sensor.Values;
        if (!rebuildForTemperatureUnit && ReferenceEquals(values, _lastValues))
            return;

        _lastValues = values;
        Points.Clear();
        AppendPoints(values, sensor.SensorType, timeOrigin, temperatureUnit);
    }

    private void AppendBoundedPoints
    (
        IReadOnlyList<SensorValue> values,
        SensorType sensorType,
        DateTime timeOrigin,
        TemperatureUnit temperatureUnit)
    {
        int excess = Math.Max(0, Points.Count + values.Count - PlotPanelHistoryStore.MaxPlotHistoryValues);
        int removeExisting = Math.Min(Points.Count, excess);
        if (removeExisting > 0)
            Points.RemoveRange(0, removeExisting);

        int skipIncoming = excess - removeExisting;
        int appendCount = values.Count - skipIncoming;
        Reserve(Points.Count + appendCount);

        for (int i = skipIncoming; i < values.Count; i++)
            Points.Add(CreatePoint(values[i], sensorType, timeOrigin, temperatureUnit));
    }

    private void AppendPoints
    (
        IEnumerable<SensorValue> values,
        SensorType sensorType,
        DateTime timeOrigin,
        TemperatureUnit temperatureUnit)
    {
        if (values is IReadOnlyList<SensorValue> list)
        {
            Reserve(Points.Count + list.Count);

            for (int i = 0; i < list.Count; i++)
                Points.Add(CreatePoint(list[i], sensorType, timeOrigin, temperatureUnit));

            return;
        }

        foreach (SensorValue value in values)
            Points.Add(CreatePoint(value, sensorType, timeOrigin, temperatureUnit));
    }

    // Leaves room for later points, up to the most that a plot holds. With room for exactly these,
    // the next point would copy the whole list, and so would each one after it.
    private void Reserve(int count)
    {
        if (Points.Capacity < count)
            Points.Capacity = Math.Max(count, Math.Min(2 * Points.Capacity, PlotPanelHistoryStore.MaxPlotHistoryValues));
    }

    private static DataPoint CreatePoint
    (
        SensorValue value,
        SensorType sensorType,
        DateTime timeOrigin,
        TemperatureUnit temperatureUnit)
    {
        return new DataPoint((value.Time - timeOrigin).TotalSeconds, DisplayValue(value.Value, sensorType, temperatureUnit));
    }

    internal static float DisplayValue(float value, SensorType sensorType, TemperatureUnit temperatureUnit)
    {
        if (temperatureUnit == TemperatureUnit.Fahrenheit)
        {
            if (sensorType == SensorType.Temperature)
                return UnitManager.CelsiusToFahrenheit(value).Value;
            else if (sensorType == SensorType.TemperatureRate)
                return UnitManager.CelsiusRateToFahrenheit(value).Value;
        }

        return value;
    }
}

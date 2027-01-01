// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Aga.Controls.Tree;
using Aga.Controls.Tree.NodeControls;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Storage;
using LibreHardwareMonitor.KernelDriver;
using LibreHardwareMonitor.Windows.Forms.UI.Themes;
using LibreHardwareMonitor.Windows.Forms.Utilities;
using PawnIoDriver = LibreHardwareMonitor.KernelDriver.PawnIo.PawnIo;

namespace LibreHardwareMonitor.Windows.Forms.UI;

public sealed partial class MainForm : Form
{
    private const string HardwareDriverSettingName = "hardwareDriver";

    private ToolStripMenuItem _autoThemeMenuItem;
    private bool _closing;
    private readonly UserOption _autoStart;
    private readonly Computer _computer;
    private readonly HardwareOptionFailurePresenter _hardwareOptionFailurePresenter;
    private readonly Logger _logger;
    private readonly UserRadioGroup _loggingInterval;
    private readonly UserRadioGroup _smartUpdateCycle;
    private readonly UserRadioGroup _updateInterval;
    private readonly UserOption _logSensors;
    private readonly UserOption _excludeUsbDevices;
    private readonly UserOption _forceDriveWakeup;
    private readonly UserOption _minimizeOnClose;
    private readonly UserOption _minimizeToTray;
    private readonly PresentationSurfaceCoordinator _presentation;
    private readonly UserOption _readBatterySensors;
    private readonly UserOption _readCpuSensors;
    private readonly UserOption _readFanControllersSensors;
    private readonly UserOption _readGpuSensors;
    private readonly UserOption _readPowerMonitorSensors;
    private readonly UserOption _readHddSensors;
    private readonly UserOption _readMainboardSensors;
    private readonly UserOption _readNicSensors;
    private readonly UserOption _readPsuSensors;
    private readonly UserOption _readRamSensors;
    private readonly Node _root;
    private readonly UserOption _runWebServer;
    private readonly RuntimePaths _runtimePaths;
    private readonly UserRadioGroup _sensorValuesTimeWindow;
    private readonly PersistentSettings _settings;
    private readonly SettingsPersistenceCoordinator _settingsPersistenceCoordinator;
    private readonly UserOption _showGadget;
    private readonly UserOption _showValue;
    private readonly UserOption _showMin;
    private readonly UserOption _showMax;
    private readonly UserOption _compactMode;
    private readonly Action<string> _openOnDesktop = DesktopShell.Open;
    private readonly StartupManager _startupManager = new();
    private readonly UnitManager _unitManager;
    private readonly UpdateVisitor _updateVisitor = new();

    private int _delayCount;
    private HardwareCategoryItems _hardwareCategories;
    private ToolStripMenuItem _hardwareDriverMenuItem;
    private HardwareDriverSwitch _hardwareDriverSwitch;
    private ToolStripMenuItem _hawkDriverMenuItem;
    private ToolStripMenuItem _openWebDashboardMenuItem;
    private ToolStripMenuItem _pawnIoDriverMenuItem;
    private Form _plotForm;
    private UserRadioGroup _plotLocation;
    private UserRadioGroup _splitPanelScalingSetting;
    private bool _selectionDragging;
    private readonly SensorFilterBar _sensorFilterBar;
    private IDictionary<ISensor, Color> _sensorPlotColors = new Dictionary<ISensor, Color>();
    private UserOption _showPlot;
    private UserRadioGroup _strokeThickness;
    private double _plotStrokeThickness = 2;
    private bool _compactLayoutActive;
    private bool _updatingSensorTreeLayout;
    private int _plotEventSuspendDepth;
    private bool _plotRebuildPending;
    private GridLineStyle _standardGridLineStyle;
    private int _standardRowHeight;
    private int _standardValueColumnWidth;
    private int _standardMinColumnWidth;
    private int _standardMaxColumnWidth;
    private int _uiTextScalePercent = UiScale.DefaultPercent;
    private Font _scaledTreeFont;   // owned; disposed on replacement (never dispose SystemFonts.MessageBoxFont)
    private Font _baseMenuFont;     // owned clone captured once from mainMenu.Font
    private Font _scaledMenuFont;   // owned; disposed on replacement

    // Debounced percent sliders (see TextScaleSliderMenu / UiTextScaleCommitGate).
    private TextScaleSliderMenu _textSizeSlider;
    private TextScaleSliderMenu _plotTextSlider;
    private int _plotTextScalePercent = UiScale.DefaultPercent;
    private int _baseValueColumnWidth = 100;
    private int _baseMinColumnWidth = 100;
    private int _baseMaxColumnWidth = 100;

    // Persist settings on this cadence so a crash, forced kill or power loss cannot revert
    // everything changed since launch; the app otherwise saves only on clean exit/log-off.
    private const int AutoSaveIntervalMilliseconds = 5 * 60 * 1000;
    private readonly object _historyCheckpointLock = new();
    private DateTime _lastHistoryCheckpoint;
    private readonly ApplicationLifecycleCoordinator _applicationLifecycle;
    private readonly System.Windows.Forms.Timer _autoSaveTimer;
    private readonly UiShutdownCoordinator _shutdownCoordinator;
    private readonly Action _sessionEndCheckpoint;
    private readonly int _uiThreadId;

    private bool IsShutdownPending =>
        _closing ||
        (_shutdownCoordinator?.IsShutdownRequested ?? false) ||
        (_applicationLifecycle?.IsStopping ?? false);

    // Stays false until the first successful Computer.Open. Saves before that keep loaded sensor
    // history; an autosave during the PawnIO prompt must not erase the graph the next start resumes.
    private bool _sensorHistoriesClaimed;
    private int _historyFlushInProgress;

    public MainForm()
    {
        _runtimePaths = RuntimePaths.Current;
        InitializeComponent();
        _uiThreadId = Environment.CurrentManagedThreadId;

        _settings = new PersistentSettings();
        _settings.Load(_runtimePaths.SettingsFilePath);
        HardwareDriver.Kind = GetConfiguredHardwareDriver(_settings);
        _settingsPersistenceCoordinator = new SettingsPersistenceCoordinator(
            _settings,
            _runtimePaths.SettingsFilePath,
            ProjectCurrentSettings,
            ex => Debug.WriteLine("Autosave of settings failed: " + ex.Message));
        _uiTextScalePercent = UiScale.ClampPercent(_settings.GetValue("uiTextScale", UiScale.DefaultPercent));
        _plotTextScalePercent = UiScale.ClampPercent(_settings.GetValue("plotTextScale", UiScale.DefaultPercent));

        _unitManager = new UnitManager(_settings);

        // make sure the buffers used for double buffering are not disposed
        // after each draw call
        BufferedGraphicsManager.Current.MaximumBuffer = Screen.PrimaryScreen.Bounds.Size;

        // set the DockStyle here, to avoid conflicts with the MainMenu
        splitContainer.Dock = DockStyle.Fill;

        Font = SystemFonts.MessageBoxFont;
        treeView.Font = SystemFonts.MessageBoxFont;

        // Set the bounds immediately, so that our child components can be
        // properly placed.
        Bounds = new Rectangle
        {
            X = _settings.GetValue("mainForm.Location.X", Location.X),
            Y = _settings.GetValue("mainForm.Location.Y", Location.Y),
            Width = _settings.GetValue("mainForm.Width", 720),
            Height = _settings.GetValue("mainForm.Height", 840)
        };
        MinimumSize = new Size(360, 420);

        Theme setTheme = Theme.All.FirstOrDefault(theme => _settings.GetValue("theme", "auto") == theme.Id);
        if (setTheme != null)
        {
            Theme.Current = setTheme;
        }
        else
        {
            Theme.SetAutoTheme();
        }

        PlotPanel plotPanel = new PlotPanel(_settings, _unitManager) { Font = SystemFonts.MessageBoxFont, Dock = DockStyle.Fill };
        plotPanel.LegendSensorNode = sensor => _legendNodes.TryGetValue(sensor, out SensorNode node) ? node : null;

        nodeCheckBox.IsVisibleValueNeeded += NodeCheckBox_IsVisibleValueNeeded;
        nodeTextBoxText.DrawText += NodeTextBoxText_DrawText;
        nodeTextBoxValue.DrawText += NodeTextBoxText_DrawText;
        nodeTextBoxMin.DrawText += NodeTextBoxText_DrawText;
        nodeTextBoxMax.DrawText += NodeTextBoxText_DrawText;
        nodeTextBoxText.EditorShowing += NodeTextBoxText_EditorShowing;

        for (int i = 1; i < treeView.Columns.Count; i++)
        {
            TreeColumn column = treeView.Columns[i];
            column.Width = Math.Max(20, Math.Min(400, _settings.GetValue("treeView.Columns." + column.Header + ".Width", column.Width)));
        }

        TreeModel treeModel = new();
        _root = new Node(Environment.MachineName) { Image = EmbeddedResources.GetImage("computer.png") };

        treeModel.Nodes.Add(_root);
        treeView.Model = treeModel;
        treeModel.StructureChanged += TreeModel_StructureChanged;

        // The box comes first with the Tab key, as on the screen. The tree still has the focus at the start.
        _sensorFilterBar = new SensorFilterBar(treeView, treeModel) { Dock = DockStyle.Top, TabIndex = 0 };
        splitContainer.Panel1.Controls.Add(_sensorFilterBar);
        treeView.TabIndex = 1;
        ActiveControl = treeView;

        _computer = new Computer(_settings);
        _applicationLifecycle = new ApplicationLifecycleCoordinator(
            OpenHardwareAsync,
            SetHardwareOption,
            _computer.Reset,
            CloseHardwareAsync);
        _hardwareOptionFailurePresenter = new HardwareOptionFailurePresenter(
            _applicationLifecycle,
            GetHardwareUserOption,
            RunOnUiThreadOrDrop,
            option => MessageBox.Show(this, $"Could not enable {option} sensors.", "Hardware option failed",
                                      MessageBoxButtons.OK, MessageBoxIcon.Error));
        _applicationLifecycle.StateChanged += HardwareOperations_StateChanged;
        _applicationLifecycle.OptionFailed += HardwareOperations_OptionFailed;
        _applicationLifecycle.ResetFailed += HardwareOperations_ResetFailed;

        SystemTray systemTray = new SystemTray(_computer, _settings, _unitManager, this);
        SensorGadget gadget = null;

        if (Software.OperatingSystem.IsUnix)
        {
            // Unix
            treeView.RowHeight = Math.Max(treeView.RowHeight, 18);
            splitContainer.BorderStyle = BorderStyle.None;
            splitContainer.SplitterWidth = 4;
            treeView.BorderStyle = BorderStyle.Fixed3D;
            plotPanel.BorderStyle = BorderStyle.Fixed3D;
            gadgetMenuItem.Visible = false;
            minCloseMenuItem.Visible = false;
            minTrayMenuItem.Visible = false;
            startMinMenuItem.Visible = false;
        }
        else
        {
            // Windows
            treeView.RowHeight = Math.Max(treeView.Font.Height + 1, 18);
            gadget = new SensorGadget(_computer, _settings, _unitManager, this, _runtimePaths.DataRoot);
        }

        // MainForm stays the composition root: it constructs the concrete surfaces above, then
        // binds them to the presentation ports. Hide/show and exit relay through the coordinator,
        // which preserves each surface's original sender and event arguments.
        _presentation = new PresentationSurfaceCoordinator(
            WinFormsPresentationAdapters.ForTree(treeView),
            WinFormsPresentationAdapters.ForPlot(plotPanel),
            WinFormsPresentationAdapters.ForTray(systemTray),
            WinFormsPresentationAdapters.ForGadget(gadget));
        _presentation.HideShowRequested += HideShowClick;
        _presentation.ExitRequested += ExitClick;

        _standardRowHeight = treeView.RowHeight;
        _standardGridLineStyle = treeView.GridLineStyle;
        _standardValueColumnWidth = treeView.Columns[1].Width;
        _standardMinColumnWidth = treeView.Columns[2].Width;
        _standardMaxColumnWidth = treeView.Columns[3].Width;
        _baseValueColumnWidth = treeView.Columns[1].Width;
        _baseMinColumnWidth = treeView.Columns[2].Width;
        _baseMaxColumnWidth = treeView.Columns[3].Width;

        InitializeGraphMenu();
        InitializeHardwareDriverMenu();

        ToolStripMenuItem compactModeMenuItem = new() { Name = "compactModeMenuItem" };
        viewMenuItem.DropDownItems.Add(compactModeMenuItem);
        _compactMode = new UserOption("compactMode", false, compactModeMenuItem, _settings);
        _compactMode.Changed += delegate { ApplySensorTreeLayout(); };

        double dpiScale = DeviceDpi / 96.0;
        _textSizeSlider = new TextScaleSliderMenu(MainMenuLayout.TextSizeTitle, _uiTextScalePercent, dpiScale,
            mainMenu.Font, Theme.Current.MenuBackgroundColor);
        _textSizeSlider.PercentChanged += percent => _uiTextScalePercent = percent;
        _textSizeSlider.CommitRequested += deferMenuRefresh => ApplyUiTextScale(deferMenuRefresh);
        _textSizeSlider.MenuItem.Name = "textSizeMenuItem";
        _textSizeSlider.InstallAt(viewMenuItem, viewMenuItem.DropDownItems.Count);

        ToolStripMenuItem autoFitColumnsMenuItem = new() { Name = "autoFitColumnsMenuItem" };
        autoFitColumnsMenuItem.Click += delegate { AutoFitTreeColumns(); };
        viewMenuItem.DropDownItems.Add(autoFitColumnsMenuItem);

        InitializeNavigationMenu();

        treeView.ShowNodeToolTips = true;
        treeView.SelectionMode = TreeSelectionMode.Multi;
        NodeToolTipProvider tooltipProvider = new();
        nodeTextBoxText.ToolTipProvider = tooltipProvider;
        nodeTextBoxValue.ToolTipProvider = tooltipProvider;
        _logger = new Logger(_computer, _runtimePaths.LogDirectory);
        var saved = _settings.GetValue("logger.fileRotation", 0); // 0 = PerSession, 1 = Daily.
        _logger.FileRotationMethod = (LoggerFileRotation)Math.Max(0, Math.Min(saved, 1));
        perSessionFileRotationMenuItem.Checked = _logger.FileRotationMethod == LoggerFileRotation.PerSession;
        dailyFileRotationMenuItem.Checked = _logger.FileRotationMethod == LoggerFileRotation.Daily;

        _computer.HardwareAdded += HardwareAdded;
        _computer.HardwareRemoved += HardwareRemoved;

        backgroundUpdater.DoWork += BackgroundUpdater_DoWork;
        backgroundUpdater.RunWorkerCompleted += BackgroundUpdater_RunWorkerCompleted;
        timer.Enabled = false;

        UserOption showHiddenSensors = new("hiddenMenuItem", false, hiddenMenuItem, _settings);
        showHiddenSensors.Changed += delegate { treeModel.ForceVisible = showHiddenSensors.Value; };

        _showValue = new UserOption("valueMenuItem", true, valueMenuItem, _settings);
        _showValue.Changed += delegate { ApplySensorTreeLayout(); };

        _showMin = new UserOption("minMenuItem", false, minMenuItem, _settings);
        _showMin.Changed += delegate { ApplySensorTreeLayout(); };

        _showMax = new UserOption("maxMenuItem", true, maxMenuItem, _settings);
        _showMax.Changed += delegate { ApplySensorTreeLayout(); };

        // Apply once now that all column options (and compact mode) are wired, so the initial
        // layout does not depend on the eager Changed callback of whichever option subscribed last.
        ApplyUiTextScale();
        ApplyPlotTextScale();

        _ = new UserOption("startMinMenuItem", false, startMinMenuItem, _settings);
        _minimizeToTray = new UserOption("minTrayMenuItem", true, minTrayMenuItem, _settings);
        _minimizeToTray.Changed += delegate { UpdateHardwareOperationUi(); };

        _minimizeOnClose = new UserOption("minCloseMenuItem", false, minCloseMenuItem, _settings);

        _autoStart = new UserOption(null, _startupManager.Startup, startupMenuItem, _settings);
        _autoStart.Changed += delegate
        {
            try
            {
                _startupManager.Startup = _autoStart.Value;
            }
            catch (InvalidOperationException)
            {
                MessageBox.Show("Updating the auto-startup option failed.",
                                "Error",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Error);

                _autoStart.Value = _startupManager.Startup;
            }
        };

        _readMainboardSensors = new UserOption("mainboardMenuItem", true, mainboardMenuItem, _settings);
        _readMainboardSensors.Changed += delegate { ApplyHardwareOption(HardwareOptionKind.Motherboard, _readMainboardSensors.Value); };

        _readCpuSensors = new UserOption("cpuMenuItem", true, cpuMenuItem, _settings);
        _readCpuSensors.Changed += delegate { ApplyHardwareOption(HardwareOptionKind.Cpu, _readCpuSensors.Value); };

        _readRamSensors = new UserOption("ramMenuItem", true, ramMenuItem, _settings);
        _readRamSensors.Changed += delegate { ApplyHardwareOption(HardwareOptionKind.Memory, _readRamSensors.Value); };

        _readGpuSensors = new UserOption("gpuMenuItem", true, gpuMenuItem, _settings);
        _readGpuSensors.Changed += delegate { ApplyHardwareOption(HardwareOptionKind.Gpu, _readGpuSensors.Value); };

        _readPowerMonitorSensors = new UserOption("powerMonitorMenuItem", true, powerMonitorMenuItem, _settings);
        _readPowerMonitorSensors.Changed += delegate { ApplyHardwareOption(HardwareOptionKind.PowerMonitor, _readPowerMonitorSensors.Value); };

        _readFanControllersSensors = new UserOption("fanControllerMenuItem", true, fanControllerMenuItem, _settings);
        _readFanControllersSensors.Changed += delegate { ApplyHardwareOption(HardwareOptionKind.Controller, _readFanControllersSensors.Value); };

        _excludeUsbDevices = new UserOption("excludeUsbDevicesItem", false, excludeUsbDevicesItem, _settings);
        _excludeUsbDevices.Changed += delegate { StorageDevice.ExcludeUsbDevices = _excludeUsbDevices.Value; };

        _readHddSensors = new UserOption("hddMenuItem", true, hddMenuItem, _settings);
        _readHddSensors.Changed += delegate { ApplyHardwareOption(HardwareOptionKind.Storage, _readHddSensors.Value); };

        _readNicSensors = new UserOption("nicMenuItem", true, nicMenuItem, _settings);
        _readNicSensors.Changed += delegate { ApplyHardwareOption(HardwareOptionKind.Network, _readNicSensors.Value); };

        _readPsuSensors = new UserOption("psuMenuItem", true, psuMenuItem, _settings);
        _readPsuSensors.Changed += delegate { ApplyHardwareOption(HardwareOptionKind.Psu, _readPsuSensors.Value); };

        _readBatterySensors = new UserOption("batteryMenuItem", true, batteryMenuItem, _settings);
        _readBatterySensors.Changed += delegate { ApplyHardwareOption(HardwareOptionKind.Battery, _readBatterySensors.Value); };

        _showGadget = new UserOption("gadgetMenuItem", false, gadgetMenuItem, _settings);

        _forceDriveWakeup = new UserOption("forceDriveWakeupItem", false, forceDriveWakeupItem, _settings);
        _forceDriveWakeup.Changed += delegate
        {
            _computer.Hardware
                .OfType<StorageDevice>()
                .ToList()
                .ForEach(sd =>
            {
                sd.ForceWakeup = _forceDriveWakeup.Value;
            });
        };

        _showGadget.Changed += delegate
        {
            _presentation.TrySetGadgetVisible(_showGadget.Value);
        };

        celsiusMenuItem.Checked = _unitManager.TemperatureUnit == TemperatureUnit.Celsius;
        fahrenheitMenuItem.Checked = !celsiusMenuItem.Checked;

        Server = new HttpServer(_root,
                                _computer,
                                _settings.GetValue("listenerIp", "?"),
                                _settings.GetValue("listenerPort", 8085),
                                _settings.GetValue("authenticationEnabled", false),
                                _settings.GetValue("authenticationUserName", ""),
                                _settings.GetValue("authenticationPassword", ""));

        if (Server.PlatformNotSupported)
        {
            webMenuItemSeparator.Visible = false;
            webMenuItem.Visible = false;
            _openWebDashboardMenuItem.Visible = false;
        }

        _runWebServer = new UserOption("runWebServerMenuItem", false, runWebServerMenuItem, _settings);
        _runWebServer.Changed += async delegate
        {
            try
            {
                if (_runWebServer.Value)
                {
                    if (!Server.StartHttpListener())
                        _runWebServer.Value = false;
                }
                else
                {
                    await Server.StopHttpListenerAsync().ConfigureAwait(true);

                    // A quick off/on toggle can race the asynchronous drain. Reassert the latest
                    // requested state after the old listener has fully stopped.
                    if (_runWebServer.Value &&
                        !IsShutdownPending &&
                        !Server.StartHttpListener())
                    {
                        _runWebServer.Value = false;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Web server state change failed: " + ex);
            }
        };

        authWebServerMenuItem.Checked = _settings.GetValue("authenticationEnabled", false);

        _logSensors = new UserOption("logSensorsMenuItem", false, logSensorsMenuItem, _settings);

        _loggingInterval = new UserRadioGroup("loggingInterval",
                                              0,
                                              new[]
                                              {
                                                  log1sMenuItem,
                                                  log2sMenuItem,
                                                  log5sMenuItem,
                                                  log10sMenuItem,
                                                  log30sMenuItem,
                                                  log1minMenuItem,
                                                  log2minMenuItem,
                                                  log5minMenuItem,
                                                  log10minMenuItem,
                                                  log30minMenuItem,
                                                  log1hMenuItem,
                                                  log2hMenuItem,
                                                  log6hMenuItem
                                              },
                                              _settings);

        _loggingInterval.Changed += (sender, e) =>
        {
            switch (_loggingInterval.Value)
            {
                case 0:
                    _logger.LoggingInterval = new TimeSpan(0, 0, 1);
                    break;
                case 1:
                    _logger.LoggingInterval = new TimeSpan(0, 0, 2);
                    break;
                case 2:
                    _logger.LoggingInterval = new TimeSpan(0, 0, 5);
                    break;
                case 3:
                    _logger.LoggingInterval = new TimeSpan(0, 0, 10);
                    break;
                case 4:
                    _logger.LoggingInterval = new TimeSpan(0, 0, 30);
                    break;
                case 5:
                    _logger.LoggingInterval = new TimeSpan(0, 1, 0);
                    break;
                case 6:
                    _logger.LoggingInterval = new TimeSpan(0, 2, 0);
                    break;
                case 7:
                    _logger.LoggingInterval = new TimeSpan(0, 5, 0);
                    break;
                case 8:
                    _logger.LoggingInterval = new TimeSpan(0, 10, 0);
                    break;
                case 9:
                    _logger.LoggingInterval = new TimeSpan(0, 30, 0);
                    break;
                case 10:
                    _logger.LoggingInterval = new TimeSpan(1, 0, 0);
                    break;
                case 11:
                    _logger.LoggingInterval = new TimeSpan(2, 0, 0);
                    break;
                case 12:
                    _logger.LoggingInterval = new TimeSpan(6, 0, 0);
                    break;
            }
        };

        _updateInterval = new UserRadioGroup("updateIntervalMenuItem",
                                             2,
                                             new[]
                                             {
                                                 updateInterval250msMenuItem,
                                                 updateInterval500msMenuItem,
                                                 updateInterval1sMenuItem,
                                                 updateInterval2sMenuItem,
                                                 updateInterval5sMenuItem,
                                                 updateInterval10sMenuItem
                                             },
                                             _settings);

        _updateInterval.Changed += (sender, e) =>
        {
            switch (_updateInterval.Value)
            {
                case 0:
                    timer.Interval = 250;
                    break;
                case 1:
                    timer.Interval = 500;
                    break;
                case 2:
                    timer.Interval = 1000;
                    break;
                case 3:
                    timer.Interval = 2000;
                    break;
                case 4:
                    timer.Interval = 5000;
                    break;
                case 5:
                    timer.Interval = 10000;
                    break;
            }
        };

        _smartUpdateCycle = new UserRadioGroup("smartUpdateCycle",
                                               SmartUpdateCyclePolicy.ResolveSelection(_settings),
                                               new[]
                                               {
                                                   smartUpdateFollowUpdateIntervalMenuItem,
                                                   smartUpdate10CyclesMenuItem,
                                                   smartUpdate25CyclesMenuItem,
                                                   smartUpdate50CyclesMenuItem,
                                                   smartUpdate100CyclesMenuItem
                                               },
                                               _settings);

        _smartUpdateCycle.Changed += (sender, e) =>
        {
            StorageDevice.SmartUpdateCycleCount = SmartUpdateCyclePolicy.ToCycleCount(_smartUpdateCycle.Value);
        };

        // The old time-window choice often matched the visible plot. Start the independent
        // history budget at 24 hours without moving any shared or detached axis.
        _sensorValuesTimeWindow = new UserRadioGroup("graphHistoryRetention",
                                                     10,
                                                     new[]
                                                     {
                                                         timeWindow30sMenuItem,
                                                         timeWindow1minMenuItem,
                                                         timeWindow2minMenuItem,
                                                         timeWindow5minMenuItem,
                                                         timeWindow10minMenuItem,
                                                         timeWindow30minMenuItem,
                                                         timeWindow1hMenuItem,
                                                         timeWindow2hMenuItem,
                                                         timeWindow6hMenuItem,
                                                         timeWindow12hMenuItem,
                                                         timeWindow24hMenuItem
                                                     },
                                                     _settings);

        perSessionFileRotationMenuItem.Checked = _logger.FileRotationMethod == LoggerFileRotation.PerSession;
        dailyFileRotationMenuItem.Checked = _logger.FileRotationMethod == LoggerFileRotation.Daily;

        _sensorValuesTimeWindow.Changed += (sender, e) =>
        {
            TimeSpan timeWindow = GetSensorValuesTimeWindow();
            _computer.Accept(new SensorVisitor(delegate(ISensor sensor) { sensor.ValuesTimeWindow = timeWindow; }));
        };

        InitializeTheme();
        InitializePlotForm();
        InitializeSplitter();

        startupMenuItem.Visible = _startupManager.IsAvailable;

        // Create a handle before background discovery starts. Hardware event dispatch must never
        // infer UI-thread ownership merely because a handle has not been created yet.
        // event marshaling (HardwareAdded/SensorAdded BeginInvoke) also requires the handle to
        // exist even when starting minimized to tray, so do not rely on side effects for this.
        _ = Handle;

        _autoSaveTimer = new System.Windows.Forms.Timer { Interval = AutoSaveIntervalMilliseconds };
        _autoSaveTimer.Tick += AutoSaveTimer_Tick;

        // Every shutdown request (Exit, FormClosing, WM_ENDSESSION and SessionEnded) runs the body on
        // the form thread, so settings projection never reads controls concurrently with autosave.
        // SessionEnded is raised on this thread through the synchronization context captured below.
        _sessionEndCheckpoint = SaveSessionEndCheckpoint;
        _shutdownCoordinator = new UiShutdownCoordinator(
            () => Environment.CurrentManagedThreadId == _uiThreadId,
            action => BeginInvoke(action),
            CloseApplicationCoreAsync);

        Microsoft.Win32.SystemEvents.SessionEnded += SystemEvents_SessionEnded;

        Microsoft.Win32.SystemEvents.PowerModeChanged += PowerModeChanged;

        _autoSaveTimer.Start();

        if (startMinMenuItem.Checked)
        {
            if (!minTrayMenuItem.Checked)
            {
                WindowState = FormWindowState.Minimized;
                Show();
            }
        }
        else
        {
            Show();
        }

        _hardwareCategories.IsBusy = true;
        _ = InitializeHardwareAsync();
    }

    private async Task InitializeHardwareAsync()
    {
        try
        {
            await _applicationLifecycle.InitializeAsync().ConfigureAwait(true);

            if (!IsShutdownPending && !IsDisposed)
                timer.Enabled = true;
        }
        catch (OperationCanceledException) when (_applicationLifecycle.IsStopping)
        {
            // Normal close while installation/discovery is queued.
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Hardware initialization failed: " + ex);
            if (!IsShutdownPending && !IsDisposed)
            {
                MessageBox.Show(
                    this,
                    "Hardware discovery could not be completed.\n\n" + ex.GetBaseException().Message,
                    "Libre Hardware Monitor",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }
        finally
        {
            if (!IsShutdownPending && !IsDisposed)
                UpdateHardwareOperationUi();
        }
    }

    private async Task OpenHardwareAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (HardwareDriver.Kind == HardwareDriverKind.PawnIo &&
                ConfirmPawnIoSetup(out bool installPawnIo) &&
                installPawnIo)
            {
                await Task.Run(InstallPawnIO).ConfigureAwait(true);
            }
        }
        catch (Exception exception)
        {
            // Without PawnIO the sensors that need it are missing. The others still work, so open anyway.
            Debug.WriteLine("PawnIO setup failed: " + exception);
            if (!IsShutdownPending && !IsDisposed)
                MessageBox.Show(this, exception.GetBaseException().Message, "PawnIO", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        if (cancellationToken.IsCancellationRequested || IsShutdownPending || IsDisposed)
            return;

        // Hardware discovery can probe firmware, buses, storage and drivers for several
        // seconds. Computer events are marshalled through the live form dispatcher.
        cancellationToken.ThrowIfCancellationRequested();
        DateTime sessionStart = DateTime.UtcNow;
        TimeSpan retention = GetSensorValuesTimeWindow();
        bool recoverCsv = _logSensors.Value;
        string saved = _settings.GetValue(GraphHistoryRecovery.CheckpointKey, (string)null);
        bool boundary = _settings.GetValue("graphHistory.cleanExit", true);
        await Task.Run(() =>
        {
            _computer.Open();
            if (!recoverCsv || cancellationToken.IsCancellationRequested)
                return;

            GraphHistoryRecovery.Restore(_computer, _runtimePaths, saved, sessionStart, retention, boundary);
        }).ConfigureAwait(true);
        _sensorHistoriesClaimed = true;
    }

    internal static HardwareDriverKind GetConfiguredHardwareDriver(PersistentSettings settings)
    {
        // Existing installations run on PawnIO. HAWK loads another kernel driver, so it is only
        // used after the user has chosen it, never because the setting is missing or unreadable.
        string value = settings.GetValue(HardwareDriverSettingName, nameof(HardwareDriverKind.PawnIo));

        return string.Equals(value, nameof(HardwareDriverKind.Hawk), StringComparison.OrdinalIgnoreCase)
            ? HardwareDriverKind.Hawk
            : HardwareDriverKind.PawnIo;
    }

    private void InitializeHardwareDriverMenu()
    {
        _hardwareDriverSwitch = new HardwareDriverSwitch(
            () => Server.PauseRequestsAsync(),
            () => Server.ResumeRequests(),
            _applicationLifecycle.RunExclusiveAsync,
            OpenHardwareDriver,
            StartLogSessionForNewSensors);
        _hardwareDriverSwitch.StateChanged += () =>
        {
            if (!IsShutdownPending && !IsDisposed)
                UpdateHardwareOperationUi();
        };

        _pawnIoDriverMenuItem = new ToolStripRadioButtonMenuItem("PawnIO") { CheckOnClick = false };
        _pawnIoDriverMenuItem.Click += async (_, _) => await SelectHardwareDriverAsync(HardwareDriverKind.PawnIo);

        _hawkDriverMenuItem = new ToolStripRadioButtonMenuItem("HAWK (experimental)") { CheckOnClick = false };
        _hawkDriverMenuItem.Click += async (_, _) => await SelectHardwareDriverAsync(HardwareDriverKind.Hawk);

        _hardwareDriverMenuItem = new ToolStripMenuItem("Hardware Driver") { Name = "hardwareDriverMenuItem" };
        _hardwareDriverMenuItem.DropDownItems.AddRange(new ToolStripItem[] { _pawnIoDriverMenuItem, _hawkDriverMenuItem });
        optionsMenuItem.DropDownItems.Insert(optionsMenuItem.DropDownItems.IndexOf(separatorMenuItem) + 1, _hardwareDriverMenuItem);

        UpdateHardwareDriverMenu();
    }

    private void UpdateHardwareDriverMenu()
    {
        _pawnIoDriverMenuItem.Checked = HardwareDriver.Kind == HardwareDriverKind.PawnIo;
        _hawkDriverMenuItem.Checked = HardwareDriver.Kind == HardwareDriverKind.Hawk;
    }

    /// <summary>
    /// Offers to install or update PawnIO when it is needed.
    /// </summary>
    /// <returns>Whether PawnIO can be used, possibly after an installation.</returns>
    private bool ConfirmPawnIoSetup(out bool install)
    {
        Version version = PawnIoDriver.Version;
        install = false;

        if (version >= new Version(2, 0, 0, 0) || (version == null && PawnIoDriver.CanOpenDevice()))
            return true;

        install = MessageBox.Show(
            this,
            version == null
                ? "PawnIO is not installed, do you want to install it?"
                : "PawnIO is outdated, do you want to update it?",
            nameof(LibreHardwareMonitor),
            MessageBoxButtons.OKCancel) == DialogResult.OK;

        return install || version != null;
    }

    private async Task SelectHardwareDriverAsync(HardwareDriverKind driverKind)
    {
        if (IsShutdownPending || (HardwareDriver.Kind == driverKind && _computer.IsOpen))
            return;

        try
        {
            if (!await _hardwareDriverSwitch.RunAsync(driverKind, () => PrepareHardwareDriverAsync(driverKind)).ConfigureAwait(true))
                return;

            _settings.SetValue(HardwareDriverSettingName, driverKind.ToString());

            if (!IsShutdownPending)
            {
                // Polling never started when hardware could not be opened at startup.
                timer.Enabled = true;
                SaveConfiguration();
            }
        }
        catch (Exception exception)
        {
            Debug.WriteLine("Hardware driver switch failed: " + exception);
            if (!IsShutdownPending && !IsDisposed)
            {
                MessageBox.Show(
                    this,
                    exception.GetBaseException().Message,
                    "Hardware Driver",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }
    }

    /// <returns>Whether the user wants the driver and it is ready to use.</returns>
    private async Task<bool> PrepareHardwareDriverAsync(HardwareDriverKind driverKind)
    {
        if (driverKind == HardwareDriverKind.PawnIo)
        {
            if (!ConfirmPawnIoSetup(out bool install))
                return false;

            if (install)
                await Task.Run(InstallPawnIO).ConfigureAwait(true);
        }
        else if (MessageBox.Show(
                     this,
                     "HAWK is a new kernel driver. Libre Hardware Monitor issue 2702 reports missing CPU readings with it, " +
                     "and a PC that restarted while switching drivers.\n\n" +
                     "Save your work first. You can switch back to PawnIO here at any time.\n\n" +
                     "Switch to HAWK now?",
                     "Hardware Driver",
                     MessageBoxButtons.YesNo,
                     MessageBoxIcon.Warning,
                     MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return false;
        }

        return !IsShutdownPending && !IsDisposed;
    }

    private void OpenHardwareDriver(HardwareDriverKind driverKind)
    {
        if (_computer.IsOpen)
        {
            _computer.SwitchHardwareDriver(driverKind);
            return;
        }

        // An earlier switch could open neither driver. Choosing one again is the way back without a restart.
        HardwareDriver.Kind = driverKind;
        _computer.Open();
    }

    private void StartLogSessionForNewSensors()
    {
        // Give sensors that need a few polls, such as the GPU hot spot rate, time to appear before the header is written.
        _delayCount = 0;
        _logger.StartNewSession();
    }

    private void BeginHardwareReset()
    {
        if (IsShutdownPending)
            return;

        _applicationLifecycle.RequestReset();
    }

    private void ApplyHardwareOption(HardwareOptionKind option, bool value)
    {
        if (IsShutdownPending)
            return;

        // UserOption invokes each handler once during construction. The lifecycle coordinator
        // applies those pre-initialization values synchronously and orders later runtime work.
        _applicationLifecycle.RequestOption(option, value);
    }

    private void HardwareOperations_OptionFailed(
        HardwareOptionKind option,
        bool value,
        long sequence,
        Exception exception)
    {
        Debug.WriteLine($"Hardware option change failed ({option}={value}): {exception}");
        _hardwareOptionFailurePresenter.Report(option, value, sequence);
    }

    private UserOption GetHardwareUserOption(HardwareOptionKind option) => option switch
    {
        HardwareOptionKind.Motherboard => _readMainboardSensors,
        HardwareOptionKind.Cpu => _readCpuSensors,
        HardwareOptionKind.Memory => _readRamSensors,
        HardwareOptionKind.Gpu => _readGpuSensors,
        HardwareOptionKind.PowerMonitor => _readPowerMonitorSensors,
        HardwareOptionKind.Controller => _readFanControllersSensors,
        HardwareOptionKind.Storage => _readHddSensors,
        HardwareOptionKind.Network => _readNicSensors,
        HardwareOptionKind.Psu => _readPsuSensors,
        HardwareOptionKind.Battery => _readBatterySensors,
        _ => throw new ArgumentOutOfRangeException(nameof(option), option, null)
    };

    private void HardwareOperations_ResetFailed(Exception exception)
    {
        Debug.WriteLine("Hardware reset failed: " + exception);
    }

    private void HardwareOperations_StateChanged()
    {
        RunOnUiThreadOrDrop(UpdateHardwareOperationUi);
    }

    private void SetHardwareOption(HardwareOptionKind option, bool value)
    {
        switch (option)
        {
            case HardwareOptionKind.Motherboard:
                _computer.IsMotherboardEnabled = value;
                break;
            case HardwareOptionKind.Cpu:
                _computer.IsCpuEnabled = value;
                break;
            case HardwareOptionKind.Memory:
                _computer.IsMemoryEnabled = value;
                break;
            case HardwareOptionKind.Gpu:
                _computer.IsGpuEnabled = value;
                break;
            case HardwareOptionKind.PowerMonitor:
                _computer.IsPowerMonitorEnabled = value;
                break;
            case HardwareOptionKind.Controller:
                _computer.IsControllerEnabled = value;
                break;
            case HardwareOptionKind.Storage:
                _computer.IsStorageEnabled = value;
                break;
            case HardwareOptionKind.Network:
                _computer.IsNetworkEnabled = value;
                break;
            case HardwareOptionKind.Psu:
                _computer.IsPsuEnabled = value;
                break;
            case HardwareOptionKind.Battery:
                _computer.IsBatteryEnabled = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(option), option, null);
        }
    }

    private void UpdateHardwareOperationUi()
    {
        bool hasResetWork = _applicationLifecycle.HasResetWork;
        bool isBusy = _applicationLifecycle.IsBusy || _applicationLifecycle.IsInitializationInProgress || _applicationLifecycle.IsExclusiveOperationInProgress;
        _hardwareCategories.IsBusy = isBusy;
        resetPlotMenuItem.Enabled = !isBusy && _sensorHistoriesClaimed && _computer.IsOpen;
        _hardwareDriverMenuItem.Enabled = !isBusy && !_hardwareDriverSwitch.IsActive;
        UpdateHardwareDriverMenu();
        _presentation.IsTrayMainIconEnabled =
            !hasResetWork &&
            _minimizeToTray.Value;
    }

    private static void InstallPawnIO()
    {
        using PawnIoInstallerLease installer = ExtractPawnIO();
        if (installer == null)
            return;

        using Process process =
            Process.Start(new ProcessStartInfo(installer.FilePath, "-install"));
        process?.WaitForExit();
    }

    private static PawnIoInstallerLease ExtractPawnIO()
    {
        if (Software.OperatingSystem.IsUnix)
            return null;

        try
        {
            using Stream resourceStream = typeof(MainForm).Assembly.GetManifestResourceStream(
                typeof(MainForm).Assembly.GetName().Name + ".Resources.PawnIO_setup.exe");
            if (resourceStream == null)
                return null;

            string trustedTemporaryRoot =
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return PawnIoInstallerLease.Create(resourceStream, trustedTemporaryRoot);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (System.Security.SecurityException)
        {
            return null;
        }
        catch (PlatformNotSupportedException)
        {
            return null;
        }
    }

    public bool AuthWebServerMenuItemChecked
    {
        get { return authWebServerMenuItem.Checked; }
        set { authWebServerMenuItem.Checked = value; }
    }

    public HttpServer Server { get; }

    private void BackgroundUpdater_DoWork(object sender, DoWorkEventArgs e)
    {
        _computer.Accept(_updateVisitor);

        // A failed driver switch can leave no open session. Its rows would be blank.
        if (_logSensors != null && _logSensors.Value && _delayCount >= 4 && _computer.IsOpen)
            _logger.Log();

        if (_delayCount < 4)
            _delayCount++;
    }

    private void BackgroundUpdater_RunWorkerCompleted(object sender, RunWorkerCompletedEventArgs e)
    {
        _applicationLifecycle.CompletePoll();

        // Runs on the UI thread. All post-update redraws live here so they (a) never mutate
        // UI/OxyPlot state from the worker thread and (b) only run when a tick actually
        // produced fresh data, instead of unconditionally from Timer_Tick.
        if (e.Error != null)
            Debug.WriteLine("Background hardware update failed: " + e.Error);

        // _closing covers the window between CloseApplication disposing the tray/timer and the
        // form actually being disposed after Application.Run returns: a worker that was in
        // flight at exit still posts its completion to the message queue.
        if (IsShutdownPending || IsDisposed)
            return;

        _presentation.RefreshSurfaces(_showPlot == null || _showPlot.Value);
    }

    private void PowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs eventArgs)
    {
        if (eventArgs.Mode == Microsoft.Win32.PowerModes.Resume)
        {
            RunOnUiThreadOrDrop(() =>
            {
                // Reset can re-enumerate every hardware group. Keep that work off the message
                // loop; the resulting hardware/sensor callbacks marshal back through this form.
                BeginHardwareReset();
            });
        }
    }

    private void InitializeTheme()
    {
        mainMenu.Renderer = new ThemedMenuRenderer();
        treeContextMenu.Renderer = new ThemedMenuRenderer();
        ThemedVScrollIndicator.AddToControl(treeView);
        ThemedHScrollIndicator.AddToControl(treeView);

        string themeSetting = _settings.GetValue("theme", "auto");
        bool themeSelected = false;

        void ClearThemeMenu()
        {
            foreach (ToolStripItem x in themeMenuItem.DropDownItems)
            {
                if (x is ToolStripMenuItem tmi)
                {
                    tmi.Checked = false;
                }
            }
        }

        if (Theme.SupportsAutoThemeSwitching())
        {
            _autoThemeMenuItem = new ToolStripMenuItem();
            _autoThemeMenuItem.Text = "Auto";
            _autoThemeMenuItem.Click += (o, e) =>
            {
                ClearThemeMenu();
                _autoThemeMenuItem.Checked = true;
                Theme.SetAutoTheme();
                _settings.SetValue("theme", "auto");
                PlotSelectionChanged(o, e);
            };
            themeMenuItem.DropDownItems.Add(_autoThemeMenuItem);
        }

        foreach (Theme theme in Theme.All)
        {
            ToolStripMenuItem item = new ToolStripMenuItem();
            item.Text = theme.DisplayName;
            item.Click += (o, e) =>
            {
                ClearThemeMenu();
                item.Checked = true;
                Theme.Current = theme;
                _settings.SetValue("theme", theme.Id);
                PlotSelectionChanged(o, e);
            };
            themeMenuItem.DropDownItems.Add(item);

            if (themeSetting == theme.Id)
            {
                item.PerformClick();
                themeSelected = true;
            }
        }

        if (!themeSelected)
        {
            themeMenuItem.DropDownItems[0].PerformClick();
        }

        Theme.Current.Apply(this);
    }

    private void InitializeSplitter()
    {
        // Clamp to the current container size: a very short/narrow window (e.g. shrunk to show only the plot)
        // makes the saved/default distance out of range, and WinForms throws on startup.
        int size = splitContainer.Orientation == Orientation.Horizontal ? splitContainer.Height : splitContainer.Width;
        int max = size - splitContainer.Panel2MinSize - splitContainer.SplitterWidth;
        if (max >= splitContainer.Panel1MinSize)
            splitContainer.SplitterDistance = Math.Max(splitContainer.Panel1MinSize, Math.Min(_settings.GetValue("splitContainer.SplitterDistance", 400), max));

        splitContainer.SplitterMoved += delegate { _settings.SetValue("splitContainer.SplitterDistance", splitContainer.SplitterDistance); };
    }

    private void InitializeGraphMenu()
    {
        ToolStripMenuItem graphMenuItem = new() { Name = "graphMenuItem" };
        mainMenu.Items.Add(graphMenuItem);

        // Both graph entry points use the same history-clear confirmation.
        _presentation.PlotResetGraphView = () => resetPlotMenuItem_Click(this, EventArgs.Empty);
        _presentation.PlotLaneRemoved = ReturnRemovedLaneSensorsToDefault;
        _presentation.PlotSensorsRemoveRequested = RemoveSensorsFromPlot;

        _plotTextSlider = new TextScaleSliderMenu(MainMenuLayout.PlotTextSizeTitle, _plotTextScalePercent, DeviceDpi / 96.0,
            mainMenu.Font, Theme.Current.MenuBackgroundColor);
        _plotTextSlider.PercentChanged += percent => _plotTextScalePercent = percent;
        _plotTextSlider.CommitRequested += deferMenuRefresh => ApplyPlotTextScale(deferMenuRefresh);

        plotWindowMenuItem.Text = "Separate Window";
        plotBottomMenuItem.Text = "Bottom";
        plotRightMenuItem.Text = "Right";
        plotLocationMenuItem.DropDownItems.Clear();
        plotLocationMenuItem.DropDownItems.AddRange(new ToolStripItem[] { plotRightMenuItem, plotBottomMenuItem, plotWindowMenuItem });

        timeWindow30sMenuItem.Text = "30 seconds";
        timeWindow1minMenuItem.Text = "1 minute";
        timeWindow2minMenuItem.Text = "2 minutes";
        timeWindow5minMenuItem.Text = "5 minutes";
        timeWindow10minMenuItem.Text = "10 minutes";
        timeWindow30minMenuItem.Text = "30 minutes";
        timeWindow1hMenuItem.Text = "1 hour";
        timeWindow2hMenuItem.Text = "2 hours";
        timeWindow6hMenuItem.Text = "6 hours";
        timeWindow12hMenuItem.Text = "12 hours";
        timeWindow24hMenuItem.Text = "24 hours";

        strokeThickness1ptMenuItem.Text = "1 pt";
        strokeThickness2ptMenuItem.Text = "2 pt";
        strokeThickness3ptMenuItem.Text = "3 pt";
        strokeThickness4ptMenuItem.Text = "4 pt";

        ToolStripMenuItem graphInputsMenuItem = new() { Name = "graphInputsMenuItem" };
        graphInputsMenuItem.Click += delegate { ShowGraphInputsForm(); };
        ToolStripMenuItem togglePlotSelectionMenuItem = new() { Name = "togglePlotSelectionMenuItem", ShortcutKeyDisplayString = "Space" };
        togglePlotSelectionMenuItem.Click += delegate { TogglePlotForSelectedSensors(); };
        ToolStripMenuItem clearGraphInputsMenuItem = new() { Name = "clearGraphInputsMenuItem" };
        clearGraphInputsMenuItem.Click += delegate { ClearGraphInputs(); };

        graphMenuItem.DropDownItems.AddRange(new ToolStripItem[]
        {
            graphInputsMenuItem, CreateSavedLayoutsMenu(), togglePlotSelectionMenuItem, clearGraphInputsMenuItem, _presentation.CreatePlotLanesMenu()
        });
        _plotTextSlider.MenuItem.Name = "plotTextSizeMenuItem";
        _plotTextSlider.InstallAt(graphMenuItem, graphMenuItem.DropDownItems.Count);
    }

    /// <summary>Adds the navigation commands, then arranges the menus. Every menu item must exist by now.</summary>
    private void InitializeNavigationMenu()
    {
        ToolStripMenuItem findSensorMenuItem = new()
        {
            Name = "findSensorMenuItem", ShortcutKeys = Keys.Control | Keys.F, ShortcutKeyDisplayString = "Ctrl+F"
        };
        findSensorMenuItem.Click += delegate { _sensorFilterBar.FocusFilter(); };
        _openWebDashboardMenuItem = new ToolStripMenuItem { Name = "openWebDashboardMenuItem" };
        _openWebDashboardMenuItem.Click += delegate { OpenWebDashboard(); };
        ToolStripMenuItem openLogFolderMenuItem = new() { Name = "openLogFolderMenuItem" };
        openLogFolderMenuItem.Click += delegate { _openOnDesktop(_runtimePaths.LogDirectory); };
        viewMenuItem.DropDownItems.AddRange(new ToolStripItem[] { findSensorMenuItem, _openWebDashboardMenuItem, openLogFolderMenuItem });

        MainMenuLayout.Apply(mainMenu);
        _hardwareCategories = new HardwareCategoryItems(
            mainboardMenuItem, cpuMenuItem, ramMenuItem, gpuMenuItem, powerMonitorMenuItem,
            fanControllerMenuItem, hddMenuItem, nicMenuItem, psuMenuItem, batteryMenuItem);
    }

    private void OpenWebDashboard()
    {
        if (!_runWebServer.Value)
        {
            string reach = Server.ListenerIp == "127.0.0.1" ? string.Empty : "\n\nOther devices on your network can then open it too.";
            if (MessageBox.Show(
                    this,
                    "The web server is off. Start it and open the web dashboard?" + reach,
                    "Web Dashboard",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            // The option starts the listener, and turns itself off again when that fails.
            _runWebServer.Value = true;
            if (!_runWebServer.Value)
            {
                MessageBox.Show(
                    this,
                    "The web server could not start. Check Options > Web Dashboard > Address and Port.",
                    "Web Dashboard",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }
        }

        _openOnDesktop(Server.LocalUrl);
    }

    private void ShowGraphInputsForm()
    {
        // The dialog routes every plot mutation (single checkbox edit or bulk action) through
        // SetSensorNodesPlot, so each user action batches into exactly one rebuild. No suppression
        // is held while the dialog is open: unrelated plot events (sensor/hardware add/remove)
        // keep rebuilding the graph normally.
        using GraphInputsForm form = new(GetAllSensorNodes(), SetSensorNodesPlot);
        form.ShowDialog(this);
    }

    private void ClearGraphInputs()
    {
        SetSensorNodesPlot(GetAllSensorNodes(), false);
    }

    private void TogglePlotForSelectedSensors()
    {
        List<SensorNode> selectedSensorNodes = GetSelectedSensorNodes(null);
        if (selectedSensorNodes.Count == 0)
            return;

        SetSensorNodesPlot(selectedSensorNodes, selectedSensorNodes.Any(node => !node.Plot));
    }

    private List<SensorNode> GetAllSensorNodes()
    {
        static IEnumerable<SensorNode> Traverse(Node node)
        {
            if (node is SensorNode sensorNode)
                yield return sensorNode;

            foreach (Node child in node.Nodes)
            {
                foreach (SensorNode childSensorNode in Traverse(child))
                    yield return childSensorNode;
            }
        }

        return Traverse(_root).ToList();
    }

    private void ApplySensorTreeLayout()
    {
        if (_showValue == null || _showMin == null || _showMax == null || treeView.Columns.Count < 4)
            return;

        bool compact = _compactMode?.Value == true;

        if (compact && !_compactLayoutActive)
        {
            _standardRowHeight = treeView.RowHeight;
            _standardGridLineStyle = treeView.GridLineStyle;
            _standardValueColumnWidth = treeView.Columns[1].Width;
            _standardMinColumnWidth = treeView.Columns[2].Width;
            _standardMaxColumnWidth = treeView.Columns[3].Width;
        }

        _updatingSensorTreeLayout = true;
        try
        {
            treeView.Columns[1].IsVisible = _showValue.Value;
            treeView.Columns[2].IsVisible = !compact && _showMin.Value;
            treeView.Columns[3].IsVisible = !compact && _showMax.Value;

            // Compact mode force-hides Min/Max regardless of the Show Min/Show Max toggles;
            // disable those items so their checkmark cannot misrepresent the actual column state.
            minMenuItem.Enabled = !compact;
            maxMenuItem.Enabled = !compact;

            if (compact)
            {
                treeView.RowHeight = UiScale.TreeRowHeight(treeView.Font.Height, compact: true);
                treeView.GridLineStyle = GridLineStyle.None;
                treeView.Columns[1].Width = UiScale.CompactValueColumnWidth(_standardValueColumnWidth, _uiTextScalePercent, DeviceDpi / 96.0);
            }
            else
            {
                treeView.RowHeight = UiScale.TreeRowHeight(treeView.Font.Height, compact: false);
                treeView.GridLineStyle = _standardGridLineStyle;

                // Restore the saved column widths only when actually leaving compact mode
                // (_compactLayoutActive still holds the previous state here; it is updated below).
                // Re-applying them on every Show Value/Min/Max toggle would clobber widths the user
                // dragged in normal mode, since _standard* is only refreshed when entering compact mode.
                if (_compactLayoutActive)
                {
                    treeView.Columns[1].Width = UiScale.ScaledColumnWidth(_baseValueColumnWidth, _uiTextScalePercent);
                    treeView.Columns[2].Width = UiScale.ScaledColumnWidth(_baseMinColumnWidth, _uiTextScalePercent);
                    treeView.Columns[3].Width = UiScale.ScaledColumnWidth(_baseMaxColumnWidth, _uiTextScalePercent);
                }
            }
        }
        finally
        {
            _updatingSensorTreeLayout = false;
        }

        _compactLayoutActive = compact;
        TreeView_SizeChanged(treeView, EventArgs.Empty);
        treeView.Invalidate();
    }

    /// <summary>
    /// Single apply path for the Text Size scale: tree font + row height + value/min/max column
    /// widths + tree glyphs + plot tracker text. Order-independent and composes with Compact Mode.
    /// </summary>
    private void ApplyUiTextScale(bool deferMenuRefresh = false)
    {
        _uiTextScalePercent = UiScale.ClampPercent(_uiTextScalePercent);

        // Tree font (scaled from the shared base). OwnedFont handles Control.Font's value-equal
        // no-op set: a second commit at the same percent (drag-pause ScaleOnly, then menu-close
        // Full) must not dispose the font the tree still holds.
        OwnedFont.Apply(treeView, new Font(
            SystemFonts.MessageBoxFont.FontFamily,
            UiScale.ScaledFontSize(SystemFonts.MessageBoxFont.SizeInPoints, _uiTextScalePercent),
            SystemFonts.MessageBoxFont.Style), ref _scaledTreeFont);   // propagates to all text NodeControls; fires FullUpdate

        _sensorFilterBar.ApplyTextScale(_uiTextScalePercent);

        // Top menu-bar font (scaled from its captured base). Scaling a child MenuStrip's font does
        // NOT trigger the form's AutoScaleMode.Font cascade — that keys off the form's own Font.
        // Deferred while the View dropdown is open: re-fonting or re-labeling the open menu makes
        // it re-layout under the cursor mid-drag (the reported slider jitter).
        if (!deferMenuRefresh)
        {
            _baseMenuFont ??= (Font)mainMenu.Font.Clone();
            OwnedFont.Apply(mainMenu, new Font(
                _baseMenuFont.FontFamily,
                UiScale.ScaledFontSize(_baseMenuFont.SizeInPoints, _uiTextScalePercent),
                _baseMenuFont.Style), ref _scaledMenuFont);

            _textSizeSlider?.RefreshMenuText(_uiTextScalePercent, mainMenu.Font);
        }

        // Value/Min/Max column widths from their 100% base (guarded so our sets don't churn the base).
        _updatingSensorTreeLayout = true;
        try
        {
            treeView.Columns[1].Width = UiScale.ScaledColumnWidth(_baseValueColumnWidth, _uiTextScalePercent);
            treeView.Columns[2].Width = UiScale.ScaledColumnWidth(_baseMinColumnWidth, _uiTextScalePercent);
            treeView.Columns[3].Width = UiScale.ScaledColumnWidth(_baseMaxColumnWidth, _uiTextScalePercent);
        }
        finally
        {
            _updatingSensorTreeLayout = false;
        }

        // Tree glyphs (expand/collapse + plot-select checkbox footprint).
        Theme.GlyphScalePercent = _uiTextScalePercent;
        NodeCheckBox.GlyphScalePercent = _uiTextScalePercent;

        // Row height + column visibility + repaint (recomputes RowHeight from the live font).
        ApplySensorTreeLayout();

        // Plot tracker text (single PlotPanel instance covers docked + separate-window modes).
        _presentation?.SetPlotTrackerTextScale(_uiTextScalePercent);

        _settings.SetValue("uiTextScale", _uiTextScalePercent);
    }

    private void ApplyPlotTextScale(bool deferMenuRefresh = false)
    {
        _plotTextScalePercent = UiScale.ClampPercent(_plotTextScalePercent);
        _presentation?.SetPlotAxisTextScale(_plotTextScalePercent);

        if (!deferMenuRefresh)
            _plotTextSlider?.RefreshMenuText(_plotTextScalePercent, mainMenu.Font);

        _settings.SetValue("plotTextScale", _plotTextScalePercent);
    }

    /// <summary>
    /// Sizes the Value/Min/Max tree columns to their widest header/cell text
    /// (clamped to <see cref="UiScale.MinColumnWidth"/>/<see cref="UiScale.MaxColumnWidth"/>).
    /// The widths are saved, so sensors that only a filter leaves out count as well.
    /// Column 0 (Sensor) already auto-fills via <see cref="TreeView_SizeChanged"/>.
    /// </summary>
    private void AutoFitTreeColumns()
    {
        (int col, Func<SensorNode, string> text)[] fitters =
        {
            (1, n => n.Value),
            (2, n => n.Min),
            (3, n => n.Max),
        };

        bool showHidden = ((TreeModel)treeView.Model).ForceVisible;
        List<SensorNode> sensorNodes = GetAllSensorNodes().Where(node => showHidden || node.IsVisible).ToList();
        using Graphics g = treeView.CreateGraphics();
        foreach ((int col, Func<SensorNode, string> text) in fitters)
        {
            int widest = TextRenderer.MeasureText(g, treeView.Columns[col].Header, treeView.Font).Width;
            foreach (SensorNode sensorNode in sensorNodes)
            {
                string s = text(sensorNode);
                if (!string.IsNullOrEmpty(s))
                    widest = Math.Max(widest, TextRenderer.MeasureText(g, s, treeView.Font).Width);
            }

            _updatingSensorTreeLayout = true;
            try { treeView.Columns[col].Width = Math.Max(UiScale.MinColumnWidth, Math.Min(UiScale.MaxColumnWidth, widest + 12)); }
            finally { _updatingSensorTreeLayout = false; }

            // Keep the scale-independent base in sync so a later slider move preserves the fit.
            int baseWidth = UiScale.BaseFromScaled(treeView.Columns[col].Width, _uiTextScalePercent);
            if (col == 1) _baseValueColumnWidth = baseWidth;
            else if (col == 2) _baseMinColumnWidth = baseWidth;
            else _baseMaxColumnWidth = baseWidth;
        }

        TreeView_SizeChanged(treeView, EventArgs.Empty);
        treeView.Invalidate();
    }

    private void InitializePlotForm()
    {
        _plotForm = new Form { FormBorderStyle = FormBorderStyle.SizableToolWindow, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual };
        AddOwnedForm(_plotForm);
        _plotForm.Bounds = new Rectangle
        {
            X = _settings.GetValue("plotForm.Location.X", -100000),
            Y = _settings.GetValue("plotForm.Location.Y", 100),
            Width = _settings.GetValue("plotForm.Width", 600),
            Height = _settings.GetValue("plotForm.Height", 400)
        };

        _showPlot = new UserOption("plotMenuItem", false, plotMenuItem, _settings);
        _plotLocation = new UserRadioGroup("plotLocation", 0, new[] { plotWindowMenuItem, plotBottomMenuItem, plotRightMenuItem }, _settings);
        _splitPanelScalingSetting = new UserRadioGroup("splitPanelScalingSetting", 0, new[] { splitPanelPercentageScalingMenuItem, splitPanelFixedPlotScalingMenuItem, splitPanelFixedSensorScalingMenuItem }, _settings);

        _showPlot.Changed += delegate
        {
            if (_plotLocation.Value == 0)
            {
                if (_showPlot.Value && Visible)
                {
                    Theme.Current.Apply(_plotForm);
                    _plotForm.Show();
                }
                else
                    _plotForm.Hide();
            }
            else
            {
                splitContainer.Panel2Collapsed = !_showPlot.Value;
            }

            treeView.Invalidate();

            // The per-tick refresh is gated on _showPlot, so the model froze while hidden;
            // bring points and the time window current immediately on re-show.
            if (_showPlot.Value)
                _presentation.RedrawPlot();
        };

        _strokeThickness = new UserRadioGroup("plotStroke", 1, new[] { strokeThickness1ptMenuItem, strokeThickness2ptMenuItem, strokeThickness3ptMenuItem, strokeThickness4ptMenuItem }, _settings);

        _strokeThickness.Changed += (sender, e) =>
        {
            _plotStrokeThickness = (_strokeThickness.Value >= 0 && _strokeThickness.Value <= 3)
                                                   ? _strokeThickness.Value + 1
                                                   : 4;
            _presentation.UpdatePlotStrokeThickness(_plotStrokeThickness);
        };

        _plotLocation.Changed += delegate
        {
            switch (_plotLocation.Value)
            {
                case 0:
                    splitContainer.Panel2.Controls.Clear();
                    splitContainer.Panel2Collapsed = true;
                    _plotForm.Controls.Add(_presentation.PlotControl);
                    if (_showPlot.Value && Visible)
                        _plotForm.Show();
                    break;
                case 1:
                    _plotForm.Controls.Clear();
                    _plotForm.Hide();
                    splitContainer.Orientation = Orientation.Horizontal;
                    splitContainer.Panel2.Controls.Add(_presentation.PlotControl);
                    splitContainer.Panel2Collapsed = !_showPlot.Value;
                    break;
                case 2:
                    _plotForm.Controls.Clear();
                    _plotForm.Hide();
                    splitContainer.Orientation = Orientation.Vertical;
                    splitContainer.Panel2.Controls.Add(_presentation.PlotControl);
                    splitContainer.Panel2Collapsed = !_showPlot.Value;
                    break;
            }
        };

        _splitPanelScalingSetting.Changed += delegate
        {
            switch (_splitPanelScalingSetting.Value)
            {
                case 0:
                    splitContainer.FixedPanel = FixedPanel.None;
                    break;
                case 1:
                    splitContainer.FixedPanel = FixedPanel.Panel2;
                    break;
                case 2:
                    splitContainer.FixedPanel = FixedPanel.Panel1;
                    break;
            }
        };

        _plotForm.FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                // just switch off the plotting when the user closes the form
                if (_plotLocation.Value == 0)
                {
                    _showPlot.Value = false;
                }

                e.Cancel = true;
            }
        };

        void MoveOrResizePlotForm(object sender, EventArgs e)
        {
            if (_plotForm.WindowState != FormWindowState.Minimized)
            {
                _settings.SetValue("plotForm.Location.X", _plotForm.Bounds.X);
                _settings.SetValue("plotForm.Location.Y", _plotForm.Bounds.Y);
                _settings.SetValue("plotForm.Width", _plotForm.Bounds.Width);
                _settings.SetValue("plotForm.Height", _plotForm.Bounds.Height);
            }
        }

        _plotForm.Move += MoveOrResizePlotForm;
        _plotForm.Resize += MoveOrResizePlotForm;

        _plotForm.VisibleChanged += delegate
        {
            Rectangle bounds = new(_plotForm.Location, _plotForm.Size);
            Screen screen = Screen.FromRectangle(bounds);
            Rectangle intersection = Rectangle.Intersect(screen.WorkingArea, bounds);
            if (intersection.Width < Math.Min(16, bounds.Width) ||
                intersection.Height < Math.Min(16, bounds.Height))
            {
                _plotForm.Location = new Point(screen.WorkingArea.Width / 2 - bounds.Width / 2,
                                               screen.WorkingArea.Height / 2 - bounds.Height / 2);
            }
        };

        VisibleChanged += delegate
        {
            if (Visible && _showPlot.Value && _plotLocation.Value == 0)
                _plotForm.Show();
            else
                _plotForm.Hide();
        };

        Theme.Current.Apply(_plotForm);
    }

    private void InsertSorted(IList<Node> nodes, HardwareNode node)
    {
        int i = 0;
        while (i < nodes.Count && nodes[i] is HardwareNode && ((HardwareNode)nodes[i]).Hardware.HardwareType <= node.Hardware.HardwareType)
            i++;

        nodes.Insert(i, node);
    }

    private void SubHardwareAdded(IHardware hardware, Node node)
    {
        if (hardware is StorageDevice storageDevice && _forceDriveWakeup != null)
            storageDevice.ForceWakeup = _forceDriveWakeup.Value;

        // Subscribe before HardwareNode takes its UI snapshot so any sensor activated during
        // hot-plug still receives the selected window through the dynamic event path.
        hardware.SensorAdded -= SensorAdded;
        hardware.SensorAdded += SensorAdded;

        HardwareNode hardwareNode = new(hardware, _settings, _unitManager, this);
        ApplySensorValuesTimeWindow(hardwareNode);
        hardwareNode.PlotSelectionChanged += PlotSelectionChanged;
        InsertSorted(node.Nodes, hardwareNode);
        foreach (IHardware subHardware in hardware.SubHardware)
            SubHardwareAdded(subHardware, hardwareNode);
    }

    private void SystemEvents_SessionEnded(object sender, Microsoft.Win32.SessionEndedEventArgs eventArgs)
    {
        // SystemEvents raises this through the synchronization context captured when the constructor
        // subscribed, so it runs synchronously on the UI thread while the SystemEvents window handles
        // WM_ENDSESSION. It runs on the SystemEvents thread only when it cannot be marshalled, for
        // example because the UI thread is gone; the form's own WM_ENDSESSION handling (WndProc)
        // covers the live case.
        if (Environment.CurrentManagedThreadId != _uiThreadId)
            return;

        try
        {
            _shutdownCoordinator.RequestAfterCheckpoint(_sessionEndCheckpoint);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Session-end shutdown failed: " + ex);
        }
    }

    private void SaveSessionEndCheckpoint()
    {
        // Windows may terminate the process as soon as WM_ENDSESSION returns, before the asynchronous
        // shutdown reaches its final save. Persist the current state synchronously first. This forced
        // write uses no dialogs (SaveConfiguration's MessageBoxes would block inside WM_ENDSESSION).
        // Copy the live graph into settings first, including history no sensor has claimed yet when
        // discovery is still running. The normal final save still follows if the process survives.
        if (_presentation == null || _settings == null)
            return;

        try
        {
            CheckpointSensorHistories(cleanExit: true);
            _settingsPersistenceCoordinator.SaveCheckpoint();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Session-end settings checkpoint failed: " + ex);
        }
    }

    private void ApplySensorValuesTimeWindow(HardwareNode hardwareNode)
    {
        TimeSpan timeWindow = GetSensorValuesTimeWindow();
        foreach (TypeNode typeNode in hardwareNode.Nodes.OfType<TypeNode>())
        {
            foreach (SensorNode sensorNode in typeNode.Nodes.OfType<SensorNode>())
                sensorNode.Sensor.ValuesTimeWindow = timeWindow;
        }
    }

    private TimeSpan GetSensorValuesTimeWindow()
    {
        // The menu-backed setting is ready before asynchronous hardware discovery begins. Keep the
        // fallback for tests and early construction paths that have not created the group yet.
        return _sensorValuesTimeWindow?.Value switch
        {
            0 => TimeSpan.FromSeconds(30),
            1 => TimeSpan.FromMinutes(1),
            2 => TimeSpan.FromMinutes(2),
            3 => TimeSpan.FromMinutes(5),
            4 => TimeSpan.FromMinutes(10),
            5 => TimeSpan.FromMinutes(30),
            6 => TimeSpan.FromHours(1),
            7 => TimeSpan.FromHours(2),
            8 => TimeSpan.FromHours(6),
            9 => TimeSpan.FromHours(12),
            _ => TimeSpan.FromHours(24)
        };
    }

    private void SensorAdded(ISensor sensor)
    {
        RunOnUiThreadOrDrop(() => sensor.ValuesTimeWindow = GetSensorValuesTimeWindow());
    }

    private void UnsubscribeSensorAdded(IHardware hardware)
    {
        hardware.SensorAdded -= SensorAdded;

        foreach (IHardware subHardware in hardware.SubHardware)
            UnsubscribeSensorAdded(subHardware);
    }

    private void HardwareAdded(IHardware hardware)
    {
        RunOnUiThreadOrDrop(() =>
        {
            SubHardwareAdded(hardware, _root);
            PlotSelectionChanged(this, null);
        });
    }

    private void HardwareRemoved(IHardware hardware)
    {
        RunOnUiThreadOrDrop(() =>
        {
            UnsubscribeSensorAdded(hardware);

            List<HardwareNode> nodesToRemove = new();
            foreach (Node node in _root.Nodes)
            {
                if (node is HardwareNode hardwareNode && hardwareNode.Hardware == hardware)
                    nodesToRemove.Add(hardwareNode);
            }

            foreach (HardwareNode hardwareNode in nodesToRemove)
            {
                _root.Nodes.Remove(hardwareNode);
                hardwareNode.PlotSelectionChanged -= PlotSelectionChanged;
                hardwareNode.Dispose();
            }

            PlotSelectionChanged(this, null);
        });
    }

    private void RunOnUiThreadOrDrop(Action action)
    {
        if (action == null || IsShutdownPending || IsDisposed)
            return;

        if (Environment.CurrentManagedThreadId == _uiThreadId)
        {
            action();
            return;
        }

        if (!IsHandleCreated)
            return;

        try
        {
            BeginInvoke((Action)(() =>
            {
                if (!IsShutdownPending && !IsDisposed)
                    action();
            }));
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private void NodeTextBoxText_DrawText(object sender, DrawEventArgs e)
    {
        if (e.Node.Tag is Node node)
        {
            if (node.IsVisible)
            {
                if (plotMenuItem.Checked && node is SensorNode sensorNode && _sensorPlotColors.TryGetValue(sensorNode.Sensor, out Color color))
                    e.TextColor = color;
            }
            else
                e.TextColor = Color.DarkGray;
        }
    }

    private void PlotSelectionChanged(object sender, EventArgs e)
    {
        // While a batching scope is active (RunBatchedPlotChange), coalesce the per-node Plot and
        // PenColor events into one pending rebuild performed when the outermost scope exits, so a
        // bulk change does not fan out into N full recomputes.
        if (_plotEventSuspendDepth > 0)
        {
            _plotRebuildPending = true;
            return;
        }

        RebuildPlotSelection();
    }

    private void RebuildPlotSelection()
    {
        // Graph membership is defined by SensorNode.Plot over the full sensor model, not the tree's
        // filtered presentation: a hidden sensor keeps its plot membership and color slot, and the
        // "Show Hidden Sensors" option cannot change graph output or automatic color assignment.
        List<SensorNode> sensorNodes = GetAllSensorNodes();

        List<ISensor> selected = new();
        IDictionary<ISensor, Color> colors = new Dictionary<ISensor, Color>();
        IDictionary<ISensor, string> laneKeys = new Dictionary<ISensor, string>();
        _legendNodes.Clear();
        int colorIndex = 0;

        foreach (SensorNode sensorNode in sensorNodes)
        {
            if (sensorNode.Plot)
            {
                if (!sensorNode.PenColor.HasValue)
                {
                    colors.Add(sensorNode.Sensor,
                               Theme.Current.PlotColorPalette[colorIndex % Theme.Current.PlotColorPalette.Length]);
                }

                selected.Add(sensorNode.Sensor);
                _legendNodes[sensorNode.Sensor] = sensorNode;
                laneKeys[sensorNode.Sensor] = sensorNode.GraphLaneKey;
            }

            colorIndex++;
        }

        // if a sensor is assigned a color that's already being used by another
        // sensor, try to assign it a new color. This is done only after the
        // previous loop sets an unchanging default color for all sensors, so that
        // colors jump around as little as possible as sensors get added/removed
        // from the plot
        var usedColors = new List<Color>();
        foreach (ISensor curSelectedSensor in selected)
        {
            if (!colors.ContainsKey(curSelectedSensor))
                continue;

            Color curColor = colors[curSelectedSensor];
            if (usedColors.Contains(curColor))
            {
                foreach (Color potentialNewColor in Theme.Current.PlotColorPalette)
                {
                    if (!colors.Values.Contains(potentialNewColor))
                    {
                        colors[curSelectedSensor] = potentialNewColor;
                        usedColors.Add(potentialNewColor);
                        break;
                    }
                }
            }
            else
            {
                usedColors.Add(curColor);
            }
        }

        foreach (SensorNode sensorNode in sensorNodes)
        {
            if (sensorNode.Plot && sensorNode.PenColor.HasValue)
                colors.Add(sensorNode.Sensor, sensorNode.PenColor.Value);
        }

        _sensorPlotColors = colors;
        _presentation.SetPlotSensors(selected, colors, laneKeys, _plotStrokeThickness);
    }

    private void NodeTextBoxText_EditorShowing(object sender, CancelEventArgs e)
    {
        e.Cancel = !(treeView.CurrentNode != null && (treeView.CurrentNode.Tag is SensorNode || treeView.CurrentNode.Tag is HardwareNode));
    }

    private void NodeCheckBox_IsVisibleValueNeeded(object sender, NodeControlValueEventArgs e)
    {
        e.Value = e.Node.Tag is SensorNode && plotMenuItem.Checked;
    }

    private void ExitClick(object sender, EventArgs e)
    {
        CloseApplication();
    }

    private void Timer_Tick(object sender, EventArgs e)
    {
        if (IsShutdownPending || backgroundUpdater.IsBusy || !_applicationLifecycle.TryBeginPoll())
            return;

        try
        {
            backgroundUpdater.RunWorkerAsync();
        }
        catch
        {
            _applicationLifecycle.CompletePoll();
            throw;
        }
    }

    private void AutoSaveTimer_Tick(object sender, EventArgs e)
    {
        if (IsShutdownPending || Interlocked.Exchange(ref _historyFlushInProgress, 1) == 1)
            return;

        // History encoding walks every open sensor. Keep that off the UI thread, then save on the
        // UI thread so the settings snapshot still matches the rest of autosave.
        Task.Run(() =>
        {
            try
            {
                CheckpointSensorHistories();
            }
            finally
            {
                try
                {
                    BeginInvoke(() =>
                    {
                        Interlocked.Exchange(ref _historyFlushInProgress, 0);
                        if (!IsShutdownPending && !IsDisposed)
                            SaveConfiguration(autoSave: true);
                    });
                }
                catch (InvalidOperationException)
                {
                    Interlocked.Exchange(ref _historyFlushInProgress, 0);
                }
            }
        });
    }

    private void CheckpointSensorHistories(bool cleanExit = false)
    {
        try
        {
            DateTime checkpoint = DateTime.UtcNow;
            // Nothing is written while hardware opens, closes or resets. The checkpoint stays then,
            // and the next start reads the log from there.
            if (_computer?.PersistSensorHistories() == true && _sensorHistoriesClaimed)
                AdvanceHistoryCheckpoint(checkpoint, cleanExit);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Sensor history checkpoint failed: " + ex);
        }
    }

    private void AdvanceHistoryCheckpoint(DateTime checkpoint, bool cleanExit = false)
    {
        lock (_historyCheckpointLock)
        {
            if (checkpoint <= _lastHistoryCheckpoint)
                return;

            _lastHistoryCheckpoint = checkpoint;
            _settings.SetValue("graphHistory.cleanExit", cleanExit);
            _settings.SetValue(GraphHistoryRecovery.CheckpointKey, checkpoint.ToString("O", CultureInfo.InvariantCulture));
        }
    }

    private void SaveConfiguration(bool autoSave = false)
    {
        if (_presentation == null || _settings == null)
            return;

        string fileName = _runtimePaths.SettingsFilePath;

        try
        {
            _settingsPersistenceCoordinator.Save(autoSave, retainUnclaimedSensorValues: !_sensorHistoriesClaimed);
        }
        catch (SettingsPersistenceException ex) when (ex.InnerException is UnauthorizedAccessException)
        {
            MessageBox.Show("Access to the path '" +
                            fileName +
                            "' is denied. " +
                            "The current settings could not be saved.",
                            "Error",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
        }
        catch (SettingsPersistenceException ex) when (ex.InnerException is IOException)
        {
            MessageBox.Show("The path '" +
                            fileName +
                            "' is not writeable. " +
                            "The current settings could not be saved.",
                            "Error",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
        }
    }

    private void ProjectCurrentSettings()
    {
        _presentation.ApplyPlotCurrentSettings();

        foreach (TreeColumn column in treeView.Columns)
        {
            int index = treeView.Columns.IndexOf(column);
            int widthToSave = index switch
            {
                1 => _baseValueColumnWidth,
                2 => _baseMinColumnWidth,
                3 => _baseMaxColumnWidth,
                _ => column.Width
            };
            _settings.SetValue("treeView.Columns." + column.Header + ".Width", widthToSave);
        }

        _settings.SetValue("uiTextScale", _uiTextScalePercent);
        _settings.SetValue("plotTextScale", _plotTextScalePercent);

        _settings.SetValue("listenerIp", Server.ListenerIp);
        _settings.SetValue("listenerPort", Server.ListenerPort);
        _settings.SetValue("authenticationEnabled", Server.AuthEnabled);
        _settings.SetValue("authenticationUserName", Server.UserName);
        _settings.SetValue("authenticationPassword", Server.PasswordSHA256);
    }

    private void MainForm_Load(object sender, EventArgs e)
    {
        Rectangle newBounds = new()
        {
            X = _settings.GetValue("mainForm.Location.X", Location.X),
            Y = _settings.GetValue("mainForm.Location.Y", Location.Y),
            Width = _settings.GetValue("mainForm.Width", 720),
            Height = _settings.GetValue("mainForm.Height", 840)
        };

        Rectangle fullWorkingArea = new(int.MaxValue, int.MaxValue, int.MinValue, int.MinValue);

        foreach (Screen screen in Screen.AllScreens)
            fullWorkingArea = Rectangle.Union(fullWorkingArea, screen.Bounds);

        Rectangle intersection = Rectangle.Intersect(fullWorkingArea, newBounds);
        if (intersection.Width < 20 || intersection.Height < 20 || !_settings.Contains("mainForm.Location.X"))
        {
            newBounds.X = (Screen.PrimaryScreen.WorkingArea.Width / 2) - (newBounds.Width / 2);
            newBounds.Y = (Screen.PrimaryScreen.WorkingArea.Height / 2) - (newBounds.Height / 2);
        }

        Bounds = newBounds;

        if (_settings.GetValue("mainForm.Maximized", false))
            WindowState = FormWindowState.Maximized;

        RestoreCollapsedNodeState(treeView.Root);

        FormClosing += MainForm_FormClosing;
    }

    private void TreeModel_StructureChanged(object sender, TreePathEventArgs e)
    {
        // A filtered tree keeps its matches in view.
        if (((TreeModel)sender).Matches != null)
            return;

        // The tree view expands every node it rebuilds, so collapse the ones that were collapsed.
        TreeNodeAdv node = treeView.FindNode(e.Path);
        if (node != null)
            RestoreCollapsedNodeState(node);
    }

    private static void RestoreCollapsedNodeState(TreeNodeAdv node)
    {
        foreach (TreeNodeAdv child in node.Children)
            RestoreCollapsedNodeState(child);

        if (node.IsExpanded && node.Tag is IExpandPersistNode { Expanded: false })
            node.IsExpanded = false;
    }

    private async void CloseApplication()
    {
        try
        {
            await _shutdownCoordinator.RequestAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Application shutdown failed: " + ex);
        }
    }

    private async Task CloseApplicationCoreAsync()
    {
        if (_closing)
            return;

        _closing = true;
        FormClosing -= MainForm_FormClosing;
        Microsoft.Win32.SystemEvents.SessionEnded -= SystemEvents_SessionEnded;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerModeChanged;
        _computer.HardwareAdded -= HardwareAdded;
        _computer.HardwareRemoved -= HardwareRemoved;
        timer.Enabled = false;
        _autoSaveTimer.Stop();
        // Exit, FormClosing, and session end all enter here on the UI thread before the first await.
        // Write the live graph now so a kill during the later hardware close still resumes this session.
        SaveSensorHistoryForRestart();

        try
        {
            Visible = false;
            _presentation.IsTrayMainIconEnabled = false;

            _applicationLifecycle.BeginStop();
            await Server.QuitAsync().ConfigureAwait(true);
            await _applicationLifecycle.StopAsync().ConfigureAwait(true);

            SaveConfiguration();

            timer.Dispose();
            _autoSaveTimer.Dispose();
            _textSizeSlider?.Dispose();
            _plotTextSlider?.Dispose();
            backgroundUpdater.Dispose();
            _applicationLifecycle.StateChanged -= HardwareOperations_StateChanged;
            _applicationLifecycle.OptionFailed -= HardwareOperations_OptionFailed;
            _applicationLifecycle.ResetFailed -= HardwareOperations_ResetFailed;
            _applicationLifecycle.Dispose();

            _scaledTreeFont?.Dispose();
            _scaledTreeFont = null;
            _scaledMenuFont?.Dispose();
            _scaledMenuFont = null;
            _baseMenuFont?.Dispose();
            _baseMenuFont = null;

            _root.Image?.Dispose();
            _root.Image = null;
            SensorTypeImageCache.DisposeAll();
            HardwareTypeImage.Instance.DisposeAll();
        }
        finally
        {
            Application.Exit();
        }
    }

    private async Task CloseHardwareAsync()
    {
        foreach (HardwareNode hardwareNode in _root.Nodes.OfType<HardwareNode>().ToList())
        {
            hardwareNode.PlotSelectionChanged -= PlotSelectionChanged;
            hardwareNode.Dispose();
        }

        _root.Nodes.Clear();
        // Disposes the available gadget before the tray, matching the previous explicit order.
        _presentation.Dispose();
        await Task.Run(() => _computer.Close()).ConfigureAwait(true);
    }

    private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
    {
        // Windows session end is answered in WndProc and never raises FormClosing here.
        e.Cancel = true;
        CloseApplication();
    }

    private void SaveSensorHistoryForRestart()
    {
        if (_presentation == null || _settings == null)
            return;

        try
        {
            CheckpointSensorHistories(cleanExit: true);
            _settingsPersistenceCoordinator.Save(
                autoSave: false,
                retainUnclaimedSensorValues: !_sensorHistoriesClaimed);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Shutdown history save failed: " + ex);
        }
    }

    private void AboutMenuItem_Click(object sender, EventArgs e)
    {
        using AboutBox aboutBox = new();
        aboutBox.ShowDialog(this);
    }

    private List<SensorNode> GetSelectedSensorNodes(TreeNodeAdv clickedNode)
    {
        List<SensorNode> nodes = treeView.SelectedNodes
                                         .Select(node => node.Tag as SensorNode)
                                         .Where(node => node?.Sensor != null)
                                         .Distinct()
                                         .ToList();

        if (clickedNode?.Tag is SensorNode clickedSensorNode && clickedSensorNode.Sensor != null && !nodes.Contains(clickedSensorNode))
            nodes.Add(clickedSensorNode);

        return nodes;
    }

    private void SetSensorNodesVisible(IEnumerable<SensorNode> sensorNodes, bool visible)
    {
        List<SensorNode> nodes = sensorNodes.Distinct().ToList();

        treeView.BeginUpdate();
        try
        {
            foreach (SensorNode node in nodes)
                node.IsVisible = visible;
        }
        finally
        {
            treeView.EndUpdate();
        }
    }

    private void SetSensorNodesPlot(IEnumerable<SensorNode> sensorNodes, bool plot)
    {
        RunBatchedPlotChange(sensorNodes, node => node.Plot = plot);
    }

    private void AssignSensorNodesToLane(IEnumerable<SensorNode> sensorNodes, PlotLane lane)
    {
        RunBatchedPlotChange(sensorNodes, node =>
        {
            node.GraphLaneKey = lane.IsDefault ? null : lane.Key;
            node.Plot = true;
        });
    }

    private void ReturnRemovedLaneSensorsToDefault(string laneKey)
    {
        List<SensorNode> nodes = GetAllSensorNodes()
            .Where(node => string.Equals(node.GraphLaneKey, laneKey, StringComparison.Ordinal))
            .ToList();
        if (nodes.Count > 0)
            RunBatchedPlotChange(nodes, node => node.GraphLaneKey = null);
    }

    // Graph-menu removal un-plots through the same node path as the sensor-tree checkbox, so
    // re-checking a sensor restores its line, lane, and color.
    private void RemoveSensorsFromPlot(IReadOnlyList<ISensor> sensors)
    {
        if (sensors == null || sensors.Count == 0)
            return;

        var removed = new HashSet<ISensor>(sensors);
        List<SensorNode> nodes = GetAllSensorNodes().Where(node => removed.Contains(node.Sensor)).ToList();
        if (nodes.Count > 0)
            SetSensorNodesPlot(nodes, false);
    }

    private ToolStripMenuItem CreateGraphLaneMenu(List<SensorNode> sensorNodes)
    {
        var menu = new ToolStripMenuItem("Graph Lane");
        SensorType[] types = sensorNodes.Select(node => node.Sensor.SensorType).Distinct().ToArray();
        if (types.Length != 1)
        {
            menu.Enabled = false;
            return menu;
        }

        SensorType type = types[0];
        foreach (PlotLane lane in _presentation.GetPlotLanes(type))
        {
            bool selected = sensorNodes.All(node =>
                string.Equals(
                    _presentation.ResolvePlotLaneKey(type, node.GraphLaneKey),
                    lane.Key,
                    StringComparison.Ordinal));
            var laneItem = new ToolStripRadioButtonMenuItem(lane.Name) { Checked = selected };
            laneItem.Click += (sender, args) => AssignSensorNodesToLane(sensorNodes, lane);
            menu.DropDownItems.Add(laneItem);
        }

        menu.DropDownItems.Add(new ToolStripSeparator());
        var create = new ToolStripMenuItem("New Lane...");
        create.Click += (sender, args) =>
        {
            string suggestedName = _presentation.GetSuggestedPlotLaneName(type);
            if (!PlotLaneNamePrompt.TryShow(this, "New Graph Lane", suggestedName, out string name))
                return;

            PlotLane lane = _presentation.CreatePlotLane(type, name);
            AssignSensorNodesToLane(sensorNodes, lane);
        };
        menu.DropDownItems.Add(create);
        return menu;
    }

    private void SetSensorNodesPenColor(IEnumerable<SensorNode> sensorNodes, Color? color)
    {
        RunBatchedPlotChange(sensorNodes, node => node.PenColor = color);
    }

    private void RunBatchedPlotChange(IEnumerable<SensorNode> sensorNodes, Action<SensorNode> change)
    {
        List<SensorNode> nodes = sensorNodes.Distinct().ToList();

        // The Plot and PenColor setters each raise PlotSelectionChanged; suspend the per-node
        // events so a bulk change recomputes the plot once instead of once per sensor. The depth
        // counter makes nested batches compose: only the outermost scope performs the rebuild,
        // and a mutation that throws mid-batch still rebuilds from the changes already applied.
        _plotEventSuspendDepth++;
        try
        {
            foreach (SensorNode node in nodes)
                change(node);
        }
        finally
        {
            _plotEventSuspendDepth--;
            if (_plotEventSuspendDepth == 0 && _plotRebuildPending)
            {
                _plotRebuildPending = false;
                RebuildPlotSelection();
            }
        }

        treeView.Invalidate();
    }

    private void AddTreeContextMenuSeparator()
    {
        // Insert a separator only between two non-empty sections: never as the first item and
        // never directly after another separator, even if a future section contributes no items.
        if (treeContextMenu.Items.Count > 0 && treeContextMenu.Items[treeContextMenu.Items.Count - 1] is not ToolStripSeparator)
            treeContextMenu.Items.Add(new ToolStripSeparator());
    }

    private void AddRevertNameMenuItem(Node node)
    {
        ToolStripItem item = new ToolStripMenuItem("Revert to Default Name");
        item.Click += delegate
        {
            node.Text = string.Empty;
            treeView.Invalidate();
        };
        treeContextMenu.Items.Add(item);
    }

    private static void ClearAndDisposeMenuItems(ToolStripItemCollection items)
    {
        while (items.Count > 0)
        {
            ToolStripItem item = items[0];
            items.RemoveAt(0);
            item.Dispose();
        }
    }

    private void AddBulkMembershipMenuItems(string addText, string removeText, List<SensorNode> sensorNodes, Func<ISensor, bool> contains, Action<ISensor> add, Action<ISensor> remove)
    {
        // The add/remove items appear only when at least one selected sensor is missing/present,
        // and the per-sensor membership check keeps mixed selections idempotent on click.
        if (sensorNodes.Any(node => !contains(node.Sensor)))
        {
            ToolStripItem item = new ToolStripMenuItem(addText);
            item.Click += delegate
            {
                foreach (SensorNode node in sensorNodes)
                {
                    if (!contains(node.Sensor))
                        add(node.Sensor);
                }
            };
            treeContextMenu.Items.Add(item);
        }

        if (sensorNodes.Any(node => contains(node.Sensor)))
        {
            ToolStripItem item = new ToolStripMenuItem(removeText);
            item.Click += delegate
            {
                foreach (SensorNode node in sensorNodes)
                {
                    if (contains(node.Sensor))
                        remove(node.Sensor);
                }
            };
            treeContextMenu.Items.Add(item);
        }
    }

    private void TreeView_Click(object sender, EventArgs e)
    {
        if (!(e is MouseEventArgs m) || (m.Button != MouseButtons.Left && m.Button != MouseButtons.Right))
            return;

        NodeControlInfo info = treeView.GetNodeControlInfoAt(new Point(m.X, m.Y));
        if (m.Button == MouseButtons.Left && info.Node != null)
        {
            if (info.Node.Tag is IExpandPersistNode expandPersistNode)
            {
                expandPersistNode.Expanded = info.Node.IsExpanded;
            }
            return;
        }

        if (info.Node == null || !info.Node.IsSelected)
            treeView.SelectedNode = info.Node;

        if (info.Node != null)
            ShowNodeContextMenu(info.Node, new Point(m.X, m.Y));
    }

    private void ShowNodeContextMenu(TreeNodeAdv viewNode, Point location)
    {
        if (viewNode.Tag is SensorNode node && node.Sensor != null)
        {
            List<SensorNode> selectedSensorNodes = GetSelectedSensorNodes(viewNode);
            bool multipleSensorsSelected = selectedSensorNodes.Count > 1;
            int count = selectedSensorNodes.Count;

            ClearAndDisposeMenuItems(treeContextMenu.Items);
            if (!multipleSensorsSelected && node.Sensor.Parameters.Count > 0)
            {
                ToolStripItem item = new ToolStripMenuItem("Parameters...");
                item.Click += delegate { ShowParameterForm(node.Sensor); };
                treeContextMenu.Items.Add(item);
            }

            if (!multipleSensorsSelected && nodeTextBoxText.EditEnabled)
            {
                ToolStripItem item = new ToolStripMenuItem("Rename") { ShortcutKeyDisplayString = "F2" };
                item.Click += delegate { nodeTextBoxText.BeginEdit(); };
                treeContextMenu.Items.Add(item);

                if (node.HasCustomName)
                    AddRevertNameMenuItem(node);
            }

            if (selectedSensorNodes.Any(selectedNode => selectedNode.IsVisible))
            {
                string text = multipleSensorsSelected ? $"Hide Selected Sensors ({count})" : "Hide";
                ToolStripItem item = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = "Del" };
                item.Click += delegate { SetSensorNodesVisible(selectedSensorNodes, false); };
                treeContextMenu.Items.Add(item);
            }

            if (selectedSensorNodes.Any(selectedNode => !selectedNode.IsVisible))
            {
                string text = multipleSensorsSelected ? $"Unhide Selected Sensors ({count})" : "Unhide";
                ToolStripItem item = new ToolStripMenuItem(text);
                item.Click += delegate { SetSensorNodesVisible(selectedSensorNodes, true); };
                treeContextMenu.Items.Add(item);
            }

            AddTreeContextMenuSeparator();

            if (selectedSensorNodes.Any(selectedNode => !selectedNode.Plot))
            {
                string text = multipleSensorsSelected ? $"Add Selected to Graph ({count})" : "Add to Graph";
                ToolStripItem item = new ToolStripMenuItem(text);
                item.Click += delegate { SetSensorNodesPlot(selectedSensorNodes, true); };
                treeContextMenu.Items.Add(item);
            }

            if (selectedSensorNodes.Any(selectedNode => selectedNode.Plot))
            {
                string text = multipleSensorsSelected ? $"Remove Selected from Graph ({count})" : "Remove from Graph";
                ToolStripItem item = new ToolStripMenuItem(text);
                item.Click += delegate { SetSensorNodesPlot(selectedSensorNodes, false); };
                treeContextMenu.Items.Add(item);
            }

            treeContextMenu.Items.Add(CreateGraphLaneMenu(selectedSensorNodes));

            {
                ToolStripItem item = new ToolStripMenuItem(multipleSensorsSelected ? $"Pen Color... ({count})" : "Pen Color...");
                item.Click += delegate
                {
                    using ColorDialog dialog = new() { Color = node.PenColor.GetValueOrDefault() };
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        SetSensorNodesPenColor(selectedSensorNodes, dialog.Color);
                };

                treeContextMenu.Items.Add(item);
            }

            {
                ToolStripItem item = new ToolStripMenuItem(multipleSensorsSelected ? $"Reset Pen Colors ({count})" : "Reset Pen Color");
                item.Click += delegate { SetSensorNodesPenColor(selectedSensorNodes, null); };
                treeContextMenu.Items.Add(item);
            }

            AddTreeContextMenuSeparator();

            if (multipleSensorsSelected)
            {
                AddBulkMembershipMenuItems($"Show Selected in Tray ({count})",
                                           $"Remove Selected from Tray ({count})",
                                           selectedSensorNodes,
                                           sensor => _presentation.TrayContains(sensor),
                                           sensor => _presentation.AddToTray(sensor, false),
                                           sensor => _presentation.RemoveFromTray(sensor));

                if (_presentation.IsGadgetAvailable)
                {
                    AddBulkMembershipMenuItems($"Show Selected in Gadget ({count})",
                                               $"Remove Selected from Gadget ({count})",
                                               selectedSensorNodes,
                                               sensor => _presentation.GadgetContains(sensor),
                                               sensor => _presentation.AddToGadget(sensor),
                                               sensor => _presentation.RemoveFromGadget(sensor));
                }

                treeContextMenu.Show(treeView, location);
                return;
            }

            {
                ToolStripMenuItem item = new("Show in Tray") { Checked = _presentation.TrayContains(node.Sensor) };
                item.Click += delegate
                {
                    if (item.Checked)
                        _presentation.RemoveFromTray(node.Sensor);
                    else
                        _presentation.AddToTray(node.Sensor, true);
                };

                treeContextMenu.Items.Add(item);
            }

            if (_presentation.IsGadgetAvailable)
            {
                ToolStripMenuItem item = new("Show in Gadget") { Checked = _presentation.GadgetContains(node.Sensor) };
                item.Click += delegate
                {
                    if (item.Checked)
                    {
                        _presentation.RemoveFromGadget(node.Sensor);
                    }
                    else
                    {
                        _presentation.AddToGadget(node.Sensor);
                    }
                };

                treeContextMenu.Items.Add(item);
            }

            if (node.Sensor.Control != null)
            {
                AddTreeContextMenuSeparator();
                IControl control = node.Sensor.Control;
                ToolStripMenuItem controlItem = new("Control");
                ToolStripItem defaultItem = new ToolStripMenuItem("Default") { Checked = control.ControlMode == ControlMode.Default };
                controlItem.DropDownItems.Add(defaultItem);
                defaultItem.Click += delegate { control.SetDefault(); };
                ToolStripMenuItem manualItem = new("Manual");
                controlItem.DropDownItems.Add(manualItem);
                manualItem.Checked = control.ControlMode == ControlMode.Software;
                for (int i = 0; i <= 100; i += 5)
                {
                    if (i <= control.MaxSoftwareValue &&
                        i >= control.MinSoftwareValue)
                    {
                        ToolStripMenuItem item = new ToolStripRadioButtonMenuItem(i + " %");
                        manualItem.DropDownItems.Add(item);
                        item.Checked = control.ControlMode == ControlMode.Software && Math.Round(control.SoftwareValue) == i;
                        int softwareValue = i;
                        item.Click += delegate { control.SetSoftware(softwareValue); };
                    }
                }

                treeContextMenu.Items.Add(controlItem);
            }

            treeContextMenu.Show(treeView, location);
        }

        if (viewNode.Tag is HardwareNode hardwareNode && hardwareNode.Hardware != null)
        {
            ClearAndDisposeMenuItems(treeContextMenu.Items);

            if (nodeTextBoxText.EditEnabled)
            {
                ToolStripItem item = new ToolStripMenuItem("Rename") { ShortcutKeyDisplayString = "F2" };
                item.Click += delegate { nodeTextBoxText.BeginEdit(); };
                treeContextMenu.Items.Add(item);

                if (hardwareNode.HasCustomName)
                    AddRevertNameMenuItem(hardwareNode);
            }

            treeContextMenu.Show(treeView, location);
        }

        if (viewNode.Tag is TypeNode typeNode)
        {
            // A filter narrows the group to the sensors it finds.
            HashSet<SensorNode> found = ((TreeModel)treeView.Model).Matches?.Sensors;
            List<SensorNode> groupSensorNodes = typeNode.Nodes.OfType<SensorNode>()
                                                        .Where(groupNode => groupNode.Sensor != null && found?.Contains(groupNode) != false)
                                                        .ToList();
            if (groupSensorNodes.Count == 0)
                return;

            int count = groupSensorNodes.Count;
            ClearAndDisposeMenuItems(treeContextMenu.Items);

            if (groupSensorNodes.Any(groupNode => groupNode.IsVisible))
            {
                ToolStripItem item = new ToolStripMenuItem($"Hide All in Group ({count})");
                item.Click += delegate { SetSensorNodesVisible(groupSensorNodes, false); };
                treeContextMenu.Items.Add(item);
            }

            if (groupSensorNodes.Any(groupNode => !groupNode.IsVisible))
            {
                ToolStripItem item = new ToolStripMenuItem($"Unhide All in Group ({count})");
                item.Click += delegate { SetSensorNodesVisible(groupSensorNodes, true); };
                treeContextMenu.Items.Add(item);
            }

            AddTreeContextMenuSeparator();

            if (groupSensorNodes.Any(groupNode => !groupNode.Plot))
            {
                ToolStripItem item = new ToolStripMenuItem($"Add Group to Graph ({count})");
                item.Click += delegate { SetSensorNodesPlot(groupSensorNodes, true); };
                treeContextMenu.Items.Add(item);
            }

            if (groupSensorNodes.Any(groupNode => groupNode.Plot))
            {
                ToolStripItem item = new ToolStripMenuItem($"Remove Group from Graph ({count})");
                item.Click += delegate { SetSensorNodesPlot(groupSensorNodes, false); };
                treeContextMenu.Items.Add(item);
            }

            treeContextMenu.Show(treeView, location);
        }
    }

    private void SaveReportMenuItem_Click(object sender, EventArgs e)
    {
        string report = _computer.GetReport();
        if (saveFileDialog.ShowDialog() == DialogResult.OK)
        {
            using (TextWriter w = new StreamWriter(saveFileDialog.FileName))
            {
                w.Write(report);
            }
        }
    }

    private void SysTrayHideShow()
    {
        Visible = !Visible;
        if (Visible)
            Activate();
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_SYSCOMMAND = 0x112;
        const int WM_WININICHANGE = 0x001A;
        const int SC_MINIMIZE = 0xF020;
        const int SC_CLOSE = 0xF060;

        // Session-end messages never reach base.WndProc: Form would raise FormClosing for the query
        // (MainForm_FormClosing cancels it and starts teardown), and would leave CloseReason stuck at
        // WindowsShutDown if the session end is then cancelled. Nor does a WM_CLOSE once shutdown is
        // running: the shutdown body has detached MainForm_FormClosing, so Form would close the
        // window and Program would exit the message loop before hardware close and the final save.
        if (_shutdownCoordinator != null &&
            _shutdownCoordinator.TryHandleShutdownMessage(m.Msg, m.WParam, _sessionEndCheckpoint, out IntPtr shutdownResult))
        {
            m.Result = shutdownResult;
            return;
        }

        if (_minimizeToTray.Value && m.Msg == WM_SYSCOMMAND && m.WParam.ToInt64() == SC_MINIMIZE)
        {
            SysTrayHideShow();
        }
        else if (m.Msg == WM_WININICHANGE && Marshal.PtrToStringUni(m.LParam) == "ImmersiveColorSet" && _autoThemeMenuItem?.Checked == true)
        {
            Theme.SetAutoTheme();
        }
        else if (_minimizeOnClose.Value && m.Msg == WM_SYSCOMMAND && m.WParam.ToInt64() == SC_CLOSE)
        {
            //Apparently the user wants to minimize rather than close
            //Now we still need to check if we're going to the tray or not
            //Note: the correct way to do this would be to send out SC_MINIMIZE,
            //but since the code here is so simple,
            //that would just be a waste of time.
            if (_minimizeToTray.Value)
                SysTrayHideShow();
            else
                WindowState = FormWindowState.Minimized;
        }
        else
        {
            base.WndProc(ref m);
        }
    }

    private void HideShowClick(object sender, EventArgs e)
    {
        SysTrayHideShow();
    }

    private void ShowParameterForm(ISensor sensorForm)
    {
        using ParameterForm form = new() { Parameters = sensorForm.Parameters, captionLabel = { Text = sensorForm.Name } };
        form.ShowDialog(this);
    }

    private void TreeView_NodeMouseDoubleClick(object sender, TreeNodeAdvMouseEventArgs e)
    {
        if (e.Node.Tag is SensorNode node && node.Sensor != null && node.Sensor.Parameters.Count > 0)
            ShowParameterForm(node.Sensor);
    }

    private void CelsiusMenuItem_Click(object sender, EventArgs e)
    {
        celsiusMenuItem.Checked = true;
        fahrenheitMenuItem.Checked = false;
        _unitManager.TemperatureUnit = TemperatureUnit.Celsius;
    }

    private void FahrenheitMenuItem_Click(object sender, EventArgs e)
    {
        celsiusMenuItem.Checked = false;
        fahrenheitMenuItem.Checked = true;
        _unitManager.TemperatureUnit = TemperatureUnit.Fahrenheit;
    }

    private void ResetMinMaxMenuItem_Click(object sender, EventArgs e)
    {
        _computer.Accept(new SensorVisitor(delegate(ISensor sensorClick)
        {
            sensorClick.ResetMin();
            sensorClick.ResetMax();
        }));
    }

    private void ExpandAllNodes_Click(object sender, EventArgs e)
    {
        treeView.ExpandAll();

        foreach (var node in treeView.AllNodes)
        {
            if (node.Tag is IExpandPersistNode expandPersistNode)
            {
                expandPersistNode.Expanded = true;
            }
        }
    }

    private void CollapseAllNodes_Click(object sender, EventArgs e)
    {
        treeView.CollapseAll();

        foreach (var node in treeView.AllNodes)
        {
            if (node.Tag is IExpandPersistNode expandPersistNode)
            {
                expandPersistNode.Expanded = false;
            }
        }
    }

    private void resetPlotMenuItem_Click(object sender, EventArgs e)
    {
        ConfirmClearGraphHistory(this, async () =>
        {
            bool cleared = false;
            await _applicationLifecycle.RunExclusiveAsync(() =>
            {
                if (!_computer.IsOpen)
                    return;

                _computer.ClearSensorHistories();
                AdvanceHistoryCheckpoint(DateTime.UtcNow);
                cleared = true;
            });
            if (IsShutdownPending || IsDisposed)
                return;

            if (cleared)
                SaveConfiguration();
            else
                MessageBox.Show(this, "Hardware is busy. Graph history was kept.", "Clear Graph History",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    internal static void ConfirmClearGraphHistory(IWin32Window owner, Action clearHistory)
    {
        if (MessageBox.Show(owner,
                "Clear the in-memory graph history for every sensor? Logged CSV files will be kept.",
                "Clear Graph History", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        clearHistory();
    }

    private void MainForm_MoveOrResize(object sender, EventArgs e)
    {
        if (WindowState == FormWindowState.Minimized)
            return;

        Rectangle b = WindowState == FormWindowState.Maximized ? RestoreBounds : Bounds;
        _settings.SetValue("mainForm.Location.X", b.X);
        _settings.SetValue("mainForm.Location.Y", b.Y);
        _settings.SetValue("mainForm.Width", b.Width);
        _settings.SetValue("mainForm.Height", b.Height);
        _settings.SetValue("mainForm.Maximized", WindowState == FormWindowState.Maximized);
    }

    private void ResetClick(object sender, EventArgs e)
    {
        BeginHardwareReset();
    }

    private void TreeView_MouseMove(object sender, MouseEventArgs e)
    {
        _selectionDragging &= (e.Button & MouseButtons.Left) > 0;
        if (_selectionDragging)
        {
            // Over empty area GetNodeAt returns null and assigning it would clear the whole
            // selection mid-drag; keep the last hovered row selected instead.
            TreeNodeAdv hit = treeView.GetNodeAt(e.Location);
            if (hit != null)
                treeView.SelectedNode = hit;
        }
    }

    private void TreeView_MouseDown(object sender, MouseEventArgs e)
    {
        // Swipe-select must not start on Ctrl/Shift-modified presses or on a press over an
        // already-selected row, otherwise a 1-pixel drag collapses a multi-selection to one node.
        _selectionDragging = e.Button == MouseButtons.Left &&
                             (ModifierKeys & (Keys.Control | Keys.Shift)) == Keys.None &&
                             treeView.GetNodeAt(e.Location)?.IsSelected != true;
    }

    private void TreeView_MouseUp(object sender, MouseEventArgs e)
    {
        _selectionDragging = false;
    }

    private void TreeView_SizeChanged(object sender, EventArgs e)
    {
        // Keep a stable native-width gutter for the vertical scrollbar. The themed indicator now
        // mirrors the real scrollbar instead of collapsing it to zero, so sizing columns against
        // the full control width would create a horizontal scrollbar as soon as vertical overflow
        // appears. Reserving the gutter at all times also prevents a visible column-width jump.
        int newWidth = GetSensorTreeColumnViewportWidth();
        for (int i = 1; i < treeView.Columns.Count; i++)
        {
            if (treeView.Columns[i].IsVisible)
                newWidth -= treeView.Columns[i].Width;
        }
        treeView.Columns[0].Width = newWidth;
    }

    private int GetSensorTreeColumnViewportWidth()
    {
        return Math.Max(0, treeView.ClientSize.Width - System.Windows.Forms.SystemInformation.VerticalScrollBarWidth);
    }

    private void TreeView_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Space:
                // Only a plain Space is the plot-toggle verb. Leave Alt+Space (window system menu),
                // Ctrl+Space and Shift+Space (selection) to the framework so they are neither
                // suppressed nor mistaken for a toggle.
                if (e.Modifiers != Keys.None)
                    return;

                // Plain Space is always consumed here so Aga's NodeCheckBox never sees it: with the
                // graph hidden that blocks an invisible selection-wide Plot change, and with it shown
                // the batched toggle below replaces N per-node toggles (and N recomputes) with one.
                if (plotMenuItem.Checked)
                    TogglePlotForSelectedSensors();

                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            case Keys.Delete:
            {
                List<SensorNode> selectedSensorNodes = GetSelectedSensorNodes(null);
                if (selectedSensorNodes.Count > 0)
                {
                    SetSensorNodesVisible(selectedSensorNodes, false);
                    e.Handled = true;
                }

                return;
            }
            case Keys.Apps:
            case Keys.F10 when e.Shift:
            {
                TreeNodeAdv selectedNode = treeView.SelectedNode;
                if (selectedNode != null)
                {
                    // Scroll a selection that was navigated off-screen back into view first, so the
                    // menu anchors to the actual row instead of clamped client-area coordinates.
                    treeView.EnsureVisible(selectedNode);
                    Rectangle bounds = treeView.GetNodeBoundsInClient(selectedNode);
                    int x = Math.Max(0, Math.Min(bounds.Left, treeView.ClientSize.Width));
                    int y = Math.Max(0, Math.Min(bounds.Bottom, treeView.ClientSize.Height));
                    ShowNodeContextMenu(selectedNode, new Point(x, y));
                    e.Handled = true;
                }

                return;
            }
        }

        if (treeView.SelectedNode != null)
        {
            switch (e.KeyCode)
            {
                case Keys.Right:
                    if (treeView.SelectedNode.Tag is IExpandPersistNode expandPersistNodeR)
                    {
                        expandPersistNodeR.Expanded = true;
                    }
                    return;
                case Keys.Left:
                    if (treeView.SelectedNode.Tag is IExpandPersistNode expandPersistNodeL)
                    {
                        expandPersistNodeL.Expanded = false;
                    }
                    return;
            }
        }
    }

    private void TreeView_ColumnWidthChanged(TreeColumn column)
    {
        if (_updatingSensorTreeLayout)
            return;

        int changedIndex = treeView.Columns.IndexOf(column);
        if (changedIndex == 1) _baseValueColumnWidth = UiScale.BaseFromScaled(column.Width, _uiTextScalePercent);
        else if (changedIndex == 2) _baseMinColumnWidth = UiScale.BaseFromScaled(column.Width, _uiTextScalePercent);
        else if (changedIndex == 3) _baseMaxColumnWidth = UiScale.BaseFromScaled(column.Width, _uiTextScalePercent);

        int index = treeView.Columns.IndexOf(column);
        int columnsWidth = 0;
        foreach (TreeColumn treeColumn in treeView.Columns)
        {
            if (treeColumn.IsVisible)
                columnsWidth += treeColumn.Width;
        }

        int nextColumnIndex = index + 1;
        while (nextColumnIndex < treeView.Columns.Count && treeView.Columns[nextColumnIndex].IsVisible == false)
            nextColumnIndex++;

        if (nextColumnIndex < treeView.Columns.Count) {
            int diff = GetSensorTreeColumnViewportWidth() - columnsWidth;
            treeView.Columns[nextColumnIndex].Width = Math.Max(20, treeView.Columns[nextColumnIndex].Width + diff);
        }
    }

    private void ServerInterfacePortMenuItem_Click(object sender, EventArgs e)
    {
        using InterfacePortForm form = new(this);
        form.ShowDialog(this);
    }

    private void AuthWebServerMenuItem_Click(object sender, EventArgs e)
    {
        using AuthForm form = new(this);
        form.ShowDialog(this);
    }

    private void perSessionFileRotationMenuItem_Click(object sender, EventArgs e)
    {
        dailyFileRotationMenuItem.Checked = false;
        perSessionFileRotationMenuItem.Checked = true;
        _logger.FileRotationMethod = LoggerFileRotation.PerSession;
        _settings.SetValue("logger.fileRotation", (int)LoggerFileRotation.PerSession);
    }

    private void dailyFileRotationMenuItem_Click(object sender, EventArgs e)
    {
        dailyFileRotationMenuItem.Checked = true;
        perSessionFileRotationMenuItem.Checked = false;
        _logger.FileRotationMethod = LoggerFileRotation.Daily;
        _settings.SetValue("logger.fileRotation", (int)LoggerFileRotation.Daily);
    }
}

// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using LibreHardwareMonitor.Hardware.Battery;
using LibreHardwareMonitor.Hardware.Controller.AeroCool;
using LibreHardwareMonitor.Hardware.Controller.AquaComputer;
using LibreHardwareMonitor.Hardware.Controller.Arctic;
using LibreHardwareMonitor.Hardware.Controller.Heatmaster;
using LibreHardwareMonitor.Hardware.Controller.MSI;
using LibreHardwareMonitor.Hardware.Controller.Nzxt;
using LibreHardwareMonitor.Hardware.Controller.Razer;
using LibreHardwareMonitor.Hardware.Controller.TBalancer;
using LibreHardwareMonitor.Hardware.Cpu;
using LibreHardwareMonitor.Hardware.Gpu;
using LibreHardwareMonitor.Hardware.Memory;
using LibreHardwareMonitor.Hardware.Motherboard;
using LibreHardwareMonitor.Hardware.Network;
using LibreHardwareMonitor.Hardware.PowerMonitor;
using LibreHardwareMonitor.Hardware.Psu.Corsair;
using LibreHardwareMonitor.Hardware.Psu.Msi;
using LibreHardwareMonitor.Hardware.Storage;
using LibreHardwareMonitor.KernelDriver;

namespace LibreHardwareMonitor.Hardware;

/// <summary>
/// Stores all hardware groups and decides which devices should be enabled and updated.
/// </summary>
public class Computer : IComputer
{
    internal const int MaxConfigurationBuildAttempts = 4;

    private readonly HardwareGroupRegistry _registry;
    private readonly List<IGroup> _groups;
    private readonly object _lock;
    private readonly OpenDependencies _openDependencies;
    private readonly ISettings _settings;
    private readonly HashSet<string> _enablingCategories = new();

    private bool _batteryEnabled;
    private bool _closing;
    private bool _controllerEnabled;
    private bool _cpuEnabled;
    private int _enabledChangeVersion;
    private int _lifecycleVersion;
    private bool _gpuEnabled;
    private bool _powerMonitorEnabled;
    private bool _memoryEnabled;
    private bool _motherboardEnabled;
    private bool _networkEnabled;
    private bool _open;
    private bool _opening;
    private bool _psuEnabled;
    private bool _resetting;
    private bool _switchingDriver;
    private SMBios _smbios;
    private bool _storageEnabled;

    /// <summary>
    /// Creates a new <see cref="IComputer" /> instance with basic initial <see cref="Settings" />.
    /// </summary>
    public Computer()
        : this(null, OpenDependencies.Default)
    {
    }

    /// <summary>
    /// Creates a new <see cref="IComputer" /> instance with additional <see cref="ISettings" />.
    /// </summary>
    /// <param name="settings">Computer settings that will be transferred to each <see cref="IHardware" />.</param>
    public Computer(ISettings settings)
        : this(settings, OpenDependencies.Default)
    {
    }

    internal Computer(ISettings settings, OpenDependencies openDependencies)
    {
        _settings = settings ?? new Settings();
        _openDependencies = openDependencies ?? throw new ArgumentNullException(nameof(openDependencies));
        _registry = new HardwareGroupRegistry(() => HardwareAdded, () => HardwareRemoved);
        _groups = _registry.Groups;
        _lock = _registry.SyncRoot;
    }

    /// <inheritdoc />
    public event HardwareEventHandler HardwareAdded;

    /// <inheritdoc />
    public event HardwareEventHandler HardwareRemoved;

    /// <inheritdoc />
    public IList<IHardware> Hardware
    {
        get
        {
            lock (_lock)
            {
                List<IHardware> list = new();

                foreach (IGroup group in _groups)
                    list.AddRange(group.Hardware);

                return list;
            }
        }
    }

    /// <inheritdoc />
    public bool IsBatteryEnabled
    {
        get { return _batteryEnabled; }
        set
        {
            if (!ShouldApplyEnabledChange(nameof(IsBatteryEnabled), value, ref _batteryEnabled))
                return;

            if (value)
            {
                EnableGroups(nameof(IsBatteryEnabled), ref _batteryEnabled, add => add(CreateRuntimeGroup(() => new BatteryGroup(_settings))));
                return;
            }
            else
            {
                _registry.RemoveType<BatteryGroup>();
            }

            CommitEnabledChange(value, ref _batteryEnabled);
        }
    }

    /// <inheritdoc />
    public bool IsControllerEnabled
    {
        get { return _controllerEnabled; }
        set
        {
            if (!ShouldApplyEnabledChange(nameof(IsControllerEnabled), value, ref _controllerEnabled))
                return;

            if (value)
            {
                EnableGroups(nameof(IsControllerEnabled), ref _controllerEnabled, add =>
                {
                    add(CreateRuntimeGroup(() => new TBalancerGroup(_settings)));
                    add(CreateRuntimeGroup(() => new HeatmasterGroup(_settings)));
                    add(CreateRuntimeGroup(() => new AquaComputerGroup(_settings)));
                    add(CreateRuntimeGroup(() => new AeroCoolGroup(_settings)));
                    add(CreateRuntimeGroup(() => new NzxtGroup(_settings)));
                    add(CreateRuntimeGroup(() => new RazerGroup(_settings)));
                    add(CreateRuntimeGroup(() => new ArcticGroup(_settings)));
                    add(CreateRuntimeGroup(() => new MsiGroup(_settings)));
                });
                return;
            }
            else
            {
                _registry.RemoveType<TBalancerGroup>();
                _registry.RemoveType<HeatmasterGroup>();
                _registry.RemoveType<AquaComputerGroup>();
                _registry.RemoveType<AeroCoolGroup>();
                _registry.RemoveType<NzxtGroup>();
                _registry.RemoveType<RazerGroup>();
                _registry.RemoveType<ArcticGroup>();
                _registry.RemoveType<MsiGroup>();
            }

            CommitEnabledChange(value, ref _controllerEnabled);
        }
    }

    /// <inheritdoc />
    public bool IsCpuEnabled
    {
        get { return _cpuEnabled; }
        set
        {
            if (!ShouldApplyEnabledChange(nameof(IsCpuEnabled), value, ref _cpuEnabled))
                return;

            if (value)
            {
                EnableGroups(nameof(IsCpuEnabled), ref _cpuEnabled, add => add(CreateRuntimeGroup(() => new CpuGroup(_settings))));
                return;
            }
            else
                _registry.RemoveType<CpuGroup>();

            CommitEnabledChange(value, ref _cpuEnabled);
        }
    }

    /// <inheritdoc />
    public bool IsGpuEnabled
    {
        get { return _gpuEnabled; }
        set
        {
            if (!ShouldApplyEnabledChange(nameof(IsGpuEnabled), value, ref _gpuEnabled))
                return;

            if (value)
            {
                EnableGroups(nameof(IsGpuEnabled), ref _gpuEnabled, add =>
                {
                    add(CreateRuntimeGroup(() => new AmdGpuGroup(_settings)));
                    add(CreateRuntimeGroup(() => new NvidiaGroup(_settings)));

                    if (_cpuEnabled)
                        add(CreateRuntimeGroup(() => new IntelGpuGroup(GetIntelCpus(), _settings)));
                });
                return;
            }
            else
            {
                _registry.RemoveType<AmdGpuGroup>();
                _registry.RemoveType<NvidiaGroup>();
                _registry.RemoveType<IntelGpuGroup>();
            }

            CommitEnabledChange(value, ref _gpuEnabled);
        }
    }

    /// <inheritdoc />
    public bool IsPowerMonitorEnabled
    {
        get { return _powerMonitorEnabled; }
        set
        {
            if (!ShouldApplyEnabledChange(nameof(IsPowerMonitorEnabled), value, ref _powerMonitorEnabled))
                return;

            if (value)
            {
                EnableGroups(nameof(IsPowerMonitorEnabled), ref _powerMonitorEnabled, add => add(CreateRuntimeGroup(() => new PowerMonitorGroup(_settings))));
                return;
            }
            else
                _registry.RemoveType<PowerMonitorGroup>();

            CommitEnabledChange(value, ref _powerMonitorEnabled);
        }
    }

    /// <inheritdoc />
    public bool IsMemoryEnabled
    {
        get { return _memoryEnabled; }
        set
        {
            if (!ShouldApplyEnabledChange(nameof(IsMemoryEnabled), value, ref _memoryEnabled))
                return;

            if (value)
            {
                EnableGroups(nameof(IsMemoryEnabled), ref _memoryEnabled, add => add(CreateRuntimeGroup(() => new MemoryGroup(_smbios, _settings))));
                return;
            }
            else
                _registry.RemoveType<MemoryGroup>();

            CommitEnabledChange(value, ref _memoryEnabled);
        }
    }

    /// <inheritdoc />
    public bool IsMotherboardEnabled
    {
        get { return _motherboardEnabled; }
        set
        {
            if (!ShouldApplyEnabledChange(nameof(IsMotherboardEnabled), value, ref _motherboardEnabled))
                return;

            if (value)
            {
                EnableGroups(nameof(IsMotherboardEnabled), ref _motherboardEnabled, add => add(CreateRuntimeGroup(() => new MotherboardGroup(_smbios, _settings))));
                return;
            }
            else
                _registry.RemoveType<MotherboardGroup>();

            CommitEnabledChange(value, ref _motherboardEnabled);
        }
    }

    /// <inheritdoc />
    public bool IsNetworkEnabled
    {
        get { return _networkEnabled; }
        set
        {
            if (!ShouldApplyEnabledChange(nameof(IsNetworkEnabled), value, ref _networkEnabled))
                return;

            if (value)
            {
                EnableGroups(nameof(IsNetworkEnabled), ref _networkEnabled, add => add(CreateRuntimeGroup(() => new NetworkGroup(_settings))));
                return;
            }
            else
                _registry.RemoveType<NetworkGroup>();

            CommitEnabledChange(value, ref _networkEnabled);
        }
    }

    /// <inheritdoc />
    public bool IsPsuEnabled
    {
        get { return _psuEnabled; }
        set
        {
            if (!ShouldApplyEnabledChange(nameof(IsPsuEnabled), value, ref _psuEnabled))
                return;

            if (value)
            {
                EnableGroups(nameof(IsPsuEnabled), ref _psuEnabled, add =>
                {
                    add(CreateRuntimeGroup(() => new CorsairPsuGroup(_settings)));
                    add(CreateRuntimeGroup(() => new MsiPsuGroup(_settings)));
                });
                return;
            }
            else
            {
                _registry.RemoveType<CorsairPsuGroup>();
                _registry.RemoveType<MsiPsuGroup>();
            }

            CommitEnabledChange(value, ref _psuEnabled);
        }
    }

    /// <inheritdoc />
    public bool IsStorageEnabled
    {
        get { return _storageEnabled; }
        set
        {
            if (!ShouldApplyEnabledChange(nameof(IsStorageEnabled), value, ref _storageEnabled))
                return;

            if (value)
            {
                EnableGroups(nameof(IsStorageEnabled), ref _storageEnabled, add => add(CreateRuntimeGroup(() => new StorageGroup(_settings))));
                return;
            }
            else
                _registry.RemoveType<StorageGroup>();

            CommitEnabledChange(value, ref _storageEnabled);
        }
    }

    private void EnableGroups(string option, ref bool enabled, Action<Action<IGroup>> addGroups)
    {
        int lifecycleVersion;
        lock (_lock)
        {
            if (enabled || !_enablingCategories.Add(option))
                return;

            lifecycleVersion = _lifecycleVersion;
        }

        var attemptedGroups = new List<IGroup>();
        try
        {
            EnsureEnableLifecycle(lifecycleVersion);
            addGroups(group =>
            {
                if (group == null)
                    return;

                lock (_lock)
                {
                    if (_groups.Contains(group))
                        return;
                }

                try
                {
                    EnsureEnableLifecycle(lifecycleVersion);
                }
                catch
                {
                    // Construction completed after the owning generation ended.
                    Exception ignored = null;
                    HardwareGroupRegistry.CaptureFailure(group.Close, ref ignored);
                    throw;
                }

                // Add publishes membership before subscriptions and callbacks,
                // so own the group even when registration itself throws.
                attemptedGroups.Add(group);
                _registry.Add(group);
                EnsureEnableLifecycle(lifecycleVersion);
            });

            lock (_lock)
            {
                EnsureEnableLifecycle(lifecycleVersion);
                CommitEnabledChange(true, ref enabled);
            }
        }
        catch
        {
            for (int i = attemptedGroups.Count - 1; i >= 0; i--)
            {
                try
                {
                    _registry.Remove(attemptedGroups[i]);
                }
                catch
                {
                    // Preserve the enable failure and drain every owned group.
                }
            }

            throw;
        }
        finally
        {
            lock (_lock)
                _enablingCategories.Remove(option);
        }
    }

    private void EnsureEnableLifecycle(int lifecycleVersion)
    {
        lock (_lock)
        {
            if (!_open || _opening || _closing || _resetting || lifecycleVersion != _lifecycleVersion)
                throw new InvalidOperationException("Hardware lifecycle changed while enabling a category.");
        }
    }

    private IGroup CreateRuntimeGroup<T>(Func<T> createGroup) where T : IGroup
    {
        return _openDependencies.CreateRuntimeGroup != null
            ? _openDependencies.CreateRuntimeGroup(typeof(T))
            : createGroup();
    }

    private bool ShouldApplyEnabledChange(string option, bool value, ref bool enabled)
    {
        lock (_lock)
        {
            if (value == enabled || _enablingCategories.Contains(option))
                return false;

            if (!_open || _opening || _closing || _resetting)
            {
                // Lifecycle callbacks may request the next configuration, but
                // they must not mutate the group set being opened or drained.
                enabled = value;
                unchecked
                {
                    _enabledChangeVersion++;
                }

                return false;
            }

            return true;
        }
    }

    private void CommitEnabledChange(bool value, ref bool enabled)
    {
        lock (_lock)
        {
            if (value == enabled)
                return;

            enabled = value;
            unchecked
            {
                _enabledChangeVersion++;
            }
        }
    }

    /// <summary>
    /// Contains computer information table read in accordance with <see href="https://www.dmtf.org/standards/smbios">System Management BIOS (SMBIOS) Reference Specification</see>.
    /// </summary>
    public SMBios SMBios
    {
        get
        {
            if (!_open)
                throw new InvalidOperationException("SMBIOS cannot be accessed before opening.");

            return _smbios;
        }
    }

    //// <inheritdoc />
    public string GetReport()
    {
        lock (_lock)
        {
            using StringWriter w = new(CultureInfo.InvariantCulture);

            w.WriteLine();
            w.WriteLine(nameof(LibreHardwareMonitor) + " Report");
            w.WriteLine();

            Version version = typeof(Computer).Assembly.GetName().Version;

            NewSection(w);
            w.Write("Version: ");
            w.WriteLine(version.ToString());
            w.WriteLine();

            NewSection(w);
            w.Write("Common Language Runtime: ");
            w.WriteLine(Environment.Version.ToString());
            w.Write("Operating System: ");
            w.WriteLine(Environment.OSVersion.ToString());
            w.Write("Process Type: ");
            w.WriteLine(IntPtr.Size == 4 ? "32-Bit" : "64-Bit");
            w.WriteLine();

            NewSection(w);
            w.WriteLine("Sensors");
            w.WriteLine();

            var hardwareSnapshots = new Dictionary<IGroup, IReadOnlyList<IHardware>>(_groups.Count);
            foreach (IGroup group in _groups)
                hardwareSnapshots.Add(group, group.Hardware);

            foreach (IGroup group in _groups)
            {
                foreach (IHardware hardware in hardwareSnapshots[group])
                    ReportHardwareSensorTree(hardware, w, string.Empty);
            }

            w.WriteLine();

            NewSection(w);
            w.WriteLine("Parameters");
            w.WriteLine();

            foreach (IGroup group in _groups)
            {
                foreach (IHardware hardware in hardwareSnapshots[group])
                    ReportHardwareParameterTree(hardware, w, string.Empty);
            }

            w.WriteLine();

            foreach (IGroup group in _groups)
            {
                string report = group.GetReport();
                if (!string.IsNullOrEmpty(report))
                {
                    NewSection(w);
                    w.Write(report);
                }

                foreach (IHardware hardware in hardwareSnapshots[group])
                    ReportHardware(hardware, w);
            }

            return w.ToString();
        }
    }

    /// <summary>
    /// Triggers the <see cref="IVisitor.VisitComputer" /> method for the given observer.
    /// </summary>
    /// <param name="visitor">Observer who call to devices.</param>
    public void Accept(IVisitor visitor)
    {
        if (visitor == null)
            throw new ArgumentNullException(nameof(visitor));

        visitor.VisitComputer(this);
    }

    /// <summary>
    /// Triggers the <see cref="IElement.Accept" /> method with the given visitor for each device in each group.
    /// </summary>
    /// <param name="visitor">Observer who call to devices.</param>
    public void Traverse(IVisitor visitor)
    {
        lock (_lock)
        {
            // Use a for-loop instead of foreach to avoid a collection modified exception after sleep, even though everything is under a lock.
            for (int i = 0; i < _groups.Count; i++)
            {
                IGroup group = _groups[i];
                IReadOnlyList<IHardware> hardware = group.Hardware;

                for (int j = 0; j < hardware.Count; j++)
                    hardware[j].Accept(visitor);
            }
        }
    }

    /// <summary>
    /// Gets whether this computer has an open hardware session.
    /// </summary>
    public bool IsOpen
    {
        get
        {
            lock (_lock)
                return _open;
        }
    }

    /// <summary>
    /// If hasn't been opened before, opens <see cref="SMBios" />, the shared <see cref="HardwareDriver" /> session and triggers the private <see cref="AddGroups" /> method
    /// depending on which categories are enabled.
    /// </summary>
    public void Open()
    {
        lock (_lock)
        {
            if (_switchingDriver)
                return;
        }

        Open(false);
    }

    private void Open(bool requireDriver)
    {
        lock (_lock)
        {
            if (_open || _opening || _closing)
                return;

            _opening = true;
        }

        bool sessionOpened = false;

        try
        {
            _smbios = _openDependencies.CreateSmbios();

            // A failed session open releases its own partial resources.
            _openDependencies.OpenSession(this);
            sessionOpened = true;

            if (requireDriver)
                _openDependencies.RequireDriver();

            for (int attempt = 0; attempt < MaxConfigurationBuildAttempts; attempt++)
            {
                int enabledChangeVersion;
                lock (_lock)
                    enabledChangeVersion = _enabledChangeVersion;

                AddGroups();

                lock (_lock)
                {
                    if (enabledChangeVersion == _enabledChangeVersion)
                    {
                        // Publish the completed generation and leave the
                        // lifecycle guard in one transition. A later setter
                        // must take the normal live-mutation path.
                        _open = true;
                        _opening = false;
                        return;
                    }
                }

                if (attempt + 1 < MaxConfigurationBuildAttempts)
                    _registry.RemoveGroups();
            }

            throw new InvalidOperationException(
                $"Hardware configuration did not stabilize after {MaxConfigurationBuildAttempts} build attempts.");
        }
        catch
        {
            // Rollback is deliberately best-effort so a cleanup failure cannot
            // replace the exception that made Open fail.
            try
            {
                RollbackOpen(sessionOpened);
            }
            catch
            {
                // Preserve the original exception.
            }

            throw;
        }
        finally
        {
            lock (_lock)
                _opening = false;
        }
    }

    private void RollbackOpen(bool closeSession)
    {
        List<IGroup> groups;

        lock (_lock)
        {
            groups = new List<IGroup>(_groups);
            _groups.Clear();
            _open = false;
            _smbios = null;

            foreach (IGroup group in groups)
                _registry.Detach(group);
        }

        for (int i = groups.Count - 1; i >= 0; i--)
        {
            IGroup group = groups[i];

            NotifyHardwareRemovedDuringRollback(group);

            try
            {
                group.Close();
            }
            catch
            {
                // Keep rolling back the remaining owners.
            }
        }

        if (closeSession)
        {
            try
            {
                _openDependencies.CloseSession();
            }
            catch
            {
                // The original Open exception remains authoritative.
            }
        }
    }

    private void NotifyHardwareRemovedDuringRollback(IGroup group)
    {
        IReadOnlyList<IHardware> hardware;

        try
        {
            hardware = group.Hardware;
        }
        catch
        {
            return;
        }

        if (hardware == null)
            return;

        int count;

        try
        {
            count = hardware.Count;
        }
        catch
        {
            return;
        }

        for (int i = 0; i < count; i++)
        {
            IHardware item;

            try
            {
                item = hardware[i];
            }
            catch
            {
                continue;
            }

            HardwareEventHandler handlers = HardwareRemoved;
            if (handlers == null)
                continue;

            foreach (HardwareEventHandler handler in handlers.GetInvocationList())
            {
                try
                {
                    handler(item);
                }
                catch
                {
                    // A consumer must not prevent remaining cleanup.
                }
            }
        }
    }

    private void AddGroups()
    {
        if (_openDependencies.AddGroups != null)
        {
            _openDependencies.AddGroups(_registry.Add);
            return;
        }

        if (_motherboardEnabled)
            _registry.Add(new MotherboardGroup(_smbios, _settings));

        if (_cpuEnabled)
            _registry.Add(new CpuGroup(_settings));

        if (_memoryEnabled)
            _registry.Add(new MemoryGroup(_smbios, _settings));

        if (_gpuEnabled)
        {
            _registry.Add(new AmdGpuGroup(_settings));
            _registry.Add(new NvidiaGroup(_settings));

            if (_cpuEnabled)
                _registry.Add(new IntelGpuGroup(GetIntelCpus(), _settings));
        }

        if (_powerMonitorEnabled)
            _registry.Add(new PowerMonitorGroup(_settings));

        if (_controllerEnabled)
        {
            _registry.Add(new TBalancerGroup(_settings));
            _registry.Add(new HeatmasterGroup(_settings));
            _registry.Add(new AquaComputerGroup(_settings));
            _registry.Add(new AeroCoolGroup(_settings));
            _registry.Add(new NzxtGroup(_settings));
            _registry.Add(new RazerGroup(_settings));
            _registry.Add(new ArcticGroup(_settings));
            _registry.Add(new MsiGroup(_settings));
        }

        if (_storageEnabled)
            _registry.Add(new StorageGroup(_settings));

        if (_networkEnabled)
            _registry.Add(new NetworkGroup(_settings));

        if (_psuEnabled)
        {
            _registry.Add(new CorsairPsuGroup(_settings));
            _registry.Add(new MsiPsuGroup(_settings));
        }

        if (_batteryEnabled)
            _registry.Add(new BatteryGroup(_settings));
    }

    private static void NewSection(TextWriter writer)
    {
        for (int i = 0; i < 8; i++)
            writer.Write("----------");

        writer.WriteLine();
        writer.WriteLine();
    }

    private static int CompareSensor(ISensor a, ISensor b)
    {
        int c = a.SensorType.CompareTo(b.SensorType);
        if (c == 0)
            return a.Index.CompareTo(b.Index);

        return c;
    }

    private static void ReportHardwareSensorTree(IHardware hardware, TextWriter w, string space)
    {
        w.WriteLine("{0}|", space);
        w.WriteLine("{0}+- {1} ({2})", space, hardware.Name, hardware.Identifier);

        ISensor[] sensors = hardware.Sensors;
        Array.Sort(sensors, CompareSensor);

        foreach (ISensor sensor in sensors)
            w.WriteLine("{0}|  +- {1,-14} : {2,8:G6} {3,8:G6} {4,8:G6} ({5})", space, sensor.Name, sensor.Value, sensor.Min, sensor.Max, sensor.Identifier);

        foreach (IHardware subHardware in hardware.SubHardware)
            ReportHardwareSensorTree(subHardware, w, "|  ");
    }

    private static void ReportHardwareParameterTree(IHardware hardware, TextWriter w, string space)
    {
        w.WriteLine("{0}|", space);
        w.WriteLine("{0}+- {1} ({2})", space, hardware.Name, hardware.Identifier);

        ISensor[] sensors = hardware.Sensors;
        Array.Sort(sensors, CompareSensor);

        foreach (ISensor sensor in sensors)
        {
            string innerSpace = space + "|  ";
            if (sensor.Parameters.Count > 0)
            {
                w.WriteLine("{0}|", innerSpace);
                w.WriteLine("{0}+- {1} ({2})", innerSpace, sensor.Name, sensor.Identifier);

                foreach (IParameter parameter in sensor.Parameters)
                {
                    string innerInnerSpace = innerSpace + "|  ";
                    w.WriteLine("{0}+- {1} : {2}", innerInnerSpace, parameter.Name, string.Format(CultureInfo.InvariantCulture, "{0} : {1}", parameter.DefaultValue, parameter.Value));
                }
            }
        }

        foreach (IHardware subHardware in hardware.SubHardware)
            ReportHardwareParameterTree(subHardware, w, "|  ");
    }

    private static void ReportHardware(IHardware hardware, TextWriter w)
    {
        string hardwareReport = hardware.GetReport();
        if (!string.IsNullOrEmpty(hardwareReport))
        {
            NewSection(w);
            w.Write(hardwareReport);
        }

        foreach (IHardware subHardware in hardware.SubHardware)
            ReportHardware(subHardware, w);
    }

    /// <summary>
    /// Writes each open sensor's in-memory history into settings without closing hardware.
    /// A restart, autosave, or session-end checkpoint can then resume the graph. No-op unless
    /// discovery has finished and hardware is not opening, closing, or resetting.
    /// </summary>
    /// <returns>Whether the histories were written. If not, the settings can still hold what an earlier call wrote.</returns>
    public bool PersistSensorHistories()
    {
        return VisitSensorHistories(sensor => sensor.PersistHistory());
    }

    /// <summary>Clears graph history on open devices, including temporarily inactive readings.</summary>
    public void ClearSensorHistories()
    {
        VisitSensorHistories(sensor => sensor.ClearValues());
    }

    /// <summary>
    /// Fills the unsaved end of each graph from chronological UTC readings keyed by sensor
    /// identifier. Only call after opening hardware. Live readings and extrema are unchanged.
    /// </summary>
    /// <param name="histories">The readings after the checkpoint. One that is not a number marks a time without readings.</param>
    /// <param name="sessionStartUtc">When this session began. Only earlier readings count.</param>
    /// <param name="checkpointUtc">When an earlier session last saved the graphs. They are complete until then, also where a sensor recorded its last point long before.</param>
    public void RestoreSensorHistories(IReadOnlyDictionary<string, IReadOnlyList<SensorValue>> histories, DateTime sessionStartUtc, DateTime checkpointUtc)
    {
        if (histories == null)
            throw new ArgumentNullException(nameof(histories));
        if (sessionStartUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("The session start must be UTC.", nameof(sessionStartUtc));
        if (checkpointUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("The checkpoint must be UTC.", nameof(checkpointUtc));

        VisitSensorHistories(sensor =>
        {
            if (histories.TryGetValue(sensor.Identifier.ToString(), out IReadOnlyList<SensorValue> readings))
                sensor.RestoreHistory(readings, sessionStartUtc, checkpointUtc);
        });
    }

    private bool VisitSensorHistories(Action<Sensor> visit)
    {
        IHardware[] roots;
        lock (_lock)
        {
            if (!_open || _opening || _closing || _resetting)
                return false;

            List<IHardware> list = new();
            foreach (IGroup group in _groups)
            {
                IReadOnlyList<IHardware> hardware;
                try
                {
                    hardware = group.Hardware;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Sensor history snapshot skipped a group: " + ex);
                    continue;
                }

                if (hardware == null)
                    continue;

                for (int i = 0; i < hardware.Count; i++)
                {
                    if (hardware[i] != null)
                        list.Add(hardware[i]);
                }
            }

            roots = list.ToArray();
        }

        foreach (IHardware hardware in roots)
            VisitHardwareHistories(hardware, visit);

        return true;
    }

    private static void VisitHardwareHistories(IHardware hardware, Action<Sensor> visit)
    {
        if (hardware == null)
            return;

        ISensor[] sensors = null;
        try
        {
            sensors = hardware is Hardware device ? device.GetHistorySensors() : hardware.Sensors;
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Sensor history snapshot skipped a device: " + ex);
        }

        if (sensors != null)
        {
            foreach (ISensor sensor in sensors)
            {
                if (sensor is not Sensor concrete)
                    continue;

                try
                {
                    visit(concrete);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Sensor history operation failed: " + ex);
                }
            }
        }

        IHardware[] children = null;
        try
        {
            children = hardware.SubHardware;
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Sensor history snapshot skipped sub-devices: " + ex);
        }

        if (children == null)
            return;

        foreach (IHardware child in children)
            VisitHardwareHistories(child, visit);
    }

    /// <summary>
    /// If opened before, removes all <see cref="IGroup" /> and releases this computer's <see cref="HardwareDriver" /> session.
    /// </summary>
    public void Close()
    {
        lock (_lock)
        {
            if (_switchingDriver)
                return;
        }

        CloseCore();
    }

    private void CloseCore()
    {
        lock (_lock)
        {
            if (!_open || _closing || _resetting)
                return;

            _closing = true;
            unchecked
            {
                _lifecycleVersion++;
            }
        }

        Exception firstFailure = null;
        try
        {
            HardwareGroupRegistry.CaptureFailure(_registry.RemoveGroups, ref firstFailure);
            HardwareGroupRegistry.CaptureFailure(_openDependencies.CloseSession, ref firstFailure);
        }
        finally
        {
            lock (_lock)
            {
                _smbios = null;
                _open = false;
                _closing = false;
            }
        }

        HardwareGroupRegistry.ThrowIfFailed(firstFailure);
    }

    /// <summary>
    /// Reopens the current computer session using the selected hardware driver. If the new driver cannot be opened, the previous driver and session are restored.
    /// Other lifecycle calls are ignored while the driver switches, as they are during <see cref="Open()" /> and <see cref="Reset" />.
    /// </summary>
    /// <param name="driverKind">The driver to open.</param>
    /// <exception cref="InvalidOperationException">The session cannot switch drivers or the requested driver cannot be opened.</exception>
    public void SwitchHardwareDriver(HardwareDriverKind driverKind)
    {
        if (driverKind is not HardwareDriverKind.Hawk and not HardwareDriverKind.PawnIo)
            throw new ArgumentOutOfRangeException(nameof(driverKind));

        if (driverKind == HardwareDriverKind.PawnIo && Software.OperatingSystem.IsUnix)
            throw new PlatformNotSupportedException("PawnIO requires Windows.");

        HardwareDriverKind previousKind;

        lock (_lock)
        {
            if (!_open || _opening || _closing || _resetting || _switchingDriver || _enablingCategories.Count > 0)
                throw new InvalidOperationException("The computer must have an open session to switch drivers.");

            previousKind = HardwareDriver.Kind;

            // If the requested driver is already in use, no action is needed.
            if (previousKind == driverKind)
                return;

            HardwareDriver.BeginComputerDriverSwitch(this);
            _switchingDriver = true;
        }

        try
        {
            bool previousDriverAvailable = HardwareDriver.IsCurrentDriverAvailable();

            try
            {
                CloseCore();

                HardwareDriver.SetComputerDriverKind(this, driverKind);
                Open(true);
            }
            catch (Exception switchError)
            {
                try
                {
                    HardwareDriver.SetComputerDriverKind(this, previousKind);
                    Open(previousDriverAvailable);
                }
                catch (Exception restoreError)
                {
                    throw new AggregateException("The driver switch and reopening the previous session failed.", switchError, restoreError);
                }

                throw;
            }
        }
        finally
        {
            HardwareDriver.EndComputerDriverSwitch();

            lock (_lock)
                _switchingDriver = false;
        }
    }

    /// <summary>
    /// If opened before, removes all <see cref="IGroup" /> and recreates it.
    /// </summary>
    public void Reset()
    {
        bool resetStarted = false;
        try
        {
            lock (_lock)
            {
                if (!_open || _closing || _resetting || _switchingDriver)
                    return;

                _resetting = true;
                unchecked
                {
                    _lifecycleVersion++;
                }
                resetStarted = true;
            }

            _registry.RemoveGroups();

            // Let a driver that could not be opened earlier try again.
            HardwareDriver.ResetFailedOpen();

            try
            {
                for (int attempt = 0; attempt < MaxConfigurationBuildAttempts; attempt++)
                {
                    int enabledChangeVersion;
                    lock (_lock)
                        enabledChangeVersion = _enabledChangeVersion;

                    AddGroups();

                    lock (_lock)
                    {
                        if (enabledChangeVersion == _enabledChangeVersion)
                        {
                            // Let subsequent setters mutate the stable group
                            // generation normally. The local flag prevents this
                            // Reset from clearing a newer reentrant Reset.
                            _resetting = false;
                            resetStarted = false;
                            return;
                        }
                    }

                    if (attempt + 1 < MaxConfigurationBuildAttempts)
                        _registry.RemoveGroups();
                }

                throw new InvalidOperationException(
                    $"Hardware configuration did not stabilize after {MaxConfigurationBuildAttempts} build attempts.");
            }
            catch
            {
                // A reset cannot restore already-closed groups, but it must not
                // leave a partial replacement set behind.
                try
                {
                    _registry.RemoveGroups();
                }
                catch
                {
                    // Preserve the replacement failure.
                }

                throw;
            }
        }
        finally
        {
            if (resetStarted)
            {
                lock (_lock)
                    _resetting = false;
            }
        }
    }

    private List<IntelCpu> GetIntelCpus()
    {
        lock (_lock)
        {
            IGroup existingCpuGroup = _groups.Find(x => x is CpuGroup);

            // Create a temporary cpu group if one has not been added.
            IGroup cpuGroup = existingCpuGroup ?? new CpuGroup(_settings);
            try
            {
                return cpuGroup.Hardware.Select(x => x as IntelCpu).ToList();
            }
            finally
            {
                if (existingCpuGroup == null)
                    cpuGroup.Close();
            }
        }
    }

    /// <summary>
    /// <see cref="Computer" /> specific additional settings passed to its <see cref="IHardware" />.
    /// </summary>
    private class Settings : ISettings
    {
        public bool Contains(string name)
        {
            return false;
        }

        public void SetValue(string name, string value)
        { }

        public string GetValue(string name, string value)
        {
            return value;
        }

        public void Remove(string name)
        { }
    }

    internal sealed class OpenDependencies
    {
        internal static readonly OpenDependencies Default = new(
            () => new SMBios(),
            HardwareDriver.OpenComputerSession,
            HardwareDriver.CloseComputerSession,
            null);

        /// <param name="createSmbios">Reads the SMBIOS tables.</param>
        /// <param name="openSession">Acquires the process-wide mutexes, op code buffer and kernel driver shared by all open computers. Must clean up after itself when it throws.</param>
        /// <param name="closeSession">Releases what <paramref name="openSession" /> acquired.</param>
        /// <param name="addGroups">Replaces hardware discovery in tests.</param>
        /// <param name="createRuntimeGroup">Replaces group creation for runtime category changes in tests.</param>
        /// <param name="requireDriver">Throws when the selected driver cannot be opened.</param>
        internal OpenDependencies(
            Func<SMBios> createSmbios,
            Action<Computer> openSession,
            Action closeSession,
            Action<Action<IGroup>> addGroups,
            Func<Type, IGroup> createRuntimeGroup = null,
            Action requireDriver = null)
        {
            CreateSmbios = createSmbios ?? throw new ArgumentNullException(nameof(createSmbios));
            OpenSession = openSession ?? throw new ArgumentNullException(nameof(openSession));
            CloseSession = closeSession ?? throw new ArgumentNullException(nameof(closeSession));
            AddGroups = addGroups;
            CreateRuntimeGroup = createRuntimeGroup;
            RequireDriver = requireDriver ?? RequireSelectedDriver;
        }

        internal Func<SMBios> CreateSmbios { get; }

        internal Action<Computer> OpenSession { get; }

        internal Action CloseSession { get; }

        internal Action RequireDriver { get; }

        internal Action<Action<IGroup>> AddGroups { get; }

        internal Func<Type, IGroup> CreateRuntimeGroup { get; }

        private static void RequireSelectedDriver()
        {
            IHardwareDriver driver = HardwareDriver.Instance;

            if (!driver.TryOpen())
                throw new InvalidOperationException($"Could not open the {driver.Name} driver.");
        }
    }
}

// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BlackSharp.Hardware.Abstractions.Events;
using BlackSharp.Hardware.Memory.Hardware;
using BlackSharp.Hardware.Memory.Provider;
using BlackSharp.Hardware.Memory.Reading;
using LibreHardwareMonitor.KernelDriver;

namespace LibreHardwareMonitor.Hardware.Memory;

internal class MemoryGroup : IGroup, IHardwareChanged
{
    private const int DiscoveryRetries = 4;
    private static readonly TimeSpan _discoveryRetryDelay = TimeSpan.FromSeconds(2.5);

    private readonly object _lock = new();
    private readonly Dictionary<string, DimmMemory> _dimms = new(StringComparer.OrdinalIgnoreCase);
    private readonly MemoryHardwareProvider _provider;
    private readonly CancellationTokenSource _retryCancellation = new();
    private readonly ISettings _settings;
    private volatile List<Hardware> _hardware;
    private Exception _lastException;
    private bool _disposed;

    public MemoryGroup(ISettings settings)
    {
        _settings = settings;

        _hardware = [new VirtualMemory(settings), new TotalMemory(settings)];

        try
        {
            var access = HardwareDriver.Instance.CreateMemory();
            if (access?.SMBus == null)
            {
                return;
            }

            _provider = new MemoryHardwareProvider(access, CreateProviderOptions());
            _provider.HardwareChanged += OnHardwareChanged;
        }
        catch (Exception ex)
        {
            _lastException = ex;
            return;
        }

        // The provider only looks for modules when it is asked to. Another program can hold the SMBus while this one starts, so ask again for a while.
        if (!DiscoverMemoryHardware())
            _ = RetryDiscoveryAsync(DiscoverMemoryHardware, DiscoveryRetries, _discoveryRetryDelay, _retryCancellation.Token);
    }

    public event HardwareEventHandler HardwareAdded;
    public event HardwareEventHandler HardwareRemoved;

    public IReadOnlyList<IHardware> Hardware => _hardware;

    public string GetReport()
    {
        StringBuilder report = new();
        report.AppendLine("Memory Report:");

        if (_lastException != null)
        {
            report.AppendLine($"Error while detecting memory: {_lastException.Message}");
        }

        foreach (Hardware hardware in _hardware)
        {
            report.AppendLine($"{hardware.Name} ({hardware.Identifier}):");
            report.AppendLine();
            report.AppendLine(hardware.GetReport());

            foreach (ISensor sensor in hardware.Sensors)
            {
                report.AppendLine($"{sensor.Name}: {sensor.Value?.ToString() ?? "No value"}");
            }
        }

        return report.ToString();
    }

    public void Close()
    {
        _retryCancellation.Cancel();

        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_provider != null)
            {
                _provider.HardwareChanged -= OnHardwareChanged;
            }
        }

        lock (_lock)
        {
            foreach (Hardware ram in _hardware)
            {
                ram.Close();
            }

            _dimms.Clear();
            _hardware = [];
        }
    }

    /// <summary>
    /// Turns off the package's DDR5 power chip (PMIC) telemetry, which is on by default. It writes measurement selectors on every refresh and takes any device that answers at
    /// SMBus address 0x40, 0x48 or 0x60 plus the slot number for a PMIC. Other devices use those addresses too: on a Kingston FURY kit the device at 0x61 is not a PMIC.
    /// </summary>
    internal static MemoryHardwareProviderOptions CreateProviderOptions()
    {
        return new MemoryHardwareProviderOptions
        {
            ReaderOptions = new MemoryReaderOptions { PMICTelemetryAccessMode = MemoryPMICTelemetryAccessMode.Disabled }
        };
    }

    /// <summary>
    /// Repeats a discovery that found nothing, a limited number of times.
    /// </summary>
    internal static async Task RetryDiscoveryAsync(Func<bool> discover, int retries, TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            for (int retry = 0; retry < retries; retry++)
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);

                if (discover())
                    return;
            }
        }
        catch (OperationCanceledException)
        {
            // The group closed.
        }
    }

    /// <returns>Whether discovery is finished: it found modules, or the group is closed.</returns>
    private bool DiscoverMemoryHardware()
    {
        try
        {
            lock (_lock)
            {
                if (_disposed || _provider == null)
                {
                    return true;
                }

                // Modules found by a retry arrive through OnHardwareChanged, which tells the subscribers. The loop only covers modules the provider already knew.
                var modules = _provider.DiscoverMemoryHardware();
                _lastException = null;

                foreach (MemoryHardware module in modules)
                {
                    AddDimm(module, false);
                }

                return modules.Count > 0;
            }
        }
        catch (Exception ex)
        {
            _lastException = ex;
            Debug.Assert(false, "Exception while detecting RAM: " + ex.Message);
            return false;
        }
    }

    private void OnHardwareChanged(object sender, HardwareChangedEventArgs<MemoryHardware> e)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            switch (e.ChangeType)
            {
                case HardwareChangeType.Added:
                    AddDimm(e.Hardware, true);
                    break;
                case HardwareChangeType.Removed:
                    RemoveDimm(e.Hardware.ID);
                    break;
            }
        }
    }

    private void AddDimm(MemoryHardware module, bool raiseEvent)
    {
        if (_dimms.ContainsKey(module.ID))
        {
            return;
        }

        int slot = DimmSensorCompatibility.GetSlot(module.Snapshot.Location.SPDAddress, module.Snapshot.Location.SlotIndex, _dimms.Values.Select(other => other.Slot));
        var dimm = new DimmMemory(module, slot, _settings);

        _dimms.Add(module.ID, dimm);
        _hardware = [.. _hardware, dimm];

        if (raiseEvent)
        {
            HardwareAdded?.Invoke(dimm);
        }
    }

    private void RemoveDimm(string hardwareId)
    {
        if (!_dimms.TryGetValue(hardwareId, out DimmMemory dimm))
        {
            return;
        }

        _dimms.Remove(hardwareId);
        _hardware = _hardware.FindAll(hardware => !ReferenceEquals(hardware, dimm));

        try
        {
            HardwareRemoved?.Invoke(dimm);
        }
        finally
        {
            dimm.Close();
        }
    }
}

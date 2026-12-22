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
    // The delay doubles each time, so the last try comes about two and a half minutes after the start. Other monitoring and lighting programs start with Windows too, and
    // read the same modules meanwhile.
    private const int DiscoveryRetries = 6;

    // Milliseconds. Only a scan waits this long. An update leaves the waiting to another thread.
    private const int BusTimeout = 2000;

    private static readonly TimeSpan _discoveryRetryDelay = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan _defaultMaximumReadingAge = TimeSpan.FromSeconds(10);

    private readonly object _lock = new();
    private readonly Dictionary<string, DimmMemory> _dimms = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _installedModules;
    private readonly TimeSpan _maximumReadingAge;
    private readonly MemoryHardwareProvider _provider;
    private readonly CancellationTokenSource _retryCancellation = new();
    private readonly ISettings _settings;
    private volatile List<Hardware> _hardware;
    private Exception _lastException;
    private bool _disposed;

    public MemoryGroup(SMBios smbios, ISettings settings) : this(settings, CountInstalledModules(smbios?.MemoryDevices), CreateProvider, _discoveryRetryDelay)
    { }

    internal MemoryGroup(ISettings settings, int installedModules, Func<MemoryHardwareProvider> createProvider, TimeSpan retryDelay, TimeSpan? maximumReadingAge = null)
    {
        _settings = settings;
        _installedModules = installedModules;
        _maximumReadingAge = maximumReadingAge ?? _defaultMaximumReadingAge;

        _hardware = [new VirtualMemory(settings), new TotalMemory(settings)];

        try
        {
            _provider = createProvider();
            if (_provider == null)
            {
                return;
            }

            _provider.HardwareChanged += OnHardwareChanged;
        }
        catch (Exception ex)
        {
            _lastException = ex;
            return;
        }

        // The provider only looks for modules when it is asked to, and leaves out a module that does not answer. Another program can use the SMBus while this one starts,
        // so ask again for a while.
        if (!DiscoverMemoryHardware())
            _ = RetryDiscoveryAsync(DiscoverMemoryHardware, DiscoveryRetries, retryDelay, _retryCancellation.Token);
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
    /// Counts the memory sockets that the firmware reports as filled. Zero means unknown.
    /// </summary>
    internal static int CountInstalledModules(IEnumerable<MemoryDevice> sockets) => sockets?.Count(socket => socket.Size > 0) ?? 0;

    private static MemoryHardwareProvider CreateProvider()
    {
        var access = HardwareDriver.Instance.CreateMemory();

        return access?.SMBus == null ? null : new MemoryHardwareProvider(access, CreateProviderOptions());
    }

    /// <summary>
    /// Repeats an unfinished discovery a limited number of times, and waits twice as long each time.
    /// </summary>
    internal static async Task RetryDiscoveryAsync(Func<bool> discover, int retries, TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            for (int retry = 0; retry < retries; retry++, delay += delay)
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

    /// <returns>Whether discovery is finished: it found every installed module, or any if their number is unknown, or the group is closed.</returns>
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

                // A scan takes about a second. If another program got the bus in the middle and kept it, the package would wait for minutes. So take the bus for the whole scan, or
                // leave the scan for later.
                if (!Mutexes.WaitSMBus(BusTimeout))
                {
                    _lastException = new TimeoutException("Another program is using the memory bus.");
                    return false;
                }

                try
                {
                    // The provider reports new modules through OnHardwareChanged, but not those of its first scan.
                    var modules = _provider.DiscoverMemoryHardware();
                    _lastException = null;

                    foreach (MemoryHardware module in modules)
                    {
                        AddDimm(module);
                    }
                }
                finally
                {
                    Mutexes.ReleaseSMBus();
                }

                return _dimms.Count >= Math.Max(1, _installedModules);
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
                    AddDimm(e.Hardware);
                    break;
                // While modules are missing from the list, the bus is busy and a known module can go unanswered too. It is still installed, and its next refresh brings it back.
                case HardwareChangeType.Removed when _dimms.Count >= _installedModules:
                    RemoveDimm(e.Hardware.ID);
                    break;
            }
        }
    }

    private void AddDimm(MemoryHardware module)
    {
        if (_dimms.ContainsKey(module.ID))
        {
            return;
        }

        int slot = DimmSensorCompatibility.GetSlot(module.Snapshot.Location.SPDAddress, module.Snapshot.Location.SlotIndex, _dimms.Values.Select(other => other.Slot));
        var dimm = new DimmMemory(module, slot, _settings, _maximumReadingAge);

        _dimms.Add(module.ID, dimm);
        _hardware = [.. _hardware, dimm];

        HardwareAdded?.Invoke(dimm);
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

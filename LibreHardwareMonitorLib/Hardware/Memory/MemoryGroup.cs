// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BlackSharp.Hardware.Abstractions.Events;
using BlackSharp.Hardware.Memory.Hardware;
using BlackSharp.Hardware.Memory.Provider;
using BlackSharp.Hardware.Memory.Reading;

namespace LibreHardwareMonitor.Hardware.Memory;

internal class MemoryGroup : IGroup, IHardwareChanged
{
    // The delay doubles each time, so the last try comes about two and a half minutes after the start. Other monitoring and lighting programs start with Windows too, and
    // read the same modules meanwhile.
    private const int DiscoveryRetries = 6;

    // Milliseconds. Only a scan waits this long. An update leaves the waiting to another thread.
    private const int BusTimeout = 2000;

    /// <summary>
    /// The time that <see cref="Close" /> gives a running read or scan to end. It is the limit for the whole group, however many modules it has. Threads that only wait for the bus leave at once.
    /// </summary>
    internal static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan _discoveryRetryDelay = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan _defaultMaximumReadingAge = TimeSpan.FromSeconds(10);

    private readonly object _lock = new();
    private readonly MemoryBus _bus;
    private readonly Dictionary<string, DimmMemory> _dimms = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _installedModules;
    private readonly MemoryHardwareProvider _provider;
    private readonly CancellationTokenSource _retryCancellation = new();
    private readonly ISettings _settings;
    private volatile List<Hardware> _hardware;
    private Exception _lastException;
    private bool _disposed;

    public MemoryGroup(SMBios smbios, ISettings settings) : this(settings, CountInstalledModules(smbios?.MemoryDevices), CreateProvider, _discoveryRetryDelay)
    { }

    internal MemoryGroup(ISettings settings, int installedModules, Func<MemoryBus, MemoryHardwareProvider> createProvider, TimeSpan retryDelay, TimeSpan? maximumReadingAge = null, Func<TimeSpan> clock = null)
    {
        _settings = settings;
        _installedModules = installedModules;

        _hardware = [new VirtualMemory(settings), new TotalMemory(settings)];
        _bus = new MemoryBus(maximumReadingAge ?? _defaultMaximumReadingAge, clock);

        try
        {
            _provider = createProvider(_bus);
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

            if (hardware is IReadingStatus status)
                report.AppendLine($"Reading: {status.ReadingState}, {status.ReadingAge?.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) ?? "unknown"} seconds old");

            foreach (ISensor sensor in hardware.Sensors)
            {
                report.AppendLine($"{sensor.Name}: {sensor.Value?.ToString() ?? "No value"}");
            }
        }

        return report.ToString();
    }

    /// <summary>
    /// Closes the group. This takes at most <see cref="CloseTimeout" /> and the time that the modules need to save their history. A read or scan that is not done by then goes on alone. Its
    /// result is not used, and it closes the lock and the driver when it ends. If an update is just publishing, its handlers of sensor events finish first. So they must not wait for this
    /// thread.
    /// </summary>
    public void Close()
    {
        List<Hardware> closing;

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

            closing = _hardware;
            _hardware = [];
            _dimms.Clear();
        }

        try
        {
            _retryCancellation.Cancel();

            foreach (Hardware ram in closing)
            {
                ram.Close();
            }
        }
        finally
        {
            _bus.Close(CloseTimeout);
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

    internal static MemoryHardwareProvider CreateProvider(MemoryBus bus)
    {
        var access = bus.OpenDriver().CreateMemory();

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
            // A scan takes about a second. If another program got the bus in the middle and kept it, the package would wait for minutes. So take the bus for the whole scan, or leave
            // the scan for later. Closing the group must not wait for a scan, so this holds no lock of the group.
            TimeSpan startedAt = _bus.Now;
            bool hadBus = _bus.TryUse(_provider.DiscoverMemoryHardware, BusTimeout, out IReadOnlyList<MemoryHardware> modules);

            _lastException = hadBus ? null : new TimeoutException("The memory bus is in use by another program or by a read that has not ended.");
            foreach (MemoryHardware module in modules ?? [])
                AddDimm(module, startedAt);

            lock (_lock)
                return _disposed || _dimms.Count >= Math.Max(1, _installedModules);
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
        // A scan returns the new modules too, and they are added when it has left the bus.
        if (e.ChangeType != HardwareChangeType.Removed)
            return;

        lock (_lock)
        {
            // While modules are missing from the list, the bus is busy and a known module can go unanswered too. It is still installed, and its next refresh brings it back.
            if (_disposed || _dimms.Count < _installedModules)
                return;
        }

        RemoveDimm(e.Hardware.ID);
    }

    private void AddDimm(MemoryHardware module, TimeSpan scannedAt)
    {
        DimmMemory dimm;

        lock (_lock)
        {
            if (_disposed || _dimms.ContainsKey(module.ID))
            {
                return;
            }

            int slot = DimmSensorCompatibility.GetSlot(module.Snapshot.Location.SPDAddress, module.Snapshot.Location.SlotIndex, _dimms.Values.Select(other => other.Slot));
            dimm = new DimmMemory(module, slot, _settings, _bus, scannedAt);

            _dimms.Add(module.ID, dimm);
            _hardware = [.. _hardware, dimm];
        }

        HardwareAdded?.Invoke(dimm);
    }

    private void RemoveDimm(string hardwareId)
    {
        DimmMemory dimm;

        lock (_lock)
        {
            if (!_dimms.TryGetValue(hardwareId, out dimm))
            {
                return;
            }

            _dimms.Remove(hardwareId);
            _hardware = _hardware.FindAll(hardware => !ReferenceEquals(hardware, dimm));
        }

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

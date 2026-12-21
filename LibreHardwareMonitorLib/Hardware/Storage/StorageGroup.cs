// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using BlackSharp.Hardware.Storage.Monitoring;
using LibreHardwareMonitor.KernelDriver;
using DeviceHost = LibreHardwareMonitor.KernelDriver.Hawk.DeviceHost;
using StorageBackend = BlackSharp.Hardware.Storage.Storage;
using StorageDisk = BlackSharp.Hardware.Storage.Devices.StorageDevice;

namespace LibreHardwareMonitor.Hardware.Storage;

/// <summary>
/// The storage hardware group facade. Discovery (subscribe-before-enumerate with buffered
/// synchronous changes), change application (diff/coalesce/close/notify), and
/// close/unsubscribe-retry mechanics live in the internal collaborators of
/// <see cref="StorageGroupLifecycle" />; this type keeps the constructors, the
/// <see cref="IGroup" /> / <see cref="IHardwareChanged" /> surface, and the settings field, and
/// delegates the mechanics without behavior change.
/// </summary>
internal class StorageGroup : IGroup, IHardwareChanged
{
    private static readonly IReadOnlyList<IHardware> EmptyHardware = Array.AsReadOnly(Array.Empty<IHardware>());

    private readonly StorageGroupLifecycle _lifecycle;
    private readonly ISettings _settings;

    public event HardwareEventHandler HardwareAdded;
    public event HardwareEventHandler HardwareRemoved;

    public StorageGroup(ISettings settings)
    {
        _settings = settings;

        // Null unless HAWK is selected; PawnIO and driverless sessions read disks without a kernel driver.
        DeviceHost deviceHost = HardwareDriver.GetStorageDeviceHost();

        _lifecycle = new StorageGroupLifecycle(settings,
                                               () => GetDisks(deviceHost),
                                               handler => StorageBackend.DevicesChanged += handler,
                                               handler => StorageBackend.DevicesChanged -= handler,
                                               (storage, hardwareSettings) => CreateStorageDevice(storage, hardwareSettings, deviceHost),
                                               () => HardwareAdded,
                                               () => HardwareRemoved);
    }

    internal StorageGroup
    (
        ISettings settings,
        Func<List<StorageDisk>> getDisks,
        Action<EventHandler<StorageDevicesChangedEventArgs>> subscribeDevicesChanged,
        Action<EventHandler<StorageDevicesChangedEventArgs>> unsubscribeDevicesChanged,
        Func<StorageDisk, ISettings, StorageDevice> createStorageDevice = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _lifecycle = new StorageGroupLifecycle(settings,
                                               getDisks,
                                               subscribeDevicesChanged,
                                               unsubscribeDevicesChanged,
                                               createStorageDevice,
                                               () => HardwareAdded,
                                               () => HardwareRemoved);
    }

    public IReadOnlyList<IHardware> Hardware => _lifecycle?.Hardware ?? EmptyHardware;

    public void Close() => _lifecycle?.Close();

    private static StorageDevice CreateStorageDevice(StorageDisk storage, ISettings settings, DeviceHost deviceHost)
    {
        // Disks that arrive through a change event were probed without the kernel driver. Read
        // them again with it, because sensors are only created for values that are present now.
        if (storage.SmartAttributes.Count == 0 && deviceHost != null && deviceHost.TryAcquire(out DeviceHost.Lease lease))
        {
            using (lease)
                StorageBackend.Refresh(storage, true, lease.Driver);
        }

        return new StorageDevice(storage, settings, deviceHost);
    }

    private static List<StorageDisk> GetDisks(DeviceHost deviceHost)
    {
        if (deviceHost == null || !deviceHost.TryAcquire(out DeviceHost.Lease lease))
            return StorageBackend.GetDisks();

        using (lease)
            return StorageBackend.GetDisks(lease.Driver);
    }

    public string GetReport() => null;
}

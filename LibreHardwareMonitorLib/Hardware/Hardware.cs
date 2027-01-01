// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace LibreHardwareMonitor.Hardware;

/// <summary>
/// Object representing a component of the computer.
/// <para>
/// Individual information can be read from the <see cref="Sensors"/>.
/// </para>
/// </summary>
public abstract class Hardware : IHardware
{
    protected readonly HashSet<ISensor> _active = new();
    // A temporarily unavailable reading can return on the same sensor instance. Keep its
    // history reachable for clear and checkpoint operations while it is absent from Sensors.
    private List<Sensor> _historySensors;
    protected readonly string _name;
    protected readonly ISettings _settings;
    private string _customName;

    /// <summary>
    /// Creates a new <see cref="Hardware"/> instance based on the data provided.
    /// </summary>
    /// <param name="name">Component name.</param>
    /// <param name="identifier">Identifier that will be assigned to the device. Based on <see cref="Identifier"/></param>
    /// <param name="settings">Additional settings passed by the <see cref="IComputer"/>.</param>
    protected Hardware(string name, Identifier identifier, ISettings settings)
    {
        _settings = settings;
        _name = name;
        Identifier = identifier;
        _customName = settings.GetValue(new Identifier(Identifier, "name").ToString(), name);
    }

    /// <summary>
    /// Event triggered when <see cref="Hardware"/> is closing.
    /// </summary>
    public event HardwareEventHandler Closing;

    /// <inheritdoc />
    public abstract HardwareType HardwareType { get; }

    /// <inheritdoc />
    public Identifier Identifier { get; }

    /// <inheritdoc />
    public string Name
    {
        get { return _customName; }
        set
        {
            string identifier = new Identifier(Identifier, "name").ToString();

            if (!string.IsNullOrEmpty(value))
            {
                _customName = value;
                _settings.SetValue(identifier, value);
            }
            else
            {
                _customName = _name;
                _settings.Remove(identifier);
            }
        }
    }

    /// <inheritdoc />
    public virtual IHardware Parent
    {
        get { return null; }
    }

    /// <inheritdoc />
    public virtual IDictionary<string, string> Properties => new SortedDictionary<string, string>();

    /// <inheritdoc />
    public virtual ISensor[] Sensors
    {
        get { return _active.ToArray(); }
    }

    /// <inheritdoc />
    public virtual IHardware[] SubHardware
    {
        get { return Array.Empty<IHardware>(); }
    }

    /// <inheritdoc />
    public virtual string GetReport()
    {
        return null;
    }

    /// <inheritdoc />
    public abstract void Update();

    /// <summary>
    /// Marks this device's built-in sensor readings unavailable after a failed update.
    /// Keeps extrema and completed history; child devices are handled independently.
    /// </summary>
    public void InvalidateSensorValues()
    {
        foreach (ISensor sensor in Sensors)
        {
            if (sensor is Sensor reading)
                reading.InvalidateValue();
        }
    }

    /// <inheritdoc />
    public void Accept(IVisitor visitor)
    {
        if (visitor == null)
            throw new ArgumentNullException(nameof(visitor));

        visitor.VisitHardware(this);
    }

    /// <inheritdoc />
    public virtual void Traverse(IVisitor visitor)
    {
        foreach (ISensor sensor in _active)
            sensor.Accept(visitor);
    }

    /// <inheritdoc />
    protected virtual void ActivateSensor(ISensor sensor)
    {
        if (_active.Add(sensor))
            SensorAdded?.Invoke(sensor);
    }

    /// <inheritdoc />
    protected virtual void DeactivateSensor(ISensor sensor)
    {
        if (_active.Remove(sensor))
            SensorRemoved?.Invoke(sensor);
    }

    internal void RegisterHistorySensor(Sensor sensor)
    {
        List<Sensor> sensors = LazyInitializer.EnsureInitialized(ref _historySensors);
        lock (sensors)
            sensors.Add(sensor);
    }

    internal Sensor[] GetHistorySensors()
    {
        List<Sensor> sensors = Volatile.Read(ref _historySensors);
        if (sensors == null)
            return Array.Empty<Sensor>();

        lock (sensors)
            return sensors.ToArray();
    }

    /// <inheritdoc />
    public virtual void Close()
    {
        foreach (Sensor sensor in GetHistorySensors())
            sensor.PersistHistory();

        Closing?.Invoke(this);
    }

#pragma warning disable 67
    public event SensorEventHandler SensorAdded;

    public event SensorEventHandler SensorRemoved;
#pragma warning restore 67
}

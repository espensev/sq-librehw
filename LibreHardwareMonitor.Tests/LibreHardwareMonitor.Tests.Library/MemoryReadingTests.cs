// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using BlackSharp.Hardware.Memory.Access;
using BlackSharp.Hardware.Memory.Hardware;
using BlackSharp.Hardware.Memory.Provider;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Memory;
using Xunit;
using static LibreHardwareMonitor.Tests.SimulatedMemory;

namespace LibreHardwareMonitor.Tests;

/// <summary>
/// What counts as a reading of a module: a new one counts once, a held one is only shown, and one of more than ten seconds counts for nothing. These tests set the clock themselves.
/// </summary>
[Collection(MemoryBusLockCollection.Name)]
public sealed class MemoryReadingTests : IDisposable
{
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(10);

    private readonly MemoryGroup _group;
    private readonly SimulatedMemory _memory = new();
    private readonly DimmMemory _module;
    private readonly Sensor _temperature;
    private long _now = TimeSpan.FromDays(1).Ticks;
    private long _step;

    public MemoryReadingTests()
    {
        // Every look at the clock can put it forward, as a wait would.
        _group = _memory.CreateGroup(clock: () => TimeSpan.FromTicks(Interlocked.Add(ref _now, _step) - _step));
        _module = Modules(_group.Hardware)[0];
        _temperature = TemperatureOf(_module);
        _temperature.ValuesTimeWindow = TimeSpan.FromHours(1);
        _temperature.ClearValues();
        _temperature.ResetMin();
        _temperature.ResetMax();
    }

    public void Dispose()
    {
        _group.Close();
        _memory.Dispose();
    }

    [Fact]
    public void HistoryPointAfterADropout_NeedsFourNewReadings()
    {
        ReadAt(40, times: 4);
        Assert.Equal([40f], History());

        ReadAt(40, times: 3);
        DropOut();
        Assert.Null(_temperature.Value);

        ReadAt(60, times: 3);
        Assert.Equal([40f], History());

        ReadAt(60, times: 1);
        Assert.Equal([40f, 60f], History());
        Assert.Equal(40f, _temperature.Min);
        Assert.Equal(60f, _temperature.Max);
    }

    [Fact]
    public void HeldReading_AddsNoSample()
    {
        ReadAt(40, times: 3);
        Assert.Equal(ReadingState.Fresh, _module.ReadingState);

        using (new OtherProgram(_memory))
        {
            _memory.Temperature = 44;
            for (int i = 1; i <= 9; i++)
            {
                PutForward(1);
                _module.Update();
                Assert.Equal(40f, _temperature.Value);
                Assert.Equal(ReadingState.Held, _module.ReadingState);
                Assert.Equal(TimeSpan.FromSeconds(i), _module.ReadingAge);
            }

            Assert.Empty(History());
            Assert.Contains("Reading: Held, 9.0 seconds old", _group.GetReport());
        }

        // One update takes the reading of the other thread or a newer one, never both.
        WaitForTheOtherThread();
        _module.Update();
        Assert.Equal(ReadingState.Fresh, _module.ReadingState);
        Assert.Equal([41f], History());
    }

    [Theory]
    [InlineData(9, 0, 0.5)]   // The reading is valid when the update starts. So the update waits 20 milliseconds, and the reading expires meanwhile.
    [InlineData(11, 0.9, 5)] // No update ran for a while. So the update waits for a new reading as long as it may.
    public void ReadingThatExpiresBeforeItIsPublished_CountsForNothing(int secondsOld, double leastWait, double longestWait)
    {
        ReadAt(40, times: 3);

        using (new OtherProgram(_memory))
        {
            _module.Update();
            _memory.Temperature = 99;
        }

        WaitForTheOtherThread();

        using (new OtherProgram(_memory))
        {
            PutForward(secondsOld);
            _step = TimeSpan.FromSeconds(2).Ticks;
            var watch = Stopwatch.StartNew();
            _module.Update();
            _step = 0;

            Assert.InRange(watch.Elapsed.TotalSeconds, leastWait, longestWait);
            Assert.Null(_temperature.Value);
            Assert.Equal(ReadingState.Expired, _module.ReadingState);
            Assert.Empty(History());
            Assert.Equal(40f, _temperature.Min);
            Assert.Equal(40f, _temperature.Max);
            _memory.Temperature = 60;
        }

        WaitForTheOtherThread();
        ReadAt(60, times: 3);
        Assert.Empty(History());
        ReadAt(60, times: 1);
        Assert.Equal([60f], History());
        Assert.Equal(60f, _temperature.Max);
    }

    [Fact]
    public void ScanThatHangs_ShowsItsModulesWithoutAValue()
    {
        long now = 0;
        _memory.WhenReading = () => Interlocked.Add(ref now, TimeSpan.FromSeconds(11).Ticks);
        MemoryGroup group = _memory.CreateGroup(clock: () => TimeSpan.FromTicks(Interlocked.Read(ref now)));
        _memory.WhenReading = null;

        try
        {
            DimmMemory module = Modules(group.Hardware)[0];
            Sensor temperature = TemperatureOf(module);

            Assert.Equal(ReadingState.Expired, module.ReadingState);
            Assert.Null(temperature.Value);
            Assert.Null(temperature.Min);
            Assert.Null(temperature.Max);

            module.Update();
            Assert.Equal(ReadingState.Fresh, module.ReadingState);
            Assert.Equal(33f, temperature.Value);
        }
        finally
        {
            group.Close();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ModuleWithoutAnAnswer_KeepsItsLastReadingForAsLongAsOnABusyBus(bool packageReportsIt)
    {
        ReadAt(40, times: 3);
        _memory.AnswersTemperature = () => packageReportsIt ? throw new InvalidOperationException("Simulated failure.") : false;

        PutForward(9);
        _module.Update();
        Assert.Equal(40f, _temperature.Value);
        Assert.Equal(ReadingState.Held, _module.ReadingState);
        Assert.Empty(History());

        PutForward(2);
        _module.Update();
        Assert.Null(_temperature.Value);
        Assert.Equal(ReadingState.Expired, _module.ReadingState);
        Assert.Equal(TimeSpan.FromSeconds(11), _module.ReadingAge);
        Assert.Contains(_module.Sensors, IsTemperature);

        _memory.AnswersTemperature = () => true;
        ReadAt(60, times: 3);
        Assert.Equal(60f, _temperature.Value);
        Assert.Equal(ReadingState.Fresh, _module.ReadingState);
        Assert.Empty(History());
    }

    /// <summary>
    /// The library relies on both. If this test fails after an update of the package, look at <c>DimmMemory.HasAnswered</c>.
    /// </summary>
    [Fact]
    public void Package_CallsARefreshWithoutAnAnswerASuccess()
    {
        var provider = new MemoryHardwareProvider((IMemoryHardwareAccess)_memory, MemoryGroup.CreateProviderOptions());
        MemoryHardware module = provider.DiscoverMemoryHardware()[0];
        Assert.Equal(33, module.Snapshot.VolatileData.TemperatureCelsius);

        _memory.AnswersTemperature = () => false;
        module.Refresh();
        Assert.True(module.LastRefreshSucceeded);
        Assert.True(module.Snapshot.VolatileData.HasThermalSensor);
        Assert.Null(module.Snapshot.VolatileData.TemperatureCelsius);

        _memory.AnswersTemperature = () => throw new InvalidOperationException("Simulated failure.");
        module.Refresh();
        Assert.False(module.LastRefreshSucceeded);
    }

    [Fact]
    public void WaitsOfAllModules_ShareOneSecond()
    {
        // The waiting is real here, so the clock must run too.
        var watch = Stopwatch.StartNew();
        TimeSpan ahead = TimeSpan.Zero;
        MemoryGroup group = _memory.CreateGroup(clock: () => watch.Elapsed + ahead);
        try
        {
            DimmMemory[] modules = Modules(group.Hardware);
            Assert.Equal([33f, 33f], Update(modules));
            ahead = TimeSpan.FromSeconds(11);

            using (new OtherProgram(_memory))
            {
                TimeSpan start = watch.Elapsed;
                Assert.Equal([null, null], Update(modules));

                // One second for the first module and 20 milliseconds for the other.
                Assert.InRange((watch.Elapsed - start).TotalSeconds, 0.9, 1.8);
            }
        }
        finally
        {
            group.Close();
        }
    }

    private float[] History() => _temperature.Values.Select(value => value.Value).ToArray();

    private void PutForward(int seconds) => Interlocked.Add(ref _now, TimeSpan.FromSeconds(seconds).Ticks);

    private void ReadAt(int temperature, int times)
    {
        _memory.Temperature = temperature;
        for (int i = 0; i < times; i++)
        {
            PutForward(1);
            _module.Update();
            Assert.Equal(temperature, _temperature.Value);
        }
    }

    /// <summary>
    /// Keeps the bus until the last reading has expired.
    /// </summary>
    private void DropOut()
    {
        using (new OtherProgram(_memory))
        {
            _module.Update();
            PutForward(11);
            _module.Update();
            _memory.Temperature = 60;
        }

        WaitForTheOtherThread();
    }

    /// <summary>
    /// Waits until the thread of the module has read it and left the bus.
    /// </summary>
    private void WaitForTheOtherThread() => Assert.True(SpinWait.SpinUntil(() => !_module.IsReadingElsewhere, _patience), "The module was not read.");
}

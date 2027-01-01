// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Diagnostics;
using System.Threading;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Psu.Corsair;
using Xunit;
using static LibreHardwareMonitor.Tests.CorsairPsuTestFixture;

namespace LibreHardwareMonitor.Tests;

[CollectionDefinition("Corsair PSU mutex", DisableParallelization = true)]
public sealed class CorsairPsuMutexCollection;

[Collection("Corsair PSU mutex")]
public sealed class CorsairPsuAccessTests : IDisposable
{
    private readonly string _mutexName = $@"Local\LibreHardwareMonitor.CorsairPsuTests.{Guid.NewGuid():N}";

    public CorsairPsuAccessTests() => Mutexes.Open(_mutexName);

    public void Dispose() => Mutexes.Close();

    [Fact]
    public void DiscoveryUpdateAndProperties_ExcludeOtherMonitorForEntireTransaction()
    {
        var device = new TestDevice("shared-psu") { OnAccess = AssertOtherMonitorCannotEnter };
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            hardware.Update();
            Assert.NotEmpty(hardware.Properties);

            Assert.Equal(3, device.Streams.Count);
            Assert.All(device.Streams, stream =>
            {
                Assert.True(stream.IsDisposed);
                Assert.InRange(stream.ReadTimeout, 1, 250);
                Assert.InRange(stream.WriteTimeout, 1, 250);
            });
            Assert.True(OtherMonitorCanEnter(1000));
        }
        finally
        {
            hardware.Close();
        }
    }

    [Theory]
    [InlineData("discovery")]
    [InlineData("update")]
    [InlineData("properties")]
    public void MissingMutex_PerformsNoDeviceIoAndRecoversWithPrivateMutex(string operation)
    {
        var device = new TestDevice("missing-mutex-psu") { NumericValue = 20 };
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            hardware.Update();
            Assert.All(hardware.Sensors, sensor => Assert.NotNull(sensor.Value));
            int streamCount = device.Streams.Count;
            int accessCount = 0;
            device.OnAccess = () => accessCount++;
            Mutexes.Close();
            try
            {
                if (operation == "discovery")
                {
                    var group = new CorsairPsuGroup(new Settings(), [device]);
                    try
                    {
                        Assert.Empty(group.Hardware);
                        Assert.Contains("Timed out waiting for Corsair PSU access", group.GetReport());
                        Assert.Contains(device.DevicePath, group.GetReport());
                    }
                    finally { group.Close(); }
                }
                else if (operation == "update")
                {
                    hardware.Update();
                    Assert.All(hardware.Sensors, sensor => Assert.Null(sensor.Value));
                }
                else
                    Assert.Empty(hardware.Properties);

                Assert.Equal(0, accessCount);
                Assert.Equal(streamCount, device.Streams.Count);
            }
            finally { Mutexes.Open(_mutexName); }

            device.OnAccess = AssertOtherMonitorCannotEnter;
            if (operation == "discovery")
            {
                var recovered = new CorsairPsuGroup(new Settings(), [device]);
                try { Assert.Single(recovered.Hardware); }
                finally { recovered.Close(); }
            }
            else if (operation == "update")
            {
                hardware.Update();
                Assert.All(hardware.Sensors, sensor => Assert.NotNull(sensor.Value));
            }
            else
                Assert.NotEmpty(hardware.Properties);

            Assert.Equal(streamCount + 1, device.Streams.Count);
            Assert.All(device.Streams, stream => Assert.True(stream.IsDisposed));
            Assert.True(OtherMonitorCanEnter(1000));
        }
        finally { hardware.Close(); }
    }

    [Theory]
    [InlineData(Failure.OpenDenied)]
    [InlineData(Failure.ReadIo)]
    public void DiscoveryFailure_ReleasesSharedAccess(Failure failure)
    {
        var device = new TestDevice("failed-psu", failure) { OnAccess = AssertOtherMonitorCannotEnter };
        var group = new CorsairPsuGroup(new Settings(), [device]);
        try
        {
            Assert.Empty(group.Hardware);
            Assert.True(OtherMonitorCanEnter(1000));
            Assert.All(device.Streams, stream => Assert.True(stream.IsDisposed));
        }
        finally
        {
            group.Close();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PollingFailure_ReleasesSharedAccess(bool readProperties)
    {
        var device = new TestDevice("failed-poll") { OnAccess = AssertOtherMonitorCannotEnter };
        var hardware = new CorsairPsu(device, new Settings(), 0);
        try
        {
            device.Failure = Failure.OpenDenied;
            Assert.Throws<UnauthorizedAccessException>(() =>
            {
                if (readProperties)
                    _ = hardware.Properties;
                else
                    hardware.Update();
            });
            Assert.True(OtherMonitorCanEnter(1000));
        }
        finally
        {
            hardware.Close();
        }
    }

    [Theory]
    [InlineData("discovery")]
    [InlineData("update")]
    [InlineData("properties")]
    public void BusyMutex_PerformsNoDeviceIo(string operation)
    {
        // Short waits keep the test short. The usual ones are long, because another program can keep the lock for seconds.
        var device = new TestDevice("busy-psu");
        var hardware = new CorsairPsu(device, new Settings(), 0, lockWait: new CorsairPsu.LockWait(200, 100));
        try
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var otherMonitor = new Thread(() =>
            {
                using var mutex = new Mutex(false, _mutexName);
                Acquire(mutex);
                entered.Set();
                try { release.Wait(); }
                finally { mutex.ReleaseMutex(); }
            }) { IsBackground = true };
            otherMonitor.Start();
            try
            {
                Assert.True(entered.Wait(5000));
                if (operation == "discovery")
                {
                    var group = new CorsairPsuGroup(new Settings(), [device], lockWait: 200, lockWaitAfterMiss: 100);
                    try
                    {
                        Assert.Empty(group.Hardware);
                        Assert.Contains("access", group.GetReport(), StringComparison.OrdinalIgnoreCase);
                    }
                    finally { group.Close(); }
                }
                else if (operation == "update")
                    hardware.Update();
                else
                    Assert.Empty(hardware.Properties);

                Assert.Single(device.Streams);
            }
            finally
            {
                release.Set();
                Assert.True(otherMonitor.Join(5000));
            }
        }
        finally
        {
            hardware.Close();
        }
    }

    [Fact]
    public void LockKeptForASecond_StillGivesEveryReading()
    {
        // The Corsair service of SND-DESK keeps the lock for 1 to 2 s at a time while the processor is busy. A wait of 500 ms left the row without PSU values.
        var device = new TestDevice("patient-psu") { NumericValue = 20 };
        var hardware = new CorsairPsu(device, new Settings(), 0, () => device.Now);
        try
        {
            using var other = new OtherMonitor(_mutexName);
            other.LetGoAfter(900);

            hardware.Update();

            Assert.All(hardware.Sensors, sensor => Assert.NotNull(sensor.Value));
        }
        finally
        {
            hardware.Close();
        }
    }

    [Fact]
    public void LockKeptForASecond_LeavesThePropertiesEmpty()
    {
        // The window asks for the properties. It must not wait for as long as a poll does.
        var device = new TestDevice("impatient-psu");
        var hardware = new CorsairPsu(device, new Settings(), 0, () => device.Now);
        try
        {
            using var other = new OtherMonitor(_mutexName);
            other.LetGoAfter(1200);

            Assert.Empty(hardware.Properties);
        }
        finally
        {
            hardware.Close();
        }
    }

    [Fact]
    public void LockThatIsKept_CostsOneLongWaitAndShortOnesUntilItWasFree()
    {
        var device = new TestDevice("kept-psu") { NumericValue = 20 };
        var hardware = new CorsairPsu(device, new Settings(), 0, () => device.Now, new CorsairPsu.LockWait(2000, 50));
        try
        {
            using (var other = new OtherMonitor(_mutexName))
            {
                // The long wait gets nothing, and the short one after it neither.
                hardware.Update();
                hardware.Update();
                Assert.All(hardware.Sensors, sensor => Assert.Null(sensor.Value));

                // The lock is free after 800 ms. A long wait would get it. The wait is still the short one, and over before.
                other.LetGoAfter(800);
                hardware.Update();
                Assert.All(hardware.Sensors, sensor => Assert.Null(sensor.Value));
            }

            // The lock is free, so the poll reads, and the next one waits long again.
            hardware.Update();
            Assert.All(hardware.Sensors, sensor => Assert.NotNull(sensor.Value));

            using (var other = new OtherMonitor(_mutexName))
            {
                other.LetGoAfter(800);
                hardware.Update();
                Assert.All(hardware.Sensors, sensor => Assert.NotNull(sensor.Value));
            }
        }
        finally
        {
            hardware.Close();
        }
    }

    [Fact]
    public void LockKeptAtTheStart_IsWaitedForWithTheLongWait()
    {
        // Four short tries are over after 1.15 s, and the PSU would be missing until the next start.
        var device = new TestDevice("late-psu");
        using var other = new OtherMonitor(_mutexName);
        other.LetGoAfter(1600);

        var group = new CorsairPsuGroup(new Settings(), [device], lockWait: 3000, lockWaitAfterMiss: 100);
        try
        {
            Assert.Single(group.Hardware);
        }
        finally
        {
            group.Close();
        }
    }

    [Fact]
    public void LockKeptThroughTheStart_CostsOneLongWaitAndThreeShortOnes()
    {
        // The four tries share one wait: 1.9 s with the pauses between them. Four long waits would take 4.75 s.
        var device = new TestDevice("kept-at-start-psu");
        using var other = new OtherMonitor(_mutexName);
        var watch = Stopwatch.StartNew();

        var group = new CorsairPsuGroup(new Settings(), [device], lockWait: 1000, lockWaitAfterMiss: 50);
        try
        {
            Assert.Empty(group.Hardware);
            Assert.InRange(watch.ElapsedMilliseconds, 1000, 3300);
        }
        finally
        {
            group.Close();
        }
    }

    private void AssertOtherMonitorCannotEnter() => Assert.False(OtherMonitorCanEnter(0));

    private bool OtherMonitorCanEnter(int timeout)
    {
        bool acquired = false;
        var otherMonitor = new Thread(() =>
        {
            using var mutex = new Mutex(false, _mutexName);
            try { acquired = mutex.WaitOne(timeout); }
            catch (AbandonedMutexException) { acquired = true; }
            if (acquired)
                mutex.ReleaseMutex();
        }) { IsBackground = true };
        otherMonitor.Start();
        Assert.True(otherMonitor.Join(5000));
        return acquired;
    }

    private static void Acquire(Mutex mutex)
    {
        try { mutex.WaitOne(); }
        catch (AbandonedMutexException) { }
    }

    /// <summary>Another program that has the shared lock, and keeps it until it is told to let go.</summary>
    private sealed class OtherMonitor : IDisposable
    {
        private readonly ManualResetEventSlim _entered = new();
        private readonly ManualResetEventSlim _letGo = new();
        private readonly Thread _thread;
        private int _delay;

        public OtherMonitor(string mutexName)
        {
            _thread = new Thread(() =>
            {
                using var mutex = new Mutex(false, mutexName);
                Acquire(mutex);
                _entered.Set();
                try
                {
                    _letGo.Wait();
                    Thread.Sleep(Volatile.Read(ref _delay));
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }) { IsBackground = true };
            _thread.Start();
            Assert.True(_entered.Wait(5000));
        }

        /// <summary>Lets the lock go after the given time, counted from now.</summary>
        public void LetGoAfter(int milliseconds)
        {
            Volatile.Write(ref _delay, milliseconds);
            _letGo.Set();
        }

        public void Dispose()
        {
            _letGo.Set();
            Assert.True(_thread.Join(5000));
            _entered.Dispose();
            _letGo.Dispose();
        }
    }

    private sealed class Settings : ISettings
    {
        public bool Contains(string name) => false;
        public string GetValue(string name, string value) => value;
        public void SetValue(string name, string value) { }
        public void Remove(string name) { }
    }
}

// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using LibreHardwareMonitor.KernelDriver;

namespace LibreHardwareMonitor.Hardware.Memory;

/// <summary>
/// The memory bus as one <see cref="MemoryGroup" /> uses it: the lock that programs share for it, and the driver that reads the modules.
/// <para>
/// A read can hang in the driver, and nothing can stop it. So the lock and the driver stay open until the group has closed and its last read has ended. The thread that reads also releases
/// the lock.
/// </para>
/// </summary>
internal sealed class MemoryBus
{
    // Milliseconds. Most uses of the bus by other programs are shorter.
    private const int ShortWait = 20;

    // Milliseconds. All modules together get this time to wait for a new reading when they have no valid one. They get it again after the maximum age of a reading.
    private const int LongWait = 1000;

    private readonly Func<TimeSpan> _clock;
    private readonly ManualResetEvent _closing = new(false);
    private readonly Mutex _lock;
    private readonly TimeSpan _maximumReadingAge;
    private readonly object _syncRoot = new();
    private IDisposable _driverShare;
    private bool _isClosed;
    private bool _isReleased;
    private TimeSpan? _longWaitStart;
    private int _users = 1; // the group

    /// <param name="maximumReadingAge">How long a module can fall back on its last reading.</param>
    /// <param name="clock">A time that never goes back. Tests replace it.</param>
    public MemoryBus(TimeSpan maximumReadingAge, Func<TimeSpan> clock = null)
    {
        _maximumReadingAge = maximumReadingAge;
        _clock = clock ?? (() => TimeSpan.FromSeconds(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency));
        _lock = Mutexes.OpenSMBus();
    }

    public TimeSpan Now => _clock();

    /// <summary>
    /// Gets the current driver and keeps it open for the reads on this bus. The group asks once, before its first read.
    /// </summary>
    public IHardwareDriver OpenDriver()
    {
        _driverShare = HardwareDriver.Share(out IHardwareDriver driver);
        return driver;
    }

    public bool IsExpired(TimeSpan? readAt) => readAt == null || Now - readAt > _maximumReadingAge;

    /// <summary>
    /// Reads a module on this thread, if the bus comes free soon. An update of all devices waits meanwhile. So it waits at most one second for all modules together, however many there are,
    /// and 20 milliseconds more for each.
    /// </summary>
    /// <param name="read">Reads the module.</param>
    /// <param name="isExpired">Whether the module has no valid reading to fall back on, so that a longer wait is worth it.</param>
    /// <param name="result">What <paramref name="read" /> returned.</param>
    /// <returns>Whether the bus was free in time.</returns>
    public bool TryRead<T>(Func<T> read, bool isExpired, out T result) => TryUse(read, isExpired ? GetLongWait() : ShortWait, out result);

    /// <summary>
    /// Uses the bus on this thread.
    /// </summary>
    /// <returns>Whether the bus was free in time. It is never free once the group has closed.</returns>
    public bool TryUse<T>(Func<T> use, int millisecondsTimeout, out T result)
    {
        result = default;
        return TryEnter() && UseAndLeave(use, millisecondsTimeout, out result);
    }

    /// <summary>
    /// Waits for the bus on another thread, however long that takes, and uses it there.
    /// </summary>
    /// <returns>What <paramref name="use" /> returns, or the default value if the group closes first. Null if it has closed already: then no thread starts.</returns>
    public Task<T> UseLater<T>(Func<T> use)
    {
        if (!TryEnter())
            return null;

        try
        {
            return Task.Factory.StartNew(() => UseAndLeave(use, Timeout.Infinite, out T result) ? result : default, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        catch
        {
            Leave();
            throw;
        }
    }

    /// <summary>
    /// Refuses the bus from now on, and sends away the threads that wait for it. One that uses it gets the rest of the time to finish.
    /// </summary>
    /// <returns>Whether the lock and the driver are closed. If not, the last read closes them when it ends.</returns>
    public bool Close(TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        bool isFirst;

        lock (_syncRoot)
        {
            isFirst = !_isClosed;
            _isClosed = true;
            if (isFirst)
                _closing.Set();
        }

        if (isFirst)
            Leave();

        lock (_syncRoot)
        {
            while (!_isReleased)
            {
                TimeSpan rest = timeout - watch.Elapsed;
                if (rest <= TimeSpan.Zero || !Monitor.Wait(_syncRoot, rest))
                    break;
            }

            return _isReleased;
        }
    }

    private int GetLongWait()
    {
        lock (_syncRoot)
        {
            TimeSpan now = Now;
            if (_longWaitStart == null || now - _longWaitStart > _maximumReadingAge)
                _longWaitStart = now;

            return Math.Max(ShortWait, LongWait - (int)(now - _longWaitStart.Value).TotalMilliseconds);
        }
    }

    private bool TryEnter()
    {
        lock (_syncRoot)
        {
            if (_isClosed)
                return false;

            _users++;
            return true;
        }
    }

    private bool UseAndLeave<T>(Func<T> use, int millisecondsTimeout, out T result)
    {
        result = default;

        try
        {
            if (!Mutexes.WaitSMBus(_lock, millisecondsTimeout, _closing))
                return false;

            try
            {
                result = use();
                return true;
            }
            finally
            {
                _lock.ReleaseMutex();
            }
        }
        finally
        {
            Leave();
        }
    }

    private void Leave()
    {
        lock (_syncRoot)
        {
            if (--_users > 0)
                return;
        }

        // Closing a driver can take a while, so nobody waits for the lock of this object meanwhile.
        try
        {
            _driverShare?.Dispose();
        }
        finally
        {
            _lock?.Dispose();
            _closing.Dispose();

            lock (_syncRoot)
            {
                _isReleased = true;
                Monitor.PulseAll(_syncRoot);
            }
        }
    }
}

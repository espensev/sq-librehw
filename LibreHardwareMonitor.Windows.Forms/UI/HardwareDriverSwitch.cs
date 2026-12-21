// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Threading.Tasks;
using LibreHardwareMonitor.KernelDriver;

namespace LibreHardwareMonitor.Windows.Forms.UI;

/// <summary>
/// Runs one hardware driver change at a time, from the user's choice until the web server answers again.
/// A second choice made while the first one still asks, installs or switches is ignored, so it can neither start another installer
/// nor resume web requests in the middle of the first switch.
/// </summary>
internal sealed class HardwareDriverSwitch
{
    private readonly Func<Task> _pauseRequests;
    private readonly Action _resumeRequests;
    private readonly Func<Action, Task<bool>> _runExclusive;
    private readonly Action<HardwareDriverKind> _switchDriver;
    private readonly Action _startLogSession;

    internal HardwareDriverSwitch(
        Func<Task> pauseRequests,
        Action resumeRequests,
        Func<Action, Task<bool>> runExclusive,
        Action<HardwareDriverKind> switchDriver,
        Action startLogSession)
    {
        _pauseRequests = pauseRequests ?? throw new ArgumentNullException(nameof(pauseRequests));
        _resumeRequests = resumeRequests ?? throw new ArgumentNullException(nameof(resumeRequests));
        _runExclusive = runExclusive ?? throw new ArgumentNullException(nameof(runExclusive));
        _switchDriver = switchDriver ?? throw new ArgumentNullException(nameof(switchDriver));
        _startLogSession = startLogSession ?? throw new ArgumentNullException(nameof(startLogSession));
    }

    /// <summary>
    /// Raised when <see cref="IsActive" /> changes, on the thread that called <see cref="RunAsync" />.
    /// </summary>
    internal event Action StateChanged;

    internal bool IsActive { get; private set; }

    /// <summary>
    /// Switches to a driver. Call this on the UI thread.
    /// </summary>
    /// <param name="driverKind">The driver to use.</param>
    /// <param name="prepareAsync">Asks the user and installs what the driver needs. Returns whether to continue.</param>
    /// <returns>Whether the driver was switched.</returns>
    internal async Task<bool> RunAsync(HardwareDriverKind driverKind, Func<Task<bool>> prepareAsync)
    {
        if (IsActive)
            return false;

        SetActive(true);
        try
        {
            if (!await prepareAsync().ConfigureAwait(true))
                return false;

            // The web server answers 503 while the sensor tree is rebuilt, instead of serving an empty
            // tree or changing a fan whose controller is being closed.
            await _pauseRequests().ConfigureAwait(true);
            try
            {
                return await _runExclusive(() =>
                {
                    _switchDriver(driverKind);

                    // The other driver can expose different sensors, which a running per-session CSV file has no columns for.
                    _startLogSession();
                }).ConfigureAwait(true);
            }
            finally
            {
                _resumeRequests();
            }
        }
        finally
        {
            SetActive(false);
        }
    }

    private void SetActive(bool value)
    {
        IsActive = value;
        StateChanged?.Invoke();
    }
}

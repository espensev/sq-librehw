// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;

namespace LibreHardwareMonitor.Hardware;

/// <summary>
/// Implemented by <see cref="IHardware" /> that can show the measurements of an earlier update, because other programs use the same connection.
/// </summary>
public interface IReadingStatus
{
    /// <summary>
    /// Gets the time since the device was last read, counted from the start of that read. Null if it never answered.
    /// </summary>
    TimeSpan? ReadingAge { get; }

    /// <summary>
    /// Gets what the measurements of the device are worth at this moment.
    /// </summary>
    ReadingState ReadingState { get; }
}

/// <summary>
/// Tells a new reading from an older one.
/// </summary>
public enum ReadingState
{
    /// <summary>
    /// The last reading is too old, or there was none. The next update leaves the measurements without a value.
    /// </summary>
    Expired,

    /// <summary>
    /// The last update got no new reading. The measurements are those of an earlier one, and count only once in averages and extremes.
    /// </summary>
    Held,

    /// <summary>
    /// The last update published a new reading.
    /// </summary>
    Fresh
}

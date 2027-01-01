// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;

namespace LibreHardwareMonitor.Hardware;

internal class Sensor : ISensor, ISensorHistoryReader
{
    // Upper bound for the base64 payload persisted per sensor under "<sensor>/values".
    // Keep in sync with PersistentSettings.MaxSensorValuesLength in the Windows Forms app,
    // which drops any larger entry so sensor history cannot bloat the settings file.
    internal const int MaxPersistedValuesLength = 64 * 1024;
    internal const int MaxHistoryValues = 10_000;

    // Legacy builds could record one averaged point per second across the longest selectable
    // 24-hour window, plus a session marker. Permit that full payload while bounding work from
    // highly compressible gzip bombs. The byte budget includes one trailing EOF probe byte.
    internal const int MaxDecodedHistoryRecords = (24 * 60 * 60) + 1;
    internal const int MaxDecodedHistoryBytes = (MaxDecodedHistoryRecords * (sizeof(long) + sizeof(float))) + 1;

    private const int PersistedValueSize = sizeof(long) + sizeof(float);

    private const int HistoryBucketSize = 4;
    private static readonly TimeSpan HistoryAnchorInterval = TimeSpan.FromMinutes(1);

    private static readonly uint[] _crc32Table = CreateCrc32Table();

    private readonly string _defaultName;
    private readonly Hardware _hardware;
    private readonly ISettings _settings;
    private readonly bool _trackMinMax;
    private readonly Func<DateTime> _utcNow;
    private readonly List<SensorValue> _values = new();
    private readonly object _valuesLock = new();
    private long _checkpointGeneration;
    private bool _historyCleared;
    private int _count;
    private float? _currentValue;
    private long _historyResetVersion;
    private long _historyVersion;
    private float? _max;
    private float? _min;
    private string _name;
    // The time of a break after the last point of the saved history. An earlier session left it, and recorded nothing since.
    private DateTime? _savedBreak;
    private float _sum;
    private SensorValue[] _valuesSnapshot;
    private TimeSpan _valuesTimeWindow = TimeSpan.FromDays(1.0);

    public Sensor(string name, int index, SensorType sensorType, Hardware hardware, ISettings settings) :
        this(name, index, sensorType, hardware, null, settings)
    { }

    public Sensor(string name, int index, SensorType sensorType, Hardware hardware, ParameterDescription[] parameterDescriptions, ISettings settings) :
        this(name, index, false, sensorType, hardware, parameterDescriptions, settings)
    { }

    public Sensor
    (
        string name,
        int index,
        bool defaultHidden,
        SensorType sensorType,
        Hardware hardware,
        ParameterDescription[] parameterDescriptions,
        ISettings settings,
        bool disableHistory = false,
        bool trackMinMax = true)
        : this(name, index, defaultHidden, sensorType, hardware, parameterDescriptions, settings, disableHistory, () => DateTime.UtcNow, trackMinMax)
    { }

    internal Sensor
    (
        string name,
        int index,
        bool defaultHidden,
        SensorType sensorType,
        Hardware hardware,
        ParameterDescription[] parameterDescriptions,
        ISettings settings,
        bool disableHistory,
        Func<DateTime> utcNow,
        bool trackMinMax = true)
    {
        if (utcNow == null)
            throw new ArgumentNullException(nameof(utcNow));

        Index = index;
        IsDefaultHidden = defaultHidden;
        SensorType = sensorType;
        _hardware = hardware;
        _utcNow = utcNow;

        Parameter[] parameters = new Parameter[parameterDescriptions?.Length ?? 0];
        for (int i = 0; i < parameters.Length; i++)
        {
            if (parameterDescriptions != null)
                parameters[i] = new Parameter(parameterDescriptions[i], this, settings);
        }

        Parameters = parameters;

        _settings = settings;
        _defaultName = name;
        _name = settings.GetValue(new Identifier(Identifier, "name").ToString(), name);
        _trackMinMax = trackMinMax && !disableHistory;
        if (disableHistory)
        {
            _valuesTimeWindow = TimeSpan.Zero;
        }

        GetSensorValuesFromSettings();

        hardware.RegisterHistorySensor(this);
    }

    public IControl Control { get; internal set; }

    public IHardware Hardware
    {
        get { return _hardware; }
    }

    public Identifier Identifier => field ??= new Identifier(_hardware.Identifier, SensorType.ToString().ToLowerInvariant(), Index.ToString(CultureInfo.InvariantCulture));

    public int Index { get; }

    public bool IsDefaultHidden { get; }

    public long HistoryVersion
    {
        get
        {
            lock (_valuesLock)
            {
                RemoveExpiredValuesForRead();
                return _historyVersion;
            }
        }
    }

    public float? Max
    {
        get
        {
            lock (_valuesLock)
            {
                return _max;
            }
        }
    }

    public float? Min
    {
        get
        {
            lock (_valuesLock)
            {
                return _min;
            }
        }
    }

    public string Name
    {
        get { return _name; }
        set
        {
            string identifier = new Identifier(Identifier, "name").ToString();

            if (!string.IsNullOrEmpty(value))
            {
                _name = value;
                _settings.SetValue(identifier, value);
            }
            else
            {
                _name = _defaultName;
                _settings.Remove(identifier);
            }
        }
    }

    public IReadOnlyList<IParameter> Parameters { get; }

    public SensorType SensorType { get; }

    public virtual float? Value
    {
        get
        {
            lock (_valuesLock)
            {
                return _currentValue;
            }
        }
        set
        {
            lock (_valuesLock)
            {
                if (_valuesTimeWindow != TimeSpan.Zero)
                {
                    DateTime now = _utcNow();
                    RemoveExpiredValues(now);

                    if (value.HasValue)
                    {
                        if (IsFinite(value.Value))
                        {
                            _sum += value.Value;
                            _count++;
                            if (_count == 4)
                            {
                                AppendValue(_sum / _count, now);
                                _sum = 0;
                                _count = 0;
                            }
                        }
                        else
                        {
                            // A non-finite reading marks a sensor dropout: discard the partial
                            // bucket so pre-dropout samples never blend into the first average
                            // produced after the sensor recovers.
                            _sum = 0;
                            _count = 0;
                        }
                    }
                }

                _currentValue = value;
                if (_trackMinMax && value.HasValue && IsFinite(value.Value))
                {
                    if (!_min.HasValue || _min > value)
                        _min = value;

                    if (!_max.HasValue || _max < value)
                        _max = value;
                }
            }
        }
    }

    internal virtual void InvalidateValue()
    {
        lock (_valuesLock)
        {
            _currentValue = null;
            _sum = 0;
            _count = 0;
        }
    }

    protected void ResetPendingHistoryBucket()
    {
        lock (_valuesLock)
        {
            _sum = 0;
            _count = 0;
        }
    }

    public IEnumerable<SensorValue> Values
    {
        get
        {
            // Cached snapshot: the returned array reference changes only when the data changed,
            // so callers can use ReferenceEquals for O(1) change detection.
            lock (_valuesLock)
            {
                RemoveExpiredValuesForRead();
                return _valuesSnapshot ??= _values.ToArray();
            }
        }
    }

    public SensorHistorySlice ReadHistory(long sinceVersion, int maxValues)
    {
        if (maxValues <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxValues), maxValues, "The maximum history value count must be positive.");

        lock (_valuesLock)
        {
            RemoveExpiredValuesForRead();
            bool resetRequired = sinceVersion < 0 || sinceVersion > _historyVersion || sinceVersion < _historyResetVersion;
            int startIndex;

            if (resetRequired)
            {
                startIndex = Math.Max(0, _values.Count - maxValues);
            }
            else
            {
                // Every version after the latest reset represents exactly one append. This
                // invariant avoids a per-point version sidecar while still making delta reads
                // O(maxValues). Any replacement/removal/decimation advances the reset version.
                long deltaCount = _historyVersion - sinceVersion;
                if (deltaCount > _values.Count || deltaCount > maxValues)
                {
                    resetRequired = true;
                    startIndex = Math.Max(0, _values.Count - maxValues);
                }
                else
                {
                    startIndex = _values.Count - (int)deltaCount;
                }
            }

            int count = _values.Count - startIndex;
            SensorValue[] values = count == 0 ? Array.Empty<SensorValue>() : new SensorValue[count];
            if (count > 0)
                _values.CopyTo(startIndex, values, 0, count);

            return new SensorHistorySlice(_historyVersion, resetRequired, values, true);
        }
    }

    public TimeSpan ValuesTimeWindow
    {
        get
        {
            lock (_valuesLock)
            {
                return _valuesTimeWindow;
            }
        }
        set
        {
            lock (_valuesLock)
            {
                if (_valuesTimeWindow != value)
                    _checkpointGeneration++;

                bool refreshPersistedValues = _valuesTimeWindow != value && _settings.Contains(new Identifier(Identifier, "values").ToString());
                _valuesTimeWindow = value;
                if (value == TimeSpan.Zero)
                {
                    _historyCleared = true;
                    ClearValuesCore();
                }
                else
                {
                    RemoveExpiredValues(_utcNow());
                    if (refreshPersistedValues)
                        SetSensorValuesToSettings();
                }
            }
        }
    }

    public void ResetMin()
    {
        lock (_valuesLock)
        {
            _min = null;
        }
    }

    public void ResetMax()
    {
        lock (_valuesLock)
        {
            _max = null;
        }
    }

    public void ClearValues()
    {
        lock (_valuesLock)
        {
            _historyCleared = true;
            ClearValuesCore();
        }
    }

    public void Accept(IVisitor visitor)
    {
        if (visitor == null)
            throw new ArgumentNullException(nameof(visitor));

        visitor.VisitSensor(this);
    }

    public void Traverse(IVisitor visitor)
    {
        foreach (IParameter parameter in Parameters)
            parameter.Accept(visitor);
    }

    /// <summary>
    /// Copies the in-memory history into settings without closing the device. Restart and
    /// autosave use this so the next process can resume the graph instead of opening a new session.
    /// </summary>
    internal void PersistHistory()
    {
        SetSensorValuesToSettings();
    }

    internal void RestoreHistory(IReadOnlyList<SensorValue> readings, DateTime sessionStartUtc, DateTime checkpointUtc)
    {
        if (readings == null || readings.Count == 0)
            return;

        lock (_valuesLock)
        {
            if (_historyCleared || _valuesTimeWindow <= TimeSpan.Zero)
                return;

            DateTime now = _utcNow();
            RemoveExpiredValues(now);
            int split = _values.Count;
            while (split > 0 && (_values[split - 1].Time >= sessionStartUtc || float.IsNaN(_values[split - 1].Value)))
                split--;

            // The saved history is complete up to the checkpoint. The last point of a sensor that
            // is read once a minute can be minutes older, because a point takes four readings.
            DateTime? last = split == 0 ? null : _values[split - 1].Time;
            if (last < checkpointUtc)
                last = checkpointUtc;

            List<SensorValue> live = null;
            DateTime? savedBreak = _savedBreak;
            bool gap = false;
            foreach (SensorValue point in readings)
            {
                if (point.Time.Kind != DateTimeKind.Utc || point.Time >= sessionStartUtc || point.Time > now ||
                    now - point.Time > _valuesTimeWindow || (last.HasValue && point.Time <= last.Value))
                    continue;

                // The break that the saved history ended with stands before the first newer reading.
                if (savedBreak < point.Time)
                {
                    gap = true;
                    savedBreak = null;
                }

                if (!IsFinite(point.Value))
                {
                    gap = true;
                    continue;
                }

                bool firstRecovered = live == null;
                if (firstRecovered)
                {
                    // Startup discovery may already have collected samples. Insert the recovered
                    // tail before them without feeding those readings into Value or its average.
                    live = _values.GetRange(split, _values.Count - split);
                    _values.RemoveRange(split, live.Count);
                    _checkpointGeneration++;
                    MarkHistoryReset();
                }

                if (last.HasValue && (gap || point.Time - last.Value > HistoryAnchorInterval))
                    AppendValue(float.NaN, point.Time);

                // Keep the last measured checkpoint endpoint even if the first CSV sample
                // continues a flat trace.
                AppendValue(point.Value, point.Time, compressFlat: !firstRecovered);
                last = point.Time;
                gap = false;
            }

            if (live == null)
                return;

            AppendValue(float.NaN, sessionStartUtc);
            foreach (SensorValue point in live)
            {
                if (float.IsNaN(point.Value) && float.IsNaN(_values[_values.Count - 1].Value))
                    continue;
                AppendValue(point.Value, point.Time, compressFlat: false);
            }
        }

        PersistHistory();
    }

    private void SetSensorValuesToSettings()
    {
        string name = new Identifier(Identifier, "values").ToString();

        SensorValue[] values;
        long generation;
        lock (_valuesLock)
        {
            generation = ++_checkpointGeneration;
            RemoveExpiredValuesForRead();
            if (_values.Count == 0)
            {
                _settings.Remove(name);
                return;
            }

            values = _values.ToArray();
        }

        // A clear, window change or newer checkpoint may win while this snapshot compresses.
        string encoded = EncodeValuesBounded(values, MaxPersistedValuesLength);
        lock (_valuesLock)
        {
            if (generation == _checkpointGeneration)
                _settings.SetValue(name, encoded);
        }
    }

    /// <summary>
    /// Encodes sensor values for persistence. Reduce older detail before sacrificing coverage
    /// so the base64 payload does not exceed <paramref name="maxEncodedLength" /> characters.
    /// </summary>
    internal static string EncodeValuesBounded(SensorValue[] values, int maxEncodedLength)
    {
        int start = Math.Max(0, values.Length - MaxDecodedHistoryRecords);
        string encoded = EncodeValues(values, start);
        if (encoded.Length <= maxEncodedLength)
            return encoded;

        List<SensorValue> reduced = new(new ArraySegment<SensorValue>(values, start, values.Length - start));
        while (encoded.Length > maxEncodedLength && reduced.Count > 0)
        {
            CompactHistory(reduced);
            encoded = EncodeValues(reduced, 0);
        }

        return encoded;
    }

    private static string EncodeValues(IReadOnlyList<SensorValue> values, int start)
    {
        using MemoryStream memoryStream = new();
        using (GZipStream gZipStream = new(memoryStream, CompressionMode.Compress))
        using (BufferedStream outputStream = new(gZipStream, 65536))
        using (BinaryWriter binaryWriter = new(outputStream))
        {
            long t = 0;

            for (int i = start; i < values.Count; i++)
            {
                long v = values[i].Time.ToBinary();
                binaryWriter.Write(v - t);
                t = v;
                binaryWriter.Write(values[i].Value);
            }

            binaryWriter.Flush();
        }

        return Convert.ToBase64String(memoryStream.ToArray());
    }

    private void GetSensorValuesFromSettings()
    {
        string name = new Identifier(Identifier, "values").ToString();
        string s = _settings.GetValue(name, null);
        DateTime now = _utcNow();
        bool loadedSuccessfully = false;

        if (!string.IsNullOrEmpty(s) && s.Length <= MaxPersistedValuesLength)
        {
            lock (_valuesLock)
            {
                try
                {
                    byte[] array = Convert.FromBase64String(s);
                    loadedSuccessfully = TryDecodeSensorValues(array,
                                                               now,
                                                               _valuesTimeWindow,
                                                               (value, time) => AppendValue(value, time, compressFlat: false),
                                                               out _,
                                                               out _,
                                                               out _savedBreak);
                }
                catch (Exception exception) when (exception is FormatException ||
                                                  exception is InvalidDataException ||
                                                  exception is IOException ||
                                                  exception is ArgumentException ||
                                                  exception is OverflowException)
                {
                    loadedSuccessfully = false;
                }

                if (!loadedSuccessfully)
                {
                    ClearValuesCore();
                    _values.Capacity = 0;
                }
            }
        }

        lock (_valuesLock)
        {
            if (loadedSuccessfully && _values.Count > 0)
                AppendValue(float.NaN, now);
        }

        // Claim only the validated, normalized history. Autosaves must retain this bounded
        // checkpoint until clean hardware close refreshes it, including after an abrupt exit.
        SetSensorValuesToSettings();
    }

    internal static bool TryDecodeSensorValues
    (
        byte[] compressedData,
        DateTime now,
        TimeSpan valuesTimeWindow,
        Action<float, DateTime> appendValue,
        out int decodedRecordCount,
        out int decodedByteCount,
        out DateTime? lastBreak)
    {
        if (compressedData == null)
            throw new ArgumentNullException(nameof(compressedData));

        if (appendValue == null)
            throw new ArgumentNullException(nameof(appendValue));

        decodedRecordCount = 0;
        decodedByteCount = 0;
        lastBreak = null;

        // RFC 1952 requires a ten-byte header and an eight-byte trailer. ISIZE lets us reject
        // ordinary gzip bombs before decompression; CRC and a one-byte EOF probe below also
        // protect against forged/truncated trailers.
        if (compressedData.Length < 18 || compressedData[0] != 0x1f || compressedData[1] != 0x8b)
            return false;

        uint expectedCrc32 = ReadUInt32LittleEndian(compressedData, compressedData.Length - 8);
        uint expectedDecodedSize = ReadUInt32LittleEndian(compressedData, compressedData.Length - 4);
        int maxDecodedDataBytes = MaxDecodedHistoryRecords * PersistedValueSize;
        if (expectedDecodedSize % PersistedValueSize != 0 || expectedDecodedSize > (uint)maxDecodedDataBytes)
            return false;

        int expectedRecordCount = (int)(expectedDecodedSize / PersistedValueSize);
        byte[] record = new byte[PersistedValueSize];
        long binaryTime = 0;
        uint crc32 = uint.MaxValue;
        bool acceptValues = true;
        bool hasReading = false;

        try
        {
            // GZipStream treats concatenated members and trailing bytes differently across the
            // supported runtimes. Limit compressed reads to one byte so read-ahead cannot hide
            // bytes after the one history member that this format permits.
            using SingleByteReadStream compressedStream = new(compressedData);
            using GZipStream decompressedStream = new(compressedStream, CompressionMode.Decompress);

            while (decodedRecordCount < expectedRecordCount)
            {
                int bytesRead = ReadPersistedRecord(decompressedStream, record);
                decodedByteCount += bytesRead;
                crc32 = UpdateCrc32(crc32, record, bytesRead);

                if (bytesRead != PersistedValueSize)
                    return false;

                decodedRecordCount++;
                binaryTime = checked(binaryTime + BitConverter.ToInt64(record, 0));
                DateTime time = DateTime.FromBinary(binaryTime);
                float value = BitConverter.ToSingle(record, sizeof(long));

                // Keep one break between two sessions. Ignore leading/trailing markers and
                // invalid infinities. The current session receives its own marker after validation.
                // The caller gets the time of a trailing one, which only a recovery needs.
                if (acceptValues && time > now)
                    acceptValues = false;
                else if (acceptValues && valuesTimeWindow != TimeSpan.Zero && now - time <= valuesTimeWindow)
                {
                    if (float.IsNaN(value) && hasReading)
                        lastBreak = time;
                    else if (IsFinite(value))
                    {
                        if (lastBreak.HasValue)
                            appendValue(float.NaN, lastBreak.Value);

                        appendValue(value, time);
                        hasReading = true;
                        lastBreak = null;
                    }
                }
            }

            // A forged small ISIZE cannot bypass the budget: only one extra decompressed byte is
            // read before the payload is rejected.
            int trailingByte = decompressedStream.ReadByte();
            if (trailingByte >= 0)
            {
                decodedByteCount++;
                return false;
            }

            return compressedStream.IsFullyConsumed &&
                   (uint)decodedByteCount == expectedDecodedSize &&
                   ~crc32 == expectedCrc32;
        }
        catch (Exception exception) when (exception is InvalidDataException ||
                                          exception is IOException ||
                                          exception is ArgumentException ||
                                          exception is OverflowException)
        {
            return false;
        }
    }

    private static uint ReadUInt32LittleEndian(byte[] bytes, int offset)
    {
        return (uint)bytes[offset] |
               ((uint)bytes[offset + 1] << 8) |
               ((uint)bytes[offset + 2] << 16) |
               ((uint)bytes[offset + 3] << 24);
    }

    private sealed class SingleByteReadStream : Stream
    {
        private readonly byte[] _data;
        private int _position;

        public SingleByteReadStream(byte[] data)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
        }

        public bool IsFullyConsumed => _position == _data.Length;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => _data.Length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (buffer == null)
                throw new ArgumentNullException(nameof(buffer));

            if (offset < 0)
                throw new ArgumentOutOfRangeException(nameof(offset));

            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count));

            if (buffer.Length - offset < count)
                throw new ArgumentException("Offset and count exceed the buffer length.");

            if (count == 0 || _position == _data.Length)
                return 0;

            buffer[offset] = _data[_position++];
            return 1;
        }

        public override int ReadByte()
        {
            return _position == _data.Length ? -1 : _data[_position++];
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }

    private static uint[] CreateCrc32Table()
    {
        uint[] table = new uint[256];
        for (int i = 0; i < table.Length; i++)
        {
            uint value = (uint)i;
            for (int bit = 0; bit < 8; bit++)
                value = (value & 1) != 0 ? (value >> 1) ^ 0xedb88320u : value >> 1;

            table[i] = value;
        }

        return table;
    }

    private static int ReadPersistedRecord(Stream stream, byte[] record)
    {
        int totalBytesRead = 0;
        while (totalBytesRead < record.Length)
        {
            int bytesRead = stream.Read(record, totalBytesRead, record.Length - totalBytesRead);
            if (bytesRead == 0)
                break;

            totalBytesRead += bytesRead;
        }

        return totalBytesRead;
    }

    private static uint UpdateCrc32(uint crc32, byte[] bytes, int count)
    {
        for (int i = 0; i < count; i++)
            crc32 = (crc32 >> 8) ^ _crc32Table[(crc32 ^ bytes[i]) & 0xff];

        return crc32;
    }

    private void AppendValue(float value, DateTime time, bool compressFlat = true)
    {
        // UTC can move backward after a wall-clock correction. Clamp recording timestamps so
        // history stays chronological and prefix-based expiry remains valid.
        if (_values.Count > 0 && time < _values[_values.Count - 1].Time)
            time = _values[_values.Count - 1].Time;

        // A single pair of endpoints collapses to a dot as soon as the first one expires.
        // Advance the endpoint only within a short run, retaining actual readings as anchors.
        if (compressFlat && _values.Count >= 2 && _values[_values.Count - 1].Value == value && _values[_values.Count - 2].Value == value &&
            (time - _values[_values.Count - 2].Time).Ticks < Math.Min(HistoryAnchorInterval.Ticks, _valuesTimeWindow.Ticks / 4))
        {
            long version = NextHistoryVersion();
            _values[_values.Count - 1] = new SensorValue(value, time);
            _historyResetVersion = version;
            _valuesSnapshot = null;
            return;
        }

        // Compact before adding so List<T> never has to grow beyond the public point cap.
        // Intercept the final geometric growth step for the same reason.
        if (_values.Count == MaxHistoryValues)
        {
            CompactHistory(_values);
            MarkHistoryReset();
        }
        else if (_values.Count == _values.Capacity && _values.Capacity > MaxHistoryValues / 2)
            _values.Capacity = MaxHistoryValues;

        NextHistoryVersion();
        _values.Add(new SensorValue(value, time));
        _valuesSnapshot = null;
    }

    private static void CopyBucketRepresentatives(List<SensorValue> values, ref int writeIndex, int start, int end)
    {
        int minimumIndex = -1;
        int maximumIndex = -1;

        for (int i = start; i < end; i++)
        {
            float value = values[i].Value;
            if (!IsFinite(value))
                continue;

            if (minimumIndex < 0 || value < values[minimumIndex].Value)
                minimumIndex = i;

            if (maximumIndex < 0 || value > values[maximumIndex].Value)
                maximumIndex = i;
        }

        // Keep every gap. A bucket can contain extrema from two different sessions.
        for (int i = start; i < end; i++)
        {
            if (i == minimumIndex || i == maximumIndex || !IsFinite(values[i].Value))
                values[writeIndex++] = values[i];
        }
    }

    private void ClearValuesCore()
    {
        _checkpointGeneration++;
        _settings.Remove(new Identifier(Identifier, "values").ToString());
        bool historyChanged = _values.Count > 0;
        _values.Clear();
        _sum = 0;
        _count = 0;
        _valuesSnapshot = null;

        if (historyChanged)
            MarkHistoryReset();
    }

    private static void CompactHistory(List<SensorValue> values)
    {
        int originalCount = values.Count;
        int recentStart = originalCount - originalCount / 2;
        int writeIndex = 1;

        // Preserve the first point, older bucket extrema and the newest half at full detail.
        // The in-place write cursor never advances beyond the current read position.
        for (int start = 1; start < recentStart; start += HistoryBucketSize)
            CopyBucketRepresentatives(values, ref writeIndex, start, Math.Min(start + HistoryBucketSize, recentStart));

        for (int i = recentStart; i < originalCount; i++)
            values[writeIndex++] = values[i];

        values.RemoveRange(writeIndex, originalCount - writeIndex);
        // Tiny buffers and alternating gap/reading streams may have no redundant points.
        // Expire a prefix rather than joining disconnected segments or retrying indefinitely.
        int minimumReduction = Math.Max(1, originalCount / 8);
        if (originalCount - writeIndex < minimumReduction)
            values.RemoveRange(0, minimumReduction - (originalCount - writeIndex));
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private void MarkHistoryReset()
    {
        _historyResetVersion = NextHistoryVersion();
    }

    private long NextHistoryVersion()
    {
        return ++_historyVersion;
    }

    private void RemoveExpiredValues(DateTime now)
    {
        int expiredCount = 0;
        while (expiredCount < _values.Count && now - _values[expiredCount].Time > _valuesTimeWindow)
            expiredCount++;

        if (expiredCount == 0)
            return;

        _values.RemoveRange(0, expiredCount);
        _valuesSnapshot = null;
        MarkHistoryReset();
    }

    private void RemoveExpiredValuesForRead()
    {
        if (_valuesTimeWindow != TimeSpan.Zero)
            RemoveExpiredValues(_utcNow());
    }
}

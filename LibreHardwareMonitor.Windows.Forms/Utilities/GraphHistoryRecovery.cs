// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using LibreHardwareMonitor.Hardware;

namespace LibreHardwareMonitor.Windows.Forms.Utilities;

/// <summary>Best-effort recovery between the last graph checkpoint and an interrupted session's last CSV row.</summary>
internal static class GraphHistoryRecovery
{
    internal const string CheckpointKey = "graphHistory.checkpointUtc";
    private const int MaxHeaderBytes = 256 * 1024;
    private const int MaxTailBytes = 8 * 1024 * 1024;
    private const int MaxRows = 1600;

    internal static void Restore(Computer computer, RuntimePaths paths, string saved, DateTime startUtc, TimeSpan retention, bool boundary)
    {
        var histories = new Dictionary<string, IReadOnlyList<SensorValue>>(StringComparer.Ordinal);
        DateTime checkpoint = default;
        try
        {
            if (saved == null)
            {
                // Before the first save of an upgraded installation, use the last
                // settings write. Never replay an existing log into a new installation.
                if (!File.Exists(paths.SettingsFilePath))
                    return;

                checkpoint = File.GetLastWriteTimeUtc(paths.SettingsFilePath);
            }
            else if (!DateTime.TryParseExact(saved, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out checkpoint) ||
                     checkpoint.Kind != DateTimeKind.Utc)
                return;

            // A recent short run can leave rows but no checkpoint after extended downtime.
            // Apply the retention limit to the rows themselves, even with an old checkpoint.
            if (checkpoint >= startUtc)
                return;

            DateTime lower = checkpoint > startUtc - retention ? checkpoint : startUtc - retention;
            string directory = paths.LogDirectory;
            RuntimePaths.EnsureSafeMutableDirectory(directory, "The log directory");
            // Per-session suffixes and midnight rotation can split the unsaved interval.
            FileInfo[] files = new DirectoryInfo(directory).EnumerateFiles("LibreHardwareMonitorLog-*.csv")
                .Where(file => file.LastWriteTimeUtc > lower)
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Take(3).Reverse().ToArray();
            foreach (FileInfo file in files)
            {
                try
                {
                    ReadTail(file.FullName, lower, startUtc, histories, boundary);
                    boundary = true;
                }
                catch (Exception ex) when (IsReadFailure(ex))
                {
                    Debug.WriteLine("Graph history skipped an unreadable log: " + ex.Message);
                }
            }
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            Debug.WriteLine("Graph history log discovery failed: " + ex.Message);
        }

        if (histories.Count != 0)
            computer.RestoreSensorHistories(histories, startUtc, checkpoint);
    }

    private static bool IsReadFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Security.SecurityException;

    private static void ReadTail(string path, DateTime lower, DateTime upper, Dictionary<string, IReadOnlyList<SensorValue>> histories, bool boundary)
    {
        RuntimePaths.EnsureSafeMutableFile(path, "The log file");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long length = file.Length;
        string header = ReadBlock(file, (int)Math.Min(length, MaxHeaderBytes));
        int first = header.IndexOf('\n');
        if (first < 1)
            return;

        string[] ids = header.Substring(0, first).TrimStart('\uFEFF').TrimEnd('\r').Split(',');
        if (ids.Length < 2 || ids.Length > 4096 || ids[0] != string.Empty)
            return;

        // Names are quoted and may contain commas and newlines. Start only after the
        // complete names record. Data rows contain a timestamp and raw numbers.
        int dataStart = FindDataStart(header, first + 1);
        if (dataStart < 0)
            return;

        var duplicate = new HashSet<string>(ids.GroupBy(id => id, StringComparer.Ordinal)
            .Where(group => group.Count() > 1).Select(group => group.Key), StringComparer.Ordinal);
        var columns = new List<SensorValue>[ids.Length];
        for (int i = 1; i < ids.Length; i++)
        {
            if (!ids[i].StartsWith("/", StringComparison.Ordinal) || duplicate.Contains(ids[i]))
                continue;

            if (!histories.TryGetValue(ids[i], out IReadOnlyList<SensorValue> existing))
                histories[ids[i]] = existing = new List<SensorValue>();
            columns[i] = (List<SensorValue>)existing;
        }

        long offset = Math.Max(0, length - MaxTailBytes);
        file.Position = offset;
        string tail = ReadBlock(file, (int)(length - offset));
        int begin = offset == 0 ? dataStart : tail.IndexOf('\n') + 1;
        int end = tail.LastIndexOf('\n'); // a missing final newline means the row may be torn
        if (begin >= end)
            return;

        int cursor = end;
        int count = 0;
        while (cursor > begin && count++ < MaxRows)
            cursor = tail.LastIndexOf('\n', cursor - 1);

        int firstRow = Math.Max(begin, cursor + 1);
        using var lines = new StringReader(tail.Substring(firstRow, end - firstRow));
        DateTime previous = default;
        while (lines.ReadLine() is string line)
        {
            int comma = line.IndexOf(',');
            if (comma != 23 || !DateTime.TryParseExact(line.Substring(0, comma), Logger.RowTimestampFormat,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime local) ||
                TimeZoneInfo.Local.IsAmbiguousTime(local) || TimeZoneInfo.Local.IsInvalidTime(local))
                continue;

            DateTime utc = local.ToUniversalTime();
            if (utc <= lower || utc >= upper || utc <= previous)
                continue;

            string[] fields = line.Split(',');
            if (fields.Length != columns.Length)
                continue;

            for (int i = 1; i < columns.Length; i++)
            {
                List<SensorValue> points = columns[i];
                if (points == null || points.Count >= MaxRows || (points.Count > 0 && utc <= points[points.Count - 1].Time))
                    continue;

                if (boundary && previous == default)
                    points.Add(new SensorValue(float.NaN, utc));

                if (float.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
                    !float.IsInfinity(value) && !float.IsNaN(value))
                    points.Add(new SensorValue(value, utc));
                else if (points.Count == 0 || !float.IsNaN(points[points.Count - 1].Value))
                    points.Add(new SensorValue(float.NaN, utc));
            }

            previous = utc;
        }
    }

    private static string ReadBlock(Stream stream, int size)
    {
        var bytes = new byte[size];
        int read = 0;
        while (read < size)
        {
            int n = stream.Read(bytes, read, size - read);
            if (n == 0)
                throw new EndOfStreamException();

            read += n;
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private static int FindDataStart(string header, int start)
    {
        if (header.IndexOf("Time,", start, StringComparison.Ordinal) != start)
            return -1;

        bool quoted = false;
        for (int i = start; i < header.Length; i++)
        {
            if (header[i] == '"')
                quoted = !quoted;
            else if (header[i] == '\n' && !quoted)
                return i + 1;
        }

        return -1;
    }
}

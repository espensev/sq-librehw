<#
.SYNOPSIS
Reports what one Libre Hardware Monitor log captured, and what it did not.

.DESCRIPTION
Reads a daily or per-session CSV log, or a ZIP that holds exactly one. It streams the input, changes nothing and writes no file.

The report keeps five things apart that all look like "no reading":
- a sensor without a column in this log (known only from a sensor tree of the same time),
- a column that never had a value,
- a blank cell in a row,
- a real zero,
- a period without any row.

.PARAMETER Path
The CSV log, or a ZIP with one CSV log in it.

.PARAMETER InventoryPath
A saved /data.json of the same machine. The report compares its sensors with the columns when the tree was saved while the log was written.

.PARAMETER InventoryTime
When the tree was saved, in the machine's local time. Without it the file time is used, and the report says so.

.PARAMETER From
Start of a closed time window in the log's local clock. The first moment belongs to the window.

.PARAMETER To
End of the window. This moment does not belong to it.

.PARAMETER GapSeconds
A pause between two rows of at least this length is a period without rows. It then counts for no device.

.PARAMETER MinimumTimeConstantSeconds
The fastest thermal time constant of interest. With it the report states how far apart samples may be. It does not resample anything.

.PARAMETER SafetyFactor
Divides the theoretical limit of that sampling interval. At least 3.

.PARAMETER Format
Text or Json. The JSON schema is sq.lhm.log-analysis, version 1.

.EXAMPLE
.\Measure-LhmLogAnalysis.ps1 .\LibreHardwareMonitorLog-2026-12-22.csv -From 05:35 -To 06:25

.EXAMPLE
.\Measure-LhmLogAnalysis.ps1 .\LibreHardwareMonitorLog-2026-12-22.csv -InventoryPath .\data-0631.json -Format Json
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)][ValidateNotNullOrEmpty()][string] $Path,
    [string] $InventoryPath,
    [Nullable[datetime]] $InventoryTime,
    [Nullable[datetime]] $From,
    [Nullable[datetime]] $To,
    [ValidateRange(0.001, 86400)][double] $GapSeconds = 5,
    [ValidateRange(0.001, 86400)][double] $MinimumTimeConstantSeconds,
    [ValidateRange(3, 100)][double] $SafetyFactor = 3,
    [ValidateSet('Text', 'Json')][string] $Format = 'Text'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$invariant = [System.Globalization.CultureInfo]::InvariantCulture

# Windows PowerShell compiles C# 5. Memory follows the number of sensors: one buffer, counters for each column and device, and two histograms of pauses.
if (-not ('LhmLogScan' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

public sealed class LhmLogColumn
{
    public string Id, Name, Type, UnreadableText; // the text of its first cell that holds no number
    public int Device, Rail = -1;
    public long Values, Blanks, Zeros, Unreadable, Changes, OutsideBand, InOtherBand, FirstValue, LastValue;
    public double Least = double.PositiveInfinity, Greatest = double.NegativeInfinity, SmallestChange = double.PositiveInfinity, LargestChange;
    internal double Previous = double.NaN;
}

public sealed class LhmLogDevice
{
    public string Id;
    public int Columns;
    public long[] RowsByValues; // index: how many of its columns had a value in the row
    public long FirstValue, LastValue, LongestEmptyRows, LongestEmptyFrom, LongestEmptyTo;
    public long EmptyRows, EmptyFrom; // the run of empty rows that is still open
    public double EmptySeconds;
    internal int Filled;
}

public sealed class LhmLogNote
{
    public long Line, From, To;
    public string Text;
}

public sealed class LhmLogScan
{
    // Review bands of the +12V, +5V and +3.3V rail of a power supply. A value outside is flagged and kept.
    public static readonly double[] RailLow = { 11, 4.5, 3.0 }, RailHigh = { 13, 5.5, 3.6 };
    public static readonly double[] RegimeFrom = { 0, 0.5, 1, 2, 5, 10, 30, 60, 300 };
    private static readonly string[] RailNames = { "+12V", "+5V", "+3.3V" };
    private const int MaxNotes = 10, MaxLine = 64 * 1024 * 1024;

    public LhmLogColumn[] Columns;
    public LhmLogDevice[] Devices;
    public string Sha256;
    public long Bytes, Lines, EmptyLines, Rows, OutsideWindow, WrongWidth, UnreadableTime, Reversals, RepeatedTimes, TrailingBytes;
    public long FirstRow, LastRow, LatestTime;
    public long Gaps, PeriodsWithoutRows, LongestGap;
    public double SecondsWithoutRows, SecondsWithRows;
    public readonly long[] RegimeGaps = new long[RegimeFrom.Length];
    public readonly double[] RegimeSeconds = new double[RegimeFrom.Length];
    public readonly List<LhmLogNote> WidthNotes = new List<LhmLogNote>(), TimeNotes = new List<LhmLogNote>(), ReversalNotes = new List<LhmLogNote>(), LongestGaps = new List<LhmLogNote>();

    private readonly int[] _milliseconds = new int[60000]; // pauses below a minute, exact
    private readonly int[] _seconds = new int[172801];     // longer pauses, up to two days
    private long _from, _to;
    private double _gapSeconds;

    public static LhmLogScan Read(Stream stream, long limit, long from, long to, double gapSeconds)
    {
        var scan = new LhmLogScan { _from = from, _to = to, _gapSeconds = gapSeconds };
        var buffer = new byte[1 << 20];
        int used = 0;
        using (SHA256 hash = SHA256.Create())
        {
            while (scan.Bytes < limit)
            {
                if (used == buffer.Length)
                {
                    if (used >= MaxLine)
                        throw NotALog("a line is longer than 64 MB");
                    Array.Resize(ref buffer, used * 2);
                }

                int read = stream.Read(buffer, used, (int)Math.Min(limit - scan.Bytes, buffer.Length - used));
                if (read == 0)
                    break;

                hash.TransformBlock(buffer, used, read, null, 0);
                scan.Bytes += read;
                int start = 0, search = used, end = used + read, next;
                while ((next = Array.IndexOf(buffer, (byte)'\n', search, end - search)) >= 0)
                {
                    scan.ReadLine(buffer, start, next > start && buffer[next - 1] == '\r' ? next - 1 : next);
                    start = search = next + 1;
                }

                used = end - start;
                Buffer.BlockCopy(buffer, start, buffer, 0, used);
            }

            hash.TransformFinalBlock(buffer, 0, 0);
            scan.Sha256 = BitConverter.ToString(hash.Hash).Replace("-", "").ToLowerInvariant();
        }

        if (scan.Lines < 2)
            throw NotALog("it has no complete header");

        // The logger writes a row and its line break at once. Without the break the row may be cut off, so it is not evidence.
        scan.TrailingBytes = used;
        foreach (LhmLogDevice device in scan.Devices)
        {
            if (device.EmptyRows > device.LongestEmptyRows)
                CloseRun(device, scan.LastRow, false);
        }

        return scan;
    }

    /// <summary>The shortest pause that is at least as long as the given share of all pauses, in seconds.</summary>
    public double Quantile(double share)
    {
        long rank = Math.Max(1, (long)Math.Ceiling(share * Gaps)), seen = 0;
        if (Gaps == 0)
            return double.NaN;
        for (int i = 0; i < _milliseconds.Length; i++)
        {
            seen += _milliseconds[i];
            if (seen >= rank)
                return i / 1000.0;
        }
        for (int i = 0; i < _seconds.Length; i++)
        {
            seen += _seconds[i];
            if (seen >= rank)
                return i;
        }
        return _seconds.Length;
    }

    private static InvalidDataException NotALog(string reason)
    {
        return new InvalidDataException("This is not a LibreHardwareMonitor log: " + reason + ".");
    }

    private void ReadLine(byte[] bytes, int start, int end)
    {
        Lines++;
        if (Lines == 1)
        {
            ReadIdentifiers(bytes, start, end);
            return;
        }

        if (Lines == 2)
        {
            ReadNames(Encoding.UTF8.GetString(bytes, start, end - start));
            return;
        }

        if (start == end)
        {
            EmptyLines++;
            return;
        }

        int fields = 1, first = -1;
        for (int i = start; i < end; i++)
        {
            if (bytes[i] != ',')
                continue;
            fields++;
            if (first < 0)
                first = i;
        }

        if (fields != Columns.Length + 1)
        {
            WrongWidth++;
            Note(WidthNotes, 0, 0, fields.ToString(CultureInfo.InvariantCulture));
            return;
        }

        long time = ParseTime(bytes, start, first);
        if (time < 0)
        {
            UnreadableTime++;
            Note(TimeNotes, 0, 0, Encoding.UTF8.GetString(bytes, start, Math.Min(first - start, 40)));
            return;
        }

        LatestTime = Math.Max(LatestTime, time);
        if (time < _from || time >= _to)
        {
            OutsideWindow++;
            return;
        }

        ReadRow(bytes, first + 1, end, time);
    }

    private void ReadRow(byte[] bytes, int start, int end, long time)
    {
        double pause = 0; // up to this row, when there were rows without a longer break
        if (Rows > 0)
        {
            long ticks = time - LastRow;
            if (ticks < 0)
            {
                Reversals++;
                Note(ReversalNotes, LastRow, time, null);
            }
            else
            {
                if (ticks == 0)
                    RepeatedTimes++;
                pause = AddGap(ticks, time);
            }
        }
        else
            FirstRow = time;

        LastRow = time;
        Rows++;

        int column = 0;
        for (int i = start; i <= end; i++)
        {
            if (i < end && bytes[i] != ',')
                continue;
            ReadCell(Columns[column++], bytes, start, i, time);
            start = i + 1;
        }

        foreach (LhmLogDevice device in Devices)
        {
            // A row speaks for the time until the next one.
            if (device.EmptyRows > 0)
                device.EmptySeconds += pause;

            device.RowsByValues[device.Filled]++;
            if (device.Filled == 0)
            {
                if (device.EmptyRows++ == 0)
                    device.EmptyFrom = time;
            }
            else
            {
                if (device.EmptyRows > 0)
                    CloseRun(device, time, true);
                if (device.FirstValue == 0)
                    device.FirstValue = time;
                device.LastValue = time;
                device.Filled = 0;
            }
        }
    }

    private static void CloseRun(LhmLogDevice device, long to, bool ended)
    {
        if (device.EmptyRows > device.LongestEmptyRows)
        {
            device.LongestEmptyRows = device.EmptyRows;
            device.LongestEmptyFrom = device.EmptyFrom;
            device.LongestEmptyTo = to;
        }

        if (ended)
            device.EmptyRows = 0;
    }

    private double AddGap(long ticks, long time)
    {
        double seconds = ticks / 1e7;
        Gaps++;
        if (ticks < 60 * TimeSpan.TicksPerSecond)
            _milliseconds[(int)(ticks / TimeSpan.TicksPerMillisecond)]++;
        else
            _seconds[(int)Math.Min(_seconds.Length - 1, ticks / TimeSpan.TicksPerSecond)]++;

        int regime = RegimeFrom.Length - 1;
        while (seconds < RegimeFrom[regime])
            regime--;
        RegimeGaps[regime]++;
        RegimeSeconds[regime] += seconds;

        LongestGap = Math.Max(LongestGap, ticks);
        int place = LongestGaps.Count;
        while (place > 0 && LongestGaps[place - 1].To - LongestGaps[place - 1].From < ticks)
            place--;
        if (place < MaxNotes)
        {
            LongestGaps.Insert(place, new LhmLogNote { Line = Lines, From = LastRow, To = time });
            if (LongestGaps.Count > MaxNotes)
                LongestGaps.RemoveAt(MaxNotes);
        }

        if (seconds >= _gapSeconds)
        {
            PeriodsWithoutRows++;
            SecondsWithoutRows += seconds;
            return 0;
        }

        SecondsWithRows += seconds;
        return seconds;
    }

    private void ReadCell(LhmLogColumn column, byte[] bytes, int start, int end, long time)
    {
        if (start == end)
        {
            column.Blanks++;
            return;
        }

        double value;
        if (!ParseNumber(bytes, start, end, out value))
        {
            if (column.Unreadable++ == 0)
                column.UnreadableText = Encoding.UTF8.GetString(bytes, start, Math.Min(end - start, 40));
            return;
        }

        column.Values++;
        Devices[column.Device].Filled++;
        if (value == 0)
            column.Zeros++;
        if (column.FirstValue == 0)
            column.FirstValue = time;
        column.LastValue = time;
        column.Least = Math.Min(column.Least, value);
        column.Greatest = Math.Max(column.Greatest, value);
        if (!double.IsNaN(column.Previous) && value != column.Previous)
        {
            double change = Math.Abs(value - column.Previous);
            column.Changes++;
            column.SmallestChange = Math.Min(column.SmallestChange, change);
            column.LargestChange = Math.Max(column.LargestChange, change);
        }
        column.Previous = value;

        if (column.Rail < 0 || (value >= RailLow[column.Rail] && value <= RailHigh[column.Rail]))
            return;
        column.OutsideBand++;
        for (int rail = 0; rail < RailLow.Length; rail++)
        {
            if (value >= RailLow[rail] && value <= RailHigh[rail])
                column.InOtherBand++;
        }
    }

    private void ReadIdentifiers(byte[] bytes, int start, int end)
    {
        if (end - start >= 3 && bytes[start] == 0xEF && bytes[start + 1] == 0xBB && bytes[start + 2] == 0xBF)
            start += 3;
        string[] fields = Encoding.UTF8.GetString(bytes, start, end - start).Split(',');
        if (fields[0].Length > 0 || fields.Length < 2)
            throw NotALog("the first line does not list sensor identifiers");

        var devices = new List<LhmLogDevice>();
        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        Columns = new LhmLogColumn[fields.Length - 1];
        for (int i = 0; i < Columns.Length; i++)
        {
            string id = fields[i + 1];
            int number = id.LastIndexOf('/'), type = number > 0 ? id.LastIndexOf('/', number - 1) : -1;
            if (type <= 0 || id[0] != '/')
                throw NotALog("the first line holds '" + id + "' instead of a sensor identifier");

            string device = id.Substring(0, type);
            int place;
            if (!places.TryGetValue(device, out place))
            {
                places.Add(device, place = devices.Count);
                devices.Add(new LhmLogDevice { Id = device });
            }

            devices[place].Columns++;
            Columns[i] = new LhmLogColumn { Id = id, Type = id.Substring(type + 1, number - type - 1), Device = place };
        }

        Devices = devices.ToArray();
        foreach (LhmLogDevice device in Devices)
            device.RowsByValues = new long[device.Columns + 1];
    }

    private void ReadNames(string line)
    {
        var names = new List<string>();
        var name = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"' && quoted && i + 1 < line.Length && line[i + 1] == '"')
            {
                name.Append(c);
                i++;
            }
            else if (c == '"')
                quoted = !quoted;
            else if (c == ',' && !quoted)
            {
                names.Add(name.ToString());
                name.Length = 0;
            }
            else
                name.Append(c);
        }

        names.Add(name.ToString());
        if (names[0] != "Time" || names.Count != Columns.Length + 1)
            throw NotALog("the second line does not name the sensors of the first");

        for (int i = 0; i < Columns.Length; i++)
        {
            LhmLogColumn column = Columns[i];
            column.Name = names[i + 1];
            if (column.Type == "voltage" && column.Id.StartsWith("/psu/", StringComparison.Ordinal))
                column.Rail = Array.IndexOf(RailNames, column.Name);
        }
    }

    private void Note(List<LhmLogNote> notes, long from, long to, string text)
    {
        if (notes.Count < MaxNotes)
            notes.Add(new LhmLogNote { Line = Lines, From = from, To = to, Text = text });
    }

    // MM/dd/yyyy HH:mm:ss with an optional fraction, or -1
    private static long ParseTime(byte[] b, int s, int e)
    {
        if (e - s < 19 || b[s + 2] != '/' || b[s + 5] != '/' || b[s + 10] != ' ' || b[s + 13] != ':' || b[s + 16] != ':')
            return -1;
        int month = Digits(b, s, 2), day = Digits(b, s + 3, 2), year = Digits(b, s + 6, 4), hour = Digits(b, s + 11, 2), minute = Digits(b, s + 14, 2), second = Digits(b, s + 17, 2);
        if (month < 1 || month > 12 || year < 1 || day < 1 || day > DateTime.DaysInMonth(year, month) || hour < 0 || hour > 23 || minute < 0 || minute > 59 || second < 0 || second > 59)
            return -1;

        long ticks = new DateTime(year, month, day, hour, minute, second).Ticks;
        if (e - s == 19)
            return ticks;
        if (b[s + 19] != '.' || e - s == 20)
            return -1;
        long unit = TimeSpan.TicksPerSecond / 10;
        for (int i = s + 20; i < e; i++, unit /= 10)
        {
            if (b[i] < '0' || b[i] > '9')
                return -1;
            ticks += (b[i] - '0') * unit;
        }
        return ticks;
    }

    private static int Digits(byte[] b, int start, int count)
    {
        int value = 0;
        for (int i = start; i < start + count; i++)
        {
            if (b[i] < '0' || b[i] > '9')
                return -1;
            value = value * 10 + b[i] - '0';
        }
        return value;
    }

    private static bool ParseNumber(byte[] b, int start, int end, out double value)
    {
        int i = start, digits = 0, decimals = -1;
        bool negative = b[i] == '-';
        long number = 0;
        for (i += negative ? 1 : 0; i < end; i++)
        {
            if (b[i] >= '0' && b[i] <= '9' && digits < 18)
            {
                number = number * 10 + b[i] - '0';
                digits++;
                if (decimals >= 0)
                    decimals++;
            }
            else if (b[i] == '.' && decimals < 0)
                decimals = 0;
            else
                break;
        }

        if (i == end && digits > 0)
        {
            value = number;
            if (decimals > 0)
                value /= Powers[decimals];
            if (negative)
                value = -value;
            return true;
        }

        string text = Encoding.UTF8.GetString(b, start, end - start);
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value);
    }

    private static readonly double[] Powers = { 1, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18 };
}
'@
}

function ConvertTo-LhmTime {
    param([long] $Ticks)
    if ($Ticks -le 0) { return $null }
    # The log's own clock. A space instead of 'T' keeps PowerShell 7 from guessing a time zone.
    return ([datetime]$Ticks).ToString('yyyy-MM-dd HH:mm:ss.fff', $invariant)
}

function ConvertTo-LhmNumber {
    param([double] $Value, [int] $Decimals = 3)
    if ([double]::IsNaN($Value) -or [double]::IsInfinity($Value)) { return $null }
    return [Math]::Round($Value, $Decimals)
}

function Get-LhmTreeSensors {
    param([Parameter(Mandatory)][string] $TreePath)
    $sensors = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([System.StringComparer]::Ordinal)
    try { $tree = [System.IO.File]::ReadAllText($TreePath) | ConvertFrom-Json } catch { throw "The sensor tree '$TreePath' is not JSON: $($_.Exception.Message)" }
    $open = New-Object System.Collections.Generic.Stack[object]
    $open.Push($tree)
    while ($open.Count -gt 0) {
        $node = $open.Pop()
        $fields = $node.PSObject.Properties
        if ($fields['SensorId'] -and $node.SensorId) { $sensors[[string]$node.SensorId] = [string]$node.Text }
        if ($fields['Children']) { foreach ($child in $node.Children) { if ($null -ne $child) { $open.Push($child) } } }
    }
    if ($sensors.Count -eq 0) { throw "The sensor tree '$TreePath' holds no sensors. Save http://<host>:<port>/data.json." }
    $label = if ($tree.PSObject.Properties['Children'] -and @($tree.Children).Count -gt 0) { [string]$tree.Children[0].Text } else { $null }
    return [pscustomobject]@{ Label = $label; Sensors = $sensors }
}

function Compare-LhmColumns {
    param([Parameter(Mandatory)][object] $Scan)

    if (-not $InventoryPath) { return [ordered]@{ status = 'unknown'; reason = 'No sensor tree was given.' } }
    $treePath = $PSCmdlet.GetUnresolvedProviderPathFromPSPath($InventoryPath)
    if (-not [System.IO.File]::Exists($treePath)) { throw "The sensor tree '$treePath' does not exist." }
    $tree = Get-LhmTreeSensors $treePath
    $time = if ($null -ne $InventoryTime) { [datetime]$InventoryTime } else { [System.IO.File]::GetLastWriteTime($treePath) }
    $about = [ordered]@{ label = $tree.Label; time = ConvertTo-LhmTime $time.Ticks; timeFrom = $(if ($null -ne $InventoryTime) { 'parameter' } else { 'file time' }); sensors = $tree.Sensors.Count }

    # A tree tells which sensors were there at its own time, and only then.
    $margin = [timespan]::FromMinutes(2).Ticks
    if ($Scan.Rows -eq 0 -or $time.Ticks -lt $Scan.FirstRow - $margin -or $time.Ticks -gt $Scan.LastRow + $margin) {
        return [ordered]@{ status = 'unknown'; reason = 'The sensor tree was not saved while these rows were written.'; tree = $about }
    }

    $columns = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([System.StringComparer]::Ordinal)
    foreach ($column in $Scan.Columns) { $columns[$column.Id] = $column }
    $live = @($tree.Sensors.Keys | Where-Object { -not $columns.ContainsKey($_) })
    $gone = @($columns.Keys | Where-Object { -not $tree.Sensors.ContainsKey($_) })
    $renamed = @($columns.Keys | Where-Object { $tree.Sensors.ContainsKey($_) -and $tree.Sensors[$_] -cne $columns[$_].Name })
    foreach ($list in $live, $gone, $renamed) { [Array]::Sort($list, [System.StringComparer]::Ordinal) }
    return [ordered]@{
        status                  = 'compared'
        reason                  = 'The sensor tree was saved while these rows were written.'
        tree                    = $about
        shared                  = $columns.Count - $gone.Count
        liveWithoutColumn       = @($live | ForEach-Object { [ordered]@{ id = $_; name = $tree.Sensors[$_] } })
        columnWithoutLiveSensor = @($gone | ForEach-Object { [ordered]@{ id = $_; name = $columns[$_].Name } })
        otherName               = @($renamed | ForEach-Object { [ordered]@{ id = $_; log = $columns[$_].Name; tree = $tree.Sensors[$_] } })
    }
}

# --- Read
$fullPath = $PSCmdlet.GetUnresolvedProviderPathFromPSPath($Path)
if (-not [System.IO.File]::Exists($fullPath)) { throw "The log '$fullPath' does not exist." }
$fromTicks = if ($null -ne $From) { ([datetime]$From).Ticks } else { [long]::MinValue }
$toTicks = if ($null -ne $To) { ([datetime]$To).Ticks } else { [long]::MaxValue }
$isZip = [System.IO.Path]::GetExtension($fullPath) -eq '.zip'
$grew = $false
$file = New-Object System.IO.FileStream $fullPath, 'Open', 'Read', ([System.IO.FileShare]'ReadWrite, Delete')
try {
    $source = [ordered]@{ path = $fullPath; kind = $(if ($isZip) { 'zip' } else { 'csv' }); entry = $null; bytes = 0; sha256 = $null; compressedBytes = $null; compressedShare = $null }
    if ($isZip) {
        Add-Type -AssemblyName System.IO.Compression
        try { $archive = New-Object System.IO.Compression.ZipArchive $file, ([System.IO.Compression.ZipArchiveMode]::Read) }
        catch { throw "'$fullPath' cannot be read as a ZIP: $($_.Exception.InnerException.Message)" }
        try {
            if ($archive.Entries.Count -ne 1) { throw "'$fullPath' must hold exactly one file. It holds $($archive.Entries.Count)." }
            $entry = $archive.Entries[0]
            $stream = $entry.Open()
            try { $scan = [LhmLogScan]::Read($stream, [long]::MaxValue, $fromTicks, $toTicks, $GapSeconds) } finally { $stream.Dispose() }
            if ($scan.Bytes -ne $entry.Length) { throw "'$fullPath' is damaged. Its file should have $($entry.Length) bytes and has $($scan.Bytes)." }
            $source.entry = $entry.FullName
            $source.compressedBytes = $file.Length
            $source.compressedShare = if ($scan.Bytes -gt 0) { ConvertTo-LhmNumber ($file.Length / $scan.Bytes) 4 } else { $null }
        }
        finally { $archive.Dispose() }
    }
    else {
        # The app may be writing. Everything up to the length at this moment is one consistent state.
        $length = $file.Length
        $scan = [LhmLogScan]::Read($file, $length, $fromTicks, $toTicks, $GapSeconds)
        $grew = $file.Length -ne $length
    }
}
catch [System.Management.Automation.MethodInvocationException] {
    throw "'$fullPath': $($_.Exception.InnerException.Message)"
}
finally { $file.Dispose() }
$source.bytes = $scan.Bytes
$source.sha256 = $scan.Sha256

# --- Shape the report
$reasons = @(
    if ($scan.LatestTime -ge [datetime]::Today.Ticks) { 'log of the current day' }
    if ($grew) { 'written while it was read' }
    if ($scan.TrailingBytes -gt 0) { 'the last row is cut off' }
)
$columnCount = $scan.Columns.Length
$neverFilled = New-Object int[] $scan.Devices.Length
$unreadable = New-Object long[] $scan.Devices.Length
$unreadableText = New-Object string[] $scan.Devices.Length
foreach ($column in $scan.Columns) {
    if ($column.Values -eq 0) { $neverFilled[$column.Device]++ }
    if ($column.Unreadable -gt 0) {
        $unreadable[$column.Device] += $column.Unreadable
        if (-not $unreadableText[$column.Device]) { $unreadableText[$column.Device] = $column.UnreadableText }
    }
}

$devices = for ($i = 0; $i -lt $scan.Devices.Length; $i++) {
    $device = $scan.Devices[$i]
    # A row is complete when every column that ever had a value has one. The number of values tells: no other column can fill in for a missing one.
    $filled = $device.Columns - $neverFilled[$i]
    $complete = if ($filled -gt 0) { $device.RowsByValues[$filled] } else { 0 }
    [ordered]@{
        id                     = $device.Id
        columns                = $device.Columns
        columnsWithoutAnyValue = $neverFilled[$i]
        unreadableCells        = $unreadable[$i]
        unreadableText         = $(if ($unreadable[$i] -gt 0) { $unreadableText[$i] } else { $null })
        rowsComplete           = $complete
        rowsPartial            = $scan.Rows - $complete - $device.RowsByValues[0]
        rowsEmpty              = $device.RowsByValues[0]
        secondsEmpty           = ConvertTo-LhmNumber $device.EmptySeconds
        longestEmpty           = $(if ($device.LongestEmptyRows -gt 0) { [ordered]@{ rows = $device.LongestEmptyRows; from = ConvertTo-LhmTime $device.LongestEmptyFrom; to = ConvertTo-LhmTime $device.LongestEmptyTo } } else { $null })
        firstValue             = ConvertTo-LhmTime $device.FirstValue
        lastValue              = ConvertTo-LhmTime $device.LastValue
        emptySince             = $(if ($device.EmptyRows -gt 0) { ConvertTo-LhmTime $device.EmptyFrom } else { $null })
    }
}

$cells = [ordered]@{ total = $scan.Rows * $columnCount; values = 0L; zeros = 0L; blanks = 0L; unreadable = 0L; reconciled = $false }
$types = New-Object 'System.Collections.Generic.SortedDictionary[string,int]' ([System.StringComparer]::Ordinal)
$sensors = foreach ($column in $scan.Columns) {
    $cells.values += $column.Values
    $cells.zeros += $column.Zeros
    $cells.blanks += $column.Blanks
    $cells.unreadable += $column.Unreadable
    if ($types.ContainsKey($column.Type)) { $types[$column.Type]++ } else { $types.Add($column.Type, 1) }
    [ordered]@{
        id             = $column.Id
        name           = $column.Name
        type           = $column.Type
        values         = $column.Values
        zeros          = $column.Zeros
        blanks         = $column.Blanks
        unreadable     = $column.Unreadable
        unreadableText = $column.UnreadableText
        least          = ConvertTo-LhmNumber $column.Least 6
        greatest       = ConvertTo-LhmNumber $column.Greatest 6
        changes        = $column.Changes
        smallestChange = ConvertTo-LhmNumber $column.SmallestChange 6
        largestChange  = ConvertTo-LhmNumber $column.LargestChange 6
        firstValue     = ConvertTo-LhmTime $column.FirstValue
        lastValue      = ConvertTo-LhmTime $column.LastValue
        review         = $(if ($column.Rail -ge 0) { [ordered]@{ low = [LhmLogScan]::RailLow[$column.Rail]; high = [LhmLogScan]::RailHigh[$column.Rail]; outside = $column.OutsideBand; inAnotherRail = $column.InOtherBand } } else { $null })
    }
}
$cells.reconciled = $cells.values + $cells.blanks + $cells.unreadable -eq $cells.total
$typeCounts = [ordered]@{}
foreach ($type in $types.Keys) { $typeCounts[$type] = $types[$type] }

$rowsReconciled = $scan.Lines -eq 2 + $scan.Rows + $scan.OutsideWindow + $scan.WrongWidth + $scan.UnreadableTime + $scan.EmptyLines
$finished = $reasons.Count -eq 0
$regimes = for ($i = 0; $i -lt [LhmLogScan]::RegimeFrom.Length; $i++) {
    if ($scan.RegimeGaps[$i] -gt 0) {
        [ordered]@{
            fromSeconds = [LhmLogScan]::RegimeFrom[$i]
            toSeconds   = $(if ($i + 1 -lt [LhmLogScan]::RegimeFrom.Length) { [LhmLogScan]::RegimeFrom[$i + 1] } else { $null })
            gaps        = $scan.RegimeGaps[$i]
            seconds     = ConvertTo-LhmNumber $scan.RegimeSeconds[$i]
        }
    }
}
$median = ConvertTo-LhmNumber $scan.Quantile(0.5)

$sampling = $null
if ($PSBoundParameters.ContainsKey('MinimumTimeConstantSeconds')) {
    $limit = [Math]::PI * $MinimumTimeConstantSeconds
    $safe = $limit / $SafetyFactor
    $steps = if ($null -ne $median -and $median -gt 0) { [Math]::Floor($safe / $median) } else { 0 }
    $sampling = [ordered]@{
        minimumTimeConstantSeconds = $MinimumTimeConstantSeconds
        safetyFactor               = $SafetyFactor
        limitSeconds               = ConvertTo-LhmNumber $limit
        safeSeconds                = ConvertTo-LhmNumber $safe
        observedMedianSeconds      = $median
        candidateSeconds           = $(if ($steps -ge 2) { ConvertTo-LhmNumber ($steps * $median) } else { $null })
        basis                      = 'First-order system: bandwidth 1/(2*pi*tau), so samples may be pi*tau apart, divided by the safety factor and rounded down to whole source steps. A planning bound only. Nothing was resampled.'
    }
}

$report = [ordered]@{
    schema       = 'sq.lhm.log-analysis'
    version      = 1
    source       = $source
    completeness = [ordered]@{
        complete              = $finished
        reasons               = $reasons
        eligibleForConversion = $finished -and $scan.Rows -gt 0 -and $scan.WrongWidth -eq 0 -and $scan.UnreadableTime -eq 0 -and $cells.unreadable -eq 0
    }
    window       = [ordered]@{
        from     = ConvertTo-LhmTime $(if ($null -ne $From) { $fromTicks } else { 0 })
        to       = ConvertTo-LhmTime $(if ($null -ne $To) { $toTicks } else { 0 })
        firstRow = ConvertTo-LhmTime $scan.FirstRow
        lastRow  = ConvertTo-LhmTime $scan.LastRow
        seconds  = ConvertTo-LhmNumber (($scan.LastRow - $scan.FirstRow) / 1e7)
    }
    rows         = [ordered]@{
        lines                  = $scan.Lines
        read                   = $scan.Rows
        outsideWindow          = $scan.OutsideWindow
        wrongWidth             = $scan.WrongWidth
        unreadableTime         = $scan.UnreadableTime
        emptyLines             = $scan.EmptyLines
        incompleteLastRowBytes = $scan.TrailingBytes
        reversals              = $scan.Reversals
        repeatedTimes          = $scan.RepeatedTimes
        reconciled             = $rowsReconciled
        wrongWidthLines        = @($scan.WidthNotes | ForEach-Object { [ordered]@{ line = $_.Line; fields = [int]$_.Text } })
        unreadableTimeLines    = @($scan.TimeNotes | ForEach-Object { [ordered]@{ line = $_.Line; text = $_.Text } })
        reversalLines          = @($scan.ReversalNotes | ForEach-Object { [ordered]@{ line = $_.Line; before = ConvertTo-LhmTime $_.From; after = ConvertTo-LhmTime $_.To } })
    }
    gaps         = [ordered]@{
        count              = $scan.Gaps
        medianSeconds      = $median
        p95Seconds         = ConvertTo-LhmNumber $scan.Quantile(0.95)
        longestSeconds     = $(if ($scan.Gaps -gt 0) { ConvertTo-LhmNumber ($scan.LongestGap / 1e7) } else { $null })
        thresholdSeconds   = $GapSeconds
        periodsWithoutRows = $scan.PeriodsWithoutRows
        secondsWithoutRows = ConvertTo-LhmNumber $scan.SecondsWithoutRows
        secondsWithRows    = ConvertTo-LhmNumber $scan.SecondsWithRows
        longest            = @($scan.LongestGaps | ForEach-Object { [ordered]@{ from = ConvertTo-LhmTime $_.From; to = ConvertTo-LhmTime $_.To; seconds = ConvertTo-LhmNumber (($_.To - $_.From) / 1e7) } })
        regimes            = @($regimes)
    }
    columns      = [ordered]@{
        count                 = $columnCount
        repeatedIdentifiers   = $columnCount - @($scan.Columns | ForEach-Object { $_.Id } | Sort-Object -Unique -CaseSensitive).Count
        byType                = $typeCounts
        coverage              = Compare-LhmColumns $scan
    }
    cells        = $cells
    devices      = @($devices)
    sensors      = @($sensors)
    sampling     = $sampling
}

if ($Format -eq 'Json') {
    ConvertTo-Json -InputObject $report -Depth 9
    return
}

# --- Print it
function Format-LhmText {
    param([Parameter(Mandatory)][string] $Pattern, [Parameter(ValueFromRemainingArguments)][object[]] $Values)
    return [string]::Format($invariant, $Pattern, $Values)
}

function Format-LhmShare {
    param([long] $Part, [long] $Whole)
    if ($Whole -eq 0) { return '-' }
    return Format-LhmText '{0:N0} ({1:0.0}%)' $Part ([Math]::Round(100.0 * $Part / $Whole, 1))
}

# Round before formatting. The PowerShell versions treat a tie such as 12.5 differently when they format it.
function Format-LhmSeconds { param([double] $Seconds) return Format-LhmText '{0:N1} s' ([Math]::Round($Seconds, 1)) }

function Format-LhmClock { param([string] $Time) return $Time.Substring(11, 8) }

# Names the devices of these sensors. Several devices of one kind, such as virtual network adapters, share a line.
function Format-LhmDevices {
    param([Parameter(Mandatory)][AllowEmptyCollection()][string[]] $Sensors)
    foreach ($kind in $Sensors | Group-Object { $_.Split('/')[1] } | Sort-Object Name) {
        $ids = @($kind.Group | ForEach-Object { $_ -replace '/[^/]+/[^/]+$', '' } | Sort-Object -Unique)
        Format-LhmText '{0:N0} of {1}' $kind.Count $(if ($ids.Count -eq 1) { $ids[0] } else { Format-LhmText '{0:N0} devices /{1}' $ids.Count $kind.Name })
    }
}

$rows = $report.rows
$gaps = $report.gaps
$coverage = $report.columns.coverage
Format-LhmText 'Log report, read only: {0}' ([System.IO.Path]::GetFileName($fullPath))
Format-LhmText '  Input     {0:N0} bytes{1}' $source.bytes $(if ($isZip) { Format-LhmText ', {0:N0} in the ZIP ({1:0.0}%)' $source.compressedBytes ([Math]::Round(100 * $source.compressedShare, 1)) } else { '' })
Format-LhmText '  State     {0}' $(if ($finished) { 'finished' } else { 'not finished: ' + ($reasons -join ', ') })
if ($scan.Rows -eq 0) { Format-LhmText '  Window    no rows' }
else { Format-LhmText '  Window    {0} to {1}, in the clock of the log' $report.window.firstRow $report.window.lastRow }
Format-LhmText '  Rows      {0:N0} read, {1:N0} outside the window, {2:N0} with a wrong width, {3:N0} without a readable time, {4:N0} empty lines' $rows.read $rows.outsideWindow $rows.wrongWidth $rows.unreadableTime $rows.emptyLines
if ($rows.reversals + $rows.repeatedTimes -gt 0) { Format-LhmText '            {0:N0} times the clock went back, {1:N0} times it stood still' $rows.reversals $rows.repeatedTimes }
foreach ($note in $rows.wrongWidthLines) { Format-LhmText '            line {0}: {1} fields instead of {2}' $note.line $note.fields ($columnCount + 1) }
foreach ($note in $rows.unreadableTimeLines) { Format-LhmText "            line {0}: '{1}' is no time" $note.line $note.text }
foreach ($note in $rows.reversalLines) { Format-LhmText '            line {0}: from {1} back to {2}' $note.line $note.before $note.after }
if ($gaps.count -gt 0) {
    Format-LhmText '  Pauses    median {0:0.000} s, 95% within {1:0.000} s, longest {2:0.000} s' $gaps.medianSeconds $gaps.p95Seconds $gaps.longestSeconds
    Format-LhmText '            {0:N0} periods without rows of {1:0.###} s or more, {2} in all' $gaps.periodsWithoutRows $gaps.thresholdSeconds (Format-LhmSeconds $gaps.secondsWithoutRows)
    foreach ($gap in $gaps.longest | Where-Object { $_.seconds -ge $GapSeconds }) { Format-LhmText '            {0} to {1}: {2}' $gap.from (Format-LhmClock $gap.to) (Format-LhmSeconds $gap.seconds) }
    foreach ($regime in $gaps.regimes) { Format-LhmText '            {0,-16} {1,9:N0} pauses, {2,10}' $(if ($null -eq $regime.toSeconds) { Format-LhmText '{0} s or more' $regime.fromSeconds } else { Format-LhmText '{0} to {1} s' $regime.fromSeconds $regime.toSeconds }) $regime.gaps (Format-LhmSeconds $regime.seconds) }
}
Format-LhmText '  Columns   {0:N0} sensors of {1:N0} devices' $columnCount $scan.Devices.Length
Format-LhmText '            {0}' (($typeCounts.Keys | ForEach-Object { "$($typeCounts[$_]) $_" }) -join ', ')
if ($coverage.status -eq 'unknown') { Format-LhmText '  Missing   unknown. {0}' $coverage.reason }
else {
    Format-LhmText '  Missing   tree of {0} at {1} ({2}): {3:N0} sensors, {4:N0} of them with a column' $coverage.tree.label $coverage.tree.time $coverage.tree.timeFrom $coverage.tree.sensors $coverage.shared
    foreach ($list in @('live sensors without a column', $coverage.liveWithoutColumn), @('columns without a live sensor', $coverage.columnWithoutLiveSensor)) {
        $devicesOfList = @(Format-LhmDevices @($list[1] | ForEach-Object { $_.id }))
        Format-LhmText '            {0:N0} {1}{2}' @($list[1]).Count $list[0] $(if ($devicesOfList.Count -gt 0) { ': ' + ($devicesOfList -join ', ') } else { '' })
    }
    foreach ($other in $coverage.otherName) { Format-LhmText "            {0} is '{1}' in the log and '{2}' in the tree" $other.id $other.log $other.tree }
}
Format-LhmText '  Cells     {0:N0}: {1:N0} values ({2:N0} of them zero), {3:N0} blank, {4:N0} unreadable' $cells.total $cells.values $cells.zeros $cells.blanks $cells.unreadable
if (-not ($rowsReconciled -and $cells.reconciled)) { '  WARNING   rows or cells do not add up. Do not use this report.' }

if ($scan.Rows -gt 0) {
    $flawless = @($devices | Where-Object { $_.rowsPartial + $_.rowsEmpty + $_.columnsWithoutAnyValue + $_.unreadableCells -eq 0 -and $_.id -notlike '/psu/*' })
    $silent = @($devices | Where-Object { $_.rowsEmpty -eq $rows.read })
    ''
    'Rows by device. A pause between rows counts for no device.'
    Format-LhmText '  {0,16} {1,16} {2,16}   {3}' 'all values' 'some' 'none' 'device'
    foreach ($device in $devices | Where-Object { $flawless -notcontains $_ -and $silent -notcontains $_ } | Sort-Object { $_.rowsComplete }, { $_.id }) {
        $notes = @(
            if ($device.unreadableCells -gt 0) { Format-LhmText "{0:N0} cells hold no number, the first one '{1}'" $device.unreadableCells $device.unreadableText }
            if ($device.columnsWithoutAnyValue -gt 0) { Format-LhmText '{0} of {1} columns never had a value' $device.columnsWithoutAnyValue $device.columns }
            if ($null -ne $device.emptySince) { "no value since $(Format-LhmClock $device.emptySince)" }
            elseif ($device.rowsEmpty -gt 0) { Format-LhmText 'longest empty run {0:N0} rows, {1} to {2}' $device.longestEmpty.rows (Format-LhmClock $device.longestEmpty.from) (Format-LhmClock $device.longestEmpty.to) }
            if ($device.rowsEmpty -gt 0) { Format-LhmText '{0} without any value' (Format-LhmSeconds $device.secondsEmpty) }
        )
        Format-LhmText '  {0,16} {1,16} {2,16}   {3}{4}' (Format-LhmShare $device.rowsComplete $rows.read) (Format-LhmShare $device.rowsPartial $rows.read) (Format-LhmShare $device.rowsEmpty $rows.read) $device.id $(if ($notes.Count -gt 0) { ': ' + ($notes -join '; ') } else { '' })
    }
    if ($silent.Count -gt 0) { Format-LhmText '  {0:N0} devices had no value at all. Their columns: {1}.' $silent.Count (@(Format-LhmDevices @($scan.Columns | Where-Object { $silent.id -contains $scan.Devices[$_.Device].Id } | ForEach-Object { $_.Id })) -join ', ') }
    if ($flawless.Count -gt 0) { Format-LhmText '  {0:N0} devices had every value in every row.' $flawless.Count }

    $supply = @($sensors | Where-Object { $_.id -like '/psu/*' })
    if ($supply.Count -gt 0) {
        ''
        'Power supply. The review ranges only flag values, and flagged values stay in the log.'
        foreach ($sensor in $supply) {
            $review = if ($null -eq $sensor.review) { '' } else { Format-LhmText '; {0:N0} outside {1} to {2} V, {3:N0} of them in the range of another rail' $sensor.review.outside $sensor.review.low $sensor.review.high $sensor.review.inAnotherRail }
            Format-LhmText '  {0,-34} {1,-13} {2,9:N0} values, {3,7:N0} blank, {4,7:N0} zero{5}' $sensor.id $sensor.name $sensor.values $sensor.blanks $sensor.zeros $review
        }
    }
}

if ($null -ne $sampling) {
    ''
    Format-LhmText 'Sampling. For a time constant of {0} s samples may be {1} s apart, or {2} s with a safety factor of {3}.' $sampling.minimumTimeConstantSeconds $sampling.limitSeconds $sampling.safeSeconds $sampling.safetyFactor
    if ($null -eq $sampling.candidateSeconds) { '  This log is not faster than that. Keep every row.' } else { Format-LhmText '  One row in {0} would do. {1}' ([Math]::Round($sampling.candidateSeconds / $median)) $sampling.basis }
}

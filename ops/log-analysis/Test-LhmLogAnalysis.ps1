[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$analyzer = Join-Path $PSScriptRoot 'Measure-LhmLogAnalysis.ps1'
$invariant = [System.Globalization.CultureInfo]::InvariantCulture
$tempBase = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
$root = Join-Path $tempBase ('sq-lhm-log-analysis-' + [guid]::NewGuid().ToString('N'))
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

# One spelling for equal values, because the PowerShell versions read a number from JSON as different types.
function Get-Canonical {
    param([AllowNull()][object] $Value)
    if ($null -eq $Value) { return 'null' }
    if ($Value -is [bool]) { return "$Value".ToLowerInvariant() }
    if ($Value -is [string]) { return "'$Value'" }
    if ($Value -is [System.Collections.IEnumerable]) { return '[' + (@($Value | ForEach-Object { Get-Canonical $_ }) -join ', ') + ']' }
    if ($Value -is [ValueType]) { return ([double]$Value).ToString('R', $invariant) }
    return '{' + (@($Value.PSObject.Properties | ForEach-Object { "$($_.Name): $(Get-Canonical $_.Value)" }) -join ', ') + '}'
}

function Assert-Equal {
    param([AllowNull()][object] $Expected, [AllowNull()][object] $Actual, [Parameter(Mandatory)][string] $What)
    $left = Get-Canonical $Expected
    $right = Get-Canonical $Actual
    if ($left -cne $right) { throw "Assertion failed: $What. Expected $left, got $right." }
}

function Assert-Refused {
    param([Parameter(Mandatory)][string] $Path, [Parameter(Mandatory)][string] $Reason)
    $message = $null
    try { $null = & $analyzer $Path -Format Json } catch { $message = $_.Exception.Message }
    if ($null -eq $message -or $message -notlike "*$Reason*") { throw "Assertion failed: '$Path' must be refused with '$Reason'. Got '$message'." }
}

# Name, content and time of every file in the test folder
function Get-FolderState {
    $hash = [System.Security.Cryptography.SHA256]::Create()
    try { return @(Get-ChildItem -LiteralPath $root | Sort-Object Name | ForEach-Object { "$($_.Name) $([BitConverter]::ToString($hash.ComputeHash([System.IO.File]::ReadAllBytes($_.FullName)))) $($_.LastWriteTimeUtc.Ticks)" }) }
    finally { $hash.Dispose() }
}

function Get-Report {
    param([Parameter(Mandatory)][string] $Path, [hashtable] $With = @{})
    return (& $analyzer $Path -Format Json @With | ConvertFrom-Json)
}

function Get-One {
    param([Parameter(Mandatory)][object[]] $From, [Parameter(Mandatory)][string] $Id)
    $found = @($From | Where-Object { $_.id -ceq $Id })
    if ($found.Count -ne 1) { throw "Assertion failed: expected one entry '$Id', found $($found.Count)." }
    return $found[0]
}

# Rows are ordered dictionaries: 'time' and a value for each sensor identifier. A missing value is a blank cell.
function Write-Log {
    param([Parameter(Mandatory)][string] $Name, [Parameter(Mandatory)][object[]] $Sensors, [Parameter(Mandatory)][AllowEmptyCollection()][object[]] $Rows, [string] $End = "`r`n")
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add(',' + (($Sensors | ForEach-Object { $_.Id }) -join ','))
    $lines.Add('Time,' + (($Sensors | ForEach-Object { '"' + $_.Name.Replace('"', '""') + '"' }) -join ','))
    foreach ($row in $Rows) {
        $cells = foreach ($sensor in $Sensors) { if ($row.Contains($sensor.Id)) { [string]::Format($invariant, '{0}', $row[$sensor.Id]) } else { '' } }
        $lines.Add($row['time'].ToString('MM\/dd\/yyyy HH\:mm\:ss.fff', $invariant) + ',' + (@($cells) -join ','))
    }
    $path = Join-Path $root $Name
    [System.IO.File]::WriteAllText($path, ($lines -join "`r`n") + $End, (New-Object System.Text.UTF8Encoding $false))
    return $path
}

function Write-Zip {
    param([Parameter(Mandatory)][string] $Name, [Parameter(Mandatory)][string[]] $Files)
    $path = Join-Path $root $Name
    $zip = [System.IO.Compression.ZipFile]::Open($path, 'Create')
    try { foreach ($file in $Files) { $null = [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file, (Split-Path $file -Leaf)) } }
    finally { $zip.Dispose() }
    return $path
}

function Write-Tree {
    param([Parameter(Mandatory)][string] $Name, [Parameter(Mandatory)][object[]] $Sensors)
    $devices = foreach ($group in ($Sensors | Group-Object { $_.Id -replace '/[^/]+/[^/]+$', '' })) {
        [ordered]@{ Text = "Device $($group.Name)"; HardwareId = $group.Name; Children = @([ordered]@{ Text = 'Readings'; Children = @($group.Group | ForEach-Object { [ordered]@{ Text = $_.Name; SensorId = $_.Id; RawValue = 1; Children = @() } }) }) }
    }
    $path = Join-Path $root $Name
    [System.IO.File]::WriteAllText($path, (ConvertTo-Json -Depth 9 ([ordered]@{ Text = 'Sensor'; Children = @([ordered]@{ Text = 'TEST-HOST'; Children = @($devices) }) })))
    return $path
}

function New-Sensor { param([string] $Id, [string] $Name) return [pscustomobject]@{ Id = $Id; Name = $Name } }

$sensors = @(
    (New-Sensor '/lpc/board/0/fan/0' 'Fan #1'), (New-Sensor '/lpc/board/0/temperature/0' 'CPU "socket", rear'),
    (New-Sensor '/psu/corsair/0/voltage/4' '+12V'), (New-Sensor '/psu/corsair/0/voltage/5' '+5V'), (New-Sensor '/psu/corsair/0/voltage/6' '+3.3V'), (New-Sensor '/psu/corsair/0/current/7' '+12V'),
    (New-Sensor '/nic/a/throughput/7' 'Upload Speed'),
    (New-Sensor '/memory/dimm/1/temperature/0' 'DIMM #1')
)
$start = [datetime]'2020-01-09T10:00:00.250'

# A minute of a normal day with everything that goes wrong in one. Row 20 comes 12.5 s late.
$rows = foreach ($i in 0..59) {
    $late = if ($i -ge 20) { 11.5 } else { 0 }
    $row = [ordered]@{ time = $start.AddSeconds($i + $late); '/lpc/board/0/fan/0' = 0; '/lpc/board/0/temperature/0' = 40.5 + ($i % 2) / 2 }
    if ($i -notin 30, 31, 32, 40) { $row['/psu/corsair/0/voltage/4'] = 12.125 }                    # 30 to 32: empty poll. 40: partial poll.
    if ($i -notin 30, 31, 32, 40) { $row['/psu/corsair/0/voltage/5'] = if ($i -eq 50) { 3.3125 } else { 5 } }
    if ($i -notin 30, 31, 32) { $row['/psu/corsair/0/voltage/6'] = if ($i -eq 51) { 4.0 } else { 3.3125 } }
    if ($i -notin 30, 31, 32) { $row['/psu/corsair/0/current/7'] = '1.5E-05' }
    if ($i -lt 25) { $row['/nic/a/throughput/7'] = $i * 100 }                                       # adapter removed
    if ($i -ge 45) { $row['/memory/dimm/1/temperature/0'] = 38 }                                     # sensor back in the middle of the day
    $row
}

try {
    $null = [System.IO.Directory]::CreateDirectory($root)
    $csv = Write-Log 'LibreHardwareMonitorLog-2020-01-09.csv' $sensors $rows
    $zip = Write-Zip 'LibreHardwareMonitorLog-2020-01-09.zip' @($csv)
    $before = Get-FolderState

    # --- What the log holds
    $report = Get-Report $csv
    Assert-Equal @('sq.lhm.log-analysis', 1) @($report.schema, $report.version) 'schema'
    Assert-Equal @(62, 60, 0, 0, 0, 0, 0, 0, $true) @($report.rows.lines, $report.rows.read, $report.rows.outsideWindow, $report.rows.wrongWidth, $report.rows.unreadableTime, $report.rows.reversals, $report.rows.repeatedTimes, $report.rows.incompleteLastRowBytes, $report.rows.reconciled) 'rows'
    Assert-Equal @('2020-01-09 10:00:00.250', '2020-01-09 10:01:10.750', 70.5) @($report.window.firstRow, $report.window.lastRow, $report.window.seconds) 'window'
    Assert-Equal @(59, 1, 1, 12.5, 1, 12.5) @($report.gaps.count, $report.gaps.medianSeconds, $report.gaps.p95Seconds, $report.gaps.longestSeconds, $report.gaps.periodsWithoutRows, $report.gaps.secondsWithoutRows) 'gaps'
    Assert-Equal @(, @('2020-01-09 10:00:19.250', '2020-01-09 10:00:31.750', 12.5)) @($report.gaps.longest | Where-Object { $_.seconds -ge 5 } | ForEach-Object { , @($_.from, $_.to, $_.seconds) }) 'the delayed row'
    # 60 rows x 8 columns; blank: PSU 3 x 4 + 2, adapter 35, memory module 45
    Assert-Equal @(480, 386, 61, 94, 0, $true) @($report.cells.total, $report.cells.values, $report.cells.zeros, $report.cells.blanks, $report.cells.unreadable, $report.cells.reconciled) 'cells'

    $fan = Get-One $report.sensors '/lpc/board/0/fan/0'
    Assert-Equal @('Fan #1', 'fan', 60, 60, 0, 0) @($fan.name, $fan.type, $fan.values, $fan.zeros, $fan.blanks, $fan.changes) 'a stopped fan reads zero and is not missing'
    $board = Get-One $report.sensors '/lpc/board/0/temperature/0'
    Assert-Equal @('CPU "socket", rear', 40.5, 41, 59, 0.5, 0.5) @($board.name, $board.least, $board.greatest, $board.changes, $board.smallestChange, $board.largestChange) 'quoted name and observed changes'
    $current = Get-One $report.sensors '/psu/corsair/0/current/7'
    Assert-Equal @(57, 0, 3) @($current.values, $current.zeros, $current.blanks) 'a tiny value in exponent form is a value and not zero'

    $psu = Get-One $report.devices '/psu/corsair/0'
    Assert-Equal @(4, 0, 56, 1, 3, 3) @($psu.columns, $psu.columnsWithoutAnyValue, $psu.rowsComplete, $psu.rowsPartial, $psu.rowsEmpty, $psu.secondsEmpty) 'PSU rows'
    Assert-Equal @(3, '2020-01-09 10:00:41.750', '2020-01-09 10:00:44.750', $null) @($psu.longestEmpty.rows, $psu.longestEmpty.from, $psu.longestEmpty.to, $psu.emptySince) 'the longest empty poll'
    $rail5 = Get-One $report.sensors '/psu/corsair/0/voltage/5'
    $rail3 = Get-One $report.sensors '/psu/corsair/0/voltage/6'
    Assert-Equal @(56, 4, 4.5, 5.5, 1, 1) @($rail5.values, $rail5.blanks, $rail5.review.low, $rail5.review.high, $rail5.review.outside, $rail5.review.inAnotherRail) 'a +5V reading that belongs to +3.3V'
    Assert-Equal @(57, 3, 1, 0) @($rail3.values, $rail3.blanks, $rail3.review.outside, $rail3.review.inAnotherRail) 'a +3.3V reading outside every band'
    $adapter = Get-One $report.devices '/nic/a'
    Assert-Equal @(25, 0, 35, '2020-01-09 10:00:36.750') @($adapter.rowsComplete, $adapter.rowsPartial, $adapter.rowsEmpty, $adapter.emptySince) 'the removed adapter'
    $module = Get-One $report.devices '/memory/dimm/1'
    Assert-Equal @(15, 45, '2020-01-09 10:00:56.750', $null) @($module.rowsComplete, $module.rowsEmpty, $module.firstValue, $module.emptySince) 'the sensor that came back'
    # The gap of 12.5 s has no rows. It counts for no device.
    Assert-Equal 44 $module.secondsEmpty 'time without values'
    Assert-Equal @($true, $true, 0) @($report.completeness.complete, $report.completeness.eligibleForConversion, @($report.completeness.reasons).Count) 'a finished day'
    Assert-Equal @('unknown', 8) @($report.columns.coverage.status, $report.columns.count) 'without a sensor tree nobody knows which columns are missing'
    Write-Host 'PASS: every row and cell of the fixture is accounted for'

    # --- The same data in another form gives the same report
    $zipReport = Get-Report $zip
    Assert-Equal @('zip', 'LibreHardwareMonitorLog-2020-01-09.csv', $report.source.sha256, (Get-Item $zip).Length) @($zipReport.source.kind, $zipReport.source.entry, $zipReport.source.sha256, $zipReport.source.compressedBytes) 'the archive'
    foreach ($part in 'completeness', 'window', 'rows', 'gaps', 'columns', 'cells', 'devices', 'sensors') { Assert-Equal $report.$part $zipReport.$part "CSV and ZIP must agree on $part" }
    $text = (& $analyzer $csv) -join "`n"
    Assert-Equal $text ((& $analyzer $csv) -join "`n") 'the text report is the same each time'
    Assert-Equal $before (Get-FolderState) 'the inputs stay untouched and nothing is written beside them'
    $reordered = Get-Report (Write-Log 'reordered.csv' @($sensors[6], $sensors[3], $sensors[0], $sensors[7], $sensors[5], $sensors[1], $sensors[2], $sensors[4]) $rows)
    foreach ($part in 'devices', 'sensors') { Assert-Equal @($report.$part | Sort-Object id) @($reordered.$part | Sort-Object id) "the column order must not matter for $part" }
    foreach ($expected in '/psu/corsair/0', 'no value since 10:00:36', '1 outside 4.5 to 5.5 V, 1 of them in the range of another rail', 'unknown') { if (-not $text.Contains($expected)) { throw "Assertion failed: the text report must say '$expected'.`n$text" } }
    Write-Host 'PASS: CSV, ZIP and reordered columns agree'

    # --- A closed time window
    $part = Get-Report $csv @{ From = $start.AddSeconds(5); To = $start.AddSeconds(15) }
    Assert-Equal @(10, 50, $true, '2020-01-09 10:00:05.250', '2020-01-09 10:00:14.250', 9) @($part.rows.read, $part.rows.outsideWindow, $part.rows.reconciled, $part.window.firstRow, $part.window.lastRow, $part.gaps.count) 'the first moment belongs to the window and the last one does not'

    $text = (& $analyzer $csv -From $start -To $start.AddSeconds(10)) -join "`n"
    if (-not $text.Contains('1 devices had no value at all. Their columns: 1 of /memory/dimm/1.')) { throw "Assertion failed: a device without any value must be named.`n$text" }

    # --- Columns against a sensor tree
    $live = @($sensors | Where-Object { $_.Id -ne '/nic/a/throughput/7' -and $_.Id -ne '/psu/corsair/0/current/7' }) + @((New-Sensor '/psu/corsair/0/current/7' 'Input'), (New-Sensor '/nic/b/throughput/7' 'Upload Speed'), (New-Sensor '/amdcpu/0/power/9' 'Package'))
    $tree = Write-Tree 'tree.json' $live
    $coverage = (Get-Report $csv @{ InventoryPath = $tree; InventoryTime = $start.AddSeconds(50) }).columns.coverage
    Assert-Equal @('compared', 'TEST-HOST', 9, 7) @($coverage.status, $coverage.tree.label, $coverage.tree.sensors, $coverage.shared) 'comparison with a tree of the same time'
    Assert-Equal @('/amdcpu/0/power/9', '/nic/b/throughput/7') @($coverage.liveWithoutColumn | ForEach-Object { $_.id }) 'live sensors without a column'
    Assert-Equal @('/nic/a/throughput/7') @($coverage.columnWithoutLiveSensor | ForEach-Object { $_.id }) 'columns without a live sensor'
    Assert-Equal @(, @('/psu/corsair/0/current/7', '+12V', 'Input')) @($coverage.otherName | ForEach-Object { , @($_.id, $_.log, $_.tree) }) 'one identifier with two meanings'
    foreach ($time in $start.AddDays(1), $start.AddHours(-1)) {
        $coverage = (Get-Report $csv @{ InventoryPath = $tree; InventoryTime = $time }).columns.coverage
        Assert-Equal @('unknown', 0) @($coverage.status, @($coverage.PSObject.Properties.Name | Where-Object { $_ -in 'shared', 'liveWithoutColumn' }).Count) 'a tree of another time says nothing about this log'
    }
    (Get-Item -LiteralPath $tree).LastWriteTime = $start.AddSeconds(20)
    Assert-Equal @('compared', 'file time') @((Get-Report $csv @{ InventoryPath = $tree }).columns.coverage | ForEach-Object { $_.status; $_.tree.timeFrom }) 'the file time is the default and is named'
    Write-Host 'PASS: column coverage needs a sensor tree of the same time'

    # --- Damaged input is counted, not guessed
    $lines = [System.IO.File]::ReadAllLines($csv)
    $damaged = @($lines[0..4]) + @('01/09/2020 10:00:03.250,1,2', '13/45/2020 10:00:04.250,0,40.5,12.125,5,3.3125,1,400,', '', $lines[5].Replace(',40.5,', ',warm,').Replace(',41,', ',NaN,'), $lines[3], $lines[3])
    $damagedPath = Join-Path $root 'damaged.csv'
    [System.IO.File]::WriteAllText($damagedPath, ($damaged -join "`r`n") + "`r`n" + $lines[7].Substring(0, 40))
    $report = Get-Report $damagedPath
    Assert-Equal @(11, 6, 1, 1, 1, 1, 1, 40, $true) @($report.rows.lines, $report.rows.read, $report.rows.wrongWidth, $report.rows.unreadableTime, $report.rows.emptyLines, $report.rows.reversals, $report.rows.repeatedTimes, $report.rows.incompleteLastRowBytes, $report.rows.reconciled) 'damaged rows'
    Assert-Equal @(6, 3, 7, 10) @($report.rows.wrongWidthLines[0].line, $report.rows.wrongWidthLines[0].fields, $report.rows.unreadableTimeLines[0].line, $report.rows.reversalLines[0].line) 'where they are'
    $board = Get-One $report.devices '/lpc/board/0'
    Assert-Equal @(1, $true, 1, 'NaN', 5, 1) @($report.cells.unreadable, $report.cells.reconciled, $board.unreadableCells, $board.unreadableText, $board.rowsComplete, $board.rowsPartial) 'text in a cell is neither a value nor blank'
    Assert-Equal @($false, $false) @($report.completeness.complete, $report.completeness.eligibleForConversion) 'a cut-off row makes the log incomplete'
    $headerOnly = Get-Report (Write-Log 'header.csv' $sensors @())
    Assert-Equal @(0, $null, $null, 0) @($headerOnly.rows.read, $headerOnly.window.firstRow, $headerOnly.gaps.medianSeconds, $headerOnly.cells.total) 'a log without rows'

    [System.IO.File]::WriteAllText((Join-Path $root 'other.csv'), "Time,CPU`r`n00:00,42`r`n")
    [System.IO.File]::WriteAllText((Join-Path $root 'empty.csv'), '')
    [System.IO.File]::WriteAllText((Join-Path $root 'broken.zip'), 'not a zip')
    Assert-Refused (Join-Path $root 'other.csv') 'not a LibreHardwareMonitor log'
    Assert-Refused (Join-Path $root 'empty.csv') 'not a LibreHardwareMonitor log'
    Assert-Refused (Join-Path $root 'absent.csv') 'does not exist'
    Assert-Refused (Join-Path $root 'broken.zip') 'cannot be read as a ZIP'
    Assert-Refused (Write-Zip 'two.zip' @($csv, $damagedPath)) 'must hold exactly one file'
    Write-Host 'PASS: damaged and foreign input is counted or refused'

    # --- Today's log, also while the app writes it
    $midnight = [datetime]::Today
    $today = Write-Log 'today.csv' $sensors @([ordered]@{ time = $midnight; '/lpc/board/0/fan/0' = 0 }, [ordered]@{ time = $midnight.AddSeconds(1); '/lpc/board/0/fan/0' = 0 })
    $report = Get-Report $today
    Assert-Equal @($false, $false, 'log of the current day') @($report.completeness.complete, $report.completeness.eligibleForConversion, $report.completeness.reasons[0]) 'the current day'
    $line = "01/09/2020 11:00:00.000,0,40.5,12.125,5,3.3125,1,400,`r`n"
    $growing = Join-Path $root 'growing.csv'
    [System.IO.File]::WriteAllText($growing, ($lines[0..1] -join "`r`n") + "`r`n" + ($line * 400000))
    $writer = [powershell]::Create()
    $began = New-Object System.Threading.ManualResetEvent $false
    $stop = New-Object System.Threading.ManualResetEvent $false
    $null = $writer.AddScript({
            param($path, $line, $began, $stop)
            $stream = New-Object System.IO.FileStream $path, 'Append', 'Write', 'ReadWrite'
            $bytes = [System.Text.Encoding]::ASCII.GetBytes($line)
            try { do { $stream.Write($bytes, 0, $bytes.Length); $stream.Flush(); $null = $began.Set() } until ($stop.WaitOne(0)) } finally { $stream.Dispose() }
        }).AddArgument($growing).AddArgument($line).AddArgument($began).AddArgument($stop)
    $running = $writer.BeginInvoke()
    try {
        # The report must overlap with the writer, also on a machine that starts it late.
        if (-not $began.WaitOne(30000)) { throw 'The writer of the growing log did not start.' }
        $report = Get-Report $growing
    }
    finally { $null = $stop.Set(); $null = $writer.EndInvoke($running); $writer.Dispose() }
    Assert-Equal @($false, $true, $true) @($report.completeness.complete, ($report.completeness.reasons -contains 'written while it was read'), $report.rows.reconciled) 'a growing log'
    Write-Host 'PASS: a log of today or a growing log is never called complete'

    # --- Cadence, and what it would allow
    $mixed = New-Object System.Collections.Generic.List[object]
    foreach ($i in 0..600) { $mixed.Add([ordered]@{ time = $start.AddSeconds($i); '/lpc/board/0/fan/0' = 900 }) }
    foreach ($i in 1..60) { $mixed.Add([ordered]@{ time = $start.AddSeconds(600 + 10 * $i); '/lpc/board/0/fan/0' = 900 }) }
    $report = Get-Report (Write-Log 'mixed.csv' @($sensors[0]) $mixed.ToArray()) @{ GapSeconds = 30; MinimumTimeConstantSeconds = 5 }
    Assert-Equal @(, @(1, 2, 600, 600)) @($report.gaps.regimes | Where-Object { $_.fromSeconds -eq 1 } | ForEach-Object { , @($_.fromSeconds, $_.toSeconds, $_.gaps, $_.seconds) }) 'ten minutes with a row each second'
    Assert-Equal @(, @(10, 30, 60, 600)) @($report.gaps.regimes | Where-Object { $_.fromSeconds -eq 10 } | ForEach-Object { , @($_.fromSeconds, $_.toSeconds, $_.gaps, $_.seconds) }) 'ten minutes with a row each ten seconds'
    Assert-Equal @(5, 3, 15.708, 5.236, 1, 5) @($report.sampling.minimumTimeConstantSeconds, $report.sampling.safetyFactor, $report.sampling.limitSeconds, $report.sampling.safeSeconds, $report.sampling.observedMedianSeconds, $report.sampling.candidateSeconds) 'pi x tau / 3, in whole source steps'
    $slow = foreach ($i in 0..20) { [ordered]@{ time = $start.AddSeconds(10 * $i); '/lpc/board/0/fan/0' = 900 } }
    $report = Get-Report (Write-Log 'slow.csv' @($sensors[0]) $slow) @{ MinimumTimeConstantSeconds = 5 }
    Assert-Equal @(10, $null) @($report.sampling.observedMedianSeconds, $report.sampling.candidateSeconds) 'a source that is already slower than the bound'
    Assert-Equal $null (Get-Report $csv).sampling 'no bound without a time constant'
    Write-Host 'PASS: cadence regimes and the sampling bound'

    # --- Memory follows the number of sensors, not of rows
    [AppDomain]::MonitoringIsEnabled = $true
    $allocated = foreach ($count in 20000, 200000) {
        $path = Join-Path $root "rows-$count.csv"
        [System.IO.File]::WriteAllText($path, ($lines[0..1] -join "`r`n") + "`r`n" + ($line * $count))
        $stream = [System.IO.File]::OpenRead($path)
        try {
            $begin = [AppDomain]::CurrentDomain.MonitoringTotalAllocatedMemorySize
            $scan = [LhmLogScan]::Read($stream, $stream.Length, [long]::MinValue, [long]::MaxValue, 5)
            [AppDomain]::CurrentDomain.MonitoringTotalAllocatedMemorySize - $begin
            Assert-Equal $count $scan.Rows 'rows of the memory check'
        }
        finally { $stream.Dispose() }
    }
    if ([Math]::Abs($allocated[1] - $allocated[0]) -gt 1MB) { throw "Assertion failed: ten times the rows must not take more memory. Bytes: $($allocated -join ', ')." }
    Write-Host 'PASS: memory does not grow with the rows'

    # --- Windows PowerShell and PowerShell 7 agree
    $other = if ($PSVersionTable.PSEdition -eq 'Core') { 'powershell.exe' } else { 'pwsh.exe' }
    $found = Get-Command $other -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) {
        $json = & $found.Source -NoProfile -ExecutionPolicy Bypass -File $analyzer $csv -Format Json | Out-String
        Assert-Equal (Get-Report $csv) ($json | ConvertFrom-Json) "$other must give the same report"
        $text = (& $analyzer $csv) -join "`n"
        Assert-Equal $text ((& $found.Source -NoProfile -ExecutionPolicy Bypass -File $analyzer $csv) -join "`n") "$other must print the same text"
        Write-Host "PASS: $other gives the same report"
    }
    else { Write-Host "SKIP: $other is not installed" }

    Write-Host 'Log analysis tests passed.'
}
finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}

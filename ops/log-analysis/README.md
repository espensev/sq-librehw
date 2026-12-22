# Log report

`Measure-LhmLogAnalysis.ps1` tells what one Libre Hardware Monitor log captured
and what it did not. It only reads. It writes no file and changes no log,
archive, setting or task.

```powershell
# One log, or a ZIP from the archive
.\ops\log-analysis\Measure-LhmLogAnalysis.ps1 .\LibreHardwareMonitorLog-2026-12-22.csv

# A closed time window in the clock of the log. The first moment belongs to it, the last one does not.
.\ops\log-analysis\Measure-LhmLogAnalysis.ps1 .\LibreHardwareMonitorLog-2026-12-22.csv -From 2026-12-22T05:35 -To 2026-12-22T06:25

# Which live sensors have no column? Save the sensor tree while the log is written, then compare.
Invoke-WebRequest http://127.0.0.1:8085/data.json -OutFile .\tree.json
.\ops\log-analysis\Measure-LhmLogAnalysis.ps1 .\LibreHardwareMonitorLog-2026-12-22.csv -InventoryPath .\tree.json

# Several days as data
Get-ChildItem .\2026\12-Dec\*.zip | ForEach-Object { .\ops\log-analysis\Measure-LhmLogAnalysis.ps1 $_.FullName -Format Json | ConvertFrom-Json }
```

It runs in Windows PowerShell 5.1 and PowerShell 7. A full day takes a few
seconds, and memory does not grow with the length of the log.

## Five kinds of "no reading"

| What the report says | What it means |
|---|---|
| Live without a column | The sensor existed when the tree was saved, but this log has no column for it. The app fixes the columns when it creates the file. |
| Column without any value | The sensor existed when the file was created and gave no value in these rows. |
| Blank cells, rows with some or none | The app wrote a row, but the device gave no value in time. |
| Zero | A real reading, for example a stopped fan. |
| Period without rows | The app wrote nothing at all. The computer slept, the app was closed, or one sweep over all devices took that long. |

A pause of `-GapSeconds` or more (default 5) is a period without rows and counts
for no device. A shorter time without values is added up for each device.

## Reading the numbers with care

- **Missing columns stay unknown without a tree of the same time.** A tree from
  another day says nothing about this log, so the report refuses the comparison.
  Without `-InventoryTime` it uses the file time of the tree and says so.
- **Review ranges only flag.** For a power supply the report counts +12V, +5V
  and +3.3V readings outside 11 to 13 V, 4.5 to 5.5 V and 3.0 to 3.6 V, and how
  many of them lie in the range of another rail. The log keeps every value.
- **A row carries one time,** the end of its sweep. A value is at most as old as the
  distance to the row before, with
  [a few exceptions](../../docs/features/feature-host-operator-utilities.md#how-old-a-value-can-be-2026-12-22).
  The report shows that a sweep was slow, but not which device was slow.
- **A log of today, a growing log and a log with a cut-off last row** are never
  called complete. A growing log is read up to its length at the start.
- `-MinimumTimeConstantSeconds` adds the largest safe distance between samples:
  pi times the time constant, divided by `-SafetyFactor` (at least 3) and rounded
  down to whole steps of the log. Nothing is resampled.

The JSON form has schema `sq.lhm.log-analysis`, version 1. Its times are in the
clock of the log and carry no time zone.

## Test

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ops\log-analysis\Test-LhmLogAnalysis.ps1
```

The test builds its own small logs in a temporary folder. Keep real logs out of
the repository. The contract is in
[Host-Neutral Operator Utilities](../../docs/features/feature-host-operator-utilities.md#log-evidence-contract).

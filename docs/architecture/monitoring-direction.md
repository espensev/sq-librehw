# LibreHW direction for development and home monitoring

**Engineering guidance · 22 December 2026**

When a power trace goes flat or an alert disappears, the operator should be
able to tell whether the machine recovered, the reading failed, or the viewer
lost contact. **Make that distinction reliable before adding more views or
increasing the polling rate.**

For everyday use, give each surface a distinct job. Use Studio to see which
machine needs attention, Standard to inspect the hardware behind a warning,
and Workspace to keep a small set of readings together. Keep the native tree
and graphs useful even when the browser is closed. A useful end-to-end test
is to follow one GPU from an alert to its sensor, then locate the same device
in the log or explain precisely why its history is missing.

Start with two changes that can proceed independently. Give the operator a
read-only report on what each log actually captured. Give Studio a regression
test for losing the only machine in alarm. Use the report to decide where the
next acquisition fix belongs.

## What the installation tells us

The [December release record](../features/feature-local-release-system.md#master-promotion--2026-12-22)
shows real progress. The upstream merge brought additional CPU readings.
Bounded discovery retries restored the missing Corsair sensor group. The
[navigation work](../features/feature-dashboard-navigation.md) made it easier
to reach readings and keep focus as new data arrived. The installed browser
check passed 167 cases. Keep those gains.

For this review, source at `aaacd03b` differed from the installed `7f9f3569`
only in tests and records. The installed and rollback executables matched
their respective manifest hashes and product versions. The observations below
cover one installation. They establish neither the running process path nor
the state of a second machine.

| Read-only observation on 22 December | What it means for the next change |
|---|---|
| Four local `/data.json` responses around 06:31 each returned HTTP 200 with 667 unique sensor IDs. Of 17 Corsair fields, 0, 17, 17 and 9 respectively had numeric values. | Track discovery and usable readings separately. A successful response can contain no usable PSU readings. |
| The daily CSV header contained 604 IDs. The live tree and header shared 599. The tree had 43 CPU and 25 network IDs absent from the header. The header had five network IDs absent from the tree. | Compare sets in both directions. The net difference of 63 hides 68 live readings with no column. |
| The promotion capture and the later tree both had 667 IDs. Five network IDs disappeared and five others appeared. | Equal counts can hide a replacement. Preserve source and device identity when comparing sessions. |

### A repeatable check on the daily log

Take rows from 05:35 inclusive to 06:25 exclusive in the file's local clock.
Use the first header row for identifiers and the second to check names. Count
non-empty fields in the 17 Corsair columns for each complete row. This was a
closed interval in a still-growing file, with no row-width errors.

| PSU coverage | Rows | Share of 3,084 rows |
|---|---:|---:|
| All 17 values present | 2,269 | 73.6% |
| 1 to 16 present | 214 | 6.9% |
| All blank | 601 | 19.5% |

The median gap between rows was 0.831 s, the 95th percentile 1.530 s and the
longest 4.697 s. Missing values within rows and delays between rows are
different problems. A row percentage cannot tell us how many seconds a device
was unavailable.

Seven of 7,308 populated voltage cells fell outside the review bands of
11–13 V for +12 V, 4.5–5.5 V for +5 V and 3.0–3.6 V for +3.3 V.
These bands only flag samples for inspection. Retain the original values.
This evidence cannot identify a competing reader, prove an electrical fault
or attribute the gaps to the merge. The release record shows similar gaps on
the earlier build.

## 1. Make gaps visible in the existing log workflow

Use the independent analyzer in the [operator utilities plan](../features/feature-host-operator-utilities.md#log-evidence-contract)
as the starting point. When specifying the inventory comparison, update the
plan's old branch reference to [origin/master](../README.md#current-installations).
A saved sensor tree should be optional input so the report also works offline.

- Stream a CSV or verified single-entry ZIP. Report the time window, timestamp
  reversals, row widths, gap distribution, complete/partial/empty rows and
  counts per rail. Identify growing files and incomplete trailing rows.
- Report a missing column separately from a blank cell, a real zero, and a
  period with no rows. Without a comparable inventory, report column coverage
  as unknown. Never infer past device presence from today's tree.
- [Logger](../../LibreHardwareMonitor.Windows.Forms/Utilities/Logger.cs)
  reopens a daily file by its existing IDs. Check the next naturally created
  header against a contemporaneous inventory. Preserve the current file.
  If same-day coverage is required, specify a compatible segment and reader
  policy before changing rotation or appending columns.

**Acceptance.** A small fixture should include reordered columns, a sensor
added mid-day, a removed adapter, zero RPM, a partial poll, an empty poll and
a delayed row. The report must reconcile every row and observed cell, give
identical coverage and timing statistics for equivalent CSV and ZIP inputs,
and leave both untouched.
Use the table above as a local cross-check. Keep private logs out of fixtures.

## 2. Protect the meaning of each PSU reading

There are two different failure paths worth testing in the
[Corsair driver](../../LibreHardwareMonitorLib/Hardware/Psu/Corsair).

**Across starts.** `UsbApi.GetOptionalCommands` probes input current.
`CorsairPsu.AddSensors` conditionally consumes an index. Consequently
`/psu/corsair/0/current/7` can denote input current with that capability or
the +12 V rail without it. This is a source-level risk. The review did not
observe a live reassignment. Extend `CorsairPsuDiscoveryTests` to toggle the
probe across two starts with saved labels and the same daily file. A label or
column must never silently acquire a different physical meaning. Document
how existing settings and logs will be read before changing any IDs.

**During polling.** Rail selection and the subsequent read are separate USB
commands. A matching length and opcode alone cannot establish which rail
supplied the value. Give each rail a distinct fixture value. Exercise a lock
miss, a rejected reply, a delayed reply with the same opcode, a mid-read
exception and recovery. Record which failures the protocol can detect.
Preserve the [export contract](../../LibreHardwareMonitor.Tests/LibreHardwareMonitor.Tests.Contracts/CorsairPsuExportTests.cs)
for unavailable readings, extrema and recovery in the same columns. Include
a valid zero so a stopped fan stays distinguishable from an unreadable fan.

Before adding retries, measure skipped ticks, sweep duration, lock misses,
I/O failures and log-write time separately. [MainForm](../../LibreHardwareMonitor.Windows.Forms/UI/MainForm.cs)
skips busy ticks and logs after the sweep. Compare similar periods of ordinary
use and show the effect on other devices' update gaps as well as PSU coverage.

## 3. Make loss of contact explicit at home

An isolated replay of the [model](../../dashboard/web/model.js) and the
[Studio health rendering code](../../dashboard/web/console.js) reproduced a
false recovery. With local data current, a peer's critical temperature became
stale. Studio displayed “All clear” beside “1 stale” and announced “Studio
telemetry alerts cleared.” The model correctly excludes stale alarms. The
summary checks only local staleness. This was a code replay with simulated
page elements. Real peer acceptance remains open.

Add a two-source case to the [dashboard browser checks](../../dashboard/README.md).
Give both sources the same raw sensor ID and keep local readings moving.

| Peer transition | Required display and announcement |
|---|---|
| Current and critical | Identify the peer and show one active alarm. |
| Timeout | Mark its last reading stale with age and reason. Remove it from current alarms. Announce lost coverage and withhold the all-clear. |
| Fresh but still critical | Restore exactly one active alarm for that peer. Ignore late replies from the old request. |
| Fresh and healthy | Clear the alarm once. Show all-clear when all monitored sources are current and no monitored reading is missing or in alarm. |

Keep finder values labelled as snapshots while the list is open. Update source
status without disturbing focus or selected text. Verify the same machine
attribution in Standard, Studio and Workspace. Then use an already authorized
HTTPS peer for [fleet acceptance](../features/feature-tailnet-fleet-view.md#acceptance-and-verification).
Check that peer traffic consists solely of credential-free `GET /data.json`
requests with redirects rejected. A successful local read or a refused browser
write leaves [listener and firewall verification](../features/feature-http-server-safety.md#acceptance-criteria)
open.

## Keep the next release small

- **Before the next promotion**, align the timeout accepted by
  [Install and Restore](../../ops/deploy/snd-desk) with the launcher. Both
  accept up to 300 seconds. After activation they pass the value to a
  launcher capped at 120 seconds. Test 120 and 121 seconds in isolated
  fixtures. Reject unsupported values before touching the task, runtime or
  rollback slot.
- **For native UI work**, retain the shipped filter. Check narrow names at
  400 px, real high contrast, monitor DPI changes and the rounded graph
  `Values` label. Follow [Phase 0](../features/feature-native-ui-modernization.md#first-bounded-implementation-packet)
  before persisting Favorites or order. Test that filtering and reordering
  leave exported IDs, graph membership and canonical tree order intact.
- **For downstream tools**, keep WinForms responsible for LibreHW hardware and
  lifecycle. A future SQ-Telemetry reader can consume the existing
  [JSON projection](../../LibreHardwareMonitor.Windows.Forms/Utilities/DataJsonProjection.cs).
  Retain source, machine context, nearest `HardwareId`, `SensorId` and `Type`.
  Use finite `RawValue` or null. Receipt time measures transport freshness.
  The [snapshot](../../LibreHardwareMonitor.Windows.Forms/Adapters/WinFormsNodeSensorSnapshotSource.cs)
  supplies no common hardware sample time. Keep cooling decisions independent
  of this optional feed.

These recommendations fit the existing [structural roadmap](refactor-roadmap.md)
and [campaign backlog](../campaign-backlog.md). Plan-014 still needs separate
approval. Reconcile any web split with [dashboard extraction](dashboard-extraction.md)
first. Record new behavior and its verification in the owning feature spec.
A documentation change leaves installed and rollback binaries in place.

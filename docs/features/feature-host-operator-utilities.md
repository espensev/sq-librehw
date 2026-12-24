# Feature Plan: Host-Neutral Operator Utilities

**Status:** the [log report](../../ops/log-analysis/README.md) is implemented
(2026-12-22). The thermal snapshot client is ready for implementation. The
report's evidence gives no reason for a lossy converter.
**Updated:** 2026-12-22

## Problem

The retired SND-HOST LibreHardwareMonitor workspace contains two useful ideas
that are not yet source-controlled here:

- one easy SSH command that identifies the telemetry source and prints useful
  CPU, GPU, fan, and board readings;
- lighter, more readable derived log data based on physical sampling principles
  instead of an arbitrary row interval or blanket rounding.

The surviving host helper is not portable. It depends on legacy WMI access and
hard-codes one Intel CPU, one NVIDIA adapter, and one motherboard controller.
The old log-processing intent is also unsafe to copy directly because the CSV
is an external contract and the verified raw archive must remain authoritative.

GPU hotspot rate and safe log archive/retention are already shipped under
`feature-thermal-trends.md` and `feature-host-log-management.md`. This plan does
not reopen either implementation.

## Decisions

| Host idea | Decision | Reason |
|-----------|----------|--------|
| Easy `thermals` snapshot over SSH | Implement first | `data.json` already provides a read-only, host-neutral contract. |
| GPU hotspot rate | No new work | The backend rate sensor is bounded, tested, and deployed. |
| Archive/sort by machine and date | No new work | Verified ZIP publish, retention, and current-day safety are deployed. |
| Log cleanup/downsampling | Evidence gate | Raw ZIPs stay authoritative; benefit and error must be measured first. |
| Copy the host WMI script | Reject | It is WMI-only and hard-codes host sensor instances. |
| Add a profile-global `thermals` alias here | Separate integration | The tracked DevHome shell repo owns profile commands. |

## Goal

Deliver two independent, read-only operations utilities:

1. a portable PowerShell thermal snapshot client over `data.json`;
2. a streaming, report-only analyzer that determines whether a separate derived
   log format is justified and what its safe sampling bounds would be.

Both utilities stay outside product code. They add no hardware access, server
route, scheduled task, runtime deployment, profile mutation, or data deletion.

## Non-goals

- No changes to `data.json`, CSV headers/rows, routes, Prometheus, WMI, or
  `AssemblyVersion`.
- No hardware writes or `/Sensor?action=Set` calls.
- No fixed machine sensor IDs, adapter index zero assumptions, or NVIDIA-only
  behavior.
- No missing-as-zero conversion; a real fan value of zero remains valid.
- No blind decimal rounding by sensor type.
- No converter, raw-log deletion, archive replacement, or scheduled processing
  in the first implementation campaign.
- No product-code or dashboard-reliability changes in the utility
  implementation lane.

## Thermal snapshot contract

Create `ops/thermal-snapshot/Get-LhmThermalSnapshot.ps1` with these behaviors:

- PowerShell 5.1 and 7, built-in facilities only, no admin requirement.
- Source precedence is explicit `-DataUri`, then `LHM_DATA_URI`, then the
  product default `http://127.0.0.1:8085/data.json`.
- Fetch is GET-only, no-store, and bounded by a configurable timeout clamped to
  `1..30` seconds.
- The first computer node at `Children[0].Text` is printed as the source label.
  It is display data, not verified machine identity. JSON output also includes
  the URI and retrieval time so remote results cannot be confused with local
  provenance.
- Tree flattening retains every sensor's `SensorId`, type, raw label, hardware
  ancestor, and `HardwareId`.
- CPU and GPU summaries use ordered semantic candidates within each hardware
  group. All detected GPUs are reported. Unsupported or absent readings render
  `unavailable`; they are never substituted with another device or zero.
- Default text includes CPU package/representative temperature, each GPU's core,
  hotspot, memory-junction, power and available rate, plus available system/GPU
  fans and useful board temperatures. Exact IDs remain visible in verbose or
  JSON output.
- Human output uses type-appropriate units and enough precision to represent the
  raw value. It does not infer a universal sensor resolution.
- `-Format Text|Json` is deterministic. JSON uses schema
  `sq.lhm.thermal-snapshot`, version `1`, and preserves nullable numeric values.
- Failures distinguish unreachable/timeout, non-JSON, invalid telemetry tree,
  and a valid tree with partial or no matching thermal sensors.

The command must work with Intel and AMD CPUs; NVIDIA, AMD, Intel, multiple, or
missing GPUs; stopped fans; missing hotspot/memory sensors; malformed payloads;
and payloads with non-finite readings already sanitized to `null`.

## Log evidence contract

Create `ops/log-analysis/Measure-LhmLogAnalysis.ps1`. The first version is a
streaming analyzer, not a converter.

It must:

- accept an explicit LHM CSV or a verified one-entry ZIP without changing it;
- validate the two-row ID/name header, column counts, timestamps, row widths,
  and parse failures;
- report bytes, rows, sensor count, sensor-type counts derived from IDs, first
  and last timestamps, cadence distribution/regimes, gaps, missingness, and
  per-sensor observed non-zero delta statistics;
- mark a current-day or growing input as incomplete and never make it eligible
  for conversion;
- operate with bounded memory proportional to sensor count, not row count;
- emit deterministic text and JSON reports without writing beside the source;
- measure ZIP compression when a verified archive is supplied;
- calculate, but not apply, candidate sampling bounds from an explicit minimum
  thermal time constant.

It keeps five kinds of "no reading" apart, because each has another cause and
another remedy:

| Kind | Evidence |
|---|---|
| No column | Only a sensor tree tells. The optional `-InventoryPath` takes a saved `/data.json`. The report compares both ways and names identifiers whose name differs. |
| A column without any value | The column exists, and no row in the window has a value for it. |
| A blank cell | The row exists. Rows are counted as complete, partial or empty for each device. |
| A real zero | Counted as a value and also on its own. |
| No row at all | A pause of at least `-GapSeconds` is a period without rows. It counts for no device. |

- **A tree is comparable only when it was saved while the reported rows were
  written,** with two minutes of tolerance. Otherwise column coverage is
  `unknown` with the reason. The time is the file time of the tree unless
  `-InventoryTime` states it. The report never infers which devices were present
  at another time.
- **Every row and cell is accounted for.** Rows with a wrong width, without a
  readable time or outside the window are counted and left out. A last row without
  its line break is not evidence. Text in a cell, such as `NaN`, is neither a
  value nor blank.
- Equivalent CSV and ZIP input gives the same report apart from the source. So does
  another column order for each sensor and device.
- For a power supply the report flags +12V, +5V and +3.3V readings outside 11 to
  13 V, 4.5 to 5.5 V and 3.0 to 3.6 V, and counts those that lie in the range of
  another rail. The bands flag values for review and change nothing.
- `-From` belongs to the window and `-To` does not. Both use the clock of the log.

For a first-order thermal system with minimum time constant `tau`, the assumed
bandwidth is `1 / (2*pi*tau)` and the absolute Nyquist interval is `pi*tau`.
Candidate output cadence must apply a documented safety factor of at least
three, so with `tau = 5 s` it may not exceed about `5.24 s`. It must align to
observed source cadence and recommend no downsampling when the source is already
at or slower than the safe candidate. This formula is a planning bound, not
permission to discard samples.

### What the first reports showed (2026-12-22)

The report reproduces the hand count in the
[direction document](../architecture/monitoring-direction.md#a-repeatable-check-on-the-daily-log)
for 05:35 to 06:25: 3,084 rows, 2,269 / 214 / 601 PSU rows and pauses of 0.831,
1.530 and 4.697 s. All seven flagged voltages belong to another rail. On the
fourteen archived days from 8 to 21 December and on the current log it found:

| Finding | Evidence | Where it leads |
|---|---|---|
| PSU rows with holes and values of another rail | 73.6% complete rows in the window above. In the last hour of the old build 78.2% of 3,757 rows, and after the fix 99.7% of 1,447. None of those is partial or flagged. | Done: [shared PSU follow-up](feature-memory-ui-reliability.md#shared-corsair-psu-follow-up-2026-12-22) |
| Sweeps that take 8.75 s for minutes to hours | 10.0 hours on 7 of 189 archived files, 3.4 hours of them on 12 December. Every device keeps giving values. | Done: [shared memory bus follow-up](feature-memory-ui-reliability.md#shared-memory-bus-follow-up-2026-12-22). A row has one time, so the log alone could not name the slow device. |
| `NaN` as network utilization, and impossible GPU engine loads | 8.8 million cells in fourteen days, and loads from -1,217,622% to 38,024% | Done: same section |
| Rows come 0.76 s apart (median), so two of three 250 ms ticks are skipped | Timed for each device with the library itself: the embedded controller takes 293 of 600 ms, because its short waits last 15 ms each. With exact waits it takes 35 of 296 ms. | **Next acquisition candidate.** It would halve the sweep. It needs its own change, because it makes the app poll more often. |
| Live sensors without a column | 43 CPU sensors that arrived with the update of the same day, and 110 sensors of 22 virtual network adapters. | Done for the CPU: the file of 23 December has all 43 columns. The network needs a decision: [filter layers](#network-filter-layers-2026-12-23). |

**Gate A: no converter.** A ZIP takes about 20% of a day's CSV. The archive of 189
files holds 3.7 GB for 18.3 GB of CSV, and nobody has named a consumer for a
smaller format.

### Network filter layers (2026-12-23)

The adapters that come and go are no adapters. They are filter layers that Windows puts on
top of a real one, such as `WiFi-QoS Packet Scheduler-0000`. Most get a new identifier at
each start of Windows, so a new rotation helps only until the next start.

| Checked in the log of 23 December, 00:00:00 to 02:50:00, 10,507 rows | Result |
|---|---|
| CPU and all other sensors against the running app at 02:50 | 483 of 483 have a column |
| Network columns against the running app at 02:50 | 60 of 150 have no sensor, and 60 sensors of 12 layers have no column. Windows restarted at 01:12. |
| Filter layers among the 30 network devices | 15, so half of the network columns |
| The three layers on `Ethernet` against the adapter itself, 4,373 rows | Both data totals are identical in every row. The speeds lie within 2% in at least 99.1% of the rows. |

The identifiers of these layers hold the time at which they were made: 18:29:43 on
22 December and 01:12:45 on 23 December. The planned copy of the sensor tree right after
the first row is missing, because the start at 18:29 ended the waiting script. The tree of
02:50 replaces it. It cannot show a sensor that came and went between midnight and then.

**Proposal, not decided: leave the filter layers out.** On `Ethernet` no reading would be
lost; the WiFi layers are not checked. Those columns would no longer die at a restart. The
layers must be told apart by a property of Windows, not by their translated names. Until
the owner decides, nothing changes.

### How old a value can be (2026-12-22)

A row gets its time after the sweep over all devices. So every value is older than its
row, and the order of reading decides by how much:

| Read in this order | Time for the device | Usual age when the row is written |
|---|---|---|
| Super I/O chip, `/lpc/nct6701d/0` | 3 ms | 0.60 s |
| Embedded controller, `/lpc/ec` | 293 ms | 0.30 to 0.60 s |
| Processor | 80 ms | 0.22 to 0.30 s |
| Memory modules | 1 ms each | 0.22 s |
| First graphics card, `/gpu-nvidia/0` | 77 ms | 0.14 to 0.22 s |
| Second graphics card, `/gpu-nvidia/1` | 74 ms | 0.07 to 0.14 s |
| Drives and network adapters | 3 ms together | 0.07 s |
| Power supply | 66 ms | 0 to 0.07 s |

These are medians from the library itself, in a sweep of 0.60 s with the coarse waits
that Windows gives to a background program. The sweeps of the app were not timed.

**The upper limit is the distance to the row before.** The app runs one sweep at a time
and writes the row at its end. So a value that was read in this sweep is never older.
On 22 December, with `9bbd74f7`:

| Window, start included and end excluded | Rows | Median | 95% | Longest |
|---|---|---|---|---|
| Ordinary use, 09:58:10 to 10:15:15 | 1,147 | 0.76 s | 1.53 s | 1.74 s |
| A language model on 16 cores, 10:15:15 to 10:19:45 | 271 | 0.99 s | 1.45 s | 2.70 s |
| Builds and tests on all cores, 13:10:00 to 13:42:00 | 1,912 | 0.78 s | 1.56 s | 10.65 s |

Some values can be older, or stand for a stretch of time:

- **A memory temperature** is blank in `9bbd74f7` when the bus is busy. Since `1d1a6c42`
  the last one stays for up to 10 s. So it can be 10 s old, plus the rest of the sweep.
- **The temperature and the used space of a drive** change only when the drive reports
  something new. A sleeping drive keeps its last temperature as long as it sleeps.
- **Loads, data rates and the power of the processor** are averages since the sweep
  before.
- **What a device averages or delays itself** is invisible to the app.

**Proposal, not decided: record the ages in a second file for each day.** It could be
named `LibreHardwareMonitorAges-<date>.csv` and have one row for each row of the log,
with the same time. Each device gets one column, and all network adapters share one. It
holds the milliseconds between the start of the reading and the row. Blank means no
reading. A held memory temperature simply shows a greater age.

| | Second file | More columns in the log | One sensor for each age |
|---|---|---|---|
| Programs that read the log | Unchanged | Must skip columns that are no sensors | Must skip them in the log, `data.json` and Prometheus |
| Size | About 7 MB a day, 3% of the log | The same | The same, plus a graph for each |
| Can start | At once | With the next daily file | With the next daily file |
| Work | A time stamp around each update, a second writer, a new name in the archive job | Time stamps, and a new rule for the header | The least |

The second file is recommended, because no reader of the log has to change. Until the
owner decides, no format changes. The library and the text report already give the age
and the state of a memory temperature.

## Converter gate

A later converter needs its own accepted spec. It may proceed only when all of
these are true:

- the first real completed prior-day archive has passed the existing ZIP/hash
  inspection gate;
- a concrete consumer and output format are named;
- the analyzer shows material benefit beyond ordinary ZIP compression;
- cadence changes and gaps remain explicit;
- extrema are preserved and representative-value error stays within a
  sensor-specific observed-resolution bound;
- raw verified archives remain untouched and authoritative;
- output uses temp-write, hash manifest, atomic publish, collision refusal, and
  an explicit separate destination.

If those conditions are not met, the correct result is to keep verified ZIPs
and stop after the report-only analyzer.

## Implementation plan

| Phase | Work | Files | Depends on | Exit |
|-------|------|-------|------------|------|
| 0 | Start from a clean `origin/master` checkpoint. | No product edits | — | Starting SHA is recorded and the utility lane has no inherited dirty files. |
| 1 | Implement and fixture-test the portable thermal snapshot client. | `ops/thermal-snapshot/*` | 0 | Intel/AMD, multi-GPU, missing, zero, malformed, timeout, text, and JSON cases pass in PS 5.1/7. |
| 2 (done) | Implement and fixture-test the streaming log evidence analyzer. | `ops/log-analysis/*` | 0 | Mixed cadence, gaps, nulls, malformed rows, current-day marking, ZIP validation, and bounded-memory cases pass in PS 5.1/7. |
| 3 | Reconcile docs and run contract regression checks. | This spec, `docs/README.md` | 1, 2 | Docs and external contracts remain current and unchanged. |
| Gate A (done: no-go) | Review analyzer evidence and decide whether a converter has a justified consumer. The first repaired-path rollover proof is already complete. | Follow-up spec only | 2 | Explicit go/no-go; no implicit converter work. |
| Gate B | Optionally expose `thermals` through the tracked DevHome shell authority. | Outside this repo | 1 | Separate review, install, and machine verification. |

Phases 1 and 2 are independent, but a single implementation lane may perform
them sequentially. No parallel-agent campaign is required.

## Codebase impact

| Path | Change | Risk |
|------|--------|------|
| `ops/thermal-snapshot/Get-LhmThermalSnapshot.ps1` | create | Medium: semantic sensor selection |
| `ops/thermal-snapshot/Test-LhmThermalSnapshot.ps1` | create | Low |
| `ops/thermal-snapshot/README.md` | create | Low |
| `ops/log-analysis/Measure-LhmLogAnalysis.ps1` | create | Medium: wide CSV streaming/parser correctness |
| `ops/log-analysis/Test-LhmLogAnalysis.ps1` | create | Low |
| `ops/log-analysis/README.md` | create | Low |
| `docs/features/feature-host-operator-utilities.md` | maintain | Low |
| `docs/README.md` | maintain | Low |

No product-code, dashboard-state, serialization, logger, project, package, or
schema file is owned by this plan.

## Compatibility and risks

- PowerShell 5.1/7 differences must be covered without external modules.
- Semantic label matches can be ambiguous; selection must remain inside the
  correct hardware ancestor, preserve IDs, and prefer explicit ordered rules.
- `data.json` has a retrieval time, not a sensor-sample timestamp. The client
  must not label a fetch time as hardware freshness proof.
- CSV names may contain quotes/commas and rows may be large. Tests need a real
  CSV parser path and must prove streaming behavior.
- Sensor type can be inferred from the identifier path for analysis, but units
  and true measurement resolution are not present in the CSV header. The
  analyzer must state that limitation instead of inventing metadata.
- ZIP compression may make lossy processing unnecessary. That is an acceptable
  no-go outcome.

## Acceptance

- [ ] The snapshot client is GET-only, host-neutral, and changes no runtime state.
- [ ] Text output includes a source label and honest unavailable states.
- [ ] JSON output retains exact IDs, hardware ancestry, nullable raw values,
  source URI, and retrieval time.
- [ ] Intel/AMD CPU plus NVIDIA/AMD/Intel/multiple/missing GPU fixtures pass.
- [ ] Zero fan readings remain zero; missing readings remain null/unavailable.
- [x] The analyzer handles wide CSVs in bounded memory and reports cadence
  regimes, gaps, missingness, type counts, and parse errors.
- [x] Current-day/growing logs are marked incomplete and never converted.
- [x] The analyzer reports the formula, assumptions, and safety factor behind
  any candidate cadence; it does not rewrite input.
- [x] A fixture with reordered columns, a sensor added mid-day, a removed adapter,
  zero RPM, a partial and an empty poll and a delayed row reconciles every row and
  cell, agrees between CSV and ZIP, and leaves both untouched.
- [x] Column coverage is `unknown` without a tree of the same time.
- [ ] Existing archive, `data.json`, CSV, dashboard, route, and version contracts
  are unchanged.
- [ ] No live task, profile, firewall, runtime, or archive is modified.

## Verification

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ops\thermal-snapshot\Test-LhmThermalSnapshot.ps1
pwsh -NoProfile -File ops\thermal-snapshot\Test-LhmThermalSnapshot.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ops\log-analysis\Test-LhmLogAnalysis.ps1
pwsh -NoProfile -File ops\log-analysis\Test-LhmLogAnalysis.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ops\log-management\Test-LhmLogManagement.ps1
dotnet test LibreHardwareMonitor.Tests\LibreHardwareMonitor.Tests.Contracts\LibreHardwareMonitor.Tests.Contracts.csproj -p:Platform=x64 --filter FullyQualifiedName~DataJsonGoldenTests
git diff --check
```

After deterministic checks, a separate read-only smoke may query an explicitly
named local or verified remote runtime. It must compare the returned source
label and sensors with the same `data.json` payload and must not install a shell
alias, modify a task, or deploy files.

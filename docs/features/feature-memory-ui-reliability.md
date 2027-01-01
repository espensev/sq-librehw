# Feature Spec: Memory, Lifetime, and UI Reliability

**Status:** reliability baseline shipped and deployed; 2026-07-25 hardware-option
queue, scrollbar teardown, transactional open, and dynamic-group snapshot fixes
deployed and live-verified on SND-HOST

**Corsair failure follow-up:** source-verified on 2026-10-07; candidate
`957923fc` was promoted to SND-DESK on 2026-10-08 and live-verified with HWiNFO
and iCUE running. It stayed in the rollback slot until 2026-10-27, when master
`aa95772b` replaced `9e68b348`. That is historical promotion evidence; current
installed and rollback identities come from the machine matrix and manifests.

**Device polling follow-up:** source-verified on 2026-10-19; deployed to
SND-DESK on 2026-10-23 within master `9e68b348`. Physical device-failure
acceptance remains separate.

**History preservation follow-up:** source-verified on 2026-10-19; the last
validated checkpoint survives dirty autosaves and abrupt reopen. Deployed to
SND-DESK on 2026-10-23 within master `9e68b348`.

**Runtime enables follow-up:** source-verified on 2026-10-19; failed enables
roll back attempted groups and reconcile UI/settings without automatic retry.
Deployed to SND-DESK on 2026-10-23 within master `9e68b348`; failed-disable
recovery remains separate.

**Session-end protocol follow-up:** source-verified on 2026-10-26; deployed to
SND-DESK on 2026-10-27 within master `aa95772b`. Live-verified on 2026-12-22 at a
restart from the Start menu. A restart that a program forces can still end the app
without a save; see the [follow-ups](#open-follow-ups).

**Shared PSU follow-up:** source-verified on 2026-12-22. A Corsair rail reading
counts only if the rail's voltage confirms it and its current and power fit each
other. Replies to other programs are skipped, a sweep counts only as a whole, and
the optional input current no longer renumbers the other sensors. Some mix-ups
cannot be told. See the
[contract, limits and evidence](#shared-corsair-psu-follow-up-2026-12-22).

**Shared memory bus follow-up:** source-verified on 2026-12-22. Another program
that keeps the memory bus no longer stalls every device, and loads that cannot be
are unavailable. A read that hangs keeps its driver and its lock when the group
closes, and only new readings count in averages and extremes. See the
[contract and evidence](#shared-memory-bus-follow-up-2026-12-22).

**PSU lock wait follow-up:** source-verified on 2027-01-01 and promoted to SND-DESK
the same day within master `22e37ca3`. A poll waits up to 2.5 s for the lock that
programs share for the PSU, and the startup task runs the app at normal priority.
Live-verified with iCUE, HWiNFO and FanControl running: no row without PSU values at
70% and 90% processor load. At 100% some remain. See the
[cause, rule and evidence](#shared-corsair-psu-lock-wait-2027-01-01).

**Updated:** 2027-01-01

## Problem and motivation

The pre-patch application passed its automated suites but still had
definite managed/static-event and native GDI leaks, avoidable history and HTTP
allocation growth, unsafe shutdown/UI-thread ownership, synchronous UI stalls,
and web-dashboard state paths that can fabricate telemetry or retain stale work.

This work closed every actionable finding in the original findings-first
review without changing sensor truth, external payloads, the read-only
dashboard policy, or supported frameworks.

## Goals

- Make every long-lived event, task, native handle, form, timer, and drawing
  resource have an explicit, idempotent owner and teardown path.
- Bound sensor-history memory and make graph/metrics reads proportional to the
  requested or newly appended points.
- Stream and compact settings safely, preserve backup recovery, order concurrent
  saves, and bound decompression expansion.
- Keep shutdown exactly once and on the UI thread; drop late hardware callbacks.
- Bound HTTP request ownership and browser polling to one cancellable generation.
- Keep state-changing HTTP actions off GET and reject cross-origin browser
  mutations before changing sensor state.
- Separate dashboard telemetry ingestion from cached rerendering.
- Make storage failures, empty states, focus, labels, and reduced-motion behavior
  safe and accessible.
- Remove avoidable UI-thread waits, duplicate image allocation, stale web-state
  cardinality, full DOM rebuilds, and nondeterministic modal-resource cleanup.
- Restore the contributor documentation map so the prescribed workflow points to
  files that actually exist.

## Non-goals

- No changes to `data.json` shape, CSV columns, Prometheus names/labels/units,
  healthy sensor IDs, min/max semantics, or hardware polling cadence. Failed
  Corsair readings use the existing unavailable-value representation below.
- No restored dashboard preview route or new server write capability.
- No automatic deletion of runtime logs or deployment/configuration changes.
- No upstream synchronization or unrelated visual redesign.
- No campaign or tracker artifacts are part of the shipped product contract.

## Device polling isolation follow-up (2026-10-19)

The application polling visitor must isolate recoverable managed exceptions
from each `IHardware.Update()` call. A failed parent does not suppress child
updates, and a failed child does not suppress siblings or later top-level
devices. Keep the current traversal lock, single-flight admission, tick cadence,
CSV startup delay, and UI-thread completion path.

On failure, invalidate the failed device's current built-in sensor readings,
including partially updated readings, while retaining sensor identity,
min/max, and completed history. Discard pending history averages and derived
temperature-rate samples so recovery cannot bridge a failed poll. CSV uses its
existing empty cell and HTTP/native UI their existing unavailable representation.
Built-in composites derive availability from their invalidated components.
The next successful update restores readings without reopening the device;
rate sensors require their normal fresh warmup.

Expose invalidation on the library `Hardware` base without changing `IHardware`
or `ISensor`, and keep exception isolation in the application visitor. Direct
library `Update()` calls retain their exception behavior. Custom `IHardware`
implementations outside that base own their sensor invalidation. Report failures
through the existing debug diagnostic channel without accumulating exceptions;
diagnostic or invalidation failures must not starve later devices. Out-of-memory,
stack-overflow, and access-violation exceptions retain propagation behavior.

Acceptance requires fixture coverage of partial/repeated failures, parent/child
and sibling continuation, stable IDs/extrema/history, fresh recovery and rate
warmup, continued CSV rows, and HTTP unavailable readings. Run the focused
regressions, the deterministic .NET suites, and both Windows application builds.
Hardware fault injection, deployment, and live acceptance remain separate.

Verification on 2026-10-19:

- `UpdateVisitorTests` initially reproduced three failures: aborted traversal,
  retained partial readings, and skipped CSV logging. Seven application
  regressions now cover continuation, history preservation, recovery, rate
  warmup, diagnostic/invalidation failures, and fatal-error propagation.
- `CorsairPsuExportTests` passes both unavailable-mutex and partial-read-exception
  cases through the application visitor, including composite readings, HTTP null
  values, CSV empty cells, and recovery in the same columns.
- `dotnet test LibreHardwareMonitor.Tests/LibreHardwareMonitor.Tests.slnf -c Release -p:Platform=x64 --no-restore`
  passed 513 tests (Library 170, Application 229, Contracts 114), with one existing
  opt-in live-config test skipped.
- Release application builds for `net10.0-windows` and `net472`, plus the library's
  five targets and package build, passed with zero warnings/errors.

## Persistent native graph history (2027-01-01)

Flat readings such as a stopped fan must remain visible as the oldest sample
expires. Keep real intermediate samples at roughly one-minute intervals or
closer for short windows. Never extend a reading to an unobserved time. Keep
the newest detail and older extrema when compacting for the 10,000-point or
64 KiB encoded limits. Preserve breaks between sessions across repeated opens.
PSU uptime and runtime traces follow the same retention rules as other plots.

On startup, only use identified CSV readings within the retention window,
strictly after the saved samples and before this session. Keep explicit breaks
and leave gaps longer than a minute disconnected. The first gap counts from the
checkpoint, because the saved history is complete until then. A point is the
average of four readings. So a sensor that is read once a minute has its last
point minutes before the checkpoint, and nothing is missing between. Recovery
changes graph history only. The live reading, minimum and maximum stay untouched.

Clearing applies to temporarily inactive sensors on open devices too. An older
autosave finishing after a clear or a window change must not undo it. Verify
with the existing library and application history and persistence suites.
For live acceptance, follow a stopped fan past the window boundary, restart
twice and inspect the gaps, then clear during a dropout and check recovery.

## Crash-time history preservation follow-up (2026-10-19)

Claim the last persisted history when a live sensor validates it, keeping a
normalized bounded snapshot in settings until clean hardware close refreshes
it. Two or more dirty autosaves must preserve that snapshot in both the primary
configuration and its backup, so abrupt exit without hardware close does not
erase the previous session's history. This does not add periodic persistence
of samples collected during the current session.

Keep the existing encoded-length, decoded-record, time-window, finite-value,
and payload-integrity checks. Reject malformed, oversized, or wholly expired
history; normalize partially expired history and session markers. Histories
never claimed by a present sensor remain eligible for stale-history cleanup.
Explicit history clearing or disabling must remove the retained snapshot so
the next save cannot resurrect it. Narrowing the configured window must trim
an existing snapshot, including when startup applies it after construction;
widening it later must not recover discarded points. Preserve `ISettings`, the
settings XML format, current/min/max readings, and both supported application
frameworks.

Acceptance requires deterministic fixtures using the real `Sensor` and
`PersistentSettings` save/load paths: two dirty saves followed by reopening
without hardware close, primary and backup recovery, absent-sensor pruning,
invalid/expired payload removal, explicit clear/disable, and clean-close
refresh. Run focused history/settings tests, the deterministic .NET suites,
both Windows application builds, and all library targets. Live crash testing
and deployment remain separate.

Verification on 2026-10-19:

- The new real-file regression first failed for valid, missing, and corrupt
  primary configurations after two dirty saves. It passes with the retained
  checkpoint, including backup recovery without hardware close.
- Focused `SettingsPersistenceTests` passed 30 tests with the existing opt-in
  live-config test skipped; `SensorHistoryTests` passed 19. Coverage includes
  normalization, stale/invalid/expired removal, explicit clearing/disabling,
  window narrowing then widening, clean-close refresh, and retained budgets.
- `dotnet test LibreHardwareMonitor.Tests/LibreHardwareMonitor.Tests.slnf -c Release -p:Platform=x64 --no-restore`
  passed 527 tests (Library 173, Application 240, Contracts 114), with one
  existing opt-in live-config test skipped.
- Release x64 application builds for `net10.0-windows` and `net472`, plus all
  five library targets and package build, passed with zero warnings/errors.

## Runtime hardware-option enable follow-up (2026-10-19)

The first runtime-option transaction slice covers enabling a disabled category
on an open `Computer`. A later group constructor, registration, or add subscriber
can fail after earlier groups have been published. The failed attempt must remove
and close only its newly created groups, attempt all rollback cleanup even when
cleanup fails, preserve the original failure, and leave the category flag false.
Previously enabled categories and their device instances remain intact. All
runtime category enables share this rule, including single-group categories.
Recursive enable of the same category cannot start another attempt; a lifecycle
change during publication invalidates the attempt before its flag can commit.
Rollback ownership never includes a separately enabled category.

The native hardware menu restores the failed enable's checkbox and persisted
value to the confirmed disabled state without emitting another option request.
It reports one concise error on the UI thread. A later click or explicit Reset
is a deliberate retry; failure does not enqueue an automatic retry or Reset.
An older failure must not overwrite a newer request for the same option, including
a newer request with the same value. Other queued options still drain normally;
shutdown drops late UI work.

This slice does not change failed disable or Reset recovery. Removal can close
devices before an error is reported, so restoring old membership would expose
closed devices. Reconstruction or committing a disabled state after cleanup
failure needs a separate decision. No driver probing, release promotion, or
live-device acceptance is implied by deterministic source verification.

Acceptance and verification use fake group factories and controlled dispatch:

- A later constructor or add subscriber failure rolls back the whole enable,
  closes each attempted group once, and preserves unrelated categories.
- Cleanup failures do not hide the original error or prevent remaining cleanup;
  a deliberate second enable succeeds without duplicate groups/subscriptions.
- Failed-enable UI/settings reconciliation issues one error, no recursive
  request, and cannot clobber newer queued intent or run after shutdown.
- Existing lifecycle serialization, open/reset, supported library targets, and
  both WinForms targets retain their regression coverage.

Verification on 2026-10-19:

- Seventeen library regressions failed before rollback; four application cases
  failed before reconciliation. The final new suites passed 20 library and seven
  application cases. Focused suites passed 45 and 30 tests respectively.
- Independent `dotnet test LibreHardwareMonitor.Tests/LibreHardwareMonitor.Tests.slnf -c Release -p:Platform=x64`
  passed 554 tests (Library 193, Application 247, Contracts 114), with the one
  established opt-in live-config test skipped. Test artifacts used an isolated
  temporary output directory.
- Release x64 application builds for `net10.0-windows` and `net472`, plus all
  five library targets and package build, passed with zero warnings/errors.
  Web syntax checks, 339 self-test assertions, and 18 contract tests passed.
- Independent review accepted the product/spec diff and reran all 27 new cases
  successfully. Live-device and attended native-UI acceptance remain separate.

## Shared Corsair PSU follow-up (2026-12-22)

Another program on SND-DESK reads the same PSU without taking the shared lock.
That left holes in the log and put readings of one rail under another rail's
name. The evidence comes from the daily logs and from read-only runs with the
driver's own commands.

| Period | What the logs hold |
|---|---|
| 5 October to 22 December, 77 files | 11,438 of 13,050,384 rail voltages lie outside their rail's band. All but two of them lie in another rail's band. |
| 20 November to 22 December, 2,360,323 rows | All 17 values in 84.0%, some in 5.8%, none in 10.1% |

**Cause.** Every open handle gets every reply, whoever asked. The old driver read
one reply per command, so one foreign reply put it a step behind for the rest of
the sweep. A rail that another program selects also holds for our next read. When
two requests meet, the PSU answers only one of them. In 45 sweeps with the old
method, 24 met foreign replies, up to 25 in one sweep. There was no lock miss and
no I/O failure, so waiting longer for the lock would not have helped.

**What a reply proves.** It echoes only the length and the number of the command. So
it proves that the PSU answered this command, for someone, since our handle opened.
It names neither the rail nor the program that asked.

**How a value is accepted.**

- A command waits for the reply that echoes it and skips all others. Without that
  reply in 50 ms it is sent again, at most three times in all.
- A value of the whole PSU is the same value if another program asked for it.
- A rail's voltage is read before and after its current and power. The values
  count only if both voltages are nearest to this rail and no other reply came in
  between. That shows which rail was selected. After eight tries the rail's three
  values are unavailable. The rail limits read at the start follow the same rule.
- Current and power must also fit each other: volts x amps against watts. If they do
  not, the rail is read again. After three such tries both are unavailable, and the
  voltage stays.
- One deadline of 500 ms covers a whole sweep: opening the PSU, sends, replies and
  repeats. A PSU that says nothing ends the sweep at once.
- No sensor changes before the whole sweep is there in time. Without a sweep all
  readings are unavailable. The unfinished average is dropped, and completed history,
  minimum and maximum stay. The same holds for a single value that is missing.

**When current and power fit.** They are two readings, 3 ms apart, and the load can
change in between. The tolerance comes from the logs of SND-DESK, from rows whose
values lie where each rail always lies there.

| Rail | They fit if the smaller one is | or if they differ by at most | Right readings in the logs |
|---|---|---|---|
| +12V | at least 50% of the larger one | 12 W | Never below 55% in 15,443 rows with this driver's method. Below 50% in 0.08% of 2.0 million rows before it. |
| +5V, +3.3V | at least 75% of the larger one | 2 W | Never below 90% in the same 15,443 rows |

A right reading outside the tolerance costs another try of about 18 ms. To see what
the check finds, the value of another rail was put in place of the right one in
1,977,005 rows: the current, the power, or both. It notices at least 99.87% of each of
the 18 mix-ups. That depends on the load, which was above 110 W on +12V in 99% of the
rows.

**What the protocol can tell.**

| Failure | Detected | Result |
|---|---|---|
| Shared lock is busy | Yes | No I/O. All readings unavailable. |
| Command refused or not known | Yes, no reply echoes it. The HX1500i repeats its last reply instead. | That reading is unavailable. |
| Reply to another program that arrives besides ours, also for the same command | Yes for rail values, because it arrives out of turn | The rail is read again. |
| Rail selected by another program | Yes, by the voltage before and after | The rail is read again. |
| Request lost | Yes, no reply in time | Sent again. A rail is then read again as a whole. |
| Request lost, and a late reply about another rail in its place | If the voltage, or current and power, do not fit | The rail is read again. Current and power are unavailable after three tries. |
| Rail selected away and back between two commands while both replies get lost | If current and power do not fit | The same. Not seen in any measured sweep. |
| Read or write error, or a sweep that takes too long | Yes | All readings unavailable. The error reaches the caller. |
| Rail voltage so far off that it is nearer to another rail | Not distinguishable from a wrong rail | The rail is unavailable. |

**What stays undetected.**

- **One value of another rail that fits.** Its request was lost, and the late reply took
  its place. Volts x amps and watts are then at most a factor of two apart on +12V, and
  at most a third on the other rails. For example, 5 A of +5V pass as +12V current while
  the +12V load is below 120 W. Differences below the 12 W and 2 W always pass.
- **Two values of two other rails that fit each other.** On +12V, 2.9 A of +3.3V make 35 W,
  and 24 W of +5V fit that. It takes two lost requests and two late replies in one try.
- **An older value of the right rail.** It is at most as old as the sweep.
- **A limit of another rail.** The limits are read once at the start and have nothing to
  be compared with. A wrong one stays until the next start.

A PSU model whose watts never fit volts x amps would show neither current nor power.

**Identifiers, settings and logs.** The input current is optional, and the PSU is
asked for it at every start. It used to take index 7 and move ten later sensors
by one. One unanswered question at a start could thus put saved labels and log
columns on other sensors. It now has the last index, so its presence moves
nothing.

| Sensors | PSU without input current | With input current, before | With input current, now |
|---|---|---|---|
| +12V, +5V, +3.3V current | `/current/7` to `/9` | `/current/8` to `/10` | `/current/7` to `/9` |
| +12V, +5V, +3.3V power | `/power/10` to `/12` | `/power/11` to `/13` | `/power/10` to `/12` |
| Total watts, Total Output | `/power/13`, `/14` | `/power/14`, `/15` | `/power/13`, `/14` |
| Uptime, Total uptime | `/timespan/15`, `/16` | `/timespan/16`, `/17` | `/timespan/15`, `/16` |
| Input current | none | `/current/7` | `/current/17` |

- **PSU without input current,** such as the HX1500i on SND-DESK: identifiers,
  settings and logs stay as they are. All 190 daily logs already name
  `/current/7` "+12V".
- **PSU with input current:** its identifiers change once, at the first start of
  this version. Saved labels, graph choices and histories are not moved, because
  the settings do not say which numbering they were saved under. Check them once.
  Start a new log file with the update, because a daily file keeps its header.
- **Old logs:** the second header row names each column. Match columns of such a
  PSU by name across the update, not by identifier.

**Time.** The PSU is a small part of a sweep over all devices.

| Measured on 22 December | Result |
|---|---|
| Commands for one PSU sweep | 25 before, 22 now |
| PSU sweep inside the lock | about 75 ms before; now 66 ms median, 126 ms at most in 50 sweeps |
| Sweeps with the lock that had all values | 21 of 45 with the old method; 159 of 159 with the new one, in three runs |
| Rows with all values from the installed app in the same seconds | 140 of 170 |
| Lock misses | 2 of 161 tries |
| I/O failures | none |
| Sweep over all devices, installed app | every 0.76 s median and 1.01 s at the 90th percentile, so two or three 250 ms ticks are skipped each time |
| Log write, 604 columns | 0.36 ms median |

**A busy processor costs whole sweeps.** Builds kept the processor busy at times
between 10:49 and 13:58 on 22 December. The installed `9bbd74f7` then wrote rows without
any PSU value:

| Mean processor load of the minute | Rows | Without PSU values |
|---|---|---|
| Below 50% | 8,707 | 5 (0.1%) |
| 50 to 79% | 1,613 | 36 (2.2%) |
| 80% and more | 496 | 92 (18.5%) |

Each of the rows came at least 1.0 s after the one before, so the sweep probably missed
its 500 ms. The new version rejects such a sweep too, and also one whose last rail comes
late. So it is likely to leave at least as many rows blank under this load. That was not
measured.

It was measured on 1 January 2027, and the guess was wrong: the sweep was never late.
The app did not get the lock in time. See [the lock wait](#shared-corsair-psu-lock-wait-2027-01-01).

`CorsairPsuSharedUseTests` lets another program interfere before every single
command of a sweep and requires every reading to stay its own. It does so with three
sets of loads. Two of them are so alike that only the order of the replies can tell the
rails apart. It also loses requests and puts late replies of other rails in their place.
`CorsairPsuFailureTests` runs the deadline on a simulated clock. `CorsairPsuDiscoveryTests`
and `CorsairPsuExportTests` switch the input current on and off across two starts with
saved labels and one daily file. A stopped fan stays zero, and an unreadable one stays
empty. All of this is simulated: nobody has seen a lost request with a late reply in its
place, or a sweep beyond the deadline, on real hardware.

FanControl on SND-DESK reads the PSU with an older copy of this library, which does
not know the lock. iCUE and HWiNFO read it too. All of them stay in use, so the
driver has to live with them.

## Shared Corsair PSU lock wait (2027-01-01)

Rows without PSU values kept coming when the processor was busy. On 1 January the
log held 52 of them in 60,397 rows up to 18:01, under four builds of the app. None
had only some PSU values.

| Processor load of the row | Rows | Without PSU values |
|---|---|---|
| Below 50% | 58,927 | 9 (0.02%) |
| 50 to 64% | 286 | 4 (1.4%) |
| 65 to 79% | 78 | 6 (7.7%) |
| 80 to 89% | 53 | 8 (15.1%) |
| 90 to 94% | 38 | 3 (7.9%) |
| 95% and more | 1,015 | 22 (2.2%) |

**Cause.** In those rows the app never got the lock that programs share for the PSU.
It waited 500 ms, and the Corsair service kept the lock for longer. The sweep itself
was never late.

**How it was measured.** Windows tells who owns a lock without anyone taking it, through
`NtQueryMutant`. A script asked about 530 times a second, while 32 threads at normal
priority loaded the processor for 60 s at a time. For the loads of 70% and 90% all
threads paused together, so the load came in bursts as it does in a build. The installed
app was `481e2ff6`.

| Processor load | The Corsair service keeps the lock for | Share of the time | A sweep of the app keeps it for |
|---|---|---|---|
| Idle, 10% | 376 ms, at most 381 ms, 0.7 times a second | 26% | 66 ms |
| 70%, bursts of 700 ms | 926 to 980 ms, at most 1,223 ms | 40% to 62% | 66 ms at normal priority |
| 90%, bursts of 900 ms | 1,912 ms, at most 1,991 ms | 88% | 66 ms |
| 100% | 3,018 ms, at most 3,149 ms | 60% | 66 ms |

The times are medians of the holds in one phase. HWiNFO keeps the lock for 9 to 17 ms and
at most 61 ms. FanControl keeps it for 23 to 32 ms and at most 99 ms, about twice a
second: its CorsairLink plugin 1.8.0 takes the lock, and its copy of this library does
not. iCUE's window never owned it.

| Phase of 60 s | Priority of the app | Rows | Without PSU values | Times the app owned the lock |
|---|---|---|---|---|
| Idle, 30 s | Below normal | 29 | 0 | 30 |
| 70% | Below normal | 35 | 4 | 31 |
| 70% | Normal | 40 | 7 | 33 |
| 70% | Below normal | 24 | 5 | 19 |
| 70% | Normal | 43 | 5 | 38 |
| 90% | Normal | 38 | 27 | 11 |
| 100% | Normal | 36 | 15 | 21 |

In every loaded phase the rows with PSU values are as many as the times the app owned the
lock. So all 63 rows without PSU values stand for a wait of 500 ms that got nothing. No
sweep came near its own 500 ms: at normal priority the app kept the lock for 80 ms at most.

**The priority of the app.** Task Scheduler starts a task at priority 7 unless told
otherwise. The app then ran with below-normal processor priority, low I/O priority and
low memory priority. That did not cause the missing values: 9 of 59 rows had none at
below-normal priority and 12 of 83 at normal priority. It cost rows, 59 instead of 83 in
two minutes. And the app then kept the lock for up to 663 ms, because it waited for a
processor while it owned the lock. Everyone else waits for that long, FanControl among
them. The [release scripts](feature-local-release-system.md#startup-and-single-instance-ownership)
now register the task with priority 4, the normal class.

**How long the driver waits for the lock.**

- A poll waits up to 2.5 s. That is longer than every hold measured up to 90% load, with
  room for the short holds of HWiNFO and FanControl that can be in line before it.
- After a wait that got nothing, a poll waits 500 ms, until it got the lock once. A
  program that keeps the lock for longer thus costs one long wait, and after that no
  more than before.
- The start follows the same rule. Its first try waits up to 2.5 s. The three others wait
  500 ms, unless the try before them got the lock and failed later. A lock that is kept
  costs a start 4.75 s instead of 2.75 s.
- The properties of the PSU still wait 500 ms, because the window asks for them.
- The 500 ms for a whole sweep are unchanged, and so is every rule for a value.

**What it costs.** All other hardware waits with the poll. From the measured holds, a
poll that arrives at any moment waits on average:

| Processor load | With a limit of 500 ms | With a limit of 2.5 s |
|---|---|---|
| 70% | 0.15 to 0.22 s, and 18% to 28% get no lock | 0.19 to 0.28 s, and all get it |
| 90% | 0.38 s, and 64% get no lock | 0.82 s, and all get it |
| 100% | 0.28 s, and 50% get no lock | 0.87 s, and 10% get no lock |

This counts the hold that is running when the poll arrives, as for a lock that goes to
waiters in the order they came. The rows show 14%, 71% and 42% without a lock, not the
shares above, so the figures are estimates.

A sweep keeps the computer for itself while it runs. So the window waits with it when it
saves settings and graph history, every five minutes and at the end of the Windows
session. That wait was at most 0.5 s longer than the sweep and is now at most 2.5 s
longer, while another program keeps the lock. This is why the limit is not 3.5 s, which
would also cover the holds at 100% load.

**Result on the installed build.** `22e37ca3` runs on SND-DESK since 19:40 on 1 January, at
normal priority. The trial ran again with the same 32 threads. The rows before are those of
`481e2ff6` at normal priority.

| Phase of 60 s | Rows before | Without PSU values | Rows now | Without PSU values | The Corsair service keeps the lock for |
|---|---|---|---|---|---|
| 70%, two phases | 83 | 12 | 80 | 0 | 1,018 to 1,023 ms, at most 1,461 ms |
| 90% | 38 | 27 | 30 | 0 | 1,960 ms, at most 2,720 ms |
| 100% | 36 | 15 | 27 | 6 | 3,302 ms, at most 6,374 ms |

At 70% the rows come as often as before, every 1.5 s. At 90% a row now takes 2.0 s instead
of 1.7 s, and the longest pause between two rows is 3.3 s instead of 2.1 s. At 100% it is
2.0 s instead of 1.65 s, and 4.5 s instead of 2.1 s. That is the cost named above: under
heavy load every row waits for the PSU.

The log has 715 rows from the start at 19:40:54 to 19:55:02. The six without PSU values are
those of the 100% phase, and no row has only some of them. The process has normal processor,
I/O and memory priority.

**What stays open.**

- A program that keeps the lock for more than 2.5 s still leaves rows without PSU values.
  The Corsair service did so at 100% load from 32 threads at normal priority. The real
  full load of 1 January lost far fewer rows than that trial, 2.2% against 42%. With the
  longer wait the trial lost 22%.
- A save at the end of the session could ask a waiting poll to give way. Then the limit
  could be longer. It is not built.
- Under heavy load the PSU can be read only once between two holds of the Corsair service,
  about every 2 s at 90%. The rows then come at that pace for all hardware. A thread that
  waits in line and hands its reading to the next poll, as for the memory bus, would keep
  the other hardware at its pace. It is not built.
- Why the Corsair service keeps the lock for 376 ms of every 1.4 s on an idle computer is
  unknown.

`CorsairPsuAccessTests` has five cases for this. It keeps the lock for 0.9 s and requires
every reading. It keeps the lock for 1.2 s and requires empty properties. It lets a kept
lock cost one long wait and then short ones until it was free. It keeps the lock at the
start for longer than four short tries last, and through a whole start, which must then
take one long wait and three short ones. Each case fails without the part of the rule that
it names.

## Shared memory bus follow-up (2026-12-22)

The [log report](../../ops/log-analysis/README.md) found 10.0 hours in which each
sweep over all devices took 8.75 s instead of 0.75 s. They lie on seven of 189
archived files, from 24 September to 20 December. The slow stretches begin and end
from one sweep to the next, last up to 56 minutes and hit every device.

**Cause.** Monitoring and lighting programs read the memory modules over one bus and
share one lock, `Global\Access_SMBUS.HTP.Method`. When another program keeps it, a
module's update waits, and all other devices wait with it.

| Memory package | Without the lock | Two modules |
|---|---|---|
| Until 21 December | Waits 2 s before each of two transfers, then reads anyway | 8 s for each sweep, with values. This is the extra time in the logs. |
| Since the [2026-12-21 sync](feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21) | Tries 12 times for each module, up to 2 s each, then gives no value | up to 48 s for each sweep |

The old logs do not show the lock itself, so for them the cause rests on the timing.
For the current package it was shown on the installed app: `3ea49eb1` wrote no row
for 7.34 s while a script kept the lock for 6 s.

**Who keeps it.** On SND-DESK the Corsair service, its CPU-ID service and HWiNFO open
the lock too. Windows tells who owns a lock without anyone taking it, through
`NtQueryMutant`.

| Measured on 22 December | Owner | Rows in which `9bbd74f7` had no temperature |
|---|---|---|
| Ordinary use, 09:58:10 to 10:15:15 | CPU-ID service, mostly for 63 ms and at most for 84 ms; HWiNFO, mostly for 3 ms | `/memory/dimm/1` 8 and `/memory/dimm/3` 7 of 1,147 |
| A language model on 16 processor cores, 10:15:15 to 10:19:45 | HWiNFO, 74.5% of the time in a sample of 12 s, and up to 2.9 s at once | `/memory/dimm/1` 193 and `/memory/dimm/3` 188 of 271 |

A window includes its start and excludes its end. The owner was sampled for some
seconds inside each window.

`9bbd74f7` was the first repair. It gave up after 100 ms, because a short measurement
had found the lock busy for 16.5 ms at most. All other devices kept their pace, but
the memory temperature was missing just when it mattered.

A busy processor also explains the short slow stretches in the logs, such as those of
3 and 20 December. In the long ones, on 18 November and on 9, 12 and 13 December, the
processor was mostly idle, with a median load of 8% to 14%. Who kept the lock then is
unknown.

**How a module is read.**

- A free bus is the usual case. The update then reads the module itself, in 1.4 ms.
- If the bus is not free within 20 ms, another thread waits for it and reads the module
  as soon as it can. The updates go on without waiting. One of them publishes the
  reading once it is there.
- An update that has neither a valid reading nor a waiting thread waits longer. That
  serves callers that update rarely. All modules share one second for it, and get it
  again after 10 seconds. So an update of all modules waits for the bus for at most one
  second, and 20 ms more for each module.
- A scan for modules takes the lock once for the whole scan, about 1.1 s, and waits
  at most 2 s for it. Without it the scan is left to the next retry. A lock lost
  half-way would cost the package up to 112 failed tries, nearly four minutes.
- A lock that this process may not open counts as taken. Windows 7 and other systems
  share no lock, so there each group has its own.

**What a reading counts for.** Its age runs from the start of the read. It is checked
when the update publishes, after every wait.

| State | When | Value | Average, minimum and maximum |
|---|---|---|---|
| Fresh | The last update published a new reading. | New | Counts once |
| Held | The last update got no new reading, and the last one is at most 10 s old. Memory warms up and cools down slowly. | The last one | Nothing is added |
| Expired | The last reading is older, or there was none. | None. The limits and the sensors stay. | The unfinished average is dropped. Completed history, minimum and maximum stay. |

- A history point is the average of four new readings. After an expired reading it
  needs four new ones. Held readings do not end an average, so its four readings can
  lie further apart.
- The first reading of a module comes from the scan and follows the same rules. If the
  scan hung for more than 10 s, the module appears without a temperature.
- `IReadingStatus` gives the state and the age of a module, and the text report shows
  both. `data.json`, the CSV log and Prometheus do not.
- The package reports a failed refresh only when its reader throws. When a module or the
  bus does not answer, it reports success and leaves the temperature empty. Both count
  as no new reading, so the last one holds for up to 10 s.
- Until 22 December an expired module was set to "no value". That kept the unfinished
  average: 40, 40, 40, a dropout and 60 °C gave a point of 45 °C. The rule for a single
  empty value came with the package on 9 December (`e96bbe31`), and `9bbd74f7` used it
  for expired readings. `67d8c4d3` could also publish a finished read that was too old.

**What closing guarantees.** A read can hang in the driver, and nothing can stop it.
Nobody has seen that on real hardware.

- The lock and the driver belong to the group and its reads, not to the session. They
  stay open until the group has closed and its last read has ended. The thread that
  reads also releases the lock, so the next owner gets it without an error.
- Closing a group gives a running read or scan one second to end. That is the limit for
  the whole group, with any number of modules. The modules save their histories before
  that. A thread that only waits for the bus leaves at once.
- A read that takes longer goes on alone. Its result is not used. After closing, no
  value and no module is published, and no thread starts.
- Opening again, `Reset`, turning the memory category off and on, and
  `SwitchHardwareDriver` all work during such a read. The new group finds the bus busy
  and repeats its scan for two and a half minutes. If the read ends later than that, the
  modules stay missing until the next `Reset` or start. HAWK opens only once in a
  process, so a new session takes over a driver that a read still uses.
- PawnIO selects its two AMD ports when it opens, and needs the bus for that. If the bus
  is busy then, modules on the second port are missing until PawnIO opens again. This
  was so before.
- If an update is just publishing, `Close` waits for its handlers of `SensorAdded` and
  `SensorRemoved`. So a handler must not wait for the thread that closes. That goes for
  every device, because `Computer.Close` waits for a running update.
- If the read never ends, the bus stays taken until the process ends, for other programs
  too, and the modules stay missing. The end of the process closes the driver that is
  left.

Three test classes run the real package on a simulated bus. `MemoryBusLockTests` covers
threads that wait for the bus, `MemoryReadingTests` the age and the history, and
`MemoryReadLifetimeTests` a read that hangs while its group closes.
`PawnIoHandleTests` closes a handle during a call.

**Loads that cannot be.** The same report found two calculations that turned missing
information into a number.

| Reading | What the logs hold | Rule |
|---|---|---|
| Network utilization of an adapter without a link speed | 8.8 million cells `NaN` in fourteen days | No link speed, no utilization. The cell is blank. |
| Engine load of a GPU (`D3D ...`) | From -1,217,622% to 38,024%. In 14.4 million readings of six days, 356 were negative and 2,160 above 100.5%. | A counter that fell, or grew by more than twice the time that passed, gives no load. Up to twice the time counts as 100%. |

The limit of twice the time comes from the readings next to the impossible ones. Up
to 200%, 94% of them lie beside a reading above 50%, so the engine was busy. Above
200% only 19% do. The largest lie on engines that were 1% busy before and after.

## Required behavior and failure handling

### Memory and persistence

- Closing or resetting a hardware group releases all event subscriptions,
  devices, sensors, histories, tasks, and native resources it owns.
- `Computer.Open()` is transactional. A constructor, group-add, or consumer
  event failure unwinds partial groups and attempted global owners in reverse
  order, preserves the initiating exception even if cleanup also fails, leaves
  `Hardware` empty, and permits an idempotent close and clean retry.
- `Computer.Open()` and `Computer.Reset()` commit a replacement group
  generation only when the desired hardware-option version remains stable
  across construction. A reentrant option change discards that generation and
  rebuilds from the latest flags; continuous churn stops after four attempts,
  cleans the partial generation, and reports a deterministic failure.
- Corsair PSU discovery isolates protocol, I/O, timeout, and access-denied
  failures per device. Working PSUs and other hardware groups remain available;
  the hardware report records the failed device path and reason. Discovery
  streams are disposed and a later reset/reopen can discover a recovered PSU.
  Unexpected programming errors retain the transactional failure behavior.
- A Corsair command accepts only a complete reply that echoes it. It skips at
  most 32 other replies and is sent at most three times. A command that the PSU
  may lack is then taken as not there. Rail values count only when the rail's own
  voltage confirms them before and after, and current and power only when they fit
  each other. Truncated replies are rejected before indexing or copying their payload.
- Corsair PSU discovery, property reads, and each complete sensor update hold
  `Global\CorsairLinkReadWriteGuardMutex` before opening the HID stream until
  after disposing it. This protects rail selection and its dependent reads
  from cooperating monitors. An update and the first try of a discovery wait at
  most 2.5 s for it, and 500 ms after a wait that got nothing, until the lock was
  free once. A property read waits at most 500 ms. See the
  [lock wait](#shared-corsair-psu-lock-wait-2027-01-01). A busy discovery
  is reported per device, while busy updates/property reads perform no I/O.
  Every acquired lock is released on success or failure. A reply may take 50 ms and
  a write 250 ms. One deadline covers everything done under the lock: 500 ms for a sweep
  or a property read, and 5 s for a start, because each command that a PSU lacks takes
  150 ms. A stalled device cannot hold the lock for longer.
- A Corsair update publishes its values only once the whole sweep is there in time. It
  invalidates all current raw readings when the shared lock is busy/unavailable, an
  open/read operation throws, or the sweep takes too long. Min/max values and completed
  history remain intact, and the unfinished average is dropped. Exceptions
  retain their propagation behavior for direct library callers; the application
  visitor isolates them per device. The next successful poll recovers
  readings without reopening the hardware group. A rejected command reply
  invalidates that command's reading rather than retaining its previous value.
- Corsair Total Output is unavailable whenever any required power rail is
  unavailable; genuine zero readings still sum to zero. HTTP exposes the
  existing null/unavailable form and CSV leaves the corresponding cell empty.
  Each sweep takes the value into the graph history, the minimum and the maximum,
  like the rails it sums. Reading it leaves them alone.
- Corsair access fails closed when the shared mutex cannot be created/opened:
  discovery reports an access timeout, properties return empty, and updates
  invalidate readings, all without HID I/O. Other mutex users retain their
  existing behavior.
- A memory module update waits 20 ms for `Global\Access_SMBUS.HTP.Method`. Then
  another thread waits for it and reads the module, and a later update publishes the
  reading. No other device waits. A reading is valid for 10 seconds. After that the
  module's measurements are unavailable, and its sensors, limits and extrema stay.
  Closing ends the wait. A module scan waits at most 2 s and is retried later.
- A load is a percentage from 0 to 100 or unavailable, never `NaN`, negative or
  above 100. This covers network utilization and GPU engine loads.
- Each supported Corsair device reserves its enumeration slot before discovery,
  including when discovery fails. Healthy-device IDs and saved labels remain
  associated with the same slot on failure and recovery. Unsupported devices
  consume no slot; general USB enumeration reordering is outside this repair.
- Process-global Mutex, OpCode, and NVIDIA ML ownership is reference-counted
  across concurrent `Computer` instances. One close or failed acquisition
  cannot release another open instance's lease.
- Dynamic Storage and NVIDIA groups publish stable read-only copy-on-write
  hardware snapshots. A Computer traversal/report/removal captures a snapshot
  once instead of combining count/index/enumeration reads from different
  generations. Close publishes empty state before external cleanup, and a late
  or blocked refresh cannot republish hardware after ownership is detached.
- Storage subscribes before its initial enumeration behind a serialized,
  bounded initialization gate. Synchronous changes are coalesced by stable
  device identity and replayed once; overflow fails and rolls back instead of
  dropping topology. Failed unsubscribe ownership remains retryable without
  closing devices twice.
- An NVIDIA monitor-cycle failure is retained in a bounded error history and
  does not stop later hot-plug refreshes. An in-flight refresh cannot reacquire
  NVIDIA ML after close, including when enumeration was blocked. Once
  detachment commits, the group's NVIDIA ML lease is released before external
  callbacks or device cleanup can block.
- Sensor history remains time-window compatible but retains at most 10,000
  representative points per sensor, preserving the newest point and old-bucket
  extrema. `ISensor` stays compatible through an optional history-reader seam.
- Default metrics reads only the latest value; archive requests read a bounded
  tail. Plot updates append deltas and rebuild only after reset/decimation.
- Settings XML is streamed, not loaded as a complete DOM. Removed oversized
  history and backup recovery mark settings dirty so autosave compacts them.
- Snapshot creation and disk write have one ordering boundary so an old save
  cannot overwrite a newer one.
- One internal `SettingsPersistenceCoordinator` owns the synchronous sequence
  of projecting current state, applying the autosave-only dirty skip, validating
  the primary/backup/staging paths, and delegating the write. `MainForm` retains
  all concrete UI/server reads, settings keys and values, the autosave timer,
  messages, and final-shutdown placement. `PersistentSettings` remains the sole
  ordered atomic backup-aware store and still owns modified-state transitions,
  load recovery, duplicate normalization, and stale-history compaction.
- Persisted history decompression rejects malformed or expanded payloads beyond
  the retained record/byte budget before allocating an unbounded buffer.

### WinForms and native UI

- Session end, form close, and autosave converge on one UI-thread, exactly-once
  shutdown path; static `SystemEvents` handlers are detached.
- Windows session end follows the documented protocol. `MainForm.WndProc`
  answers `WM_QUERYENDSESSION` TRUE with no side effects, so it never vetoes and
  never starts teardown on a query, and ignores a cancelled `WM_ENDSESSION`
  (wParam FALSE). A confirmed end writes one forced, dialog-free settings
  checkpoint synchronously and then starts the ordered teardown before the
  message returns, because Windows may terminate the process at any point after
  that. The checkpoint also runs when a user Exit teardown is already in
  progress, because that teardown's final save still sits behind its awaits.
  Session end can arrive while hardware discovery (or the PawnIO prompt) is
  still running, before sensors have claimed their loaded history, so the
  checkpoint keeps unclaimed `<sensor>/values` history instead of dropping it as
  departed hardware; the next ordinary save still drops what stays unclaimed.
  Neither message reaches `Form.WndProc`, so a cancelled end cannot leave
  `CloseReason.WindowsShutDown` behind. Once shutdown is requested, `WM_CLOSE` is
  swallowed too: Restart Manager sends it right after `WM_ENDSESSION` returns,
  and Form would otherwise close the window and end the message loop before
  hardware close and the final save. The teardown still exits the application
  when it finishes. The trade-off: if a teardown stalls (for example in a hung
  driver close), non-forced close requests such as `taskkill` without `/F` or
  a non-forced Restart Manager shutdown no longer end the process; forced
  termination and a real session end still do. `SystemEvents.SessionEnded` is
  raised on the UI thread through the subscriber's synchronization context and
  takes the same once-only path. At a real logoff or power-off, hardware close and the post-close final
  save still run only if Windows lets the process live long enough.
- Hardware callbacks marshal through a captured live UI dispatcher and are
  discarded after closing begins. A missing/destroyed handle is not permission
  for background UI mutation.
- Gadget HBITMAP/DC selection, HWND, menu, ShowDesktop subscription, fonts,
  theme drawing resources, tree static events, tooltips, dialogs, icons, and
  cloned images are deterministically released.
- Tray retry, DNS resolution, server stop, PawnIO setup, and discovery do not
  sleep or wait for multi-second operations while blocking the UI thread.
- Hardware-option clicks capture their desired value before asynchronous work.
  One bounded drain retains the latest pending value per option, preserves
  request order across distinct options, and never treats the disabled busy
  presentation as permission to discard a click. Manual and resume resets are
  coalesced and run after pending option values; shutdown cancels and drains the
  coordinator before disposing its lifecycle gate.
- One internal `ApplicationLifecycleCoordinator` now owns initialization,
  lifecycle cancellation and admission, the existing ordered option/reset
  coordinator, independent single-flight poll admission/completion, and
  idempotent drain/close sequencing. `MainForm` retains composition and policy.
  PawnIO prompt/install still occurs before `Computer.Open`, but now runs after
  the asynchronously released lifecycle start barrier rather than synchronously
  during `MainForm` construction. This observable timing deviation is policy-
  and outcome-neutral and safer: shutdown can observe and drain the complete
  prompt/install/open sequence before closing hardware.
- Option setters invoked reentrantly during open, close, or reset retain the
  requested backing flag but do not mutate the group collection being built or
  drained. Open/reset version reconciliation either rebuilds from those latest
  flags or fails cleanly at the bounded churn limit. Normal open-state option
  changes keep their existing synchronous commit-on-success behavior.
- Repeated form/theme/font/gadget operations remain within a stable GDI-handle
  envelope.
- The sensor-tree scroll indicators mirror the native system-metric hit area
  instead of collapsing it to a thin overlay. The painted hit target exposes a
  distinct UI Automation `ScrollBar` with writable `RangeValue` that mirrors the
  native scrollbar range and value. Its resting thumb has at least 3:1 contrast
  in Light, Dark, and Black, grows and brightens on hover/drag, retains a 24 px
  minimum length, and falls back to the native scrollbar when Windows enters
  high-contrast mode. Once queried, either indicator can destroy or recreate its
  HWND without passing a null provider through the managed UI Automation API or
  truncating WinForms teardown.

### HTTP and dashboard

- Server handlers have bounded concurrency, are tracked, observe cancellation,
  and drain during stop. Slow response writes do not hold the serialization gate.
- Browser polling has at most one active request, aborts on pause/reconfigure,
  ignores stale generations, observes a timeout, and pauses while hidden.
- Cached rerenders paint only; they never increment samples, history, extrema,
  ticks, or telemetry persistence. (Derived power limits were removed on
  2026-12-13; stored legacy samples are only normalized and pruned.)
- Dashboard storage access is isolated behind a safe adapter with an in-memory
  fallback when access, quota, enumeration, or removal throws.
- Departed sensor state is pruned after a grace period and globally bounded.
- Stable dashboard regions reuse keyed DOM nodes or skip unchanged content rather
  than clearing and rebuilding complete sections on every poll.
- Every input has an accessible name, stateful controls expose state, keyboard
  focus remains valid, and reduced-motion behavior is preserved.

## Compatibility and risks

- Both `net472` and `net10.0-windows` x64 remain supported.
- `ISensor` and external data contracts remain unchanged; optimized history is
  an optional additive interface with legacy fallbacks. The legacy reset HTTP
  actions intentionally move from GET to POST; header-less automation remains
  supported by posting the same query.
- Existing XML settings and browser-local `sq.dashboard.v1` state remain readable.
- A 24-hour graph still represents 24 hours, with older density compacted rather
  than truncating the selected time range.
- Admin/hardware access requirements do not change.
- Upstream-sync risk is concentrated in existing local-fork WinForms, settings,
  history, HTTP, and embedded-web surfaces.

## Acceptance criteria

- [x] Repeated storage reset/resume/toggle does not retain closed groups or add
  duplicate device-change callbacks.
- [x] A failed `Computer.Open()` closes partial groups/global owners, preserves
  the original failure, leaves no hardware, and can retry without duplicate
  events.
- [x] A Corsair firmware reply mismatch, device I/O failure, timeout, or access
  denial preserves working devices and records the failed path/reason; the
  discovery stream closes and a recovered PSU can appear on the next open.
- [x] A stale Corsair identity reply followed by a matching response recovers
  the correct vendor/product; exhausted or truncated responses fail within
  four reads, while unsupported optional commands still use one read.
- [x] Corsair discovery, polling, and property reads exclude another mutex
  owner for the complete HID transaction, perform no device I/O when busy,
  and release the lock after open/read failures. Reads/writes have bounded
  timeouts. Real HX1500i readings remain complete with HWiNFO and iCUE running.
- [x] Seeded Corsair readings become unavailable on the first/repeated lock
  miss and on open/read/partial-poll exceptions; min/max survive and a successful
  retry recovers values. Busy/missing locks perform no HID I/O.
- [x] One deadline covers the sends, replies and repeats of a Corsair sweep, down to its
  last reply. No reading changes before the sweep is complete. A sweep that is late, busy
  or failed leaves history, minimum and maximum as they were, and a new history point
  then needs four new readings.
- [x] When a Corsair rail request is lost and a late reply of another rail takes its place,
  the reading is right or unavailable. The section above says which mix-ups fit and pass.
- [x] Corsair power totals distinguish valid zero, one missing rail, all missing
  rails, and recovery; expired readings serialize as HTTP null and empty CSV.
- [x] Failed-first, failed-middle, multiple-failure and recovered Corsair
  discovery preserve identifiers and saved labels with unsupported devices
  excluded from slot numbering.
- [x] Missing Corsair mutex handles prevent discovery/update/property I/O;
  private-mutex recovery and existing lock-release regressions pass.
- [x] While another program keeps the memory bus lock, updates of the modules ask the
  memory package for nothing. They wait at most 20 ms for each module, and one second in
  all when the readings have expired. The last reading holds for a limited time, and the
  sensors stay. The modules are read as soon as the bus is free. Closing sends the
  waiting threads away at once.
- [x] An expired reading reaches no value, average, history, minimum or maximum, also when
  it expires during the wait of an update. A history point after a dropout has four new
  readings. A held reading adds none, and a refresh without an answer does not count as
  one.
- [x] A module read that hangs keeps its driver handle and the bus lock until it ends, and
  releases the lock on its own thread. Closing its group takes one second at most, with
  any number of modules and during a scan. Nothing is published after that. Reopening,
  `Reset`, the memory category and a driver switch are safe meanwhile.
- [x] A module scan is not interrupted by a program that wants the lock, and a scan
  without the lock is made up for by a later one that announces the modules.
- [x] Network utilization without a link speed and GPU engine loads from a counter
  that fell or jumped are unavailable.
- [x] Captured Storage/NVIDIA snapshots remain stable across add, remove,
  driver availability changes, and close; Computer traversals and reports use
  one captured generation per group.
- [x] Storage initialization reconciles synchronous add/remove callbacks without
  duplicates, retries failed unsubscribe, and rolls back on bounded-buffer
  overflow; NVIDIA monitor failures remain observable and later cycles recover.
- [x] Multiple NVIDIA groups hold independent process-wide ML leases; closing
  either group cannot release the other's lease. Detachment releases the local
  lease before blocking removal callbacks/device cleanup, and a blocked late
  refresh cannot reacquire after close.
- [x] A simulated 24 hours at 250 ms retains no more than 10,000 history points,
  preserves newest/extrema, and does not change current/min/max values.
- [x] Large-config loading stays bounded, compacts cleanup, orders overlapping
  saves, and rejects excessive decompression expansion.
- [x] Settings projection, autosave dirty-skip, safe-path validation, save
  delegation, retry behavior, and final-save error propagation have one tested
  owner without moving storage semantics or concrete UI policy out of their
  established owners.
- [x] Metrics and plots use bounded tail/delta reads and retain their existing
  public/visual contracts.
- [x] Session/form shutdown executes once on the UI thread and releases all
  static subscriptions and owned resources.
- [x] Repeated gadget resize, theme/font changes, tray failure, and modal dialogs
  do not leak GDI/native handles or freeze the UI.
- [x] Late hardware events cannot mutate controls before handle creation or after
  closing.
- [x] A second hardware-option click made while the first is still applying is
  retained, same-option bursts remain bounded and last-value-wins, and a
  concurrent manual/resume reset runs after the pending option values.
- [x] Initialization, ordered option/reset work, timer-driven single-flight
  polling, and shutdown drain/close have one tested owner; polling remains
  independent of option/reset serialization, busy ticks drop, and late poll
  completion cannot redraw after shutdown.
- [x] Reentrant option requests during close/reset cannot add replacement groups
  or prevent teardown from terminating; the requested flag remains available
  for the next explicit lifecycle reconciliation.
- [x] An option request that arrives after its category was visited during
  open/reset causes a complete rebuild from the latest configuration; continuous
  reentrant churn stops after four attempts, leaves no partial generation, and
  permits a clean retry.
- [x] Destroying either queried scroll-indicator HWND reaches base WinForms
  teardown without an escaped `ArgumentNullException`.
- [x] HTTP request bursts and slow clients stay within configured concurrency;
  stop cancels and drains active handlers.
- [x] `ResetMinMax` and `/ResetAllMinMax` mutate only on POST; GET cannot reset
  telemetry, and cross-origin browser POSTs are rejected before mutation.
- [x] Prometheus label values escape backslash, quote, and line feed without
  changing metric names, label names, units, or numeric values.
- [x] Dashboard appearance changes leave telemetry sample counts and derived
  values byte-for-byte unchanged.
- [x] Poll pause/reconfigure/visibility changes leave no overlapping or stale
  request able to paint.
- [x] Throwing browser storage still boots with usable in-memory state.
- [x] Departed web sensor state is pruned and stable sections avoid full rebuilds.
- [x] UI inputs and stateful controls pass accessible-name/focus checks.
- [x] Sensor-tree scrollbars keep a native-sized gutter without creating an
  overflow-only horizontal bar; all three themes meet the scrollbar contrast
  floor and expose distinct hover/drag states. Both painted orientations are
  discoverable by screen position as UI Automation `ScrollBar`/`RangeValue`
  elements, and `SetValue` updates the native scrollbar.
- [x] Contributor documentation contains no required links to absent files.
- [x] The golden `data.json` contract remains unchanged; all tests and both
  Release target builds pass.

## Open follow-ups

- [x] Source-fixed Corsair stale readings: missed transactions invalidate current
  readings immediately, preserve extrema, and recover on the next valid poll.
- [x] Source-fixed Corsair discovery slots: failed devices retain their supported
  enumeration slot so saved sensor labels stay with the later devices.
- [x] Source-fixed Corsair Total Output: missing rails propagate null rather than
  partial or zero watts; valid zero remains valid.
- [x] Source-fixed Corsair missing-mutex access: no discovery/update/property HID
  I/O occurs without a handle. The generic policy for other mutexes is unchanged.
- [x] Verified the repaired Corsair behavior on the real HX1500i with HWiNFO and
  iCUE after the separately authorized 2026-10-08 promotion of `957923fc`:
  17/17 readings across 45 samples, and the first 606 CSV rows show three
  whole-row empty PSU gaps with immediate recovery and no partial rows. See the
  [local release record](feature-local-release-system.md#corsair-failure-path-promotion--2026-10-08).
  The [cross-review](../reviews/review-2026-10-07-corsair-psu-crossreview.md)
  retains original reproductions; the [handoff and issue review](../reviews/review-2026-10-07-handoff-and-open-issues.md)
  retains the broader deferred queue.
- [x] SND-DESK HX1500i shared-access repair `07d2d25e` is installed and verified:
  all 17 PSU readings remained valid across 45 samples with HWiNFO and iCUE
  running. See the [local release record](feature-local-release-system.md#corsair-psu-discovery-repair--2026-10-07).
- [x] Source-fixed readings of a PSU that other programs read without the shared
  lock: a reading of another rail is rejected unless it happens to fit, foreign replies
  leave no holes, and the optional input current renumbers no sensor. The
  [shared PSU follow-up](#shared-corsair-psu-follow-up-2026-12-22) lists what stays
  undetected.
- [x] Source-fixed rows without PSU values under processor load: a poll waits up to
  2.5 s for the lock that the Corsair service keeps for 1 to 2 s then, and the startup
  task runs the app at normal priority. See the
  [lock wait](#shared-corsair-psu-lock-wait-2027-01-01).
- [x] Verified that on the real HX1500i with iCUE, HWiNFO and FanControl, on the installed
  `22e37ca3`: no row without PSU values at 70% and 90% processor load, where `481e2ff6`
  lost 12 of 83 and 27 of 38. At 100% load 6 of 27 rows still have none.
- [ ] Decide whether a waiting poll should give way to a save of the window, and
  whether a thread should wait in line for the PSU lock, as for the memory bus. Under
  heavy load every poll now waits for the Corsair service, and all hardware with it.
- [x] Source-fixed `Total Output` of the PSU, which recorded no graph history, minimum or
  maximum while the app ran. Its value is computed when it is read and was never set, as
  in upstream. Now each sweep records it. Found on 1 January at `22e37ca3`.
- [x] Source-fixed a break that the refill from the log put before the restored readings of
  a sensor whose last saved point was over a minute old, though the app ran until the
  checkpoint and after it. On 1 January the 16 sensors of the second NVMe drive had it. See
  the [forced interruption](feature-graph-lanes.md#saved-layouts-and-retained-history-2027-01-01).
  Two limits stay. Restored readings more than a minute apart stand apart, also when the
  log interval is that long. And a device that was away and came back between the
  checkpoint and the first log row after it gets no break.
- [x] Source-fixed a checkpoint that could be newer than the saved history. An autosave
  during a hardware reset, as after standby, saved no history but still moved the
  checkpoint. A device saves its history when it closes. But for one that was not closed
  yet, the next start would have missed the log rows since the save before. Found in
  review, not seen on a machine.
- [x] Source-fixed two sources of garbage that grew with the history of a day. A plot
  copied its whole point list for nearly every new point, because the list never had room
  to spare: 4,000 copies for 4,500 points in the test, now one. A save of the settings
  filled a buffer that doubled until the file fitted, and took five times the file size.
  Now it takes about twice. After two hours of `22e37ca3`, point lists and byte buffers
  were 134 of the 217 MB that waited for a collection.
- [ ] The process takes 350 to 750 MB for about 110 MB of objects in use, and fixing the
  two sources above did not change that. It is no leak: on `5c396738` the garbage
  collector held nearly all of the rest, most of it as holes between large objects and as
  emptied regions. Each save replaces the encoded history of every sensor, up to 128 KB of
  text each, and the collector usually leaves such holes open. The .NET setting
  [`System.GC.ConserveMemory`](https://learn.microsoft.com/dotnet/core/runtime-config/garbage-collector#conserve-memory)
  makes it do so, at the price of more collections and possibly longer pauses. It is
  not tried. With a full day of history the figures will be larger than these.
- [x] Promote the verified scrollbar follow-up only with explicit deployment
  approval. It shipped in the verified 2026-07-18 SND-HOST build.
- [x] Extend keyed DOM reuse and focus preservation to the Standard view
  (`renderPinnedCards`, `renderPFD`, `renderPanels`). The "stable regions reuse
  keyed DOM nodes" acceptance now covers Studio, Workspace, and Standard.
- [ ] Repeat the real monitor hit-target, drag, and UI Automation smoke on
  SND-HOST; deployment validation covered runtime and HTTP health, not manual UI.
- [x] Preserve the forced first dashboard snapshot when a persisted-paused page
  starts hidden, so first visibility does not stay blank until Resume.
- [x] Source-fixed preservation of the last bounded on-disk sensor histories
  across autosave until clean hardware close refreshes `/values`; explicit
  clear/disable and window narrowing update the retained checkpoint.
- [x] Make `Computer.Open()` transactional: on any group-construction or
  add-event failure, close every partial group/global owner, leave `Hardware`
  empty, preserve the original exception, and permit a clean retry.
- [x] Publish stable snapshots from dynamic Storage/NVIDIA groups and capture one
  snapshot per Computer traversal/report/removal. Concurrent hotplug, driver
  restart, and close must not skip, double-close, or index a changing list.
- [x] Reference-count process-global Mutex, OpCode, and NVIDIA ML leases across
  multiple `Computer` instances, and make close/reset cleanup continue after
  consumer or device cleanup failures.
- [x] Select rollback-to-confirmed-state for failed hardware-option
  reconciliation. Automatic retry/reset is rejected because it can repeatedly
  probe a failing driver without a fresh operator action.
- [x] Make runtime hardware-option enables transactional and restore failed
  enables' checkbox/settings without recursively queuing another operation;
  show one concise UI-thread error and preserve newer queued intent. See the
  [enable follow-up](#runtime-hardware-option-enable-follow-up-2026-10-19).
- [ ] Define and implement failed disable recovery before extending that policy
  to every mutation. Removal can already have closed devices when it reports
  failure; reattaching those instances is invalid. Decide between reconstructing
  prior groups and committing a disabled state with a cleanup error, then verify
  consistent checkbox, persisted flag, backing flag, and group membership.
- [x] Give process-global NVIDIA ML state an explicit multi-`Computer` lease
  contract, including phase-aware release while enumeration is blocked and
  bounded monitor-error recovery.
- [ ] Decide whether failed `Computer.Reset()` must reconstruct the last known
  group set. The current failure path closes every partial replacement and
  leaves no mixed generation, but already-closed prior groups cannot be restored.
- [x] Live-verified the session-end protocol on 2026-12-22 with `3ea49eb1`. At the
  restart from the Start menu at 09:17:16, the app saved its settings twice within
  the same second, for the checkpoint and the final save, and closed its web server
  0.5 s after the User32 1074 event. Winsrv 10001 named other programs only. The
  drive's change journal gives the times of earlier saves:
  `fsutil usn readjournal <drive>: csv`, elevated. Task result `0x80070004` stays
  expected.
- [x] On 2027-01-01 the owner chose CSV recovery for missing graph samples.
  Look in the last 8 MiB of up to three recent log files for complete local rows
  after the checkpoint. Match exact identifiers, reject ambiguous clock times
  and keep at most 1,600 entries per sensor. The first upgrade uses the settings
  modification time when a dedicated checkpoint is absent. A restart can still
  lose unsaved settings or samples without corresponding log rows.
  Windows may end
  an application without notice when a program
  [forces the restart](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-exitwindowsex#remarks).
  Two restarts through WMI on 2026-12-22, at 07:19:48 and 09:07:43, ended the app
  after about six seconds without a save. That lost settings changes and graph
  history since the last autosave, 148 and 284 s. The CSV log lost nothing. Which
  messages the app got is unknown, so a save on `WM_QUERYENDSESSION` might not help.
  A restart through `shutdown.exe` at 12:07:03 lost nothing: the app saved twice and
  closed its web server within a second. PowerShell's `Restart-Computer`
  [restarts through WMI](https://learn.microsoft.com/powershell/module/microsoft.powershell.management/restart-computer#notes).
  Who did so on 22 December is unknown.
  The installer ends the app without a save as well, with `Stop-Process`. It could ask
  the app to close first and end it only if that fails.

  | Option | A forced restart can still lose | Cost |
  |---|---|---|
  | Original five-minute autosave | Up to 5 minutes of settings changes and graph history | None |
  | Restart with `shutdown.exe /r /t 0` or the Start menu, not through WMI. **Recommended** | Nothing, as far as seen | No code. The caller must be found and changed. A delay above 0 [implies `/f`](https://learn.microsoft.com/windows-server/administration/windows-commands/shutdown#parameters), so keep `/t 0`. It does not help when the computer crashes. |
  | Save every minute | Up to 1 minute of both | One constant. 0.9 GB written a day instead of 0.2 GB, and 8 ms of the UI thread for each save |
  | Save changed settings within seconds, the graphs every 5 minutes | Seconds of settings changes, up to 5 minutes of graph history | The graphs are 85% of the file and need a file of their own, with a migration |
  | Fill the gap in the graphs from the CSV log at the start (selected) | Up to 5 minutes of settings changes, and graphs of sensors without a column | Read bounded log tails during hardware discovery. |

  Measured on 22 December: a settings file of 0.62 to 0.67 MB, and 7.7 ms (median)
  for a save of a copy with a debug build.
- [x] Keep unclaimed `<sensor>/values` history in every save until hardware
  discovery has finished a successful `Computer.Open`, not only in the
  session-end checkpoint. Autosave, Exit, FormClosing, and the session-end
  checkpoint also copy live sensor samples into that history before writing, so
  a restart resumes the graph instead of opening an empty session. A hard kill
  still loses samples newer than the last autosave (five minutes).
- [ ] Optional confidence gate: run a 60-minute current-commit live soak.

## Verification plan

Use red-capable regression tests at the owning seam before or with each fix:

- weak-reference/event-count reset tests for storage groups and static UI events;
- deterministic 24-hour history, bounded decompression, save-ordering, metrics,
  plot-delta, shutdown-coordinator, HTTP-concurrency, reset-method/origin, and
  Prometheus label-escaping tests;
- Win32 GDI-count loops for gadget resize/theme/font where practical;
- focused WinForms checks for scrollbar contrast, native bounds/accessibility,
  effective range endpoints, minimum thumb geometry, and shown-window UI
  Automation hit-testing for both orientations;
- deterministic hardware-operation coordinator tests that block one option,
  enqueue distinct and same-key updates, coalesce reset/resume intent, and
  cancel/drain pending work during shutdown;
- injected `Computer.Open()` owner/group/event failures with cleanup failures
  and retry, reentrant open/reset, shared global-owner leases, cleanup after
  throwing removal handlers, bounded configuration-version rebuild/churn,
  immutable Storage/NVIDIA snapshot generations,
  Storage initialization/subscription/callback failures, two NVIDIA ML lease
  holders, monitor-cycle recovery, acquired-lease NVIDIA refresh blocked while
  close detaches ownership, and lease release before blocking removal/device
  cleanup;
- Node tests with a throwing storage stub, delayed fetches, visibility/pause
  transitions, departed sensors, and cached Studio rerenders;
- manual current-HEAD smoke for graph, gadget, tray, Studio/Standard, pause,
  dark/light, narrow viewport, and web-server restart.

Required final commands:

```powershell
node --check dashboard\web\console.js
node --check dashboard\web\workspace.js
node dashboard\tests\selftest.node.js
node --test dashboard\tests\console.tests.js dashboard\tests\workspace.tests.js
dotnet test LibreHardwareMonitor.Tests\LibreHardwareMonitor.Tests.slnf -p:Platform=x64
dotnet build LibreHardwareMonitor.Windows.Forms\LibreHardwareMonitor.Windows.Forms.csproj -c Release -f net10.0-windows -p:Platform=x64
dotnet build LibreHardwareMonitor.Windows.Forms\LibreHardwareMonitor.Windows.Forms.csproj -c Release -f net472 -p:Platform=x64
git diff --check
```

Build Release outputs in a staging directory while the currently deployed
binary is running. After automated verification, run a bounded current-HEAD
memory/GDI/reset-resume/poll smoke; do not replace the deployed runtime without
separate maintainer approval.

## Verification log

- 2026-12-22 session end, live: three real restarts, read afterwards from the change
  journal, the event log and the CSV log. One saved, and two through WMI ended the
  app without a save; see the [follow-ups](#open-follow-ups). Evidence:
  `E:\Monitoring\LibreHW\handoff-2026-12-22\evidence-session-end\summary.md`.
- 2026-10-27 master promotion, live: master `aa95772b` (the session-end
  protocol fix on top of fleet phase 1) was promoted on SND-DESK with
  `9e68b348` in the rollback slot. Live verification, a 45-sample PSU watch,
  and a 10.5-minute soak passed: 613 sensors (50 `/nic/` IDs added by a fresh
  adapter enumeration, none removed), 17/17 PSU readings in all 688 CSV rows
  with no partial or empty rows and a 1.6-second maximum gap, package power
  changing on both GPUs, no crash event, and HWiNFO, iCUE, and Corsair.Service
  untouched. The shutdown-save behavior is not yet observed. Evidence:
  `D:\DevHome\tmp\librehw-master-promotion-20261027`; record in the
  [local release spec](feature-local-release-system.md#master-promotion--2026-10-27).
- 2026-10-26 session-end protocol, source-only: event logs from 10-19 to 10-24
  showed that the `MainForm_FormClosing` veto only occurred after the window had
  been shown and caused no measurable delay. Task result `0x80070004` is shared
  by every logon-task application at session end. The real defect was that the
  settings file was never written at any of the five checkable shutdowns. The
  fix was reviewed by a three-lens panel with per-finding verifiers and an
  independent critic. A Restart Manager probe found that `WM_CLOSE` arrives
  about 1 ms after `WM_ENDSESSION` returns. The critic reproduced history loss
  from a checkpoint saved during discovery, and both findings were fixed with
  regression tests. Six coordinator and persistence mutations each failed at
  least one test. `eng\ci\Invoke-LhmGates.ps1 -All` passed 10 gates (`ci-gates`
  is self-skipped): Application 266 passed with one opt-in skip, Library 193,
  Contracts 115, and both x64 Release targets built clean. Not yet promoted or
  observed at a real shutdown; see the open follow-up.
- 2026-10-23 master promotion, live: master `9e68b348` (67 commits past
  `957923fc`, including the device-polling isolation, history-preservation,
  and runtime-enables fixes and the 2026-10-19 upstream integration) was
  promoted on SND-DESK with `957923fc` in the rollback slot. Live verification,
  a 45-sample stability watch, and a 10.6-minute soak passed: 613 sensors (41
  added, none removed), 17/17 PSU readings in all 723 CSV rows with no partial
  or empty rows, all nine NVIDIA power sensors changing on both GPUs, no crash
  event, and HWiNFO, iCUE, and Corsair.Service untouched. Evidence:
  `D:\DevHome\tmp\librehw-master-promotion-20261023`; record in the
  [local release spec](feature-local-release-system.md#master-promotion--2026-10-23).
- 2026-10-08 Corsair failure handling, live: candidate `957923fc` was promoted
  on SND-DESK after an adversarial pre-promotion review found no defect in the
  diff. Live verification and a 45-sample stability watch passed with 17/17
  readings and HWiNFO, iCUE, and Corsair.Service running. Over the first 10.5
  minutes the CSV recorded 606 rows: 603 with complete PSU values and three
  whole-row empty gaps that recovered on the next tick, with no partial rows;
  the installed `07d2d25e` baseline showed none because it logged stale values.
  Evidence: `D:\DevHome\tmp\librehw-corsair-promotion-20261008`.
- 2026-10-07 Corsair failure handling, source-only: the expanded suite first
  failed 20 library cases and one export case against the prior implementation.
  These covered stale readings, partial exceptions, nullable power totals,
  missing mutex access, identifier slots and saved labels. After the fixes,
  the full Release suite passed Library 131/131, Contracts 110/110, and
  Application 212 with one established opt-in skip (453 passed, one skipped).
  The 38 Corsair library cases and one Contracts export case are included.
  The export regression uses the same real Corsair sensors through
  `HttpServer.WriteDataJson` and `Logger.Log`: populated values, then null JSON
  and empty CSV cells, then recovered values in the same identifiers/columns.
  Both WinForms x64 Release targets built with zero warnings/errors; web syntax,
  self-test 339/339 and focused Node tests 18/18 passed. The `data.json` golden
  retained SHA-256 `BEBDE807A7F0037827E16CFBC1F41707701F2BEE7232385C3D2EAEBD2261D2F3`.
  Evidence: `D:\DevHome\tmp\librehw-corsair-failure-fix-20261007`
  (`red.log`, `full-tests.log`, `build-net10.log`, `build-net472.log`,
  `web-tests.log`). Fake HID fixtures and isolated local Corsair mutexes exercise
  failures without probing the physical PSU. No candidate or deployment was
  created; installed `07d2d25e` remained the separate live implementation
  until the 2026-10-08 promotion.
- 2026-10-07 HX1500i shared-access repair: transport traces captured interleaved
  command replies and wrong-rail readings. Holding the standard
  `Global\CorsairLinkReadWriteGuardMutex` restored all supported commands in
  20 probe cycles. Eight isolated concurrency tests failed before the driver
  acquired this lock; all 22 Corsair cases passed afterward. A C# probe using
  the real `Computer.Open()` path then completed three discoveries and 30 polls,
  each with 17/17 values and correct 12V/5V/3.3V rails; HWiNFO, iCUE, and the
  Corsair service retained their process IDs. Evidence:
  `D:\DevHome\tmp\librehw-psu-discovery-20261007` (`transport-comparison.log`,
  `transport-corsair-mutex.log`, `mutex-isolated-red.log`, `mutex-green.log`,
  `coexist-source.log`). Tests use a unique local mutex to avoid touching other
  monitors; production uses the standard global name. Release gates passed
  Library 115, Application 212 (one existing skip), and Contracts 109; both x64
  targets built without warnings/errors. Installed `07d2d25e` passed strict
  PSU, 45-sample stability, native hardware-report, CSV, hash/rollback, and
  launcher checks. `installed-psu-stability.json` and
  `installed-mutex-hardware-report.txt` retain the live results.
- 2026-10-07 HX1500i protocol follow-up: a direct C# probe captured replies one
  command behind, including an INIT reply to the vendor request. Five new
  regression cases failed before bounded identity reads and payload-length
  validation. All 14 focused cases then passed; the real PSU was discovered in
  three consecutive probe attempts, with temperature readings in the first. Optional-command
  behavior remains single-read. Evidence under the same directory:
  `psu-group-probe.log`, `protocol-red.log`, `protocol-green.log`, and
  `psu-probe-fixed.log`.
- 2026-10-07 SND-DESK Corsair discovery regression: the installed monitor served
  an empty hardware tree after an HX1500i vendor-reply mismatch. A scripted HID
  stream reproduced the exact `Can't read vendor string` exception; six
  isolation/recovery cases failed before the fix. All eight focused cases then
  passed, including the real `Computer.Open()` path and unexpected-error
  propagation. The Library suite passed 101/101. Evidence:
  `D:\DevHome\tmp\librehw-psu-discovery-20261007` (`baseline.json`, `red.log`,
  `green.log`, `library.log`). Candidate and live verification are recorded in
  [the local release contract](feature-local-release-system.md).
- 2026-08-02 Plan-011 source-only settings extraction: AP source/integration
  `e58e38d` (stable patch-id `4fd7e493`, blobs `ccccdbd3`/`bb1f0e8b`)
  added the internal settings persistence coordinator and exactly seven facts;
  AQ source/integration `8f68c09` (stable patch-id `32b27bfa`, MainForm blob
  `13d2a728`) wired only `MainForm`. Coordinator passed 7/7; settings passed
  65 with the one established opt-in skip/66; lifecycle families passed 27/27;
  Application was exactly 167 discovered/166 passed/one established skip;
  Contracts passed 73/73; and the deterministic aggregate was exactly
  308/307/1. Both WinForms x64 Release targets built 0W/0E, Avalonia remained
  75/75 with only established AVLN3001, web remained 315/315 plus 18/18, and
  the final non-deploying sweep passed all eight included gates. The data.json
  golden retained blob `05113704a` and SHA-256
  `BEBDE807A7F0037827E16CFBC1F41707701F2BEE7232385C3D2EAEBD2261D2F3`.
  Read-only SND-HOST closure proof retained the separate live PID 11980, exact
  task/listener and three HTTP 200s while the CSV grew 12,885 bytes in six
  seconds. This campaign created no candidate and made no deployment or live
  change; ledger state is `implemented`, not person-accepted.
- 2026-08-01 Plan-010 source-only lifecycle extraction: AM initial source
  `6871323` plus race fix `7fc7f77` and AN source/integration `479c89b` added the
  internal lifecycle coordinator and rewired `MainForm`. The new facts passed
  8/8; all coordinator families passed 27/27; lifetime passed 18/18; Application
  was exactly 160 discovered/159 passed/one established live-config skip;
  Contracts passed 73/73; and the deterministic aggregate was exactly
  301/300/1. Both WinForms x64 Release targets built with 0 warnings/errors,
  Avalonia remained 75/75 with only established AVLN3001, web remained 315/315
  plus 18/18, and all eight included non-deploying gates passed after the
  criterion ledger was added. The data.json golden retained blob `05113704a`
  and SHA-256 `BEBDE807A7F0037827E16CFBC1F41707701F2BEE7232385C3D2EAEBD2261D2F3`.
  The PawnIO timing deviation above was independently reviewed as behaviorally
  compatible and safer, not silently treated as literal wiring-spec timing.
  This campaign created no candidate and made no deployment or live change.
- 2026-07-30 SND-HOST upstream integration: dashboard self-test 315/315 and
  focused Node tests 18/18 passed; the .NET suite passed 258 with one
  intentional skip; both x64 Release targets built with zero warnings/errors.
  Runtime-path and PawnIO lease regressions passed 31/31 under the current
  non-elevated SND-HOST identity, including fail-closed descriptor probes, exact
  protected ACL rules, fully qualified trusted-root enforcement, and an actual
  Windows image launch while the read-only identity lock remained held. This
  was source verification only: the live product remains
  `0.9.6+d693da7.2026-07-25`, and no process, task, configuration, or logs were
  replaced.
- 2026-07-25 SND-HOST clean deployment: candidate
  `0.9.6-20260725-165558646-d693da7` was created from clean commit
  `d693da7b1cd23159732123ba1a672ed8d9cf244b` under
  `E:\SQ_HQ\Monitoring\LibreHardwareMonitor-Releases`. Both PowerShell engines
  independently accepted it as current-source and promotable. The manifest
  SHA-256 is
  `B65E7A7C4E3A38E6AFA57683323B239B72325FECCADE1A68A73670EC0E984CC5`;
  the deployed 35-file framework-dependent net10/win-x64 ZIP SHA-256 is
  `e6408c4023bc578f5aea97e19dad5693442aad70baac8f88ce0327ea389d990e`.
  The app exited normally through its hidden WinForms window; no force stop was
  needed. A clean directory swap preserved only configuration, backup
  configuration, and the active CSV alongside the manifest-declared payload.
  Product version `0.9.6+d693da7.2026-07-25` then ran as the sole exact-path
  process through `\LibreHardwareMonitor`, whose result was `0x41301`. `/`,
  `/data.json`, and `/metrics` returned 200, the retired route returned 404,
  all 443 baseline sensors stabilized with identical group counts, and the CSV
  resumed growth. The complete old runtime and task XML are recoverable at
  `E:\SQ_HQ\Monitoring\LibreHardwareMonitor-Rollback\20260725-175907-pre-0.9.6-20260725-165558646-d693da7`.
  Historical `LibreHW-No-UAC` and `C:\ProgramData` entries below describe older
  deployments, not the current runtime owner/path.
- 2026-07-25 SND-HOST source fix: a red shown-window regression captured the
  managed `ArgumentNullException` escaping vertical scrollbar `WM_DESTROY`
  after UI Automation queried both indicators. It passed after both indicators
  stopped calling the managed null-provider overload and always continued into
  base teardown. Five coordinator regressions passed for queued distinct
  options, ordered same-key coalescing, reset coalescing, initialization
  barrier retention, and shutdown cancellation. A follow-on lifecycle pass
  verified transactional-Open failure/retry and reentrancy, shared global-owner
  leases, best-effort close/reset cleanup, single-generation Computer
  traversal/reporting, stable Storage/NVIDIA snapshots, bounded Storage
  initialization replay and unsubscribe retry, shared NVIDIA ML leases,
  monitor-cycle recovery, and an acquired-lease NVIDIA refresh blocked while
  close detaches ownership. Final clearance added immediate NVIDIA ML lease
  release before potentially blocking removal/device cleanup and
  configuration-version reconciliation that rebuilds open/reset generations
  from late option changes with a four-attempt churn bound. The final
  affected-surface gate passed 45/45. The full .NET suite passed (182 passed,
  one opt-in skip), including the unchanged `data.json` golden contract;
  JavaScript syntax, the 306/306 dashboard self-test, and all 18 focused
  console/workspace tests passed; both x64 Release targets built with zero
  warnings/errors. This was source verification only: no installed runtime,
  task, or live configuration was replaced.
- 2026-07-25 SND-DESK source-only dashboard review hardening:
  `ResetMinMax` and `/ResetAllMinMax`
  are POST-only, GET cannot mutate min/max telemetry, and cross-origin browser
  POSTs are rejected before reset; header-less automation may POST the same
  query. Prometheus label values escape `\`, `"`, and newline;
  workspace table min/max and panel-head Load guards use explicit null/empty
  checks; Standard-view `renderPinnedCards`, `renderPFD`, and `renderPanels`
  converted from full `innerHTML=''` rebuilds to `syncKeyedRegion` keyed reuse
  with exhaustive range, control, and bounded-animation signatures; keyboard
  focus is captured/restored across cards, rows, detail overlays, and panel
  controls during polls. `System.Text.Json` bumped 10.0.8 -> 10.0.10 to match
  sibling `System.*` packages. Node selftest 315/315, Node suites 18/18, and the
  .NET suite passed 163 with 1 skipped; both x64 Release targets built cleanly.
  This record did not replace the SND-HOST runtime.
- 2026-07-18 SND-DESK persisted-paused hidden-start follow-up: an exact Node
  regression first observed zero requests and zero paints after first visibility.
  A second red regression showed that hide-before-settlement could consume the
  intent with one request and no paint; a third reproduced the same loss during
  poll-rate reconfiguration. All passed after the poll controller retained the
  forced-snapshot intent until successful data handling and queued a forced
  single-flight follow-up after either cancellation. Pause remained active and
  no recurring timer was scheduled. JavaScript syntax, 18 focused
  polling/workspace tests, the 285/285 dashboard self-test, and the .NET suite
  (150 passed, one opt-in skip) passed. Both x64 Release targets built in isolated
  output folders with zero warnings/errors because the running local process held
  the standard `net10.0-windows` output; it was not stopped or replaced.
- 2026-07-18 SND-DESK -> SND-HOST deployment: the scrollbar follow-up shipped
  in product version `0.9.6+ebedd8b-dirty.2026-07-18`. Identity, process/task,
  HTTP, live telemetry, logging, and controller-to-host access checks passed.
  The manual scrollbar hit-target/drag/UI Automation smoke was not repeated on
  the target and remains explicitly open above.
- 2026-07-15 scrollbar accessibility follow-up: five focused WinForms checks
  and the full suite passed (129 passed, one existing opt-in skip); both x64
  Release targets built in isolated output folders with zero warnings/errors.
  A shown-window UI Automation hit-test found both painted orientations as
  `ScrollBar`/`RangeValue`, propagated `SetValue` to the native controls, and
  passed 10 consecutive stress iterations. A non-elevated real-control preview
  confirmed the 17 px native gutter, 11 px resting thumb, brighter/wider hover
  state, true bottom drag endpoint, readable value column, unchanged graph
  split, and no incidental horizontal scrollbar. The deployed
  `LibreHW-No-UAC` task/process was not modified or restarted.
- Implementation `5b9c6f9` deployed as `0.9.6+5b9c6f9.2026-07-14` through
  `\SevGrp\AdminTask\LibreHW-No-UAC`; 71 candidate files matched. Rollback:
  `C:\ProgramData\LibreHardwareMonitor\backups\20260714-042926-pre-5b9c6f9`.
- The task action was repaired from invalid command `:` to the deployed
  executable; its long-running settings now have no time limit or battery stop.
  It then passed a graceful close/start with one process, result `0x41301`, and
  healthy local routes.
  Broken-definition backup:
  `C:\ProgramData\LibreHardwareMonitor\backups\20260714-052253-task-fix`.
- Node passed 267/267 plus 3/3; .NET passed 124 with one opt-in skip; the golden
  `data.json` stayed unchanged; both x64 Release targets built cleanly.
- Browser, three staged resume cycles, 180 polls, 32 concurrent requests,
  shutdown, and deployed reset/restart smokes passed with bounded memory,
  GDI/USER, handles, and a clean browser console.
- Live `/`, `/data.json`, and `/metrics` returned 200; retired
  `/dash/cardtruth[/]` returned 404.
- A clean close persisted 475 valid bounded histories in 2,889,088 bytes; later
  autosaves compacted primary and backup to 22,643 bytes. The remaining history
  continuity edge is tracked above.
- Final fixed-point review found no high/medium residual. Detailed audit and
  measurement history remains in Git at `60b9e23`.

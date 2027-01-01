# Official upstream integration - 2026-10-19

**Status:** source verified; promoted to SND-DESK on 2026-10-23 within master
`9e68b348` and live-verified (see the
[local release record](feature-local-release-system.md#master-promotion--2026-10-23));
attended hardware checks remain separate. Follow-on syncs to official
`3f118427` (2026-10-27), `ca275536` (2026-12-21), `d9070296` (2026-12-28) and
`422a1503` (2027-01-01) are recorded in the last four sections. SND-DESK runs
the last one since 2027-01-01.

**Baseline:** local `5ff9d2d29f7373343273943d5954ad4971131a42`; official
`LibreHardwareMonitor/LibreHardwareMonitor` master
`e68a7ef7326fa875210e89e1402d93a45ffe4d3e`, with shared baseline `d6cb260`.

## Scope and compatibility

Merge the 50 official commits since the shared baseline, including hardware
support, NVIDIA handle refresh, storage discovery/dependency updates, and native
UI crash fixes. Preserve the fork's hardware lifetime coordination, shared
NVIDIA ML leases, Corsair failure handling, bounded HTTP dispatch, graph lanes,
hotspot rate sensor, and central package management.

The official byte-unit migration (`677a3a56`) is deferred: `Data` and `SmallData`
retain existing units, enum values, sensor identifiers, history, native display,
CSV, `data.json`, and Prometheus behavior. Adopting bytes needs a separate
versioned compatibility and migration specification. Preserve Flow in litres
per hour when accepting the corrected Intel 700 water-flow register address.

New motherboard enum members append after existing members. New AMD PM-table
entries use indices `1000 + table offset`, per-core temperatures use
`2000 + core ID`, and aggregate Core VIDs uses voltage index `2000`. These
separate indices leave existing sequential CPU sensor IDs and saved selections
unchanged; existing PM-table versions keep their original allocation.
Missing or invalid per-core PM-table readings clear the new cached voltage and
temperature; a valid current MSR voltage remains the fallback.
NCT6701D temperatures are rebuilt each poll so invalid or remapped register
sources cannot retain previous readings.

The new USB-storage exclusion option defaults to false and retains upstream's
setting name under `Hardware > Storage Options`. It requests an asynchronous rescan;
an already-running scan may finish with the prior selection. DiskInfoToolkit's
new namespaces use the fork's existing storage lifetime seams. Host counters
retain the old whole GiB or GB values according to the dependency's device
profile, including integer truncation. Values exceeding the new dependency's
UInt64-byte range remain unavailable; the compatibility adapter does not undo
its overflow guard. Review the profile rules on future dependency updates.
Accept explicit loopback selection without
weakening invalid-host rejection or asynchronous interface discovery.

NVIDIA polling must reacquire NVML handles under its existing global lock.
Retain group-owned lease release and publish the hotspot rate from the final
fresh hotspot sample, including unavailable readings when no source succeeds.
New PawnIO resources remain under the existing extraction and device-lifetime
contracts. AssemblyVersion remains `0.9.6`.

## Non-goals

- No runtime deployment, restart, hardware fault injection, task/service change,
  remote-host mutation, or push.
- No completion of the separate PawnIO OS-gating patch or unrelated open-work
  backlog in this integration.
- No claim of validation on physical hardware absent an attended check.

## Acceptance and verification

- Official `e68a7ef7` and the original local baseline are ancestors of the merged
  local master; no upstream-only commits remain at the captured reference.
- The original working-tree deletions, modified documentation and untracked
  audits remain intact; integration builds use a complete isolated worktree.
- All merge conflicts are reviewed; no conflict markers or inline NuGet package
  versions remain. Package changes are pinned in `Directory.Packages.props`.
- Existing contract/golden, lifecycle, Corsair and web tests pass. Targeted
  regressions cover adaptations where existing tests do not protect behavior.
- Both x64 Release application frameworks (`net472`, `net10.0-windows`) build.
- Record current unresolved work and exact verification results in the linked
  integration review before landing. Live hardware acceptance remains separate.

## Verification record

- Full Release .NET suite: **505 passed, one intentional opt-in skip**
  (Library 170, Application 222 plus one skip, Contracts 113).
- x64 Release application builds: `net10.0-windows` and `net472`, both zero
  warnings and errors. Library builds/pack also pass for `net472`,
  `netstandard2.0`, `net8.0`, `net9.0`, and `net10.0`.
- Web self-test **339/339**; focused Node suites **18/18**; log-management fixture
  passes; release-system fixture **191 assertions** passes.
- New fake-register/sensor regressions cover invalid NCT6701D mappings, AMD
  missing/invalid PM tables and recovery, NVIDIA identity refresh and fresh
  hotspot selection, storage units, all 337 existing motherboard enum values,
  external data units, collapsed plots, gadget bounds, and explicit loopback.
- Independent integration review accepted the final source adaptations after
  the AMD and NCT6701D stale-reading corrections. Physical hardware, real Linux,
  and native-driver failure injection were not exercised. Live promotion
  followed on 2026-10-23 within master `9e68b348`: the SND-DESK runtime now
  exposes 613 sensors (41 added, none removed: NVIDIA per-channel hot-spot and
  memory temperatures on both GPUs plus an embedded-controller node), all nine
  NVIDIA power sensors read on both GPUs, and no crash event was logged.

See the [integration and open-work review](../reviews/review-2026-10-19-upstream-and-open-work.md)
for scope, recovery evidence, remaining work and verification commands.

## Follow-on sync - 2026-10-27 (source-only)

Official `e68a7ef7..3f118427` (six commits: `617ab24e`, `a8381734`, `f0ceab1f`,
`feb0e0ee`, `e4313b25`, `3f118427`) merged into master on 2026-10-27. The
runtime was not changed by that source integration. Later promotion evidence
is recorded in the local release and pane-control specs; query the deployment
manifest for current installed identity.

- Dependency bumps are pinned in `Directory.Packages.props`: DiskInfoToolkit
  2.2.1 to 2.2.2 (dependency updates only; the 2.2.1 USB exclusion, overlapped
  I/O, and NVMe percentage-used fixes were already integrated, so the host
  counter profile rules recorded above are unchanged), RAMSPDToolkit-NDD 1.6.2
  to 1.6.4 (1.6.3 improves DDR5 hub detection; 1.6.4 is dependencies only),
  Microsoft.Windows.CsWin32 0.3.363 to 0.3.367, and System.IO.Ports,
  System.Management, System.Resources.Extensions, System.Text.Json, and
  System.Threading.AccessControl 10.0.13 to 10.0.14. The three `.csproj`
  conflicts kept the fork's versionless `PackageReference` items.
- ASUS ROG MAXIMUS XI HERO / HERO (WI-FI) support (`e4313b25`): identification,
  the Intel 300 embedded-controller table, and the NCT6798D voltage/fan layout
  are taken as upstream. Upstream inserted `Model.ROG_MAXIMUS_XI_HERO` after
  `ROG_MAXIMUS_XI_FORMULA`; the fork appends it after `EX58_UD5` so the 337
  baseline enum values and the members appended on 2026-10-19 keep their
  numbers (`MotherboardModelCompatibilityTests`). Its `FanWaterFlow` source
  keeps the fork's litres-per-hour flow unit.
- Verification (worktree `wt/upstream-sync-20261027`, 2026-10-27):
  `eng\ci\Invoke-LhmGates.ps1 -All` under Windows PowerShell 5.1 passed all
  ten runnable gates in 2.4 minutes (`ci-gates` is self-skipped): Library
  193/193, Application 266 with the one opt-in skip, Contracts 115/115 with
  the golden `data.json` unchanged, the web self-test and 72 Node tests,
  PawnIO portable, log-management, live-verification, campaign-control,
  release-candidate, and the 191-assertion local release fixture. Both x64
  Release Windows Forms targets built with zero warnings or errors; the one
  warning in the run is the pre-existing Avalonia spike AVLN3001.
  `MotherboardModelCompatibilityTests` passes with the appended member. The
  range is not promoted, and the new board has no hardware check here.

The per-file state of the fork against official `3f118427` is kept in the
[upstream divergence ledger](../architecture/upstream-divergence.md).

## Follow-on sync - 2026-12-21

Official `3f118427..ca275536` (32 commits) merged. The largest change is
`e96bbe31` (#2666): a driver abstraction with a second kernel driver, HAWK, and
new storage and memory packages that are used with either driver.

### Decisions

- **PawnIO stays the default driver.** HAWK is offered under
  `Hardware > Hardware Driver`, marked experimental, and asks first. A missing or
  unreadable `hardwareDriver` setting means PawnIO. Upstream defaults to HAWK.
  Reason: HAWK 1.0.0 dates from 2026-12-04, and upstream issue 2702 reports
  missing CPU readings on a Ryzen 9 9950X and a PC that restarted while
  switching. The driver itself is signed by Microsoft and its device admits only
  administrators and the system.
- **A switch cannot overlap other hardware work.** It runs through
  `ApplicationLifecycleCoordinator.RunExclusiveAsync`: the running poll finishes
  first, polls are skipped, queued option and reset work waits, and a stop waits
  for the switch. The web server answers sensor requests with 503 meanwhile. If
  the new driver cannot be opened, the previous driver and session return. If
  neither opens, logging stops writing blank rows and choosing a driver again
  opens a session. `HardwareDriverSwitch` runs one choice at a time from the
  click on, so a second click cannot start another installer or resume web
  requests during the first switch.
- **A failed PawnIO installation does not stop the rest.** The error is shown and
  the hardware opens without the sensors that need the driver.
- **A new log session waits for slow sensors.** The four-poll start delay applies
  after a driver switch too, so the header includes the GPU hot spot rate.
- **DDR5 power chip telemetry is off.** `BlackSharp.Hardware.Memory` enables it
  by default. It writes a measurement selector on every refresh to any device
  that answers at SMBus address `0x40`, `0x48` or `0x60` plus the slot number.
  On SND-DESK (Kingston KF560C36-32) the device at `0x61` returned `0x5A` for
  every register, vendor bytes included, so it is not a power chip.
- **Sensor identifiers stay stable.** The new desktop Granite Ridge PM table
  `0x00620205` follows the 1000-plus-offset rule; sequential allocation would
  have renumbered every per-core sensor of a Ryzen 9 9950X3D. DDR5 timing
  sensors 27 to 33 keep their meaning, and memory modules keep manufacturer and
  slot in their names. A module's slot number stays the one on its own SMBus
  controller; the package adds eight for every controller before it, which would
  rename the modules of a board whose first controller has none.
- **Memory discovery still retries.** The package looks for modules only when
  asked, and leaves out a module that does not answer. A busy SMBus at startup
  would otherwise hide modules until a restart. The group asks again up to six
  times in two and a half minutes, until it has every module that SMBIOS reports.
  Before 2026-12-22 one module was enough to end the search. After the restart
  at 07:23 that day, iCUE and HWiNFO read the bus at the same moment, and module
  1 of 2 stayed away with its 21 sensors. A module that was found stays listed
  when a later scan misses it.
- **Package pins run ahead of upstream where its pins have known defects.**
  `BlackSharp.Hardware.*` is 1.0.4, because 1.0.0 can make files on USB hard
  disks unreadable (upstream issue 2678). `System.*` is 11.0.1, because
  `System.Text.Json` 11.0.0 is affected by CVE-2026-128145 and CVE-2026-136570.
- **`net11.0` is not targeted** while `global.json` pins the .NET 10 SDK.
  `net8.0` and `net9.0` are dropped with upstream.
- **Upstream's Avalonia application is kept unchanged** and is not part of any
  gate, candidate or release. `LibreHardwareMonitor.Avalonia/Directory.Packages.props`
  opts it out of central package management.
- The byte-unit decision above still applies. Throughput text now comes from one
  shared formatter that keeps KB/s and MB/s.

### Security fix

Upstream `4c64fb50` (GHSA-9r76-vvq4-53hc) showed a gap in the fork's own guard:
a DNS rebinding page runs under the server's own origin, so it passed the
same-origin check and could change fan controls. The fork now also refuses
changes from a browser page unless the request names this computer. See the
[HTTP server contract](feature-http-server-safety.md#changes-from-browser-pages).

### Also taken from upstream

Collapsed tree nodes stay collapsed after hardware changes, a splitter clamp for
small windows, `Revert to Default Name` for renamed sensors and hardware, tray
tooltips for throughput, frequency and time spans, SMU sensors for the
Ryzen 9 9950X3D, fixed temperature registers preferred on the NCT6701D, and board
and sensor corrections.

### Verification - 2026-12-21

- Library 207, Application 422 plus one opt-in skip, Contracts 150 with the
  golden `data.json` unchanged. New regressions cover driver switching with
  rollback, exclusive operations, foreign-page refusal, 503 while paused, the
  PawnIO default, the NCT6687DR fan restore against a simulated controller, and
  the memory identifiers.
- One read of SND-DESK's sensors with the merged library, PawnIO and 1.0.4
  packages, compared with the running `b6ccb1dd`: all 604 sensors present with
  the same identifiers, types and units, and 43 added for the CPU. That probe's
  first run still had power chip telemetry on and wrote ADC selectors to
  SMBus `0x49` and `0x61`; the second run, after the change, did not.
- An independent review of the merge found four defects: the missing log delay,
  a failed PawnIO installer that left the application without sensors, driver
  choices that could overlap, and the lost memory retry. All four are fixed, with
  tests for the last two and the order of the first.
- HAWK was not loaded on any machine. Switching drivers on real hardware, USB
  hot-plug and SND-HOST remain unverified.

## Follow-on sync - 2026-12-28

Official `ca275536..d9070296` (13 commits) merged. Most of it is board data:
sensor names for 884 Gigabyte boards, more ASUS and MSI boards, and one laptop.

### Decisions

- **Model numbers stay stable.** The 884 new `Model` members follow the existing
  ones, as 351 to 1234 in upstream's order. Upstream inserts them in place, which
  would move `Unknown` from 335 and renumber the fork's later members.
- **No log file while there is no sensor** (`2f003cca`, #2586), applied to this
  fork's logger. A per-session start uses no session number. A daily rollover
  writes neither a header nor a row with the previous day's columns. Both try
  again at the logging interval, and forget the file name meanwhile, so an empty
  file that was already there takes no row either.
- **Package pins equal upstream's again.** `BlackSharp.Hardware.*` 1.0.5,
  `BlackSharp.Driver` 1.0.1, `BlackSharp.Core` 1.3.4, `Microsoft.Windows.CsWin32`
  0.3.382 and OxyPlot 2.2.1. Upstream names 1.0.5 as its fix for blue screens in
  the storage and memory packages. In the memory package a power chip is now used
  only when its type and vendor bytes match the module's SPD. This fork still
  keeps that telemetry off. The driver package's changes are in the HAWK open and
  stop path, which runs only when HAWK is chosen.
  The storage package's rules for gigabyte and gibibyte counters are the same
  file in 1.0.4 and 1.0.5, so `StorageHostCounterUnits` keeps its divisors.
- **The SDK pin stays.** Upstream added a `global.json` with SDK 11.0.100 and
  `latestMajor`. The fork keeps 10.0.400 with latest-patch roll-forward, and
  `net11.0` stays untargeted.
- **Dependabot stays removed.** Upstream's Avalonia application stays unchanged,
  now at its Avalonia 12.2.2 and BlackSharp 1.3.4 pins, and outside every gate.

### Also taken from upstream

Ten-bit voltages on the IT8689E and IT8696E. The second ITE chip behind an IT8883
bridge on Gigabyte AM5 boards: one write to the bridge at `0x4E`, only when it
answers with ID `0x8883`. A detected ITE chip is no longer also reported as an
unknown Winbond chip. A second T_Sensor on the ROG Strix X870-I. Read-only EC
sensors for the Nbook HX, without bank switching.

None of these names SND-DESK's board (ROG STRIX X870-F, NCT6701D).

## Follow-on sync - 2027-01-01

Official `d9070296..422a1503` (8 commits) merged. The 2026-12-28 merge reached
`master` in the same pass: it had passed its gates and was not merged.

### Decisions

- **Storage Spaces monitoring is not adopted** (`ba9a4df0`, #2541). Upstream
  rebuilds the storage tree in `StorageGroup`. This fork discovers and closes
  disks in `StorageGroupLifecycle`, so the feature needs a port, not a merge.
  Its sizes are bytes, which belongs to the deferred byte migration. It changes
  how the Prometheus exporter labels sub-hardware. It reads pools over WMI while
  the storage tree is built and, where a pool exists, every five seconds.
  `SensorType.Health` and `HardwareType.StorageSpaces` stay out with it.
  Upstream inserts the second before `Network`, which would renumber the later
  members. Adopting the feature needs its own specification. SND-DESK has no
  pool.
- **The fork's UI-thread and resume handling stays** (`e852408c`, #2735). The
  tree, tray and gadget already change on the UI thread, and the lifecycle
  coordinator already resets hardware off it after a resume. Upstream's
  three-second wait before that reset and its pause of the update timer during
  suspend are not taken.
- **Four parts of the HTTP fix are taken** (`0e0efd2d`, #2733).
  `Accept-Encoding` quality values decide gzip: `gzip;q=0` refuses it, also
  beside a wildcard. A `data.json` answer carries `Vary: Accept-Encoding`. A
  parameter without a value, such as a cache-busting `&_`, no longer fails a
  sensor request. The listener task reads its cancellation token before it
  starts. net472 references `System.Net.Http` for the header parser.
- **The rest of that fix was here already or is not taken.** Routes already
  matched the URL path, and a stop already woke the waiting accept. A method
  other than GET or POST still answers 404, and a refused sensor read still
  answers 200 with `"result":"fail"`. The wire contract tests pin both.
- **Package pins equal upstream's.** `BlackSharp.Hardware.*` 1.0.6. The storage
  package now asks an NVMe drive for its SMART log with namespace 0 first, and
  knows the Solidigm driver. Its rules for gigabyte and gibibyte counters are
  unchanged, so `StorageHostCounterUnits` keeps its divisors. The memory package
  has no source change.

### Also taken from upstream

The AMD GPU copies its PMLog block with `ReadProcessMemory` and restarts the log
when the driver has unmapped it (`c511dc8c`, #2722). Fan names and voltages of
33 ASUS boards (`f97d4e28`, #2746). Temperature places on boards with an
NCT6798D or NCT6797D, and a CPU temperature at place 21 or 22 on six X870 and
B850 boards (`422a1503`, #2747). Upstream's Avalonia application gets a tray
icon. It stays unchanged and outside every gate.

SND-DESK's board (ROG STRIX X870-F, NCT6701D) has no case of its own in
`SuperIOHardware.cs`, so none of the name changes applies to it.

### Verification - 2027-01-01

- All twelve gates passed on `56d20ad5`, and the gate runner's own suite passed
  its 126 assertions. Library 355, Application 508 plus one opt-in skip,
  Contracts 170 with the golden `data.json` unchanged. This run covers the
  2026-12-28 merge as well.
- New tests cover a parameter without a value, `Vary` on the identity and the
  gzip answer, gzip refused beside a wildcard, and twelve `Accept-Encoding`
  headers.
- net472 was built against the `Microsoft.NETFramework.ReferenceAssemblies`
  package. SND-DESK's installed .NET Framework targeting packs have no
  `mscorlib.dll`, so the run pointed `TargetFrameworkRootPath` at an empty
  folder. The packs are not repaired.
- One earlier run of the same code failed one test once:
  `SensorFilterBarTests.ClickingAMatchThatIsSelectedAlready_KeepsItInViewAfterwards`.
  It passed in the three other runs. The tree control reads the real Shift and
  Ctrl keys, and the test does not isolate them. The merge changed neither.
- An independent review of the merge found no code defect. It found three
  ledger rows joined on one line, which is fixed.
- SND-DESK runs `481e2ff6` since 16:33. All 663 sensors of `912348ae` are there
  with the same identifiers, names and types, and both NVMe drives report the
  same SMART counters. The 50 added sensors belong to ten network layers of the
  Wi-Fi adapter. The previous process, started at boot, did not list them.
- The live server sends `Vary`, answers `gzip;q=0, *` without gzip, and answers
  a sensor request that ends in `&_`.
  [The promotion record](feature-local-release-system.md#upstream-sync--2027-01-01)
  has the log and health checks.
- Not verified: suspend and resume on real hardware, an AMD GPU, and SND-HOST.

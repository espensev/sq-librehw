# Upstream divergence ledger

**Status:** current; checked by `eng/ci/tests/Test-UpstreamDivergenceLedger.ps1`
**Updated:** 2027-01-01
**Upstream:** `LibreHardwareMonitor/LibreHardwareMonitor` on GitHub, fetched as the
`upstream` remote (push disabled)
**Upstream base:** `422a150391eed28e88dd81d47653fe6a2cc5f568`

The upstream base is the merge-base of `master` and `upstream/master`. Every
official commit through it is an ancestor of `master`, so the complete
difference between this fork and the original source is exactly
`git diff <base>..master`. This file lists every upstream-owned path in that
difference with what changed, why, and where the owning record lives. New
fork-only areas are listed by area. Narrative for each upstream integration
stays in the sync specifications linked below; this file does not repeat it.

## Rule

- A path that exists in the upstream base and differs from it must have a row
  in the upstream-owned sections below. A row must name the owning feature
  spec, review, or commit.
- A fork-only file inside an inherited product root (`Aga.Controls`,
  `LibreHardwareMonitorLib`, `LibreHardwareMonitor.Windows.Forms`) must be
  listed in the fork-only section.
- Edit the row in the same pass as the code change. After an upstream sync,
  update the base commit, add rows for new adaptations, and remove rows for
  paths that no longer differ.
- The included `upstream-divergence` gate runs this check and its regression
  fixtures locally and in hosted `Non-deploying gates`. `eng/ci/Test-LhmCiGates.ps1`
  also runs them with the other `eng/ci` tests. The check fails when a differing upstream-owned path has no row, when
  a row names an upstream-owned path that no longer differs, when a fork-only
  file added inside an inherited product root is not listed, or when the pinned
  base is no longer the merge-base with a fetched `upstream/master`. Missing
  base history fails; fetch the base before retrying. A checkout without an
  `upstream/master` ref still compares every path against the pinned base,
  but cannot check that ref's merge-base freshness.

Classes used below: **fork** is intentional fork behavior; **adapt** is a
change carried only by an upstream integration merge to preserve fork
contracts; **declined** means the fork kept the pre-change upstream content;
**noise** is whitespace, line-ending, or byte-order-mark only; **removed** and
**moved** describe deletions and renames.

## Regenerating the inventory

```powershell
git fetch upstream
git merge-base master upstream/master                      # must equal the pinned base
git -c core.quotePath=false diff --name-status 422a1503 -- # upstream-owned rows are M, D, R
git diff --numstat 422a1503 -- <path>; git diff -w --numstat 422a1503 -- <path>   # noise check
git log --format='%h %ad %s' --date=short 422a1503..master -- <path>              # provenance
```

Initial inventory at `4e4f1be7` on 2026-10-27: 464 paths differ; 74 upstream-owned
paths are modified, 32 deleted, 6 moved, and 352 are fork-only additions.
`.editorconfig`, `LICENSE`, `THIRD-PARTY-NOTICES.txt`, and `Directory.Build.props`
are unchanged from upstream.

Upstream integrations that carry the `adapt` rows: `3a805fab` (2026-07-25,
through official `81e8f83`), `08e1223e` (2026-08-09, through `d6cb2604`),
`93bd9704` (2026-10-19, through `e68a7ef7`), `2e3b059b` (2026-10-27,
through `3f118427`), the 2026-12-21 merge (through `ca275536`), the
2026-12-28 merge (through `d9070296`), and the 2027-01-01 merge (through
`422a1503`). See the
[2026-07-25](../features/feature-upstream-sync-2026-07-25.md) and
[2026-10-19](../features/feature-upstream-sync-2026-10-19.md) sync
specifications and the
[integration review](../reviews/review-2026-10-19-upstream-and-open-work.md).

<!-- ledger:upstream-owned:begin -->
## 1. Upstream-owned files the fork modified

### Repository configuration and build

| Path | What differs | Class | Record |
|---|---|---|---|
| `.gitignore` | Adds fork ignores: local Claude settings, `.roslyn-mcp/`, Python bytecode, generated `.audit/` receipts, and the campaign runtime cache files under `data/`. Comments point at the cleanup record. | fork | [build-output cleanup](repository-build-output-cleanup.md); `dc7ad47c`, `e0758bf4`, `1fae77fb`, `9b1eb527`, `25bdde6e`, `774f46c1`, `f7f0d631` |
| `global.json` | Pins the .NET SDK 10.0.400 with latest-patch roll-forward. Upstream added its own file on 2026-12-24 (`c1b6a530`): SDK 11.0.100 with `latestMajor`. | fork | `456a126b`; [2026-12-28 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-28) |
| `README.md` | Fork banner at the top linking to `docs/README.md` and to this ledger; the upstream text follows, with the driver under this fork's `Hardware` menu. Leading byte-order mark dropped. | fork, noise | `23913a01` |
| `LibreHardwareMonitor.sln` | Adds the four boundary test projects (Library, Application, Contracts, Attended) with x64 configurations. Leading byte-order mark dropped. | fork, noise | [plan-006](../campaign-plan-006-verification-suite-boundaries.md); `bef5bbf6`, `129d2f76` |
| `Aga.Controls/Aga.Controls.csproj` | Multi-targets `net472;net10.0-windows` with `UseWindowsForms`, net472-only framework references, WFO1000 suppressed on .NET, versionless package references under central package management, artifacts-aware output path. | fork | `7b0e0796`, `63b1b672`, `3f5b59d7`, `70e2eb74` |
| `LibreHardwareMonitorLib/LibreHardwareMonitorLib.csproj` | Versionless package references (central package management), artifacts-aware output paths, `InternalsVisibleTo` for the four test suites and the PawnIO portable fixture. Leading byte-order mark dropped. The `net11.0` target is left out while `global.json` pins the .NET 10 SDK. | fork, noise | [plan-006](../campaign-plan-006-verification-suite-boundaries.md), [PawnIO gating](../features/feature-pawnio-platform-gating.md); `63b1b672`, `3f5b59d7`, `e0758bf4`, `70e2eb74`, `129d2f76`, `8f4a143c`; [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21) |
| `LibreHardwareMonitor.Windows.Forms/LibreHardwareMonitor.Windows.Forms.csproj` | Per-target application manifest (`LibreHardwareMonitor.Windows.Forms/Resources/app.net472.manifest` for net472, `LibreHardwareMonitor.Windows.Forms/Resources/app.manifest` plus `ApplicationHighDpiMode` for .NET); central package management with UI Automation references on net472 and the WPF framework reference on .NET; `InternalsVisibleTo` for the test suites; embeds `dashboard/web/` under the original `Resources.Web` logical names; local builds stamp FileVersion and ProductVersion with the git SHA and date (skipped under GitHub Actions, AssemblyVersion stays 0.9.6); artifacts-aware output path. `System.Net.Http` is referenced for net472, as upstream does since `0e0efd2d`. | fork | [dashboard extraction](dashboard-extraction.md), [sensor workspace](../features/feature-sensor-workspace.md), [release packaging](../features/feature-release-packaging.md); `ee4d1fdc`, `63b1b672`, `3f5b59d7`, `cacc1bb2`, `48496529`, `70e2eb74`, `9b1eb527`, `129d2f76`, `5cc2856a`; [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |

### Aga.Controls (tree control)

| Path | What differs | Class | Record |
|---|---|---|---|
| `Aga.Controls/Threading/AbortableThreadPool.cs` | `Thread.Abort` paths compile only for `NETFRAMEWORK`; on .NET an abort request reports the item as still executing. | fork | `7b0e0796` |
| `Aga.Controls/Tree/TreeNodeAdv.cs` | `System.Security.Permissions` usage limited to `NETFRAMEWORK`; `SYSLIB0050` suppressed around the serialization path. | fork | `7b0e0796` |
| `Aga.Controls/Tree/TreeViewAdv.cs` | Link demands limited to `NETFRAMEWORK`; owned measure bitmap; guarded `BeginInvoke` in icon redraw; `GetNodeBounds` made public and `GetNodeBoundsInClient` added for keyboard context-menu placement; horizontal grid-line extent cached per paint. | fork | [memory and UI reliability](../features/feature-memory-ui-reliability.md); `7b0e0796`, `2d0ac02a`, `f931a8cc`, `5b9c6f9f` |
| `Aga.Controls/Tree/TreeViewAdv.Designer.cs` | `Dispose` unsubscribes the expanding-icon event, cancels the thread pool, disposes the tooltip, measure graphics, bitmaps, timer, and pens, and clears the fields. | fork | [memory and UI reliability](../features/feature-memory-ui-reliability.md); `5b9c6f9f` |
| `Aga.Controls/Tree/TreeViewAdv.Draw.cs` | Header-band clip test uses the clip rectangle bottom so short partial repaints (for example under RDP) still draw rows; grid-line right edge computed once per paint instead of per row. | fork | `f931a8cc` |
| `Aga.Controls/Tree/NodeControls/BindableControl.cs` | Static member-lookup cache for the paint-path reflection. | fork | `f931a8cc` |
| `Aga.Controls/Tree/NodeControls/NodeCheckBox.cs` | `GlyphScalePercent` scales the checkbox glyph with the Text Size slider. | fork | [independent text scaling](../features/feature-independent-text-scaling.md); `d3e53f92` |

### Library: hardware core and lifetimes

| Path | What differs | Class | Record |
|---|---|---|---|
| `LibreHardwareMonitorLib/Hardware/Computer.cs` | Clears registered graph histories and recovers recent CSV samples by exact sensor ID. Group registry extracted to `LibreHardwareMonitorLib/Hardware/HardwareGroupRegistry.cs`; open and close lifetimes hardened; failed category enables roll back their groups and report through the failure presenter. `PersistSensorHistories` copies open sensor histories into settings without closing hardware, and tells whether it did. The process-wide mutexes, op code buffer and kernel driver belong to upstream's `HardwareDriver` session; `SwitchHardwareDriver` runs on the fork's lifecycle guards, and the temporary CPU group for Intel graphics is closed again. The memory group gets the SMBIOS record, for the number of installed modules. | fork | [hardware lifecycle seams](../features/feature-hardware-lifecycle-seams.md), [memory and UI reliability](../features/feature-memory-ui-reliability.md); `103c49c9`, `8745660e`, `c5ff5415`; [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21) |
| `LibreHardwareMonitorLib/Hardware/Hardware.cs` | Tracks temporarily inactive sensors for graph history clearing and recovery. Adds `InvalidateSensorValues` so a failed device poll marks its readings unavailable while keeping extrema and history. | fork | [memory and UI reliability](../features/feature-memory-ui-reliability.md); `8aae1fbc` |
| `LibreHardwareMonitorLib/Hardware/ISensor.cs` | `Data` stays GB and `SmallData` (MB) is retained instead of the upstream byte migration; adds `TemperatureRate` (degrees Celsius per second). Upstream's `Health` type (`ba9a4df0`) is absent, with Storage Spaces monitoring. | declined, fork | [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md), [thermal trends](../features/feature-thermal-trends.md); `bbaa9207`; [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitorLib/Hardware/HardwareType.cs` | Upstream's `StorageSpaces` member (`ba9a4df0`) is absent, with Storage Spaces monitoring. Upstream inserts it before `Network`, which renumbers every later member. | declined | [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitorLib/Hardware/Sensor.cs` | Flat readings retain periodic anchors, recovery preserves session gaps and counts the first one from the checkpoint, and older checkpoints cannot undo a clear. Timestamped bounded history exposed through `ISensorHistoryReader` and `SensorHistorySlice`; validated history checkpoint preserved across autosaves and crash reopen; `InvalidateValue` for polling isolation; non-finite handling for the external contracts. `PersistHistory` writes the in-memory samples without waiting for hardware close. | fork | [memory and UI reliability](../features/feature-memory-ui-reliability.md); `dc424c52`, `ee4d1fdc`, `d035a906`, `e0758bf4`, `5b9c6f9f`, `bbaa9207`, `8aae1fbc`, `7522851e` |
| `LibreHardwareMonitorLib/Hardware/CompositeSensor.cs` | Nullable reducer and seed so a failed component poll yields no value instead of a stale or zero composite. `Record` takes the computed value into the history and the extrema; upstream's composite has neither. | fork | [Corsair cross-review](../reviews/review-2026-10-07-corsair-psu-crossreview.md), [memory and UI reliability](../features/feature-memory-ui-reliability.md#open-follow-ups); `957923fc`; `CorsairPsuFailureTests` |
| `LibreHardwareMonitorLib/Hardware/Mutexes.cs` | Adds the CorsairLink read/write guard mutex (wait with timeout, release, close) shared with other Corsair software, and opens the memory bus mutex shared with other monitoring and lighting software for each group that needs it. | fork | [local release: Corsair repair](../features/feature-local-release-system.md#corsair-psu-discovery-repair--2026-10-07), [shared memory bus](../features/feature-memory-ui-reliability.md#shared-memory-bus-follow-up-2026-12-22); `07d2d25e`, `957923fc`; `MemoryBusLockTests` |
| `LibreHardwareMonitorLib/Hardware/Psu/Msi/MsiPsu.cs` | Runtime history survives restarts independently of min/max tracking. | fork | [memory and UI reliability](../features/feature-memory-ui-reliability.md) |
| `LibreHardwareMonitorLib/Hardware/Psu/Corsair/CorsairPsu.cs` | Uptime history survives restarts independently of min/max tracking. All HID exchanges run under the CorsairLink mutex and one deadline; a sweep is published only as a whole, and a failed or late one invalidates readings and keeps history, extrema and device identity. Each rail is read as one group, and the optional input current has the last index so that it cannot renumber other sensors. Each sweep also records the computed total output. A poll and the start wait up to 2.5 s for the lock, and 500 ms after a wait that got nothing, because another program keeps the lock for seconds while the processor is busy. | fork | [Corsair cross-review](../reviews/review-2026-10-07-corsair-psu-crossreview.md), [shared PSU](../features/feature-memory-ui-reliability.md#shared-corsair-psu-follow-up-2026-12-22), [lock wait](../features/feature-memory-ui-reliability.md#shared-corsair-psu-lock-wait-2027-01-01); `d035a906`, `07d2d25e`, `957923fc`; `CorsairPsuSharedUseTests`, `CorsairPsuFailureTests`, `CorsairPsuAccessTests` |
| `LibreHardwareMonitorLib/Hardware/Psu/Corsair/CorsairPsuGroup.cs` | Discovery failures are isolated per device so other hardware still opens. A busy or unanswered PSU is tried four times, because one failed attempt hid it until the next start. The tries share one wait for the lock: the first is long, and the others are short while the lock is kept. | fork | same, [lock wait](../features/feature-memory-ui-reliability.md#shared-corsair-psu-lock-wait-2027-01-01); `6a493f3d`, `957923fc`; `CorsairPsuDiscoveryTests`, `CorsairPsuAccessTests` |
| `LibreHardwareMonitorLib/Hardware/Psu/Corsair/UsbApi.cs` | A command skips the replies to other programs and is sent again when it was displaced. A rail reading counts only if the rail's own voltage confirms it before and after, and current and power only if they fit each other. `UsbApi.Connection` keeps the deadline. | fork | same; `cb963503`; `CorsairPsuSharedUseTests` |
| `LibreHardwareMonitorLib/Hardware/Gpu/NvidiaGpu.cs` | Unique sensor identifiers for duplicate GPUs, NVML access through the shared lease, hotspot temperature-rate sensor, lifetime hardening. Leading byte-order mark dropped. A busy PCI bus skips the hot-spot poll, so the rate sensor never sees the same sample twice. Engine loads come from `D3DDisplayDevice.GetNodeLoad`. | fork, noise | [thermal trends](../features/feature-thermal-trends.md), [memory and UI reliability](../features/feature-memory-ui-reliability.md); `d5e84ad8`, `d035a906`, `bbaa9207`, `103c49c9`; [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21) |
| `LibreHardwareMonitorLib/Hardware/Gpu/NvidiaGroup.cs` | Monitoring loop and handle refresh moved to `LibreHardwareMonitorLib/Hardware/Gpu/Nvidia/NvidiaGroupLifecycle.cs`; the group keeps the public group and hardware-changed surface. | fork | [hardware lifecycle seams](../features/feature-hardware-lifecycle-seams.md); `103c49c9`, `ff5c9134` |
| `LibreHardwareMonitorLib/Interop/NvidiaML.cs` | Initialize and close become a counted lease under one sync root; availability flag is volatile. | fork | [memory and UI reliability](../features/feature-memory-ui-reliability.md); `103c49c9` |
| `LibreHardwareMonitorLib/Hardware/Storage/StorageGroup.cs` | Discovery, rescan, and close moved to `LibreHardwareMonitorLib/Hardware/Storage/StorageGroupLifecycle.cs`. Leading byte-order mark dropped. Hot-plugged disks are read again with the HAWK driver when it is selected. Upstream's Storage Spaces pools (`ba9a4df0`) are not read. | fork, noise, declined | [hardware lifecycle seams](../features/feature-hardware-lifecycle-seams.md); `5b9c6f9f`, `103c49c9`, `5de63074`; [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21); [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitorLib/Hardware/Storage/StorageDevice.cs` | Space and host-counter sensors stay in GB through `LibreHardwareMonitorLib/Hardware/Storage/StorageHostCounterUnits.cs`; testable `AdvanceSmartUpdateCycle`. Upstream's Storage Space sensors and names (`ba9a4df0`) are absent. | adapt, declined | [2026-07-25 sync](../features/feature-upstream-sync-2026-07-25.md), [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md), [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21); merges `3a805fab`, `08e1223e`, `93bd9704`; [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitorLib/Hardware/Cpu/Amd17Cpu.cs` | Sensors of the Granite Ridge PM tables `0x00620205` (desktop, Ryzen 9 9950X3D) and `0x00621202` take indices 1000 plus table offset and 2000 plus core id, so existing sequential sensor ids and saved selections stay stable; a failed or partial table also clears the cached core temperature. | adapt | [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md), [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21); merge `93bd9704` |
| `LibreHardwareMonitorLib/Hardware/Motherboard/Model.cs` | Upstream enum members added since the first sync are appended after `Unknown` instead of inserted in place so public numeric values stay stable: fifteen through 2026-12-21, then the 884 of the 2026-12-28 sync in upstream's order. Pinned by `MotherboardModelCompatibilityTests`. | adapt | both sync specs; merges `3a805fab`, `93bd9704`, `2e3b059b`, 2026-12-21, 2026-12-28 |
| `LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/Nct677X.cs` | NCT6701D temperatures are cleared each poll so remapped sources cannot retain old readings. The former NCT6687DR fan-restore adaptation ended when upstream adopted the same behavior. | adapt | [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md), [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21); merge `93bd9704` |
| `LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/EC/EmbeddedController.cs` | Intel 700 water-flow factor multiplied by 60 so `SensorType.Flow` keeps litres per hour. | adapt | [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md); merge `93bd9704` |
| `LibreHardwareMonitorLib/Hardware/D3DDisplayDevice.cs` | Adds `GetNodeLoad`: an engine load is 0 to 100% or unavailable when the counter fell or jumped. | fork | [shared memory bus](../features/feature-memory-ui-reliability.md#shared-memory-bus-follow-up-2026-12-22); `ImpossibleLoadTests` |
| `LibreHardwareMonitorLib/Hardware/Gpu/AmdGpu.cs` | Upstream's file with memory sensors kept in MB (`SmallData`) instead of bytes, and engine loads from `D3DDisplayDevice.GetNodeLoad`. | declined, fork | [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md), [shared memory bus](../features/feature-memory-ui-reliability.md#shared-memory-bus-follow-up-2026-12-22); [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitorLib/Hardware/Gpu/IntelDiscreteGpu.cs` | Identical to upstream before `677a3a56`; memory sensors stay MB. | declined | [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md) |
| `LibreHardwareMonitorLib/Hardware/Gpu/IntelIntegratedGpu.cs` | Identical to upstream before `677a3a56` except for engine loads from `D3DDisplayDevice.GetNodeLoad`; D3D memory sensors stay MB. | declined, fork | [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md), [shared memory bus](../features/feature-memory-ui-reliability.md#shared-memory-bus-follow-up-2026-12-22) |
| `LibreHardwareMonitorLib/Hardware/Memory/DimmMemory.cs` | Module names keep manufacturer and slot, timing sensors keep the fork's identifiers and names through `LibreHardwareMonitorLib/Hardware/Memory/DimmSensorCompatibility.cs`, SPD time bases are not published, capacity stays whole GiB, and the slot number stays the one on the module's own SMBus controller. While another program keeps the memory bus, another thread waits for it, and the last reading is valid for 10 seconds. Only new readings count in averages and extremes, and `IReadingStatus` tells them apart. | adapt, declined, fork | [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21), [shared memory bus](../features/feature-memory-ui-reliability.md#shared-memory-bus-follow-up-2026-12-22); `MemoryBusLockTests`, `MemoryReadingTests` |
| `LibreHardwareMonitorLib/Hardware/Memory/MemoryGroup.cs` | Turns off the package's DDR5 power chip telemetry, which writes to unidentified SMBus devices, and repeats a discovery at the start until every module the firmware reports has been found. A scan keeps the memory bus until it is done. Closing waits at most one second for a scan or a read, which keep the lock and the driver open until they end. | adapt, fork | [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21), [shared memory bus](../features/feature-memory-ui-reliability.md#shared-memory-bus-follow-up-2026-12-22); `MemoryBusLockTests`, `MemoryReadLifetimeTests` |
| `LibreHardwareMonitorLib/Hardware/Memory/MemoryLinux.cs` | Identical to upstream before `677a3a56`; values stay GB. | declined | [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md) |
| `LibreHardwareMonitorLib/Hardware/Memory/MemoryWindows.cs` | Identical to upstream before `677a3a56`; values stay GB. | declined | same |
| `LibreHardwareMonitorLib/Hardware/Network/Network.cs` | Identical to upstream before `677a3a56` except that an adapter without a link speed has no utilization; uploaded and downloaded totals stay GB. | declined, fork | same, [shared memory bus](../features/feature-memory-ui-reliability.md#shared-memory-bus-follow-up-2026-12-22); `ImpossibleLoadTests` |
| `LibreHardwareMonitorLib/KernelDriver/HardwareDriver.cs` | Counts the users of a driver, so that a module read that hangs keeps it open after its session has closed. A new session takes over such a driver, and the end of the process closes it. | fork | [shared memory bus](../features/feature-memory-ui-reliability.md#shared-memory-bus-follow-up-2026-12-22); `MemoryReadLifetimeTests` |
| `LibreHardwareMonitorLib/KernelDriver/PawnIo/PawnIo.cs` | Unix gate: the version probe and module load return a not-loaded instance instead of throwing from registry or device access. Moved with upstream's driver abstraction. A call keeps the handle open until it returns. | fork | [PawnIO gating](../features/feature-pawnio-platform-gating.md); `1a18c5ab`; [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21), [shared memory bus](../features/feature-memory-ui-reliability.md#shared-memory-bus-follow-up-2026-12-22); `PawnIoHandleTests` |

### Windows Forms application

| Path | What differs | Class | Record |
|---|---|---|---|
| `LibreHardwareMonitor.Windows.Forms/Program.cs` | Release smoke entry point (`ReleaseSmoke.TryRun`) before any UI; `RuntimePaths.Initialize` with a failure dialog; `SetHighDpiMode` on .NET; the required-files check is net472-only. | fork | [local release system](../features/feature-local-release-system.md), [release packaging](../features/feature-release-packaging.md); `7b0e0796`, `9b1eb527`, `c733e891` |
| `LibreHardwareMonitor.Windows.Forms/Resources/app.manifest` | The `dpiAware` block is removed for .NET builds, where DPI comes from `ApplicationHighDpiMode` and `SetHighDpiMode`; net472 keeps it in `LibreHardwareMonitor.Windows.Forms/Resources/app.net472.manifest`. `requireAdministrator` is unchanged. | fork | `7b0e0796`, `ee4d1fdc` |
| `LibreHardwareMonitor.Windows.Forms/UI/MainForm.Designer.cs` | Window title "Libre Hardware Monitor - Sev IQ". | fork | `bb432e19` |
| `LibreHardwareMonitor.Windows.Forms/UI/MainForm.cs` | Saved layouts and independent graph retention with recovery from recent CSV rows. Largest change (34 fork commits): lifecycle, settings-persistence, hardware-operation, and presentation coordinators; graph lanes and Graph Inputs dialog; graph-menu sensor removal routed to the plot selection; themed menu rendering and confirmed history clearing; bulk selection and keyboard access; text scaling with owned fonts; fail-closed HTTP listener host; hardware-option rollback; Windows session-end protocol. Autosave, Exit, and session end flush live sensor histories, and saves keep unclaimed history until the first successful open. Hardware driver menu that defaults to PawnIO, asks before HAWK, and switches through the lifecycle coordinator. Sensor filter box above the tree; menus regrouped at run time; commands that open the web dashboard and the log folder; Compact Mode sizes the Value column for the display scale too. Upstream's delayed reset after a resume and its marshalling through an owner control (`e852408c`, #2735) are not taken: the lifecycle coordinator already resets off the UI thread. | fork, declined | [plan-010](../campaign-plan-010-application-lifecycle-and-polling.md), [plan-011](../campaign-plan-011-settings-projection-and-persistence.md), [plan-012](../campaign-plan-012-winforms-presentation-surface-adapters.md), [graph lanes](../features/feature-graph-lanes.md), [graph pane controls](../features/feature-graph-pane-controls.md), [independent text scaling](../features/feature-independent-text-scaling.md), [HTTP server safety](../features/feature-http-server-safety.md), [memory and UI reliability](../features/feature-memory-ui-reliability.md); [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21); [navigation packet](../features/feature-native-ui-modernization.md#navigation-packet); [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitor.Windows.Forms/UI/PlotPanel.cs` | Restores named layouts, preserves surviving lane assignments and unit conversions, and offers a live graph legend. Operator-defined graph lanes, persisted value ranges, local/elapsed time labels, independent text scales and temperature-rate plotting; wheel values / Shift+wheel time with explicit This pane/All panes scope, normalized anchors, stable shared Auto on detach, pane-aware pan and focused keyboard menus. Inherited zoom/reset bindings are removed; pane menus expose current state (with one-decimal `Values` bounds), share persistent Graph Options items, hide irrelevant Height and deduplicate lane controls; graph-menu sensor removal remains. | fork | [graph lanes](../features/feature-graph-lanes.md), [graph pane controls](../features/feature-graph-pane-controls.md), [independent text scaling](../features/feature-independent-text-scaling.md), [thermal trends](../features/feature-thermal-trends.md); `ee4d1fdc`, `8ebf19ea`, `bbaa9207`, `159b417a`, `29e19e47`, `d65d2ae3`, `fbb3a3ea`, `baca022a`, `1bf2655f`, `e890693d`, `dd5b30bb`, `ac3ff26e`, `fef3fbd8` |
| `LibreHardwareMonitor.Windows.Forms/UI/ScaledPlotModel.cs` | CS0618 and CS0672 suppressed around the `HandleMouseDown` override that OxyPlot 2.2 still dispatches through; final newline added. | adapt | merge `93bd9704` |
| `LibreHardwareMonitor.Windows.Forms/UI/SensorNode.cs` | GB and MB formatting kept; temperature-rate format in Celsius or Fahrenheit per second; `GraphLaneKey` setting; construction no longer persists a plot entry per sensor or raises change events; change-guarded setters. Throughput text comes from the shared `UnitManager` formatter. Upstream's `Health` text (`ba9a4df0`) is absent. | fork, declined | [graph lanes](../features/feature-graph-lanes.md), [thermal trends](../features/feature-thermal-trends.md); `f9114359`, `bbaa9207`, `29e19e47`; [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21); [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitor.Windows.Forms/UI/TypeNode.cs` | Sensor-type images cached once and disposed together; `IDisposable` unsubscribes node events; Temperature Rates and `SmallData` groups. The saved expansion is not written while a sensor filter is in use. Upstream's `Health` group (`ba9a4df0`) is absent. | fork, declined | [memory and UI reliability](../features/feature-memory-ui-reliability.md), [thermal trends](../features/feature-thermal-trends.md); `5b9c6f9f`, `bbaa9207`; [navigation packet](../features/feature-native-ui-modernization.md#navigation-packet); [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitor.Windows.Forms/UI/HardwareNode.cs` | Hardware events marshalled to the UI thread; type nodes keyed by sensor type; `IDisposable` unsubscription. The saved expansion is not written while a sensor filter is in use. Upstream's later marshalling through an owner control (`e852408c`, #2735) is not taken. | fork, declined | [memory and UI reliability](../features/feature-memory-ui-reliability.md); `f9114359`, `5b9c6f9f`; [navigation packet](../features/feature-native-ui-modernization.md#navigation-packet); [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitor.Windows.Forms/UI/Node.cs` | Global `SyncRoot` serializes tree mutations against HTTP listener threads that read the node tree. `IsTreeFiltered` tells a node that a sensor filter is in use. | fork | same; `f9114359`; [navigation packet](../features/feature-native-ui-modernization.md#navigation-packet) |
| `LibreHardwareMonitor.Windows.Forms/UI/TreeModel.cs` | Optional sensor filter in the view: the tree lists matches only, and changes while filtering raise a structure change instead of indexed events. Node order and visibility never change, and without a filter it behaves as upstream. | fork | [navigation packet](../features/feature-native-ui-modernization.md#navigation-packet) |
| `LibreHardwareMonitor.Windows.Forms/UI/NodeToolTipProvider.cs` | The tooltip starts with the full text when the text does not fit its column. | fork | [navigation packet](../features/feature-native-ui-modernization.md#navigation-packet) |
| `LibreHardwareMonitor.Windows.Forms/UI/UpdateVisitor.cs` | Recoverable per-device update failures are isolated, invalidate that device's readings, are reported, and do not stop the sweep. | fork | [memory and UI reliability](../features/feature-memory-ui-reliability.md#device-polling-isolation-follow-up-2026-10-19); `8aae1fbc` |
| `LibreHardwareMonitor.Windows.Forms/UI/UserOption.cs` | Initialize-on-subscribe fires only the newly added handler; `SetValueWithoutNotification` supports enable rollback. | fork | `f931a8cc`, `c5ff5415` |
| `LibreHardwareMonitor.Windows.Forms/UI/UserRadioGroup.cs` | Initialize-on-subscribe fires only the newly added handler; marks exclusive choices for themed dots. | fork | `f931a8cc`, [graph pane controls](../features/feature-graph-pane-controls.md) |
| `LibreHardwareMonitor.Windows.Forms/UI/StartupManager.cs` | The in-app startup option is unavailable while a managed scheduled-task path is configured; deployment tooling owns startup. | fork | [local release system](../features/feature-local-release-system.md#startup-and-single-instance-ownership); `9b1eb527` |
| `LibreHardwareMonitor.Windows.Forms/UI/SystemTray.cs` | UI-thread marshalling for hardware events, owned menu and icon disposal, hardware unsubscription. Upstream's later marshalling through an owner control (`e852408c`, #2735) is not taken. | fork, declined | [memory and UI reliability](../features/feature-memory-ui-reliability.md); `bb432e19`, `f9114359`, `5b9c6f9f`; [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitor.Windows.Forms/UI/SensorNotifyIcon.cs` | Icons regenerated only when text, value, or colour change; owned context menu disposed; temperature-rate text. Upstream's `Health` text (`ba9a4df0`) is absent. | fork, declined | same; `f931a8cc`, `5b9c6f9f`, `bbaa9207`; [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitor.Windows.Forms/UI/NotifyIconAdv.cs` | Shell notify-icon registration retries (40 attempts, 200 ms apart) for tray readiness after logon; disposal guards. | fork | same; `5b9c6f9f` |
| `LibreHardwareMonitor.Windows.Forms/UI/SensorGadget.cs` | UI-thread marshalling, owned string formats, disposal guards, GB and MB formatting kept. Throughput text comes from the shared `UnitManager` formatter. Upstream's `Health` text (`ba9a4df0`) and its marshalling through an owner control (`e852408c`) are not taken. | fork, declined | same; `f9114359`, `f931a8cc`, `5b9c6f9f`, `bbaa9207`, `9b1eb527`; [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21); [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitor.Windows.Forms/UI/GadgetWindow.cs` | Layered-window bitmap handles tracked and released; disposal guards. | fork | same; `5b9c6f9f` |
| `LibreHardwareMonitor.Windows.Forms/UI/HardwareTypeImage.cs` | Adds `DisposeAll`. Upstream's Storage Spaces image (`ba9a4df0`) is absent. | fork, declined | same; `5b9c6f9f`; [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitor.Windows.Forms/UI/InterfacePortForm.cs` | Interface discovery runs asynchronously after the form is shown; loopback is always offered; the configured listener address stays selected; duplicates removed. The hint names the menu where this fork starts the server. | fork | same, [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md); `5b9c6f9f`; [navigation packet](../features/feature-native-ui-modernization.md#navigation-packet) |
| `LibreHardwareMonitor.Windows.Forms/UI/Theme.cs` | Tree glyphs scale and centre with the Text Size slider; replaced pens and brushes are disposed; hover, pressed, and border scrollbar colours; blended menu state, disabled, highlight, separator and border colours. The sensor filter box applies its own theme colours. | fork | [independent text scaling](../features/feature-independent-text-scaling.md), [sensor workspace](../features/feature-sensor-workspace.md), [graph pane controls](../features/feature-graph-pane-controls.md); `edc173f5`, `5b9c6f9f`, `48496529`, `ac3ff26e`; [navigation packet](../features/feature-native-ui-modernization.md#navigation-packet) |
| `LibreHardwareMonitor.Windows.Forms/UI/Themes/BlackTheme.cs` | Scrollbar hover, pressed, and border colours. | fork | [sensor workspace](../features/feature-sensor-workspace.md); `48496529` |
| `LibreHardwareMonitor.Windows.Forms/UI/Themes/DarkTheme.cs` | Scrollbar hover, pressed, and border colours. | fork | same |
| `LibreHardwareMonitor.Windows.Forms/UI/Themes/LightTheme.cs` | Scrollbar hover, pressed, and border colours. | fork | same |
| `LibreHardwareMonitor.Windows.Forms/UI/Themes/ThemedHScrollIndicator.cs` | Accessible scroll indicator: UI Automation provider, hover and pressed states, shared geometry helper, owner event unsubscription. | fork | same; `48496529`, `103c49c9` |
| `LibreHardwareMonitor.Windows.Forms/UI/Themes/ThemedVScrollIndicator.cs` | Same as the horizontal indicator. | fork | same |
| `LibreHardwareMonitor.Windows.Forms/UI/UnitManager.cs` | Upstream byte-formatting helpers from `677a3a56` not adopted; adds `CelsiusRateToFahrenheit`. `ThroughputToString` keeps KB/s and MB/s, without upstream's GB/s and TB/s steps. | declined, fork | [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md), [thermal trends](../features/feature-thermal-trends.md); `bbaa9207`; [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21) |
| `LibreHardwareMonitor.Windows.Forms/Utilities/HttpServer.cs` | Listener dispatch extracted to `LibreHardwareMonitor.Windows.Forms/Utilities/HttpListenerDispatchService.cs`; `data.json` projected from immutable snapshots by `LibreHardwareMonitor.Windows.Forms/Utilities/DataJsonProjection.cs`; non-finite values serialize as null; sensor writes require a full matching origin; cardtruth preview route retired; embedded resource prefix from the executing assembly name. Changes sent by a browser page need this computer's host name (GHSA-9r76-vvq4-53hc) while scripts without browser headers keep working; sensor requests get 503 while the hardware driver is switched. `LocalUrl` is the address at which this computer reaches the running listener. From upstream `0e0efd2d` (#2733): `Accept-Encoding` quality values decide gzip, `Vary` is sent, a parameter without a value no longer fails a sensor request, and the listener task reads its token before it starts. Its status changes (405 for other methods, 400 for a refused sensor read), upstream's read through an owner control (`e852408c`) and its Prometheus labels for sub-hardware (`ba9a4df0`) are not taken. | fork, adapt, declined | [plan-008](../campaign-plan-008-immutable-sensor-snapshot-and.md), [plan-009](../campaign-plan-009-http-listener-dispatch-service.md), [HTTP server safety](../features/feature-http-server-safety.md), [memory and UI reliability](../features/feature-memory-ui-reliability.md); `22e23748`, `5a95bd78`, `58e240b4`, `0b500f32`, `5b9c6f9f`, `bbaa9207`, `ceecf610`, `3a31eb59`, `b510f47d`; [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21); [navigation packet](../features/feature-native-ui-modernization.md#navigation-packet); [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitor.Windows.Forms/Utilities/IconFactory.cs` | Icons created from a handle are tracked so `DestroyIcon` runs exactly once. | fork | `f931a8cc` |
| `LibreHardwareMonitor.Windows.Forms/Utilities/Logger.cs` | CSV rows carry millisecond timestamps on a monotonic interval gate; bounded time-zone cache refresh before due writes; session-numbered file names in a configurable directory; per-unit value rounding with a significant-digit floor; duplicate identifiers fan out to distinct columns. Leading byte-order mark dropped. `StartNewSession` resets the monotonic interval gate. Upstream's rule that no file is started while the computer has no sensor (`2f003cca`, #2586) is applied to this logger's own rotation paths; its comma-placement rewrite of the header is not needed. | fork, adapt, noise | [CSV clock recovery](../features/feature-csv-clock-recovery.md), [CSV storage efficiency](../features/feature-csv-log-storage-efficiency.md), [local release system](../features/feature-local-release-system.md); `d5e84ad8`, `d035a906`, `1ea62672`, `9b1eb527`, `72d44e18`, `8897a3e3`, `9609a4ca`, `795847fc`; [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21), [2026-12-28 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-28) |
| `LibreHardwareMonitor.Windows.Forms/Utilities/PersistentSettings.cs` | Captures only graph settings for named layouts. Bounded history persistence; durable save with a preserved backup and failing fallback; validated history checkpoint; Windows session-end save protocol. | fork | [memory and UI reliability](../features/feature-memory-ui-reliability.md); `e0758bf4`, `45abee20`, `5b9c6f9f`, `7522851e`, `aa95772b` |

## 2. Upstream-owned files the fork deleted

### GitHub configuration

Removed by `64898466` (2026-07-21) because they served the upstream project:
sponsorship, upstream Dependabot layout, and workflows gated on the upstream
repository name. The fork's hosted checks are
`.github/workflows/non-deploying-gates.yml` and
`.github/workflows/pawnio-portable.yml`; see the
[gate runner](../../eng/ci/README.md).

| Path | Class | Record |
|---|---|---|
| `.github/FUNDING.yml` | removed | `64898466` |
| `.github/dependabot.yml` | removed | `64898466` |
| `.github/workflows/master.yml` | removed | `22e23748` (publish guard), then `64898466` |
| `.github/workflows/pull requests.yml` | removed | `64898466` |

### Storage Spaces monitoring

Upstream added these with `ba9a4df0` (#2541, 2026-12-29). The fork does not
carry them; see the
[2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01).

| Path | Class | Record |
|---|---|---|
| `LibreHardwareMonitorLib/Hardware/Storage/StorageSpaces/StorageHealth.cs` | declined | 2027-01-01 sync |
| `LibreHardwareMonitorLib/Hardware/Storage/StorageSpaces/StorageSpacesData.cs` | declined | 2027-01-01 sync |
| `LibreHardwareMonitorLib/Hardware/Storage/StorageSpaces/StorageSpacesDiskSensors.cs` | declined | 2027-01-01 sync |
| `LibreHardwareMonitorLib/Hardware/Storage/StorageSpaces/StorageSpacesPool.cs` | declined | 2027-01-01 sync |
| `LibreHardwareMonitorLib/Hardware/Storage/StorageSpaces/StorageSpacesReader.cs` | declined | 2027-01-01 sync |
| `LibreHardwareMonitor.Windows.Forms/Resources/storagespaces.png` | declined | 2027-01-01 sync |

### Legacy web dashboard

The stock jQuery, jQuery UI, Knockout, and treeTable dashboard was replaced by
the fork's dashboard and deleted by `86dde89d` (2026-07-04). The fork page now
lives at `dashboard/web/index.html` and is embedded under the original resource
names; Git reports the upstream page as deleted because no content is shared.
Record: [Studio dashboard view](../features/feature-web-dashboard-studio-view.md),
[dashboard extraction](dashboard-extraction.md), `86dde89d`, `5cc2856a`.

| Path | Class |
|---|---|
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/index.html` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/ohm_web.css` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/jquery.treeTable.css` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/jquery-ui-1.8.16.custom.css` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-bg_flat_0_aaaaaa_40x100.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-bg_glass_55_fbf9ee_1x400.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-bg_glass_65_ffffff_1x400.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-bg_glass_75_dadada_1x400.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-bg_glass_75_e6e6e6_1x400.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-bg_glass_75_ffffff_1x400.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-bg_highlight-soft_75_cccccc_1x100.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-bg_inset-soft_95_fef1ec_1x100.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-icons_222222_256x240.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-icons_2e83ff_256x240.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-icons_454545_256x240.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-icons_888888_256x240.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/css/custom-theme/images/ui-icons_cd0a0a_256x240.png` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/js/ohm_web.js` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/js/jquery-1.7.2.js` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/js/jquery-1.7.2.min.js` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/js/jquery-ui-1.8.16.custom.min.js` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/js/jquery.tmpl.js` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/js/jquery.tmpl.min.js` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/js/jquery.treeTable.min.js` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/js/knockout-2.1.0.js` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/js/knockout-2.1.0.min.js` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/js/knockout.mapping-latest.js` | removed |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/js/knockout.mapping-latest.min.js` | removed |

## 3. Upstream-owned files the fork moved

Moved unchanged into the dashboard source tree by `5cc2856a` (2026-10-24) and
embedded under their original resource names. Record:
[dashboard extraction](dashboard-extraction.md).

| Upstream path | Fork path | Class |
|---|---|---|
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/favicon.ico` | `dashboard/web/favicon.ico` | moved |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/images/toggle-collapse-dark.png` | `dashboard/web/images/toggle-collapse-dark.png` | moved |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/images/toggle-collapse-light.png` | `dashboard/web/images/toggle-collapse-light.png` | moved |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/images/toggle-expand-dark.png` | `dashboard/web/images/toggle-expand-dark.png` | moved |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/images/toggle-expand-light.png` | `dashboard/web/images/toggle-expand-light.png` | moved |
| `LibreHardwareMonitor.Windows.Forms/Resources/Web/images/transparent.png` | `dashboard/web/images/transparent.png` | moved |
<!-- ledger:upstream-owned:end -->

<!-- ledger:fork-only:begin -->
## 4. Fork-only files inside the inherited product roots

| Path | Purpose | Record |
|---|---|---|
| `LibreHardwareMonitorLib/Hardware/HardwareGroupRegistry.cs` | Group registry extracted from `Computer` | [hardware lifecycle seams](../features/feature-hardware-lifecycle-seams.md); `8745660e` |
| `LibreHardwareMonitorLib/Hardware/Gpu/Nvidia/NvidiaGroupLifecycle.cs` | NVIDIA monitoring loop and handle refresh | same; `ff5c9134` |
| `LibreHardwareMonitorLib/Hardware/Storage/StorageGroupLifecycle.cs` | Storage discovery, rescan, and close | same; `5de63074` |
| `LibreHardwareMonitorLib/Hardware/Storage/StorageHostCounterUnits.cs` | Host-counter divisor by the storage package's device profile (GB contract) | [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md), [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21); merge `93bd9704` |
| `LibreHardwareMonitorLib/Hardware/Memory/DimmSensorCompatibility.cs` | Memory module names and timing identifiers kept across upstream's memory package change | [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21) |
| `LibreHardwareMonitorLib/Hardware/Memory/MemoryBus.cs` | The memory bus of one group: its lock, its share of the driver, the waits and the end of the last read | [shared memory bus](../features/feature-memory-ui-reliability.md#shared-memory-bus-follow-up-2026-12-22) |
| `LibreHardwareMonitorLib/Hardware/IReadingStatus.cs` | State and age of a device's readings: fresh, held or expired | same |
| `LibreHardwareMonitorLib/Hardware/ISensorHistoryReader.cs` | Bounded history read contract | [memory and UI reliability](../features/feature-memory-ui-reliability.md); `5b9c6f9f` |
| `LibreHardwareMonitorLib/Hardware/SensorHistorySlice.cs` | Immutable history slice | same; `5b9c6f9f` |
| `LibreHardwareMonitorLib/Hardware/TemperatureRateSensor.cs` | Derived temperature-rate sensor | [thermal trends](../features/feature-thermal-trends.md); `bbaa9207` |
| `LibreHardwareMonitor.Windows.Forms/Adapters/WinFormsNodeSensorSnapshotSource.cs` | Immutable node-tree capture | [plan-008](../campaign-plan-008-immutable-sensor-snapshot-and.md); `cbd1013c` |
| `LibreHardwareMonitor.Windows.Forms/Application/Snapshots/SensorSnapshot.cs` | Snapshot model | same; `cbd1013c` |
| `LibreHardwareMonitor.Windows.Forms/Resources/app.net472.manifest` | net472 manifest keeping the legacy `dpiAware` block | `ee4d1fdc` |
| `LibreHardwareMonitor.Windows.Forms/UI/ApplicationLifecycleCoordinator.cs` | Application lifecycle seam, including exclusive operations such as a driver switch | [plan-010](../campaign-plan-010-application-lifecycle-and-polling.md), [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21); `6871323b` |
| `LibreHardwareMonitor.Windows.Forms/UI/SettingsPersistenceCoordinator.cs` | Settings persistence seam. An ordinary save can keep unclaimed sensor history until discovery has claimed it. | [plan-011](../campaign-plan-011-settings-projection-and-persistence.md), [memory and UI reliability](../features/feature-memory-ui-reliability.md); `e58e38dc` |
| `LibreHardwareMonitor.Windows.Forms/UI/PresentationSurfaceCoordinator.cs` | Presentation surface contract | [plan-012](../campaign-plan-012-winforms-presentation-surface-adapters.md); `36c74675` |
| `LibreHardwareMonitor.Windows.Forms/UI/WinFormsPresentationAdapters.cs` | WinForms presentation adapters | same; `7d2600bb` |
| `LibreHardwareMonitor.Windows.Forms/UI/HardwareOperationCoordinator.cs` | Hardware open, close, and option operations | [memory and UI reliability](../features/feature-memory-ui-reliability.md); `103c49c9` |
| `LibreHardwareMonitor.Windows.Forms/UI/HardwareDriverSwitch.cs` | Runs one hardware driver change at a time, with web requests paused | [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21) |
| `LibreHardwareMonitor.Windows.Forms/UI/HardwareOptionFailurePresenter.cs` | Reports failed category enables | same; `c5ff5415` |
| `LibreHardwareMonitor.Windows.Forms/UI/UiShutdownCoordinator.cs` | Ordered UI shutdown | same; `5b9c6f9f` |
| `LibreHardwareMonitor.Windows.Forms/UI/GraphInputsForm.cs` | Graph Inputs management dialog | `1f4225cd`, `2d0ac02a` |
| `LibreHardwareMonitor.Windows.Forms/UI/PlotLanes.cs` | Operator-defined graph lanes | [graph lanes](../features/feature-graph-lanes.md); `29e19e47` |
| `LibreHardwareMonitor.Windows.Forms/UI/MainForm.GraphLayouts.cs` | Save, restore and delete graph layouts | [graph lanes](../features/feature-graph-lanes.md) |
| `LibreHardwareMonitor.Windows.Forms/Utilities/GraphLayoutStore.cs` | Bounded graph-only snapshots, independent of history and hardware settings | [graph lanes](../features/feature-graph-lanes.md) |
| `LibreHardwareMonitor.Windows.Forms/Utilities/GraphHistoryRecovery.cs` | Read recent complete CSV records after the last saved checkpoint | [memory and UI reliability](../features/feature-memory-ui-reliability.md) |
| `LibreHardwareMonitor.Windows.Forms/UI/PlotLaneNamePrompt.cs` | Content-sized lane name prompt on the owner screen | [graph pane controls](../features/feature-graph-pane-controls.md); `29e19e47` |
| `LibreHardwareMonitor.Windows.Forms/UI/PlotTimeAxes.cs` | Shared and per-pane time axes, band-confined rendering, pane transforms between paints and pane-aware pan; plotted series contribute detached histories to shared Auto and skip unprepared hit-testing/tracker points | [graph pane controls](../features/feature-graph-pane-controls.md) |
| `LibreHardwareMonitor.Windows.Forms/UI/PlotRangePrompt.cs` | Content-sized, unit-labelled pane value-range prompt and one-decimal menu state formatter | same |
| `LibreHardwareMonitor.Windows.Forms/UI/PlotPromptDialog.cs` | Shared content layout and owner-screen placement for graph prompts | same |
| `LibreHardwareMonitor.Windows.Forms/UI/Themes/ThemedMenuRenderer.cs` | Scaled checks and choice dots, parent state text, headers, highlights, separators and chevrons | same |
| `LibreHardwareMonitor.Windows.Forms/UI/UiScale.cs` | Text-size scaling math, and the Compact Mode Value column at the display scale | [independent text scaling](../features/feature-independent-text-scaling.md); `1e71994b` |
| `LibreHardwareMonitor.Windows.Forms/UI/TextScaleSliderMenu.cs` | Debounced text-scale slider menu | same; `acd4b6bd` |
| `LibreHardwareMonitor.Windows.Forms/UI/UiTextScaleCommitGate.cs` | Deferred text-scale commit | same; `0f9476b7` |
| `LibreHardwareMonitor.Windows.Forms/UI/OwnedFont.cs` | Font ownership for text scaling | same; `159b417a` |
| `LibreHardwareMonitor.Windows.Forms/UI/SensorTreeFilter.cs` | Matches the words of a sensor filter, and keeps and counts shown and hidden matches | [navigation packet](../features/feature-native-ui-modernization.md#navigation-packet) |
| `LibreHardwareMonitor.Windows.Forms/UI/SensorFilterBar.cs` | Filter box above the sensor tree; restores the earlier expansion, selection, and scroll position when it is cleared | same |
| `LibreHardwareMonitor.Windows.Forms/UI/MainMenuLayout.cs` | Menu regroup with access keys; keeps the Hardware menu open while categories are ticked | same |
| `LibreHardwareMonitor.Windows.Forms/UI/SmartUpdateCyclePolicy.cs` | S.M.A.R.T. update-cycle menu policy and legacy throttle migration | [2026-07-25 sync](../features/feature-upstream-sync-2026-07-25.md); merge `3a805fab` |
| `LibreHardwareMonitor.Windows.Forms/UI/Themes/ScrollIndicatorAutomationProvider.cs` | UI Automation provider for themed scrollbars | [sensor workspace](../features/feature-sensor-workspace.md); `48496529` |
| `LibreHardwareMonitor.Windows.Forms/UI/Themes/ScrollIndicatorGeometry.cs` | Shared scrollbar geometry | same; `48496529` |
| `LibreHardwareMonitor.Windows.Forms/Utilities/DataJsonProjection.cs` | `data.json` projection from snapshots | [plan-008](../campaign-plan-008-immutable-sensor-snapshot-and.md); `3a31eb59` |
| `LibreHardwareMonitor.Windows.Forms/Utilities/HttpListenerDispatchService.cs` | Bounded HTTP listener dispatch | [plan-009](../campaign-plan-009-http-listener-dispatch-service.md); `b510f47d` |
| `LibreHardwareMonitor.Windows.Forms/Utilities/LoggerClock.cs` | Monotonic cadence and refreshable local time for CSV writes | [CSV clock recovery](../features/feature-csv-clock-recovery.md); `795847fc` |
| `LibreHardwareMonitor.Windows.Forms/Utilities/RuntimePaths.cs` | Managed data-root and startup-task resolution | [local release system](../features/feature-local-release-system.md); `9b1eb527` |
| `LibreHardwareMonitor.Windows.Forms/Utilities/PawnIoInstallerLease.cs` | Serialized PawnIO installer extraction | same; `9b1eb527` |
| `LibreHardwareMonitor.Windows.Forms/Utilities/DesktopShell.cs` | Opens the web dashboard and the log folder without administrator rights | [navigation packet](../features/feature-native-ui-modernization.md#navigation-packet) |
| `LibreHardwareMonitor.Windows.Forms/Utilities/ReleaseSmoke.cs` | Candidate smoke entry point | [release packaging](../features/feature-release-packaging.md); `c733e891` |
<!-- ledger:fork-only:end -->

## 5. Fork-only areas

| Area | Purpose | Record |
|---|---|---|
| `AGENTS.md` | Contributor and agent rules, spec-first workflow | itself |
| `Directory.Packages.props` | Central package management; the single place NuGet versions are pinned. Equal to upstream's pins at `422a1503` for every package both use. `BlackSharp.Hardware.*` must stay at 1.0.4 or later and `System.*` at 11.0.1 or later, because earlier builds have known defects. | `3f5b59d7`, both sync specs, [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21), [2026-12-28 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-28), [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| `LibreHardwareMonitor.Avalonia/Directory.Packages.props` | Opts upstream's otherwise unchanged Avalonia application out of central package management | [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21) |
| `sq-app.json` | Machine-verified application record for SND-DESK (paths and consumers only; versions are read from `release.json` and Git) | [local release system](../features/feature-local-release-system.md) |
| `live-tracker.md` | Campaign tracker, agent-level completion only | [campaign control plane](campaign-control-plane.md) |
| `.github/workflows` | Two non-deploying hosted workflows that delegate to the gate runner | [gate runner](../../eng/ci/README.md) |
| `.codex/skills` | Gate definitions (`project.toml`) and the planning contract | [gate runner](../../eng/ci/README.md) |
| `dashboard` | Dashboard source, fixtures, and Node tests embedded by the Windows project | [dashboard README](../../dashboard/README.md), [dashboard extraction](dashboard-extraction.md) |
| `docs` | Feature specs, architecture, campaign records, reviews | [docs README](../README.md) |
| `eng` | Guarded build-output cleanup and the non-deploying CI gate runner with its tests | [gate runner](../../eng/ci/README.md) |
| `ops/candidate` | External candidate creation, validation, and executable identity | [release packaging](../features/feature-release-packaging.md) |
| `ops/deploy/snd-desk` | SND-DESK local publish, promotion, rollback, and launcher tooling | [local release system](../features/feature-local-release-system.md) |
| `ops/live-verification` | Read-only manifest-driven live-state verifier | [live state verification](../features/feature-live-state-verification.md) |
| `ops/log-analysis` | Read-only report on what a log captured | [operator utilities](../features/feature-host-operator-utilities.md#log-evidence-contract) |
| `ops/log-management` | Host log archive and retention package | [host log management](../features/feature-host-log-management.md) |
| `LibreHardwareMonitor.Tests` | Library, Application, Contracts, and Attended suites, fixtures, and the solution filter | [plan-006](../campaign-plan-006-verification-suite-boundaries.md) |
| `experiments/avalonia-fixture-explorer` | Fixture-only, non-shipping Avalonia spike | [Avalonia fixture explorer](../features/feature-avalonia-fixture-sensor-explorer.md) |
| `scripts` | Campaign planner, task runtime, and analysis tooling | [campaign playbook](../campaign-playbook.md) |
| `agents`, `data/plans` | Immutable campaign agent packets and plan JSON | [campaign control plane](campaign-control-plane.md) |

## 6. Upstream changes deliberately not adopted

| Upstream change | Decision | Record |
|---|---|---|
| `677a3a56` "Report raw sensor value for Data and SmallData in Bytes" (#2533, 2026-09-29) | Not adopted. `Data` stays GB and `SmallData` MB across native display, CSV, `data.json`, Prometheus, history, and saved selections. Adopting bytes needs a versioned compatibility and migration specification. The seven `declined` rows above plus the `ISensor.cs`, `UnitManager.cs`, `SensorNode.cs`, and `SensorGadget.cs` rows carry this decision. | [2026-10-19 sync](../features/feature-upstream-sync-2026-10-19.md) |
| Upstream GitHub sponsorship, Dependabot, and release workflows | Removed; the fork runs only non-deploying hosted gates and never publishes the upstream NuGet package. | `64898466`, [gate runner](../../eng/ci/README.md) |
| Upstream `HttpServer` named floating-point serializer (2026-07-25 range) | Fork side kept: non-finite sensor values serialize as null, which the external `data.json` contract requires. | [2026-07-25 sync](../features/feature-upstream-sync-2026-07-25.md) |
| HAWK as the default kernel driver (`e96bbe31`, #2666, 2026-12-09) | Available under `Hardware > Hardware Driver`, never selected by default. Existing installations run on PawnIO, and upstream issue 2702 is open. | [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21) |
| DDR5 power chip telemetry in `BlackSharp.Hardware.Memory` (`e96bbe31`) | Turned off. It writes to any device at SMBus address `0x40`, `0x48` or `0x60` plus the slot; on SND-DESK the device at `0x61` is not a power chip. | [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21) |
| `net11.0` library target (`c2fc6528`, #2630) | Not adopted while `global.json` pins the .NET 10 SDK for both machines and the hosted gates. `net8.0` and `net9.0` were dropped with upstream. | [2026-12-21 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-21) |
| Upstream `global.json` (`c1b6a530`, 2026-12-24): SDK 11.0.100 with `latestMajor` | Not adopted. The fork keeps its own pin on the .NET 10 SDK with latest-patch roll-forward, so a newer major SDK on one machine cannot change what a candidate is built with. | [2026-12-28 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2026-12-28) |
| Upstream in-place `Model` enum insertions | New members appended at the end of the enum so numeric values stay stable. | both sync specs |
| Windows Storage Spaces monitoring (`ba9a4df0`, #2541, 2026-12-29) | Not adopted. It reads pools over WMI while the storage tree is built and, where a pool exists, every five seconds. It reports sizes in bytes and rebuilds the storage tree outside `StorageGroupLifecycle`. Adopting it needs a feature specification. `SensorType.Health` and `HardwareType.StorageSpaces` are absent with it. SND-DESK has no pool. | [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| Upstream's hibernation and tree fix (`e852408c`, #2735, 2026-12-30) | Fork side kept. The fork already changes the tree, tray and gadget on the UI thread and resets hardware off it after a resume. Upstream's three-second wait before that reset and its pause of the update timer during suspend are not taken. | [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |
| Status codes of upstream `0e0efd2d` (#2733, 2026-12-30) | Not adopted. A method other than GET or POST still answers 404, and a refused sensor read still answers 200 with `"result":"fail"`. The wire contract tests pin both. | [2027-01-01 sync](../features/feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01) |

## 7. Whitespace, line-ending, and byte-order-mark differences

These rows change no code. They came from merge resolutions and editor saves
and are recorded so a reviewer does not mistake them for behavior. They are not
normalized here because that would touch product files without a behavioral
reason.

| Path | Difference |
|---|---|
| `LibreHardwareMonitorLib/Hardware/Gpu/NvidiaGpu.cs` | leading byte-order mark dropped (plus real changes) |
| `LibreHardwareMonitorLib/Hardware/Storage/StorageGroup.cs` | leading byte-order mark dropped (plus real changes) |
| `LibreHardwareMonitor.Windows.Forms/Utilities/Logger.cs` | leading byte-order mark dropped (plus real changes) |
| `LibreHardwareMonitorLib/LibreHardwareMonitorLib.csproj` | leading byte-order mark dropped (plus real changes) |
| `LibreHardwareMonitor.sln` | leading byte-order mark dropped (plus real changes) |
| `README.md` | leading byte-order mark dropped (plus the banner) |

## Verification

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File eng\ci\tests\Test-UpstreamDivergenceLedger.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File eng\ci\Test-LhmCiGates.ps1 -Filter Test-UpstreamDivergenceLedger
powershell.exe -NoProfile -ExecutionPolicy Bypass -File eng\ci\Invoke-LhmGates.ps1 -Gate upstream-divergence
```

The check reads the pinned base from this file, lists every upstream-owned path
that differs from it in the working tree and every fork-only file added inside
the inherited product roots, and compares both lists with the paths named
between the ledger markers. It runs under Windows PowerShell 5.1 and
PowerShell 7 and requires the base commit object. The hosted workflow fetches
full history and runs the separate `upstream-divergence` gate; the
self-referential `ci-gates` suite remains excluded from `-All`.

New files must be staged before checking; existence is checked against the
tracked working tree so documented additions can pass before their first commit.

Acceptance: both PowerShell engines must accept a complete documented fixture
and a documented staged addition,
and reject a nonexistent base, a shallow clone missing the base, an undocumented
upstream change, and an undocumented fork-only product file. Runner and workflow
tests must keep this gate included and the checkout configured for full history.

Verification log:

- 2026-10-27: ledger written at fork head `4e4f1be7` against base `3f118427`;
  112 upstream-owned rows (74 modified, 32 deleted, 6 moved) and 32 fork-only
  files inside product roots; the check passed under both engines with the
  fetched `upstream/master` merge-base equal to the pinned base.
- 2026-10-27, second pass: the check now also requires every fork-only file
  added inside the inherited product roots to be listed (32 of 32 listed); the
  `EmbeddedController.cs` and `Identification.cs` merge attributions were
  corrected to `93bd9704` from `git blame`; both engines pass.
- 2026-10-27, review follow-up: nonexistent-base and shallow-clone fixtures
  reproduced an exit-zero skip. Both now fail; the standalone gate is included
  in `-All`, with full history in the hosted checkout. The complete `eng/ci`
  suite passes 122 assertions under each PowerShell engine, with two optional
  PyYAML skips; the dedicated gate also passes both verification steps.
- 2026-10-27, SND-HOST integration: added the recovered `LoggerClock.cs` row
  and clock-recovery ownership for `Logger.cs`. A staged-file regression exposed
  the old HEAD-only existence check; the gate now uses the tracked working tree.
  Both engine suites pass 124 assertions with the same two PyYAML skips.
- 2026-12-21: base moved to `ca275536`. Rows for `LpcIO.cs`, `LpcPort.cs` and
  `Identification.cs` ended because those files equal upstream again; rows for
  `MemoryGroup.cs` and `DimmSensorCompatibility.cs` were added.

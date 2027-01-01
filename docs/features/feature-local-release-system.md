# Feature Spec: Local Release and Runtime Separation

The SND-DESK public command accepts `librehw /?` or `librehw --help` in CMD and PowerShell. Help prints before RunW or LibreHardwareMonitor starts.

**Machine scope:** production/live paths are SND-DESK only. Deployment and
launcher actions fail closed to `snd-desk`; the non-live fixture is intentionally
peer-safe under isolated temporary roots. Do not treat these paths, tasks,
users, or runtime state as SND-HOST instructions.

**Status:** the local release and launcher system is installed on SND-DESK.
Read the [machine matrix](../README.md#current-installations) and deployment
`release.json` / `rollback/release.json` for current identities. The dated
verification records below establish only the revisions and observations they
name; refresh live health and launcher convergence before operational writes.
Source delivery and candidate verification do not authorize promotion.

Current Data/Bin authority is persisted `SEV_LOCAL_DATA` / `SEV_LOCAL_BIN`
(User, then Machine, then Process), with recursive expansion of `%...%`
templates. The app-owned `librehw` launcher is the sole activation authority.
Completed migrations and their dated evidence are retained below.
**Updated:** 2026-12-22

## Problem

Before this release, Libre Hardware Monitor was launched from disposable
repository build output:

- `E:\SQ_HQ\u-programs\bin\librehw.cmd` delegates to
  `E:\UserProfile\script-data\Start-LibreHardwareMonitor.ps1`;
- that script targets
  `bin\Debug\net10.0-windows\LibreHardwareMonitor.Windows.Forms.exe`;
- both live scheduled tasks target the corresponding nested Release path.

The build tree was also mutable runtime storage. Settings and backups followed
the executable path, while CSV logs used the executable base directory. The
Release directory accumulated 3,361 CSV files totalling 9,058,052,916 bytes.
Normal builds, live state, startup ownership, and deployment were therefore
coupled.

## Goals

- Keep `librehw.cmd` as the permanent public command under `%SEV_LOCAL_BIN%`.
- Run one fixed, shallow installed EXE rather than a Debug/Release build output.
- Publish the local net10 x64 app as one framework-dependent EXE.
- Keep config, backups, and CSV logs under the dedicated machine-local
  `%SEV_LOCAL_DATA%\LibreHardwareMonitor` root.
- Provide manifest-backed promotion, exactly one rollback slot, and bounded
  retention.
- Converge the launcher, no-UAC task, logon start, shortcuts, and process checks
  on the same installed path.
- Keep source builds and both target-framework verification independent of the
  live runtime.

## Non-goals

- MSI/MSIX, system-wide installation, automatic internet updates, or a package
  feed.
- Deploying net472 locally; it remains a compatibility build gate.
- Retaining an unbounded release/package history.
- Deleting or archiving the existing 9 GB log store during release cutover. A
  later, separately accepted repository-output cleanup preserved it outside the
  repository; the bounded 2026-08-15 relocation keeps that payload intact.
- Force-stopping an unknown or path-mismatched process.
- Changing the existing managed tray-toggle/foreground restoration behavior.

## Baseline evidence before implementation

- At discovery,
  `LibreHardwareMonitor.Windows.Forms/LibreHardwareMonitor.Windows.Forms.csproj`
  declared `WinExe`, targeted `net472;net10.0-windows`, and forced normal output
  under `..\bin\$(Configuration)\`.
- `LibreHardwareMonitor.Windows.Forms/Program.cs` required four managed
  DLLs to exist physically beside the EXE.
- `LibreHardwareMonitor.Windows.Forms/UI/MainForm.cs` loaded/saved settings
  beside the EXE and used the process working directory for PawnIO extraction.
- `LibreHardwareMonitor.Windows.Forms/Utilities/Logger.cs` used the EXE base
  directory for CSV logs.
- `StartupManager` compared and registered the exact executable path, including
  a scheduler-root task.
- CI built and uploaded raw `bin/Release` directories.
- The Debug and Release config files materially differed: 7,051 bytes versus
  30,554 bytes with different SHA-256 hashes. First migration could not infer
  authority from name or modification time.
- Live startup ownership was split:
  - `\LibreHardwareMonitor` was the scheduler-root logon task and most recently
    returned `0xC0000005`;
  - `\SevGrp\AdminTask\LibreHW-No-UAC` was the managed on-demand elevated task
    and most recently returned `0x40010004`;
  - both named the nested Release executable.
- The required .NET 10 Windows Desktop runtime was present on `snd-desk`
  (`Microsoft.WindowsDesktop.App 10.0.10`).

## Selected release shape

### Stable runtime

```text
E:\Monitoring\LibreHW\
├─ Runtime\
│  ├─ LibreHardwareMonitor.Windows.Forms.exe
│  ├─ release.json
│  ├─ librehw.runtime.json
│  └─ rollback\
│     ├─ LibreHardwareMonitor.Windows.Forms.exe
│     └─ release.json
└─ Scripts\
   └─ Start-LibreHardwareMonitor.ps1
```

The fixed process path is:

```text
E:\Monitoring\LibreHW\Runtime\LibreHardwareMonitor.Windows.Forms.exe
```

There are no version-named live directories and no package cache. Promotion
retains only the current and immediately previous verified payload. The
`rollback` directory is empty after the first install and holds one verified
EXE/manifest pair after a later successful promotion.

The runtime remains shallow and release-owned, while the sibling `Scripts`
directory holds the source-controlled launcher outside the closed runtime
inventory. The earlier data-root relocation did not move, copy, or republish
the application payload; the later guarded runtime-root migration does.

### Mutable data

```text
%SEV_LOCAL_DATA%\LibreHardwareMonitor\
├─ LibreHardwareMonitor.Windows.Forms.config
├─ LibreHardwareMonitor.Windows.Forms.config.backup
└─ logs\
   └─ LibreHardwareMonitorLog-*.csv
```

Deploy scripts resolve that root from persisted `SEV_LOCAL_DATA` at User, then
Machine, then Process scope. They must not prefer inherited Process `sqdata` or
`sqbin`: a long-lived agent can keep the pre-cutover values after User/Machine
already name SevLocal. The installed runtime JSON still stores an expanded
absolute `dataRoot` because the app requires a filesystem path. The app
resolves that runtime configuration first, then an explicit Libre Hardware
Monitor data-root override, then falls back to executable-adjacent storage.
Ambient `%sqdata%` remains not application authority because other hosts and
shells may bind it to unrelated state.

### Public launcher

`%SEV_LOCAL_BIN%\librehw.cmd` remains the public command. Its canonical source
invokes the installed, receipted `%SEV_LOCAL_BIN%\runw\runw.exe` with
`/wait /quiet /cwd:-`,
starts the app-owned
`Start-LibreHardwareMonitor.ps1` through Windows PowerShell 5.1, forwards all
arguments, and returns the helper's exit code. The host is pinned to
`%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe`; ambient command
search is not launcher authority. It does not use `start`, so a
caller can observe activation failure instead of receiving an asynchronous
success. The PowerShell helper owns the bounded launch mutex, stable
EXE/working-directory checks, managed-task start, and existing-window
tray-toggle/foreground restoration.

No SoleX target or command participates in LibreHW launch or activation.
`Retire-LibreHardwareMonitorSoleXIntegration.ps1` owns the completed transition,
its recovery packet, and idempotent Plan/Apply/Validate proof.

`Sync-LibreHardwareMonitorLauncher.ps1` is the continuing convergence owner.
`Plan` and `Validate` report source, deployed-artifact, receipt, and managed-task
drift without mutation. `Apply` first requires the installed known-folder v2
identity for `snd-desk`, validates but never recreates the existing managed
task, validates the installed central RunW bytes against
`%SEV_LOCAL_DATA%\RunW\install-receipt-v2-1.3.1-1125451-repair-20261002.json`, and transactionally replaces only the
app relay and public CMD. RunW is an authority dependency, not an app-vendored
deployment or rollback target. The convergence tool retains a typed v2 receipt
and exact two-file rollback packet under
`%SEV_LOCAL_DATA%\LibreHardwareMonitor\launcher-convergence`.
The newest five packets are retained, while the packet referenced by the
active receipt is protected during cleanup. Non-live fixture mode accepts only
explicit paths below the OS temporary root.

### SevLocal env-var current roots — 2026-09-01

After the machine SevLocal cutover, current Data/Bin production paths are no
longer drive-letter constants. Deploy scripts resolve `SEV_LOCAL_DATA` and
`SEV_LOCAL_BIN` from persisted User, then Machine, then Process scope, and
join `LibreHardwareMonitor` / `librehw.cmd` / `runw\runw.exe`. Inherited
Process `sqdata` / `sqbin` are not authority because a long-lived agent can
keep pre-cutover values. Canonical `librehw.cmd` stores
`%SEV_LOCAL_BIN%\runw\runw.exe`. The app still requires an expanded absolute
`dataRoot` in `librehw.runtime.json`.

Since the 2026-09-01 DevHome storage-role work, the persisted values are
`REG_EXPAND_SZ` templates chained through other persisted variables
(`SEV_LOCAL_DATA = %SEV_LOCAL_ROOT%\Data`,
`SEV_LOCAL_ROOT = %MACHINE_TOOLS_ROOT%SevLocal`), and
`[Environment]::GetEnvironmentVariable` returns User/Machine values
unexpanded. `Get-LhmPersistedEnvironmentValue` and the canonical launcher
therefore expand persisted `%...%` references recursively against the same
User, then Machine, then Process order. Token values substitute verbatim so a
trailing separator in a drive root such as `E:\` survives; unresolvable or
cyclic references fail closed. `Get-LhmRequiredEnvironmentRoot` additionally
requires the resolved root to be an absolute path to an existing directory.

A 2026-09-01 identity-gated pointer
repair retargeted the live runtime JSON and installed launcher; recovery
copies are under
`%SEV_LOCAL_DATA%\LibreHardwareMonitor\release-recovery\sevlocal-env-pointer-20260901`.
The same day's RunW root relocation wrote
`%SEV_LOCAL_DATA%\RunW\install-receipt-v2-1.3.1-b5cda6d-relocated.json`
(`Operation=Relocated`) without changing launcher bytes or alias targets.
Launcher convergence accepts Applied or Relocated RunW v2 receipts. The same
session's identity-verified Apply wrote the canonical public shim
(`%SEV_LOCAL_BIN%\runw\runw.exe`) and a current
`sq.librehw.launcher-convergence.v2` receipt. Validate then returned PASS.

### Data-root relocation compatibility island — 2026-08-15

The pre-activation handoff keeps the install and public-launch chain fixed while
changing only authoritative mutable-data selection:

```text
E:\SQ_HQ\u-programs\bin\librehw.cmd
  -> E:\UserProfile\script-data\Start-LibreHardwareMonitor.ps1
  -> \SevGrp\AdminTask\LibreHW-No-UAC
  -> E:\SQ_HQ\Monitoring\LibreHW\LibreHardwareMonitor.Windows.Forms.exe

Authoritative data -> E:\Data\LibreHardwareMonitor
```

The mutable payload has already been moved normally to the new data root and
the previous `E:\SQ_HQ\sqprofile\sqdata\LibreHardwareMonitor` root is absent.
The live runtime descriptor now selects `E:\Data\LibreHardwareMonitor`; the
existing managed task is enabled and running from the retained stable install
root. The public shim and pre-stable recovery packet remain byte-identical.

`Relocate-LibreHardwareMonitorDataRoot.ps1` is the single production transition
entry point. It requires verified `snd-desk` identity, the exact three roots and
compatibility launcher/shim paths, normal non-reparse boundaries, an existing
installed release, the exact managed-task contract, and the existing
manifest-only pre-stable packet. First convergence requires the task disabled;
validated recovery and already-converged states are resumable. Before changing
anything it atomically
persists a bounded packet under
`E:\Data\LibreHardwareMonitor\release-recovery\data-root-relocation` containing
only the old runtime config, launcher, task definition, and recovery manifest.
It never copies application or data payloads and never rewrites or removes the
pre-stable packet.

Runtime config and canonical launcher deployment use same-directory temporary
files plus rename/readback. Only after config, launcher, shim, task, and recovery
readback does the script enable and start the existing task. Acceptance then
requires one exact installed process, the new data-root descriptor, and HTTP
health. A pre-activation failure leaves the task disabled and the recovery
packet intact; a rerun resumes without rewriting that packet. The public shim
hash must remain unchanged throughout.

### Runtime-root retirement — 2026-08-16

`Move-LibreHardwareMonitorRuntimeRoot.ps1` is the only production entry point
for retiring the compatibility runtime and launcher roots. Production paths are
fixed to:

```text
E:\SQ_HQ\Monitoring\LibreHW                    old runtime
E:\UserProfile\script-data\Start-LibreHardwareMonitor.ps1
                                                   old launcher
E:\Monitoring\LibreHW\Runtime                  new runtime
E:\Monitoring\LibreHW\Scripts\Start-LibreHardwareMonitor.ps1
                                                   new launcher
E:\Bin\librehw.cmd                              public command
```

The operation requires exact installed DevMesh v2 identity, the accepted
legacy runtime/launcher/shim hashes, the closed runtime inventory, runtime data
descriptor, and managed-task contract. It snapshots the old launcher, shim,
and task plus a bounded manifest under
`E:\Data\LibreHardwareMonitor\release-recovery\runtime-root-relocation`, copies
and verifies the runtime in a same-parent staging directory, stops only the
exact old process, rebinds the launcher/shim/task, and requires one exact new
process plus HTTP health. Pre-activation failure restores the task and shim,
removes the new target, and restarts the old runtime. Only accepted activation
permits deletion of the two old leaves and their now-empty compatibility
parents.

The non-live suite covers a complete move and an injected post-binding failure
with byte-for-byte task/shim rollback. `Plan` is report-only, `Apply` is the
guarded transition, and `Validate` proves the final path/task/process contract.
That one-time historical migration generator remains evidence of the then-
accepted sibling app-vendored HideLaunch transition and still fails closed on
its own authority contract. It is not current public-shim generator authority
and cannot regenerate the central-RunW shim; continuing convergence belongs to
`Sync-LibreHardwareMonitorLauncher.ps1`.

## Package decision

The selected local package is:

- target framework: `net10.0-windows`;
- runtime: `win-x64`;
- framework-dependent;
- single-file;
- not trimmed;
- native libraries included for self-extraction;
- no legacy binding-redirect sidecar for net10;
- no XML documentation sidecar;
- no PDB in the installed payload.

Isolated probes produced:

| Package | Files | Bytes |
|---|---:|---:|
| Framework-dependent multi-file | 33 | 11,219,682 |
| Framework-dependent single-file, default | 5 | 11,268,827 |
| Framework-dependent single-file, selected settings | 1 | 10,787,318 |
| Self-contained multi-file | 487 | 189,842,439 |
| Self-contained single-file, selected settings | 1 | 183,097,837 |

The one-file probe used:

```powershell
dotnet publish LibreHardwareMonitor.Windows.Forms\LibreHardwareMonitor.Windows.Forms.csproj `
  -c Release -f net10.0-windows -r win-x64 -p:Platform=x64 `
  --self-contained false -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:AutoGenerateBindingRedirects=false `
  -p:GenerateDocumentationFile=false `
  -p:PublishTrimmed=false `
  -p:DebugType=None -p:DebugSymbols=false `
  -p:OutputPath=<isolated-build>\ `
  --artifacts-path <isolated-artifacts> `
  -o <candidate>
```

An explicit `OutputPath` is required because the project overrides normal
output into the repository's shared `bin` tree.

## Source behavior

### Single-file startup

- Retain the user-friendly physical companion-file check for net472.
- Do not require physical managed DLLs for modern .NET single-file publish;
  assembly loading is the authority.
- Keep trimming disabled until a separately evidenced trimming contract exists.

### Data root

- Resolve and create the selected data and log directories before loading
  settings or starting logging.
- Preserve the existing settings filename and atomic backup/write semantics.
- A missing explicit/machine data root falls back to executable-adjacent paths.
- Log-management tooling receives the selected `logs` directory explicitly.
- PawnIO temporary extraction and relative gadget-image behavior must no longer
  depend on an arbitrary shell working directory.

### Startup and single-instance ownership

- `\SevGrp\AdminTask\LibreHW-No-UAC` is the sole managed elevated start owner on
  `snd-desk`; it supports the intended logon and on-demand starts.
- Managed installations hide the in-app `Run On Windows Startup` checkbox because
  deployment tooling owns the permanent task. Automatic startup is active when
  that task and its single enabled logon trigger are enabled; the checkbox is not
  a second startup authority.
- The task action and working directory name the stable runtime.
- A non-zero process exit receives at most three restart attempts at one-minute
  intervals. This restores monitoring after a transient native-provider crash
  without creating an unbounded restart loop.
- The task starts the app with priority 4, the normal class. Task Scheduler's
  own default is 7: below-normal processor priority, low I/O priority and low
  memory priority. Under load that cost rows and held up the other programs at
  the [lock for the PSU](feature-memory-ui-reliability.md#shared-corsair-psu-lock-wait-2027-01-01).
  Each promotion registers the task again, so the priority takes effect with
  the next one. The validators do not compare it.
- The app must not recreate a scheduler-root task under this managed install.
- The duplicate root `\LibreHardwareMonitor` task is retired only after the
  managed task and logon behavior pass.
- The finalizer fingerprints the discovered root task's current repository-build
  path and can preserve an already-absent Start Menu shortcut as an explicit
  absence record. It still refuses task shape, principal, trigger, or path drift.
- The managed task stores `%MACHINE_TOOLS_ROOT%\` instead of a drive, and its
  account by SID. Every validator expands the path and compares the account by
  SID, so a drive or computer-name change does not invalidate the task. Before
  2026-12-28 they accepted only the name `SND-DESK\Sev`, which blocked launcher
  convergence after the computer was renamed on 15 December.
- Release acceptance proves one PID and the exact installed process path.

## Build and manifest contract

The source-controlled publish entry point:

1. refuses a dirty source release by default;
2. runs the repository's .NET tests and both x64 Release target builds;
3. publishes into an isolated temporary build/artifact root, never the live
   directory;
4. verifies that the candidate contains exactly one EXE;
5. reads the built file/product version and commit;
6. calculates SHA-256;
7. emits a bounded release manifest with schema, release ID, commit, version,
   framework, runtime, self-contained flag, timestamp, and hash.

The manifest never authorizes deleting files outside the fixed current and
rollback payload slots.

### Stage one local test release

Review and commit the intended source first. Invoke the publisher once with a
new external candidate directory, for example:

```powershell
.\ops\deploy\snd-desk\Publish-LibreHardwareMonitor.ps1 `
  -CandidateDirectory 'E:\Monitoring\LibreHW\Candidates\local-test-<commit>'
```

The publisher owns the three test suites, both compatibility build gates, and
the single-file publish. Do not duplicate those gates with preliminary builds.
Tool discovery selects the first `git` and `dotnet` application on PATH, so
duplicate application paths do not become an invalid command array.
It retains one candidate EXE plus `release.json` and removes its temporary
build outputs. One release invocation still performs those required internal
compilations; no skip-build or skip-verification switch exists.

Validate the manifest/hash and exact two-file candidate shape with
`Read-LhmReleasePayload -RequireCandidateShape` from
`LhmLocalRelease.Common.ps1`. The manifest commit must equal the clean source
commit used for publication. Installer preflight can then run without promotion:

```powershell
.\ops\deploy\snd-desk\Install-LibreHardwareMonitorRelease.ps1 `
  -CandidateDirectory 'E:\Monitoring\LibreHW\Candidates\local-test-<commit>' `
  -AllowStopExactProcess -WhatIf
```

`-WhatIf` leaves the running application and installed payloads intact.
Launch through `librehw` only after a separately authorized guarded promotion;
do not launch a candidate directly into the active hardware/settings session.
The runtime and its one rollback slot remain separate from staged candidates.

Verification on 2026-09-11: independent review accepted the staging commands
and scalar tool-discovery fix. PowerShell 7.6.6 and Windows PowerShell 5.1 both
parsed the publisher without errors, selected one Git application from two
PATH matches, and successfully invoked the selected Git and .NET SDK. The
guarded repository cleanup removed 1,643 generated files (1,427,399,207 bytes)
from 16 output roots; runtime and rollback payload hashes remained valid.

## Promotion and rollback contract

- Before a machine mutation, run
  `common_dev\v2\Test-LocalMachineIdentity.ps1` under `LocalApplicationData` and require `VERIFIED` for `snd-desk`.
- Preflight the .NET 10 Windows Desktop runtime, candidate manifest/hash,
  install/data roots, task namespace, and exact process identity.
- First migration requires an explicit Debug-or-Release config source. Copy it
  to a temporary file under the data root, verify length/hash, then rename it
  into place. Never infer authority from modification time.
- Stage the candidate on the same volume as the install root.
- Persist and flush a bounded transaction journal before replacing current or
  rollback payloads. An interrupted operation repairs from that journal before
  accepting another promotion.
- Keep launcher/task snapshots durable in the transaction journal before the
  first launcher/task mutation. On first install, after activation and health
  acceptance, copy those snapshots into a separately bounded, strictly
  validated pre-stable recovery packet before committing/removing the
  transaction journal. A pre-packet interruption repairs from the journal.
  Recovery manifests never authorize paths, task XML, launchers, or shortcuts
  outside their source-pinned contracts.
- By default, refuse activation while Libre Hardware Monitor is running.
  Any active-stop mode targets only the confirmed exact process.
- Copy the journaled current EXE/manifest into `rollback`, then copy and verify
  the staged candidate/manifest in the fixed current slots. The durable journal
  repairs any interruption across the multi-file replacement.
- Start through the managed task and verify health.
- Accept an activation timeout of 5 to 120 seconds, the launcher's own limit.
  Promotion, rollback and cutover refuse a longer one before they change
  anything. Until 2026-12-22 they took up to 300 seconds and failed only in the
  launcher, with the task, runtime and rollback slot already replaced.
- On failed activation, stop only the exact failed candidate, restore the
  rollback pair, restart, and verify rollback health.
- A later successful promotion replaces the one old rollback pair; no older
  package is retained.
- Old build-directory config/log cleanup was a separate approved operation and
  is recorded in `docs/architecture/repository-build-output-cleanup.md`.

## First-install proof — 2026-07-25

The first install selected the existing Release config explicitly because it
has the dashboard, logging, listener, and start-minimized settings needed by
the health contract. The smaller Debug config does not enable the web server.

- Release:
  `0.9.6_fd4d238-dirty.2026-07-25-fd4d23854fb5-20260725T163201Z`
- Installed EXE SHA-256:
  `597dd221c58684ff3c25ba79233e0e4856521bb2a421451faf83b2702d979cd3`
- Config source SHA-256:
  `68d83c865af307d558d09730ab469ae5fd5205c0352a06c68d25ff49dd841496`
- One exact stable process passed HTTP `data.json` with status 200 and a
  populated `SND-DESK` hardware tree.
- The native window was responding and exposed populated tree/menu/scrollbar
  controls through UI Automation.
- A new CSV appeared under the then-selected `sqdata` log directory.
- The 3,361 existing Release-tree CSV files (9,058,052,916 bytes) remained
  untouched during installation. The later accepted cleanup moved them,
  unchanged and collision-isolated, under
  `E:\Data\LibreHardwareMonitor\historical\pre-stable-repo-build-output-2026-07-25`.
- The public command still resolves to the unchanged `librehw.cmd`; an
  elevated invocation restored the existing stable process without creating a
  duplicate.
- The final cleanup gate caught and fixed a Windows PowerShell 5.1
  scalar-`Count` incompatibility in the delegated launcher's existing-process
  enumeration. The non-live suite now executes `-ValidateScriptOnly` through
  the same Windows PowerShell host used by `librehw.cmd`.
- The pre-stable launcher/task recovery packet validated successfully before
  cleanup. It is now historical audit evidence because its Debug/Release
  payloads were intentionally removed.
- The normal-user `librehw.cmd` foreground check was accepted. Both Start Menu
  shortcuts now target the unchanged public command, the exact duplicate
  scheduler-root task is absent, and the managed task is the sole startup
  owner.
- Both bounded recovery packets validated after finalization. Their old startup
  restore entry points now fail closed before mutation; installed stable
  rollback remains supported. No launcher helper remains after foreground
  restoration.

## Zero-process launcher follow-up — 2026-07-28

An identity-verified `snd-desk` re-smoke found that Windows PowerShell 5.1
StrictMode rejected `$entries.Process` when no Libre Hardware Monitor process
existed. That prevented the public wrapper from reaching the managed task in
the exact absent-process state it is meant to handle.

- The launcher now pipeline-projects process entries, so an empty query returns
  an empty array without a StrictMode member-enumeration failure.
- The release suite now forces an empty `Get-Process` result under Windows
  PowerShell 5.1 and requires `DetectedProcessCount : 0`.
- `-ValidateScriptOnly` inspects but does not enforce live executable ownership,
  so source verification remains non-mutating and can run on a peer whose own
  LibreHardwareMonitor process uses a different approved path. Normal launcher
  execution still fails closed on any path mismatch.
- Source and deployed launcher SHA-256 both are
  `068381618170282fdde593d41ed01d24d983d356d6841bb70780a07e0052be84`.
- Windows PowerShell 5.1 and PowerShell 7 `-ValidateScriptOnly` checks passed.
- Invoking the PATH-resolved `librehw` with no process started exact stable PID
  `46608` through `\SevGrp\AdminTask\LibreHW-No-UAC`; a repeated invocation
  retained that PID and foregrounded its visible window without a helper or
  duplicate.
- The live UI exposed 19 UI Automation descendants, the named `treeView` pane,
  two scrollbars, and the main menu. `data.json` returned HTTP 200.
- The same responding PID remained healthy after a 232-second dwell with no
  new Application 1000/1026 crash event. This is a launcher smoke, not closure
  of separate long-duration native GPU polling stability.

## Cross-host source verification — 2026-07-30

SND-HOST imported this SND-DESK-only workflow without touching production or
live paths. The fixture exercised install, restore, and cleanup behavior only
against isolated temporary roots in non-live mode; it did not publish a release
or invoke production task actions.

- `-ValidateScriptOnly` detected the existing SND-HOST process through its
  inspection-only path and did not reject that peer-approved executable.
- The fixture passed 12/12 failure-injection cases, 16/16 hostile recovery
  manifests, 12/12 hostile reparse cases, its Windows PowerShell 5.1 launcher
  checks, and cleanup compatibility.
- Non-elevated junction fixtures cover the same fail-before-touch reparse guards
  without requiring symbolic-link privilege.
- No SND-DESK path, task, launcher, configuration, or runtime state was
  materialized on SND-HOST.

## Managed-task restoration — 2026-08-03

The app was found stopped with `\SevGrp\AdminTask\LibreHW-No-UAC` entirely
absent (the whole `AdminTask` folder was gone). The last pre-gap CSV write was
2026-08-01 20:29; no register/update/delete events for the task appeared in the
last 400 Task Scheduler registration events, so the removal cause is
undetermined.

- Preflight passed before any mutation: identity `VERIFIED`/`snd-desk`,
  installed payload hash and manifest, runtime config, public shim hash, and
  deployed-vs-repo launcher hash all matched this contract.
- `Register-LhmManagedTask` recreated the task under one attended UAC consent:
  single Exec on the stable EXE/working directory, one `MSFT_TaskLogonTrigger`,
  Interactive/Highest principal, `IgnoreNew`, `StartWhenAvailable`, no hard
  terminate, `PT0S`.
- The unchanged shim/launcher chain then started one process through the task
  (last result `0x41301` running). `/`, `/data.json`, and `/metrics` all
  returned HTTP 200; `/data.json` retained the expected `Sensor` envelope. A
  new `LibreHardwareMonitorLog-2026-08-03.csv` appeared under the then-selected
  `sqdata` logs
  root. A repeated shim invocation kept the same PID with no duplicate.
- The separate `hardware-optimization` health-feed task was also absent from
  Task Scheduler on this date. Its definition lives outside this repository;
  the owning package must decide whether to recreate it against the dedicated
  `E:\Data\LibreHardwareMonitor\logs` directory or retire it. It was not
  recreated here.

## Rebuilt-profile deployment — 2026-08-14

An identity-verified `snd-desk` deployment started with no installed runtime,
launcher, managed task, or prior Libre Hardware Monitor data root. The source
was fast-forwarded from `librehw-host/main`; the local release workflow then
needed two bounded fixes before it could safely bootstrap that clean state.

- The machine verifier authority now uses the enrolled
  `OneDrive\Common\common_development\common_dev` path in both the installer
  and deployed launcher.
- First-install recovery accepts both legacy startup owners being absent and
  writes a manifest-only packet. It still rejects either asymmetric state.
  The non-live release suite covers both the ownerless success and asymmetric
  rejection.
- The final published and installed release is
  `0.9.6_e977e57.2026-08-14-e977e577ea13-20260814T205711Z`; its installed EXE
  SHA-256 is
  `e2ac66b3791dba60d77d297708056d5716e44ec596d63f1b778e950352f0fca8`.
- One exact-path process remained at the stable shallow runtime after repeated
  direct activation. The native window was visible and responsive
  with the named `treeView` pane, five menu items, and two scrollbars.
- `/`, `/data.json`, and `/metrics` returned HTTP 200. The data payload kept
  its `Sensor` envelope, metrics exposed 670 lines, and the new 1-second CSV
  grew from 142,535 to 149,240 bytes during the acceptance sample.
- The public `librehw.cmd` retained its required hash and used the app-owned
  launcher for a tray-hidden process; that path returned exit 0, restored the
  same PID, and created no duplicate.
- The canonical all-target gate passed 9/9 runnable targets. This included 370
  deterministic .NET tests passing with one intentional skip, both shipping
  framework builds, 75/75 Avalonia spike tests, dashboard checks, and the
  SND-DESK local-release fixture.

## Runtime-root retirement acceptance — 2026-08-16

- Source commit `9de2314dbe1a770153f6d254f3c3b01a96d4533f` passed the
  complete non-live local-release suite, including two runtime-root migration
  cases, and the canonical launcher passed `-ValidateScriptOnly` in PowerShell
  7.6.5 and Windows PowerShell 5.1.
- The installed DevMesh v2 verifier returned exactly one `VERIFIED` identity for
  `snd-desk` instance `ca96d510-7d87-4cec-8e1a-bd8fc3866903` before mutation.
  Live `Apply` and an independent `Validate` then returned `PASS`.
- One exact process runs from
  `E:\Monitoring\LibreHW\Runtime\LibreHardwareMonitor.Windows.Forms.exe`; the
  managed task uses that executable and working directory with
  Interactive/Highest, `IgnoreNew`, and `PT0S`. `data.json` returned HTTP 200
  and a new `LibreHardwareMonitorLog-2026-08-16-4.csv` grew under the dedicated
  data root.
- Repeated direct `E:\Bin\librehw.cmd` calls retained one PID and restored the
  visible `Libre Hardware Monitor - Sev IQ` window. Fresh
  PowerShell 7 and 5.1 sessions both resolve `librehw` to `E:\Bin\librehw.cmd`.
- The launcher authority uses the app-owned launcher directory and exact
  migrated executable. Tasks, services, running
  process paths, User/Machine environment, registry startup values, shortcuts,
  and managed live-file text contain no executable binding to `E:\SQ_HQ` or
  `E:\UserProfile`. The controlling Codex process retains one inherited stale
  pre-cutover PATH entry, which is not persistent and is absent from fresh
  shells.
- Both legacy roots are absent. The exact pre-migration launcher, shim, task,
  release ID, and hashes remain in the bounded recovery packet at
  `E:\Data\LibreHardwareMonitor\release-recovery\runtime-root-relocation`.

## Bounded crash-recovery hardening — 2026-08-22

- Libre Hardware Monitor and HWiNFO both terminated during an NVIDIA
  driver/NVML incident. Libre's Application 1026 stack ended in
  `NvmlDeviceGetPowerUsage`, its task returned `0xC0000005`, and the logon-only
  task left monitoring and HTTP down after the crash.
- Identity was reverified as `snd-desk` instance
  `ca96d510-7d87-4cec-8e1a-bd8fc3866903`. The installed executable still
  matched release `0.9.6_e977e57.2026-08-14-e977e577ea13-20260814T205711Z`
  and SHA-256
  `e2ac66b3791dba60d77d297708056d5716e44ec596d63f1b778e950352f0fca8`
  before task mutation.
- The exact managed task was re-registered with three one-minute restart
  attempts, `IgnoreNew`, no hard termination, and the unchanged executable and
  working directory. Its prior XML is retained at
  `E:\Data\LibreHardwareMonitor\release-recovery\managed-task-hardening-2026-08-22`.
- Exact stable PID `56392` then returned HTTP 200. `data.json` reached 148,829
  bytes with the `Sensor` root and `/metrics` reached 604 populated lines. No
  new Libre crash event appeared during the acceptance dwell.
- No firewall rule was added. HTTP.sys currently registers `HTTP://+:8085/`
  and authentication remains disabled, so intentional remote access is still
  gated on a separately selected listener/authentication/firewall boundary.
  The source fail-closed listener change is not present in this installed
  2026-08-14 binary and requires a separately authorized promotion.

## Wait-capable launcher convergence — updated 2026-08-31

- `ops/deploy/snd-desk/librehw.cmd` is now the canonical public-shim source.
  Its normalized expected deployment hash is
  `13a96605268b43dbf1052e837f15557ff655165c1e31ea936a1d30f452dbaee3`;
  the shared release validators and convergence tool use the same bytes. The
  historical runtime-migration generator remains intentionally separate.
- The convergence tool trusts only the installed
  `E:\Bin\runw\runw.exe`. Its RunW v2 authority receipt must self-bind to
  `E:\Data\RunW\install-receipt-v2-1.3.1-b5cda6d.json`, contain exactly one destination row
  for that canonical path, and match the destination hash plus artifact hash
  and length to the installed bytes. It also records the exact clean
  `b5cda6d` source commit, source root, artifact path, and version 1.3.1;
  recorded historical paths need not remain present. Mutable build output and
  source HEAD are not continuing launcher authority.
- Immutable legacy v2 receipts remain compatible only through their exact
  two-field destination row; current four-field rows require strict Boolean
  existence and conditional pre-state hash evidence. Other row shapes block.
- The convergence receipt is `sq.librehw.launcher-convergence.v2`. It records
  the central launcher path/hash and authority-receipt path/hash, while its
  managed targets and rollback manifest contain only the app relay and public
  CMD. A structurally valid v1 app-vendored receipt is recognized only as
  migration input: Plan reports drift and proposes v2, and it is never current.
- Fixture Apply is identity-gated before writes, stages and hashes both owned
  files, retains displaced files, and restores from a fixed in-memory
  plan after injected failures following each owned file and the receipt.
  Receipt validation rejects source, central-authority, managed-task,
  target-set, rollback ancestry, manifest, and backup tampering. Original and
  rollback failures are reported separately, retention is bounded, and both
  the managed-task fixture and central RunW bytes remain unchanged.
- The focused 25-case launcher-convergence suite passed in PowerShell 7 and
  Windows PowerShell 5.1. It uses only isolated OS-temp fixture roots.
- The 2026-08-31 live Plan was non-mutating: central RunW, its receipt, and the
  managed task were current with no blocker; the public shim and convergence
  receipt remained drifted. No LibreHW Apply ran. Identity-verified Apply,
  Validate, and attended absent/running/tray-hidden foreground smokes remain
  the promotion gate. The app relay retains its start-if-closed and tray
  restore/foreground behavior; the CMD does not use generic `/focus`.

## Historical live launcher Plan recheck — 2026-08-27

- The installed verifier returned `VERIFIED` for `snd-desk` instance
  `ca96d510-7d87-4cec-8e1a-bd8fc3866903`. One process still runs the accepted
  `e977e577` executable, and `/`, `/data.json`, and `/metrics` returned HTTP 200.
- The managed task still has the accepted action, working directory, and
  `IgnoreNew`, but its exported XML has no `RestartOnFailure`; the observed
  restart count is zero. The bounded three-attempt/PT1M contract has drifted.
- The then-current v1 `Sync-LibreHardwareMonitorLauncher.ps1 -Mode Plan` was
  non-mutating and returned `DRIFT`. Its blocking issues were the missing
  authority-pinned
  `D:\Development\System\launch-hidden-shim\bin\runw.exe` artifact and
  the managed-task contract mismatch. The runtime HideLaunch file is absent,
  the public shim is still the old asynchronous form, and the convergence
  receipt is not current.
- This evidence predates the v2 central-launcher implementation above. Current
  source no longer consumes the missing mutable build artifact or source HEAD,
  and the observed task drift remains relevant until an authorized recheck.

## Central-RunW v2 read-only Plan — 2026-08-28

- The source `Plan` performed no mutation, confirmed the installed central
  RunW and its authority receipt, reported the public-shim drift, recognized
  the existing exact v1 app-vendored receipt as migration input, and proposed
  `sq.librehw.launcher-convergence.v2`.
- Scheduled-task inspection returned `Access denied` in the current shell, so
  the Plan remained blocked and did not supersede the earlier task-contract
  finding. No Apply, file deployment, task change, or process action ran.

## Acceptance

- [x] `Get-Command librehw` resolves `%SEV_LOCAL_BIN%\librehw.cmd` in fresh
  PowerShell 7 and Windows PowerShell 5.1 sessions.
- [x] Publish emits exactly one framework-dependent x64 EXE and a separate
  bounded manifest.
- [x] The installed process path is the fixed shallow path.
- [x] Debug/Release builds and tests do not write into the installed runtime.
- [x] Config load/save and the generated backup stay under the selected
  data root.
- [x] New CSV logs appear only under the selected `logs` root.
- [x] Launcher promotion/repair and persistent settings/log writes reject
  reparse-point ancestors or leaves before touching an external target.
- [x] An explicit current config migrates with verified length/hash and retains
  listener, dashboard, logging, UI, and sensor settings.
- [x] A rebuilt-profile first install may record both legacy startup owners as
  absent; an asymmetric packet with only the launcher or only the task still
  fails closed.
- [x] `\SevGrp\AdminTask\LibreHW-No-UAC` owns on-demand and intended logon start,
  with the stable action/working directory.
- [x] The Start Menu/Desktop shortcut scan contains no legacy-root binding;
  public command entry points route through `%SEV_LOCAL_BIN%` rather than a
  repository `bin` tree.
- [x] The duplicate scheduler-root task is absent after accepted cutover.
- [x] Direct task, normal-user `librehw.cmd`, and repeated launcher calls
  converge on one process.
- [x] The managed-task source contract uses bounded restart-on-failure: three
  attempts at one-minute intervals, while `IgnoreNew` prevents duplicates.
- [ ] The live managed task matches that restart contract. The 2026-08-27
  read-only recheck observed restart count zero and no `RestartOnFailure` XML.
- [x] Canonical `librehw.cmd` uses the exact installed
  `%SEV_LOCAL_BIN%\runw\runw.exe` with `/wait /quiet /cwd:-`, pins the System32
  Windows PowerShell 5.1 host, forwards arguments, propagates non-zero status,
  and contains no asynchronous `start`, generic `/focus`, ambient host lookup,
  or recursive public-command dispatch.
- [x] Launcher convergence validates the central RunW receipt self path, exact
  destination row, hash, length, and installed bytes without mutable artifact
  or source-HEAD coupling; v1 receipts are migration input only.
- [x] Non-live launcher convergence covers drift reporting, identity-before-
  write, exact two-file deployment, task/central-launcher immutability,
  retained rollback, and restoration after an injected partial deployment in
  PowerShell 7 and Windows PowerShell 5.1.
- [ ] Identity-verified live Apply and Validate have deployed the new launcher
  chain and attended absent/running/tray-hidden smokes have accepted foreground
  behavior and status propagation.
- [x] Existing-window restore shows populated child controls and obtains
  foreground ownership from a normal unelevated shell without a lingering
  helper.
- [x] The actual Windows PowerShell 5.1 host used by `librehw.cmd` passes the
  process-enumeration compatibility check and restores a genuinely tray-hidden
  stable window through the public command.
- [x] Local `data.json` responds with HTTP 200 and valid JSON. Release identity
  is proven separately by the one exact installed process path plus the
  installed EXE hash and file/product version matching `release.json`;
  `data.json` retains its stable API compatibility version.
- [x] A deliberately invalid candidate cannot replace current, and a failed
  post-start check restores the last-known-good release.
- [x] No existing CSV log is deleted as part of release installation.
- [x] The later accepted cleanup preserves all 3,361 historical CSVs and three
  old config files outside the repo, then removes every ignored repo-local
  `bin`/`obj` tree and all 32 non-authoritative EXEs.
- [x] The non-live relocation fixture covers exact-path refusal, old-root
  presence refusal, junction refusal, bounded recovery validation and tamper
  rejection, pre-activation task disablement, resumability, and a byte-stable
  idempotent Windows PowerShell 5.1 rerun.
- [x] Production relocation readback proved the unchanged public shim, canonical
  compatibility launcher, enabled existing task, one exact stable process using
  `E:\Data\LibreHardwareMonitor`, HTTP 200 health, and a fresh CSV write. The
  deployed/canonical launcher SHA-256 was
  `8C71D3167F8DC212E9BF282F086F848CE0C80BC6BFDCFCDA3F15448EE7061096`;
  the public shim (`FE319AAB...0D73`) and immutable pre-stable recovery manifest
  (`3A9366E8...CE04`) were unchanged. The relocation recovery directory contains
  exactly the four bounded config/launcher/task/manifest files.
- [x] Runtime-root migration moved the verified payload and launcher into
  `E:\Monitoring\LibreHW`, rebound the task and launcher metadata, preserved the
  release/data contract, and removed `E:\SQ_HQ` and `E:\UserProfile` only after
  exact-process, HTTP, logging, and launcher acceptance passed.

## Verification

Repository gate:

```powershell
dotnet test LibreHardwareMonitor.Tests\LibreHardwareMonitor.Tests.slnf -p:Platform=x64
dotnet build LibreHardwareMonitor.Windows.Forms\LibreHardwareMonitor.Windows.Forms.csproj -c Release -f net10.0-windows -p:Platform=x64
dotnet build LibreHardwareMonitor.Windows.Forms\LibreHardwareMonitor.Windows.Forms.csproj -c Release -f net472 -p:Platform=x64
```

Release gate:

- inspect candidate count, version, size, manifest, and SHA-256;
- test data-root selection and executable-adjacent fallback in temporary roots;
- run a single-file launch smoke without touching the live install;
- run installer and rollback integration tests against temporary install/data
  roots;
- run the relocation entry point against temporary roots, including a
  Windows PowerShell 5.1 idempotence pass, recovery tamper, reparse, and injected
  pre-activation failure/resume cases;
- cover an ownerless first install and require its bounded recovery packet to
  contain only the manifest with both legacy owners recorded absent;
- preserve external sentinels across hostile launcher, payload, rollback,
  transaction, settings, log, cleanup, and recovery reparse cases;
- verify `-WhatIf` changes no file, process, task, shortcut, or runtime state.

Operator workflow:

```powershell
# Non-live parser, failure-injection, hostile-input, and rollback checks
.\ops\deploy\snd-desk\Test-LhmLocalRelease.ps1

# Focused launcher convergence checks in the current host
.\ops\deploy\snd-desk\Test-LhmLocalRelease.ps1 -LauncherConvergenceOnly

# Report launcher drift; Apply remains a separately attended live gate
.\ops\deploy\snd-desk\Sync-LibreHardwareMonitorLauncher.ps1 -Mode Plan
.\ops\deploy\snd-desk\Sync-LibreHardwareMonitorLauncher.ps1 -Mode Validate

# After QA: relocate only runtime authority, launcher content, and existing task
.\ops\deploy\snd-desk\Relocate-LibreHardwareMonitorDataRoot.ps1 `
  -DataMoveAlreadyCompleted -Confirm:$false

# Publish an isolated candidate; omit -AllowDirty for normal committed releases
.\ops\deploy\snd-desk\Publish-LibreHardwareMonitor.ps1 `
  -CandidateDirectory E:\path\to\candidate

# Preview, then perform promotion
.\ops\deploy\snd-desk\Install-LibreHardwareMonitorRelease.ps1 `
  -CandidateDirectory E:\path\to\candidate `
  -InitialConfigSource E:\path\to\LibreHardwareMonitor.Windows.Forms.config `
  -WhatIf
.\ops\deploy\snd-desk\Install-LibreHardwareMonitorRelease.ps1 `
  -CandidateDirectory E:\path\to\candidate `
  -InitialConfigSource E:\path\to\LibreHardwareMonitor.Windows.Forms.config `
  -Confirm:$false

# Swap current and the one rollback payload
.\ops\deploy\snd-desk\Restore-LibreHardwareMonitorRelease.ps1 -WhatIf

# After attended UI and normal-user launcher acceptance
.\ops\deploy\snd-desk\Finalize-LibreHardwareMonitorCutover.ps1 `
  -AttendedUiAccepted -NormalUserLauncherAccepted -WhatIf
```

The accepted repository-output cleanup permanently retires first-migration
recovery to the old Debug/Release payloads. The two old startup-recovery
entry points remain only as fail-closed tombstones and throw before any
launcher, task, or shortcut mutation. Use
`Restore-LibreHardwareMonitorRelease.ps1` for bounded installed-release
rollback.

Identity-verified cutover gate:

- prove the exact current process and both task actions before mutation;
- promote the candidate and inspect the installed manifest/hash;
- prove one exact-path process, managed task ownership, settings persistence,
  new log location, populated UI restoration, and HTTP health;
- retain old build/runtime evidence until the new release passes.

Source verification on 2026-09-01 (resolver expansion and Relocated RunW
receipt; not a promotion):

- `Test-LhmLocalRelease.ps1` PASS, including Windows PowerShell 5.1 launcher,
  data-root relocation, and cleanup compatibility.
- `Test-LhmReleaseSystem.ps1` PASS, 144 assertions.
- Deterministic .NET suites: 384 passed, one established live-config test
  skipped, zero failed; both x64 Release target frameworks 0W/0E.

## Launcher alignment — 2026-09-11

The installed RunW 1.3.1 binary now matches the September 4 v2 receipt for
source commit `64472d33d43aeac0493781f1739c8ebe7ae1165b`, SHA-256
`422F4534350A8174712345C972C5618F320A7FDDFFED5BD46368A91EBCDA9E96`,
and length 316928. The prior `b5cda6d` pin rejects those installed bytes.
Convergence adopts this exact receipt and artifact identity while retaining
all destination, schema, clean-source, identity, and hash checks. It does not
update RunW itself or infer authority from RunW's current working tree.

The public shim retains its existing helper path token
`%MACHINE_TOOLS_ROOT%\Monitoring\LibreHW\Scripts\Start-LibreHardwareMonitor.ps1`.
The System32 host, wait/exit behavior, and fixed SND-DESK operation boundaries
remain unchanged. Fixture mode continues to use explicit temporary paths.
The app-owned helper receives the already-implemented recursive persisted
environment-variable resolver so chained Data/Bin values resolve correctly.

Acceptance and verification:

- [x] Focused launcher fixtures pass in PowerShell 7 and Windows PowerShell 5.1;
  the complete local-release fixture passes with the updated pins and shim.
- [x] Plan verifies the current RunW receipt and managed task with no blockers.
- [x] Identity-verified Apply and Validate converge the helper, shim, and receipt;
  installed RunW, application executable, and managed task remain unchanged.
- [x] The public launcher forwards `-ValidateScriptOnly` successfully and normal
  activation retains the exact installed PID with a populated native window.

Verified on controller/target `snd-desk`, installation
`ca96d510-7d87-4cec-8e1a-bd8fc3866903`, at 2026-09-10 23:02 UTC:
Apply and Validate returned `PASS`, no drift or blockers, and all five
current-state checks true. The full fixture passed with 25 launcher cases,
12 injected failures, 16 hostile manifests, and 12 hostile-reparse cases.
Runtime executable, RunW, public shim, and exported managed-task XML hashes
matched the pre-apply baseline. Public validation and activation exited zero
from the elevated controller shell; the existing PID `15072` was retained
and its native window changed from hidden to visible (`MainWindowHandle=66534`).
This does not add an unelevated-shell acceptance claim.

### Graph-lane release promotion — 2026-09-11

- Clean source `96a3e629087200b3fcfacdd7de8b99536228e84f` produced candidate
  `0.9.6_96a3e62.2026-09-11-96a3e6290872-20260910T230940Z` under
  `E:\Monitoring\LibreHW\Candidates\graph-lanes-20260911-2310`.
  The publisher's duplicate Git PATH discovery was avoided by removing the
  redundant Git `bin` entry only in its child process; persisted PATH and
  publisher source were unchanged.
- Candidate gates passed: Library 93, Application 195 plus one established
  skip, Contracts 109; both Release frameworks zero warnings/errors.
  Guarded installer WhatIf passed, followed by verified `snd-desk` promotion
  at 2026-09-10 23:10 UTC. Installed SHA-256:
  `cfeb25307a961b21bb2488822e79fa25170b9dc29db9432cfecf443f3e513771`.
- Independent checks confirmed one exact installed process, all three HTTP
  endpoints returning 200, continuing CSV growth, matching installed and
  rollback hashes, and launcher Validate PASS without drift.
- Rollback retains source `e977e577ea133fa6e9486f40f29b2266dcc22d70`,
  SHA-256 `e2ac66b3791dba60d77d297708056d5716e44ec596d63f1b778e950352f0fca8`.
  Initial graph-lane live tests found a manual-zoom startup regression, repaired
  by the subsequent promotion below. Promotion success is not operator sign-off.

### Startup zoom repair promotion — 2026-09-11

- User-authorized repair source `d65d2ae336820a5cc97541319f971f30bd682dfb`
  produced candidate `0.9.6_d65d2ae.2026-09-11-d65d2ae33682-20260910T234223Z`
  under `E:\Monitoring\LibreHW\Candidates\graph-lanes-zoom-fix-20260911`.
- Candidate gates: 401 passed, one established skip; both Release frameworks
  zero warnings/errors. Identity-verified WhatIf and promotion succeeded on
  `snd-desk` at 2026-09-10 23:43 UTC, using the existing data root and task.
- Installed SHA-256:
  `c7fb15fe9a26494db5cab2c0b9bdd1adcd3279c64df1ba84255a60fafa68bf10`.
  The one rollback slot now retains `96a3e629`, SHA-256
  `cfeb25307a961b21bb2488822e79fa25170b9dc29db9432cfecf443f3e513771`.
- Independent checks passed for installed/rollback hashes, exact process,
  HTTP health, CSV growth, and launcher convergence. Native clean-exit and
  restart checks preserved exact zoom bounds for both voltage lanes, plus
  membership, CPU 3x height, and Auto Range. See `feature-graph-lanes.md` for
  the numeric evidence and remaining operator sign-off boundary.

## Initial config decision

The 2026-09-11 focused value zoom promotion retained the existing mutable
data root and graph settings. Installed source is
`fbb3a3ea079b4aab863cac4a59b2bbb0aa812e62`; rollback retains `d65d2ae336820a5cc97541319f971f30bd682dfb`.
The guarded publisher and installer, independent hashes, sole runtime PID,
managed-task ownership, launcher convergence/public activation, HTTP health,
and CSV growth passed. See the focused value zoom promotion record in
[the graph-lane spec](feature-graph-lanes.md) for exact release and evidence.

The same day, the guarded finalizer was aligned with the actual disabled legacy
task at `E:\Monitoring\sq-librehw\bin\Release\net10.0-windows` and taught to
record already-absent legacy shortcuts safely. The full local-release fixture
passed, a restricted-token normal-user `librehw` validation and activation
retained the installed PID, and finalizer WhatIf passed before execution.
Finalization preserved bounded recovery under
`%SEV_LOCAL_DATA%\LibreHardwareMonitor\release-recovery\legacy-root-task-cutover`,
converged both Start Menu links on the public shim, and removed exactly
`\LibreHardwareMonitor`. The remaining managed task is enabled with one enabled
logon trigger for `SND-Desk\Sev`, so automatic startup remains active while the
in-app `Run On Windows Startup` item stays intentionally hidden.

Resolved for the first install: use the then-current
`bin\Release\net10.0-windows\LibreHardwareMonitor.Windows.Forms.config`
(30,554 bytes at cutover). Its verified settings enable the dashboard and
logging required by release health. The exact Release config/backup and the
7,051-byte Debug config are now preserved under the historical archive recorded
in `docs/architecture/repository-build-output-cleanup.md`.

## RunW repair receipt alignment — 2026-10-02

The current RunW 1.3.1 installation is owned by
`%SEV_LOCAL_DATA%\RunW\install-receipt-v2-1.3.1-1125451-repair-20261002.json`,
source commit `112545120784a46cd0e3931e8ec18a66bbfcf169`, SHA-256
`9922B256D045088C13FED1F8C4FBB60F2393075911C1E4817605E663B7CCAD7D`,
and length 316928. Its owning receipt-led validator returned `Validated` on
SND-DESK. The September receipt still describes its historical bytes and must
remain immutable.

LibreHW's production receipt resolver and convergence pins must consume this
exact authority together. Existing schema, source cleanliness, destination,
artifact, length, version, and rollback checks remain required. Convergence
repairs the app-owned public shim and receipt before installer preview;
it does not replace RunW.

The updated authority fixture reproduced rejection by the September pins before
the fix. The complete local-release fixture then passed in PowerShell 7 and
Windows PowerShell 5.1, including 25 launcher-convergence cases per engine.
Identity-verified launcher Apply and Validate passed at 2026-10-02 18:45 UTC.
The helper remains SHA-256 `823d2ef3914194fdbdce68939cf59979b3c328ef33fb677be57ff2a5000c1e79`;
the public shim now matches the canonical pin
`5ca38a21f048eca89c5cbc79126393567da4a91a182bf7a0ac490ff16fad172b`.
RunW, its owning receipt, and the exported managed-task XML remain unchanged.

### Merge release candidate and blocked promotion — 2026-10-02

Clean source `cca11b882e42ab7156a216022e12a59c080a74f9` includes the host merge
and the RunW authority alignment. It produced
`E:\Monitoring\LibreHW\Candidates\desk-release-20261002-cca11b88`, version
`0.9.6+cca11b8.2026-10-02`, SHA-256
`0fe2b392d998f25b20cfa04c27e6ee0caecdb1914362e9f98b164138b461cc5f`.
Candidate integrity and the exact EXE's pre-UI `--release-smoke` both passed.
The deterministic suites passed 414 tests with one established opt-in skip;
both Release x64 frameworks built with zero warnings/errors. Dashboard checks
passed 339/339 and Node suites passed 18/18.

Installer preview also exposed a pre-existing orphan: the rollback directory
contained the `d65d2ae` manifest without its executable. The baseline already
recorded that absence. The exact manifest was hash-verified and preserved as
`D:\DevHome\tmp\librehw-desk-merge-20261002-67642d22\orphan-rollback-d65d2ae-release.json`
before removing that lone record from the active rollback slot. No prior
rollback executable was recovered or claimed.

The subsequent preview passed. Promotion then failed the HTTP health gate and
automatically restored `fbb3a3ea079b4aab863cac4a59b2bbb0aa812e62`, SHA-256
`f1788f34e968545898b9d5b60b0b96dfa0fa2cf96b80967d30b6a99f3ca14097`.
Readback at 19:01 UTC verified one responding exact-path process, no remaining
release transaction, unchanged runtime data-root configuration, and preserved
CSV files with continuing writes. The 12 main-checkout deletions remain intact.

The health blocker is local: TCP 8085 belongs to this Codex session's
`codex.exe`, PID 75788, created at 18:24:51 UTC. The monitor's configured port
is 8085 and its persisted `runWebServerMenuItem` is false. This run did not
change the port owner or enable the webserver. The active rollback slot is
empty after restoration; a complete, independently validated current-release
recovery pair is preserved under
`D:\DevHome\tmp\librehw-desk-merge-20261002-67642d22\last-known-good-fbb3a3ea`.

Receipts and failure details are under
`D:\DevHome\tmp\librehw-desk-merge-20261002-67642d22`; `final-state.json` records
the verified readback. Next gate: free TCP 8085, enable the monitor's webserver
and verify its own HTTP response, then retry the guarded candidate preview and
promotion from the clean merge worktree. New-release live health and attended
UI acceptance remain open. No remote publication or host mutation occurred.

### Desktop continuation review — 2026-10-02

The continuation review at 19:25 UTC confirmed source `08ff03f6`, candidate
`cca11b88`, and the installed/recovery `fbb3a3ea` payload hashes. Installer
WhatIf and launcher Validate passed; both PowerShell engines passed all 25
launcher convergence fixture cases. CSV logging continued from the exact
installed process. The review corrected the current RunW authority reference
above to match the already implemented repair receipt.

The HTTP gate remains blocked: this session owns TCP 8085 (PID 73740),
and other Codex processes own 8086–8091. The monitor still stores port 8085,
wildcard listener `+`, and a disabled webserver. Port 18085 was free during
the check. The operator choice is pending: retain 8085 and free it before
retry, or select loopback port 18085 and enable the webserver before guarded
promotion with an explicit matching `-HealthUri`. No live setting, task,
launcher, or runtime payload was changed during this review.

Fresh receipts are retained under
`D:\DevHome\tmp\librehw-resume-20261002-1925`; `state.json` records current
identity, payload validation, preview, launcher, process, port, and CSV checks.
The reporting follow-up remains deferred in
[repository-output cleanup](../architecture/repository-build-output-cleanup.md#open-reporting-follow-up).

### Desktop candidate promotion — 2026-10-02

After the operator instructed continuation, the webserver was enabled on
loopback `127.0.0.1:18085` to avoid the Codex-owned ports. The exact settings
file was backed up before changing only `listenerIp`, `listenerPort`, and
`runWebServerMenuItem`. The previous `fbb3a3ea` runtime passed HTTP health on
the new endpoint before promotion.

Identity-verified installer preview and guarded promotion then passed with
the explicit matching `-HealthUri`. Installed `cca11b88` matches the candidate
SHA-256 `0fe2b392d998f25b20cfa04c27e6ee0caecdb1914362e9f98b164138b461cc5f`;
rollback `fbb3a3ea` matches
`f1788f34e968545898b9d5b60b0b96dfa0fa2cf96b80967d30b6a99f3ca14097`.
The release transaction was removed after activation.

Independent readback verified one responding exact-path process, HTTP 200
from `/`, `/data.json`, and `/metrics`, continuing CSV growth, and launcher
Validate PASS. Runtime data-root configuration, managed-task XML, app relay,
public CMD, central RunW executable, and its authority receipt retained their
baseline hashes. HTTP.sys registers the specific loopback prefix for 18085.
No firewall, remote runtime, or remote publication was changed.

Evidence is retained under `D:\DevHome\tmp\librehw-promotion-20261002-1933`:
`baseline.json`, `settings-before.config`, `previous-runtime-health.json`,
`promotion.log`, `promotion.json`, `launcher-validate.json`, and `live-state.json`.
Technical deployment health is verified; attended native UI/layout sign-off
remains separate.

The public `librehw.cmd` activation returned exit code zero after promotion.
Browser captures show Standard, Studio, and Workspace with live data at
1440x1000. The mobile check timed out in `Runtime.evaluate` after those
captures; a fresh DevHome headless instance on port 9002 did not become ready.
Mobile rendering and complete viewport/profile acceptance are therefore
unverified. The disposable dashboard tab was closed; existing user tabs and
browser processes were retained. `public-launcher.json` and
`browser-coverage.json` retain the results and limits.

### Corsair PSU discovery repair — 2026-10-07

The installed `cca11b88` process returned an empty hardware tree after a Corsair
HX1500i vendor-string failure. Commit `6a493f3d` isolates expected PSU discovery
errors per device. Commit `cb963503` also tolerates up to three stale replies
during firmware identification and validates reply length before copying.
These restored other hardware, but the installed PSU report still recorded
`Can't read product`. User screenshots showed the same PSU reporting readings
in HWiNFO and iCUE. A transport trace captured interleaved command replies and
wrong-rail values; the general USB sensor mutex did not protect this device.

Commit `07d2d25e` holds `Global\CorsairLinkReadWriteGuardMutex` across discovery,
property reads, and each complete poll, opening/closing the HID stream within
the lock. Lock acquisition and HID I/O are bounded; all exit paths release
ownership. Twenty guarded transport cycles read every supported command. The
real C# `Computer.Open()` probe then completed three discoveries and 30 polls
with 17/17 values and correct rail voltages. No other monitor was stopped;
the earlier proposed HWiNFO isolation test is no longer needed for this repair.
The implementation and regression tests are C#; no application PowerShell
dependency was added.

The final candidate passed Library 115/115, Application 212 with one existing
opt-in skip, and Contracts 109/109. Both x64 Release targets built with zero
warnings/errors. Exact-executable smoke, candidate hash validation, installer
preview, and machine-verified promotion passed with the explicit loopback
health URI. Installed SHA-256 is
`c502fee0cda440eaa59f62de9e90d3834047f703f8897e6d640ff19772f0c97c`;
rollback `cb963503` matches its prior installed payload. The earlier `cca11b88`
candidate remains retained in the candidate store.

Live verification found one responding installed process, 54 hardware nodes,
554 sensors (552 with values), all 17 Corsair readings, changing telemetry,
and continuing CSV growth. The strict PSU check passed. Another 45 consecutive
HTTP samples each retained 17/17 readings and correct rail voltages; PSU uptime
advanced 45 seconds. HWiNFO, iCUE, and Corsair.Service retained the same process
IDs and start times. The native Save Report output also contains the HX1500i
and its sensor values, with no Corsair discovery error. This verifies the
current configuration; apps that bypass the shared mutex can still contend.

Launcher Validate passed against the source paths already bound in its receipt
(`D:\DevHome\worktrees\sq-librehw\host-merge-20261002`). Validation from the new
fix worktree reports only source-path receipt drift; launcher bytes, public
shim, task, and RunW authority pass. No launcher repair is required by this fix.

Evidence is retained under `D:\DevHome\tmp\librehw-psu-discovery-20261007`:
`baseline.json`, `cb963503-live-before-mutex.json`, `transport-comparison.log`,
`transport-corsair-mutex.log`, `mutex-isolated-red.log`, `mutex-green.log`,
`coexist-source.log`, `publish-mutex.log`, `candidate-smoke-mutex.json`,
`install-mutex.log`, `live-verification.json`, `installed-psu-stability.json`,
`installed-mutex-hardware-report.txt`, and `launcher-mutex-validation.json`.
The diagnostic C# sources and settings recovery copies remain in that directory.

### Corsair failure-path promotion — 2026-10-08

Commit `957923fc` (branch `fix/corsair-psu-discovery-20261007`) was published
from its clean worktree as candidate `desk-corsair-failure-20261008-957923fc`.
Release verification passed Library 131/131, Application 212 with the one
existing opt-in skip, and Contracts 110/110; both x64 Release targets built
with zero warnings/errors, and the exact-executable smoke reported product
version `0.9.6+957923f.2026-10-08`. Before promotion a byte-identical copy of
the installed `07d2d25e` executable (`LibreHardwareMonitor.Windows.Forms - Copy.exe`)
was found in the install root and moved to the evidence directory, because the
closed-inventory assert rejects any unexpected entry and would also block
rollback.

A pre-promotion review of the `07d2d25e..957923fc` diff ran as three
independent read-only lenses (invalidation and recovery, mutex and I/O
lifetime, identity and export) plus an install-preconditions audit, with
adversarial refutation of the two high findings. Of 38 findings none is a
defect in the promoted change. The audit's hard conditions were met: an
elevated pwsh 7.6.6 session, the explicit loopback `-HealthUri` with
`-AllowStopExactProcess` on both preview and promotion, and the exact
four-entry install root. The refuted stray-copy finding and the elevation
precondition are recorded in `prepromotion-review.json` and
`prepromotion-verdict.json`.

The identity-verified preview passed, and the guarded promotion completed in
4.7 seconds at 06:11 local. Installed SHA-256 is
`79e4d9efea541ba92c84e73d99906aee0e43a10a7586ccbe1d6ca1df3f9da489`;
rollback `07d2d25e` matches its prior installed payload
`c502fee0cda440eaa59f62de9e90d3834047f703f8897e6d640ff19772f0c97c`. The
earlier `cb963503` rollback payload remains only in the candidate store. No
release transaction remained after activation.

Live verification found one responding exact-path process, 54 hardware nodes,
554 sensors (552 with values), all 17 Corsair readings, 241 changing sensors,
and continuing CSV growth. Another 45 consecutive HTTP samples each retained
17/17 readings and correct rail voltages; PSU uptime advanced 46 seconds, and
HWiNFO, iCUE, and Corsair.Service kept their process IDs and start times.
Launcher Validate reports launcher, central launcher, public shim, and managed
task current; only the convergence receipt is stale, as on 2026-10-07.

The repaired failure path is now visible in the CSV. Over the installed
`07d2d25e` build's final 43 minutes, 2583 rows all carried 17 PSU values,
because missed polls retained stale readings. In the first 10.5 minutes on
`957923fc`, 606 rows held 603 complete PSU rows and three whole-row empty PSU
gaps (0.5 percent), each followed by full recovery, with no partial rows. Two
of the three were consecutive ticks directly after a 3.6 second logging gap,
consistent with bounded HID timeouts during contention; a separate 3.2 second
gap logged complete rows. This is the intended fail-visible behavior, not a
regression; `Count-PsuNullRows.ps1` in the evidence directory can re-measure
any later window of the daily CSV.

Evidence is retained under `D:\DevHome\tmp\librehw-corsair-promotion-20261008`:
`baseline.json`, `publish.log`, `candidate-smoke.json`, `stray-move.json`,
`prepromotion-review.json`, `prepromotion-verdict.json`, `install-preview.log`,
`install.log`, `install-result.json`, `live-verification.json`,
`installed-psu-stability.json`, `launcher-validate.log`,
`psu-null-baseline-installed.json`, `psu-null-soak-candidate.json`, and
`closeout.json`.

### Master promotion — 2026-10-23

Commit `9e68b348` (`master`, 67 commits past the installed `957923fc`) was
published from the clean primary checkout as candidate
`desk-master-20261023-9e68b348`. Release verification passed Library 193/193,
Application 247 with the one existing opt-in skip, and Contracts 114/114; both
x64 Release targets built with zero warnings/errors, and the exact-executable
smoke reported file version `0.9.6.2492` and product version
`0.9.6+9e68b34.2026-10-23` with the manifest SHA-256 matching the payload.
The non-live release fixture passed under Windows PowerShell 5.1 and pwsh 7
with the new 18085 health pin, and the fork's non-deploying CI gate passed for
the same commit. The promoted range carries the 2026-10-19 official upstream
integration (its per-update NVML handle refresh targets the power-usage call
path in which the previous runtime crashed on 2026-10-19; a ten-minute soak
cannot settle recurrence), the device-polling isolation, history-preservation,
and runtime-enables follow-ups, and the health-gate default fix.

Preconditions were rechecked immediately before promotion: an elevated pwsh
7.6.7 session, a verified `snd-desk` identity, the clean checkout at the
expected HEAD, the exact four-entry install root without a release
transaction, one responding exact-path process, the log-management task idle,
and the .NET 10 Desktop runtime present. The identity-verified `-WhatIf`
preview reached the promotion ShouldProcess point without error, and the
guarded promotion (`-AllowStopExactProcess`, explicit loopback `-HealthUri`)
completed in 3.9 seconds at 18:42 local with the health probe answering 200.
Installed SHA-256 is
`0d6e4ece5e80035c46647906519d05d9f7ad7778fc541c93fcbec9688dda7173`; rollback
`957923fc` matches its prior installed payload
`79e4d9efea541ba92c84e73d99906aee0e43a10a7586ccbe1d6ca1df3f9da489`. No release
transaction remained after activation.

Live verification found one responding exact-path process (new PID, started
18:42:45), 54 hardware nodes, 613 sensors (609 with values), all 17 Corsair
readings, all nine NVIDIA power sensors across both GPUs, 253 changing
sensors, continuing CSV growth, and no Application crash event since start.
Against the pre-promotion baseline of 572 sensors, 41 sensor IDs were added
and none removed: NVIDIA per-channel hot-spot and memory temperatures (plus a
hot-spot rate) on both GPUs, and a new embedded-controller node with CPU,
package, motherboard, VRM, and T-sensor temperatures. Another 45 consecutive
HTTP samples each retained 17/17 readings and correct rail voltages; PSU
uptime advanced 45 seconds, and HWiNFO, iCUE, and Corsair.Service kept their
process IDs and start times. Launcher Validate reports launcher, central
launcher, public shim, and managed task current; only the convergence receipt
is stale, as on 2026-10-08, because the 2026-10-02 receipt names the merge
worktree it was applied from, not the primary checkout, as its source while
every hash still matches.

A 10.6-minute soak confirmed the same process still responding with no crash
event, all nine NVIDIA power readings changing between samples on both GPUs,
and 723 CSV rows from 18:42:53 to 18:53:14 all carrying 17 PSU values, with no
partial or empty rows and a maximum row gap of 2.6 seconds. The daily CSV was
opened by the previous build, so the 41 new sensors join the log only from the
next daily file.

Evidence is retained under `D:\DevHome\tmp\librehw-master-promotion-20261023`:
`baseline.json`, `before-data.json`, `release-fixture-ps51.log`,
`release-fixture-pwsh7.log`, `publish.log`, `candidate-smoke.json`,
`preview-start.json`, `install-preview.log`, `preview-result.json`,
`promotion-start.json`, `install.log`, `promotion-result.json`,
`after-data.json`, `live-verification.json`, `installed-psu-stability.json`,
`launcher-validate.log`, `closeout.json`, `psu-null-soak.json`, and
`post-promotion-soak.json`.

### Master promotion — 2026-10-27

Commit `aa95772b` (`master`, 9 commits past the installed `9e68b348`) was
published from the clean primary checkout as candidate
`desk-master-20261027-aa95772b`. Release verification passed Library 193/193,
Application 266 with the one existing opt-in skip, and Contracts 115/115; both
x64 Release targets built with zero warnings/errors, and the exact-executable
smoke reported file version `0.9.6.2496` and product version
`0.9.6+aa95772.2026-10-27` with the manifest SHA-256 matching the payload. The
non-live release fixture passed under Windows PowerShell 5.1 and pwsh 7, and
the fork's non-deploying CI gate passed for the same commit (run 40250298067).
The promoted range carries the tailnet fleet view phase 1 (`1cc3af3c`,
`5cc2856a`, `619dda7e`, `d8263a13`) and the Windows session-end protocol fix
(`aa95772b`).

Preconditions were rechecked immediately before promotion: an elevated pwsh
7.6.7 session, a verified `snd-desk` identity, the clean checkout at the
expected HEAD, the exact four-entry install root without a release
transaction, one responding exact-path process answering 200, the
log-management task idle, and the .NET 10 Desktop runtime present. The
identity-verified `-WhatIf` preview reached the promotion ShouldProcess point
without error, and the guarded promotion (`-AllowStopExactProcess`, explicit
loopback `-HealthUri`) completed in 3.9 seconds at 19:30 local with the health
probe answering 200. Installed SHA-256 is
`eea0e77529d280349c439e553a15a27dcec83811c7d1bde2692aa99a5a8403b1`; rollback
`9e68b348` matches its prior installed payload
`0d6e4ece5e80035c46647906519d05d9f7ad7778fc541c93fcbec9688dda7173`. No release
transaction remained after activation.

Live verification found one responding exact-path process (new PID, started
19:30:31), 54 hardware nodes, 613 sensors (609 with values), all 17 Corsair
readings, all nine NVIDIA power sensors across both GPUs, 251 changing
sensors, continuing CSV growth, and no Application crash event since start.
Against the pre-promotion baseline of 563 sensors, 50 sensor IDs were added
and none removed, all of them `/nic/` entries: the previous process had
enumerated 30 adapters at the 14:23 boot while Windows now has 40, and the
fresh enumeration picked up the rest. Another 45 consecutive HTTP samples each
retained 17/17 readings and correct rail voltages; PSU uptime advanced 45
seconds, and HWiNFO, iCUE, and Corsair.Service kept their process IDs and
start times. Launcher Validate reports launcher, central launcher, public shim,
and managed task current; only the convergence receipt is stale, as before.

A 10.5-minute soak confirmed the same process still responding (20 of 20
samples, HTTP 200 each), no crash event, package power changing on both GPUs,
and 688 CSV rows from 19:30:40 to 19:40:57 all carrying 17 PSU values, with no
partial or empty rows and a maximum row gap of 1.6 seconds. For comparison,
the previous build's log since the 14:23 boot held 37 all-empty PSU rows in
21,157 and an 18.9-second gap in the ten minutes before promotion.

Installed-dashboard smoke (read-only, isolated DevHome headless browser on CDP
port 9001): the runtime serves the extracted dashboard assets; the page booted
on the fleet poller with the local source current, the Machines panel listed
the local row, Standard rendered 14 primary cards and 12 panels, Studio 6
focus cards and 12 systems, and Workspace 3 panels and 8 cards over 613 live
sensors; the trace held only same-origin GETs and no console error or
exception. The Machines form is keyboard-reachable: Enter or Space on the
toolbar summary opens it, Tab reaches the enable toggle, import, label, URL,
and add controls, and Escape closes it. No peer was configured in the live
dashboard. The session-end save is still to be observed at the next real
shutdown (see the reliability spec).

Evidence is retained under `D:\DevHome\tmp\librehw-master-promotion-20261027`;
its `README.txt` maps every file to the step above.

### Health gate under Windows PowerShell 5.1 - 2026-11-10

The `d5e53c0d` promotion run from Windows PowerShell 5.1 activated the
candidate, then failed `Assert-LhmHttpHealth` for its full window and rolled
back. The rollback's health gate failed the same way, although `curl` and pwsh
7 read `data.json` from both processes. Cause: the probe called
`Invoke-WebRequest` without `-UseBasicParsing`. In 5.1 that hands the response
to the retired IE engine, which on SND-DESK hangs well past `-TimeoutSec`, even
for a 691-byte fixture body, or throws a `NullReferenceException`. Every
script that uses this gate was affected: install, rollback, cutover, runtime
move and data-root relocation.

Repair: the probe now uses `-UseBasicParsing -Proxy $null`, as
`ops/live-verification/Test-LhmLiveState.ps1` already did. `Test-LhmLocalRelease.ps1`
launches `powershell.exe` via `ProcessStartInfo` (with clean 5.1 `PSModulePath`,
since `Start-Process -PassThru` without `-Wait` leaves `ExitCode` null when the
suite itself runs under Windows PowerShell 5.1) against a loopback `data.json`
fixture with a 30-second hard limit. It failed (hang) before the repair and
passes under both `powershell.exe` 5.1 and `pwsh` 7 after. The repaired function
also passes against the live runtime under 5.1 (257 ms) and pwsh 7.

### Master promotion — 2026-12-22

Commit `51547708` (official upstream `ca275536` merged, web and native navigation
rebuilt) was promoted over `b6ccb1dd` at 02:51. Health and the web-server host
check passed. Of the 604 earlier sensor IDs, only the 17 Corsair PSU ones were
missing. Discovery runs once at start, so one failed attempt loses the PSU for
the whole run. A probe built from the same source then found it 12 of 12 times.

Commit `ad6ef91d` retries Corsair discovery four times, 250 ms apart, on
protocol, I/O and timeout failures. Three of its four new test cases fail without
the retry. All gates passed with 875 .NET tests and 1 skipped. Candidate
`desk-master-20261222-ad6ef91d` passed Library 220/220, Application 504 with one
opt-in skip, and Contracts 150/150. The `-WhatIf` preview left the running
process alone, and the promotion activated it at 03:07. Hosted non-deploying
gates passed for the same commit (runs 50950615932 and 50950619243).

Installed SHA-256 is
`1c4555340ede0b0842335c7e653d5aeb045005e52c0c78fbcf8dd170668cc0e0`; rollback
`51547708` is
`6f70421ffc53a92d2659c5f5280065a8e77e747cdb30caac1f135263923e22bf`. The pre-merge
build stays in the candidate store as `local-test-b6ccb1dd`.

Live verification found one responding process, 667 sensors, all 604 earlier
IDs, 63 added (43 CPU and 20 network), no crash event, and a fresh CSV.
`browser-check.mjs` passed 135 of 135 against the installed app. Twelve samples
over 33 seconds held 17 PSU sensors; 10 samples had every value, and 2 had 10
and 12, which is the known contention with other monitors.

That day's CSV holds 24 PSU rail voltages outside their rail's range in 18,673
readings from `b6ccb1dd`, such as 12 V on the 3.3 V rail. `ad6ef91d` had none in
its first 427, too few to compare. The 2026-10-07 entry notes that apps which
skip the shared mutex can still contend.

From 03:08 to 03:17 the process kept responding, and no rail voltage was out of
range. The PSU values were all blank in 134 of 567 CSV rows (24%). Under
`b6ccb1dd` earlier that day the hourly figure was 17% to 27%, so the promotion
did not cause it. Both are far above the 0.5% measured on 2026-10-08.

Commit `7f9f3569` replaced `ad6ef91d` at 04:57. It holds the fixes from the
[review of the new navigation](feature-dashboard-navigation.md#independent-review).
All gates passed with 878 .NET tests and 1 skipped. Candidate
`desk-master-20261222-7f9f3569` passed Library 220/220, Application 508 with one
opt-in skip, and Contracts 150/150. The `-WhatIf` preview left the running
process alone. Installed SHA-256 is
`92d245b758220cea4eb325ac0b378ca015b067c2d5f9d5bc75023490ac3136e5`, and
`ad6ef91d` is the rollback.

The mirror's hosted gate failed once for this commit. One test held every shared
thread of a small runner, and another waited for a thread until its deadline.
`b4b20e81` fixes the tests and changes nothing else. All local gates passed for
it, and so did the hosted gates on both remotes (runs 50966206953 and
50966212269).

Live verification found one responding process, 667 sensors, no ID missing
against either earlier version, a value in all 17 PSU sensors, and no crash
event. `browser-check.mjs` passed 167 of 167 against the installed app. Changes
from a page under a foreign host name got 403.

From minute 30 to minute 85, `ad6ef91d` held 177 MB of private memory, 631 to 634
handles, 63 GDI and 70 USER objects. Over its 110 minutes the PSU values were all
blank in 1,337 of 6,433 CSV rows (21%), and 15 of 14,978 rail voltages were out of
range (0.10%). `b6ccb1dd` had 21% and 0.13% that day, so neither came with the
upstream merge.

From 04:50 other programs filled the memory and the processors. Under that load
`ad6ef91d` logged 17 rows a minute and `7f9f3569` 27, against 62 before. After it
eased at 05:04, `7f9f3569` logged 61 rows a minute. It used 0.12 s of processor
time per row, the same as `ad6ef91d`.

Commit `3ea49eb1` replaced `7f9f3569` at 08:43. It reads the Corsair PSU
[beside other programs](feature-memory-ui-reliability.md#shared-corsair-psu-follow-up-2026-12-22)
and looks for memory modules until all installed ones are found. All gates passed
with 907 .NET tests and 1 skipped. Candidate `desk-master-20261222-3ea49eb1` passed
Library 246/246, Application 508 with one opt-in skip, and Contracts 153/153. Hosted
gates passed on both remotes (runs 51001496734 and 51001502151). Its SHA-256 is
`57421355cffb6600d8453da53bbd6bfa74adfb4b63e3f9032db66cc3c4bdc3e3`.

Live verification found one responding process, 667 sensors, and no crash event. The
windows include their start and exclude their end:

| CSV rows | `7f9f3569`, 07:43:00 to 08:43:00 | `3ea49eb1`, 08:44:00 to 09:07:00 |
|---|---|---|
| All 17 PSU values | 2,937 of 3,757 | 1,442 of 1,447 |
| Some PSU values | 168 | 0 |
| No PSU value | 652 | 5 |
| Temperature of `/memory/dimm/1` | 0 | 1,447 |
| Temperature of `/memory/dimm/3` | 3,757 | 1,447 |

Commit `9bbd74f7` replaced `3ea49eb1` at 09:57. A program that keeps the memory bus no
longer [stalls every device](feature-memory-ui-reliability.md#shared-memory-bus-follow-up-2026-12-22),
and loads that cannot be are blank. All gates passed with 925 .NET tests and 1 skipped.
Candidate `desk-master-20261222-9bbd74f7` passed Library 264/264, Application 508 with
one opt-in skip, and Contracts 153/153. The `-WhatIf` preview left the running process
alone. Its SHA-256 is
`05f609703fdda659bb0abaa236038178ee987204bd482c8291847263f8c6bab5`, and `3ea49eb1` is the
rollback.

The hosted gates failed for this commit, each remote in one test that depended on the
speed of a small runner (runs 51011971219 and 51011984217). `bdb9f016` fixes the tests and
changes nothing else. Its hosted gates passed on both remotes (runs 51014686987 and
51014701752).

Live verification right after the start found one responding process, 667 sensors, none
missing of the 617 seen before, and no crash event. All 1,147 rows from 09:58:10 to
10:15:15 had all PSU values, and so had all 4,715 rows from 10:48:55 to 12:07:04. From
13:10:00 to 13:42:00 builds and tests kept all processor cores busy. Then 100 of 1,912
rows had none.
The browser check passed once and then failed one of 185 checks, because adapters with
little traffic came and went.

**Two blue screens fell into this time.** The dumps blame neither the app nor PawnIO:

| Stopped at | Dump | Last settings save | Last row |
|---|---|---|---|
| 10:35:37 | `0x1E`: a jump to address 0 in the file filter manager of Windows, while another program read a file | 10:32:36 | 10:35:35 |
| 10:45:35 | `0x133`: a routine of the NVIDIA driver `nvlddmkm.sys` ran too long | 10:43:16 | 10:43:55 |

The app reads both NVIDIA cards in every sweep, so the second dump does not clear it for
certain. Windows had recorded a hanging graphics card on 20 December already, two days
before this build. No other blue screen was recorded since 15 December.

**Held candidate.** `desk-master-20261222-7d353841` was staged at 10:32 and never
promoted. It passed all local gates with 929 .NET tests and 1 skipped, and the hosted
gates on both remotes (runs 51022824564 and 51022830518). A review then found in
simulation that a memory module read could outlive its driver, and that module history
took samples it should reject. It also found two older faults in the PSU driver and one
in the network panel. `1d1a6c42`, `08327133`, `f629fa90`, `551d4527` and `fd8628ba` fix
them. The file `release-installed-7d353841.json` in the evidence folder is a copy of the
candidate's manifest. It does not prove a promotion: that day `Runtime\release.json`
named `9bbd74f7`.

**Its replacement.** `desk-master-20261222-82d33c48` took its place. It was staged at
14:14 on 22 December. All local gates passed with 1,016 .NET tests and 1 skipped.
The candidate itself passed Library 355/355, Application 508 with one opt-in skip, and
Contracts 153/153. The browser check passed 203 of 203 on recorded data with the same
dashboard, at `d095ead1`. The `-WhatIf` preview changed no file and left the running
process alone. Its SHA-256 is
`f582401e419bf2872d972ebae8f3613f24089b7362b15c4ac7178ace2fdb986d`.

The hosted gates passed on the mirror (run 51066316525). GitHub Actions was switched off
for `origin` by then, so that remote has no result for this commit.

**Promoted on 23 December.** The owner installed `82d33c48` at 02:56. `9bbd74f7` is in the
rollback slot, and both files match their manifests. The log has no row from 02:56:10.699
to 02:56:21.274, 10.6 s.

| Checked live | Result |
|---|---|
| Sensors | The same 483 as before, without the network. The network has 36 devices instead of 30, because Windows added six filter layers. |
| PSU, 02:56:15 to 03:05:00 | All 17 values in 551 of 552 rows, none in one row at full processor load. No partial row, and every rail voltage in its band. |
| The 82 of these rows with a processor load of 80% or more | One without PSU values |
| Memory temperatures | In all 552 rows |
| Dashboard | Loads without a console error and shows 10 active and 26 idle adapters |

Nine minutes do not prove the rare cases. The faults that this build repairs were only ever
seen in simulation, and none of them came up here.

The installer stops the app with `Stop-Process`, and the app cannot save then. So each
promotion can lose the settings changes and graph history since the last autosave, up to
five minutes. What this one lost was not measured.

Evidence is retained under
`E:\Monitoring\LibreHW\handoff-2026-12-22\promotion\`, and for the blue screens under
`evidence-crashes\` beside it.

### Graph history and layouts — 2027-01-01

The installed manifest before this promotion identified `82d33c48`, promoted
on 23 December. The verified SND-DESK installer promoted
`74464dc7` and kept `82d33c48` in the rollback slot. The previous window closed
normally and wrote its settings before installation. The new executable matched
the candidate SHA-256. The managed task ran one responding instance. The first
health check returned HTTP 200 with 713 sensors, 258 changing over three seconds,
fresh CSV output and no application crash or hang since launch.

All 12 local gates passed. The separate gate-runner suite passed 126 assertions.
Candidate verification built both Windows targets and passed Library 355,
Application 508 and Contracts 153 with the existing opt-in settings check skipped.
See [saved layouts and retained history](feature-graph-lanes.md#saved-layouts-and-retained-history-2027-01-01)
for the UI and persistence checks.

The follow-up release `912348ae` corrected the layout bounds check and removed
an age check that could prevent recovery after a long shutdown. Both targets
built and the same candidate suites passed with the same opt-in skip. After
the verified preview and a normal close, the installer promoted the candidate
and retained `74464dc7` as rollback. The installed hash matched. One responding
process served HTTP 200, 266 readings changed in three seconds and the CSV
resumed. The sensor count reached 713 after startup.

### Upstream sync — 2027-01-01

The installed manifest before this promotion identified `912348ae`. The verified
SND-DESK installer promoted `481e2ff6` at 16:33 and kept `912348ae` in the
rollback slot. Both files match their manifests. The `-WhatIf` preview changed
no file and left the running process alone. The previous window then closed
normally in 1.3 s and wrote its settings before installation. The log has no
row from 16:33:12.360 to 16:33:27.529, 15.2 s.

All 12 local gates passed on `56d20ad5`, and the separate gate-runner suite
passed 126 assertions. `481e2ff6` adds only a document. Candidate verification
built both Windows targets and passed Library 355, Application 508 and
Contracts 170 with the existing opt-in settings check skipped. The candidate's
SHA-256 is `20bcfdb42f9ae99c6c7b21abb763756a8dd8fc5b1b9cea55aa9087e4040fe14b`.

| Checked live | Result |
|---|---|
| Sensors | The same 663 as before, with the same identifiers, names and types. 50 more for ten network layers of the Wi-Fi adapter. The previous process, started at boot, did not list them. |
| NVMe | All 45 values on both drives, with the same SMART counters as before |
| PSU, 16:33:27 to 16:44:08 | All 17 values in 615 of 615 rows |
| Memory, board, GPU, CPU and USB | Every value in all 615 rows |
| Health after 11 minutes | One responding process, HTTP 200, 240 readings changed in three seconds, no application crash or hang |
| Driver | PawnIO, the default. The settings name no other driver. |

Three later rows, from 16:45:40 to 16:45:49, have no PSU values. Total processor
load was 65% to 84% in them. This is the known dropout under load: on the same
day `82d33c48` lost 17 of its 80 rows at 65% or more between 03:29 and 05:27.
Up to 16:50 the new build lost 3 of 27 such rows, and none below 65%.

Eleven minutes do not prove the rare cases, and suspend and resume were not
tried. See [the sync record](feature-upstream-sync-2026-10-19.md#follow-on-sync---2027-01-01)
for what the merge took and declined.

Evidence is retained under `E:\Monitoring\LibreHW\handoff-2027-01-01\`.

### PSU lock wait and normal priority — 2027-01-01

The installed manifest before this promotion identified `481e2ff6`. The verified
SND-DESK installer promoted `22e37ca3` at 19:40 and kept `481e2ff6` in the
rollback slot. Both files match their manifests. The `-WhatIf` preview changed
no file and left the running process alone.

This time the installer stopped the running process itself, 2 min 24 s after
its last autosave, so the app could not save. The log has no row from
19:40:41.016 to 19:40:54.654, 13.6 s. The new process took the readings since
that autosave from the log: see the
[forced interruption](feature-graph-lanes.md#saved-layouts-and-retained-history-2027-01-01).

All 12 local gates passed on `22e37ca3`, and the separate gate-runner suite
passed 126 assertions. Candidate verification built both Windows targets and
passed Library 360, Application 508 and Contracts 170 with the existing opt-in
settings check skipped. The candidate's SHA-256 is
`17ce3f15d3417877a886c3067e62dcde8a1a2d4823a97acfda02f11b10324563`.

| Checked live | Result |
|---|---|
| Sensors | The same 721 as before, with the same identifiers. Fourteen minutes later 713: two USB drives had left the list and one had joined it. |
| Priority of the process | Normal for processor, I/O and memory. It was below normal, low and low. The task is registered with priority 4. |
| PSU, 19:40:54 to 19:55:02 | All 17 values in 709 of 715 rows. The six others are from one minute of full load in a trial. No row has only some values. |
| PSU under load | No row without PSU values at 70% and 90% processor load, where `481e2ff6` lost 12 of 83 and 27 of 38. See [the lock wait](feature-memory-ui-reliability.md#shared-corsair-psu-lock-wait-2027-01-01). |
| Health after 14 minutes | One responding process, HTTP 200, 246 readings changed in three seconds, no application crash or hang |
| Memory | Private memory swings. It was 434 MB at minute 100 and 739 MB at minute 122, with a peak of 762 MB. Objects in use were only 103 and 110 MB of that, and apart from the graph history nothing had grown in number. The rest was mostly garbage that waited for a collection and holes between large arrays. Nothing points to a leak so far. Two sources of the garbage are fixed after this build, see the [follow-ups](feature-memory-ui-reliability.md#open-follow-ups). `481e2ff6` had a working set of 242 MB after 11 minutes, this build 504 MB after 14 minutes that held the load trials. A full day of history is not checked yet. |

Fourteen minutes do not prove the rare cases, and suspend and resume were not
tried. Evidence is retained under `E:\Monitoring\LibreHW\handoff-2027-01-01\`.

### Graph history and memory fixes — 2027-01-01

The installed manifest before this promotion identified `22e37ca3`. The verified
SND-DESK installer promoted `5c396738` at 22:01 and kept `22e37ca3` in the
rollback slot. Both files match their manifests. The `-WhatIf` preview changed
no file and left the running process alone. The installer stopped the running
process 26 s after its last autosave. The log has no row from 22:01:10.281 to
22:01:23.614, 13.3 s.

All 12 local gates passed on `7214274e`, and the separate gate-runner suite
passed 126 assertions. `5c396738` adds documents, a comment and a test case.
Candidate verification built both Windows targets and passed Library 372,
Application 515 and Contracts 170 with the existing opt-in settings check
skipped. The candidate's SHA-256 is
`f6ad67bc82e9ff043d9c927bba7dc82e4b7da565a8dcbc986948395062155aeb`.

| Checked live | Result |
|---|---|
| Sensors | The same 713 as before, with the same identifiers |
| `Total Output` of the PSU | 231.5 W as minimum and 307.0 W as maximum within the first minute, where both were empty before, and a graph history of its own |
| Refill after the stop | All 548 sensors with logged values got them back, and no break stands without a reason. See the [forced interruption](feature-graph-lanes.md#saved-layouts-and-retained-history-2027-01-01). |
| PSU, 22:01:23 to 22:32:47 | All 17 values in all 1,818 rows. No row had a processor load of 65% or more. |
| Health after 32 minutes | One responding process at normal priority, HTTP 200, 232 readings changed in three seconds, no application crash or hang |
| Garbage | Discarded point lists took 50 MB before and next to nothing now, and byte buffers half of what they did |
| Memory | Not lower for it. Private memory was between 346 and 691 MB in the first 32 minutes, with a peak of 717 MB. At minute 32 only 107 MB were objects in use and 44 MB native memory. The garbage collector held most of the rest: 203 MB of holes between large objects, 193 MB of emptied regions and 111 MB of garbage. See the [open follow-up](feature-memory-ui-reliability.md#open-follow-ups). |

Evidence is retained under `E:\Monitoring\LibreHW\handoff-2027-01-01\`.

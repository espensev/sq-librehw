# LibreHardwareMonitor Sev IQ - Contributor and agent notes

**Project:** LibreHardwareMonitor Sev IQ local fork  
**Status:** Active implementation fork  
**Updated:** 2026-11-10
**Purpose:** keep feature work spec-first without blocking normal review, build, launch, and bugfix work.

**Machines:** current installations include SND-DESK and SND-HOST, sharing one source history
(`origin/master`; the `librehw-host` remote is a fast-forward mirror of it).
The machine matrix in `docs/README.md` is the single description of each
machine's checkout, remote, release tooling, runtime root, and live version
authority. Identify the target with the platform's machine identity and follow
its operational verification policy before writes; another machine's paths
never establish local authority.

**Portability:** shared code and instructions must not require SND-DESK's
environment-variable naming scheme on other machines. Resolve source paths
from the checkout or script location, and deployment paths from explicit
arguments and the target's own configuration/manifests. Environment-variable
shortcuts are optional where the tool supports them. Keep machine-specific
adapters, including `ops/deploy/snd-desk` and `sq-app.json`, explicitly scoped;
do not require another machine to create or rename global variables to use
the shared tooling.

This repository is not specs-only: product code exists and normal maintenance can proceed. The rule is narrower: **new features and meaningful behavior changes need a clear feature spec before implementation starts**, unless the maintainer explicitly asks for a small direct fix or exploratory spike.

## 1. First classify the task

Before editing, decide which lane the user asked for:

- **Review/audit:** inspect code, docs, build output, or runtime behavior. Stay read-only unless the user asks for fixes.
- **Build/launch/verification:** run the requested build, clean, launch, or monitoring steps. No feature spec is needed.
- **Bugfix:** fix a concrete defect. For small fixes, implement directly and document the result. If the fix changes user-facing behavior or settings/API semantics, update or create a feature spec.
- **Spec/doc refinement:** edit docs only. Keep requirements traceable to acceptance and verification.
- **New feature or behavior change:** start from the nearest current feature spec in `docs/`; when none exists, create a compact spec covering the readiness checklist below.

If a requested implementation is ambiguous and acceptance is unclear, draft the spec or ask for the missing decision before writing product code.

## 2. Source-of-truth map

- `docs/README.md`: **start here** — compact current-state, contract, implementation, and verification map.
- `docs/architecture/refactor-roadmap.md`: **current continuation checkpoint** — active
  structural phases, non-negotiable boundaries, standing prohibitions,
  preserved branch evidence, open quarantine decisions, and exit gates. Read
  before resuming the structural baseline or starting another campaign.
- `dashboard/README.md` and `docs/architecture/dashboard-extraction.md`: frontend
  ownership, direct Node tests, fixture development, and stable embedded resources.
- `docs/architecture/upstream-divergence.md`: **upstream divergence ledger** listing
  every upstream-owned file the fork modified, deleted, moved, or declined, classified
  and linked to its owning spec or commit. Update its row in the same pass as any edit
  to a file that also exists upstream.
- `docs/campaign-backlog.md`: the sequenced campaign queue — what to run next,
  its entry conditions, ownership, and exit criteria.
- `docs/campaign-playbook.md`: how to actually run a campaign here, including
  the tooling behavior and environment traps that are not obvious from this
  file. Read it before your first campaign.
- `docs/campaign-history.md`: durable per-criterion campaign acceptance ledger.
  A row here is human acceptance evidence, not authority to deploy.
- `docs/architecture/campaign-control-plane.md`: campaign truth layers,
  runtime provenance, configuration ownership, safety rules, and the
  campaign-history acceptance transition contract.
- `eng/ci/README.md`: the non-deploying gate runner, its gate classification,
  the excluded deploying keys, and the deny-list.
- `docs/features/feature-release-packaging.md`: source-test, development-build,
  immutable candidate, executable-identity, and non-deploying package-smoke
  boundaries for SND-HOST.
- `docs/features/feature-memory-ui-reliability.md`: shipped memory, ownership, efficiency, and UI-reliability contract, verification, and open follow-ups.
- `docs/features/feature-dashboard-navigation.md`: view tabs, addresses, section bar, sensor finder, and settings menu shared by all dashboard views; in implementation.
- `docs/features/feature-web-dashboard-studio-view.md`: shipped Studio dashboard behavior and verification record.
- `docs/features/feature-sensor-workspace.md`: deployed Workspace view with named profiles, ordered panels, and bounded import/export.
- `docs/features/feature-standard-context-layouts.md`: merged Standard context trims (Main/Gaming/Storage) over a materialize-swap contexts key; card gauges use only overrides and real hardware limits, promoted on SND-DESK at `b6ccb1dd` (2026-12-13).
- `docs/features/feature-thermal-trends.md`: deployed NVIDIA GPU hotspot rate sensor across native, web, CSV, and Prometheus.
- `docs/features/feature-independent-text-scaling.md`: shipped independent sensor-pane and graph-axis text scaling.
- `docs/features/feature-http-server-safety.md`: fail-closed HTTP listener host resolution and exposure contract; source implemented, live deployment not yet promoted.
- `docs/features/feature-graph-lanes.md`: promoted and live-verified on SND-DESK, including repaired manual-zoom persistence; operator layout sign-off remains separate.
- `docs/features/feature-graph-pane-controls.md`: per-pane scales, menus, sensor removal, wheel values / Shift+wheel time, explicit scope, contextual menus, one-decimal `Values` state text and scaled prompts are promoted on SND-DESK; menus, gestures, `Fixed Range...`, remove-from-graph and an installed restart passed live acceptance, while a real monitor-DPI switch and a live check of the rounded `Values` label remain open.
- `docs/features/feature-host-log-management.md`: deployed host-neutral CSV archive, retention, and task-install package.
- `docs/features/feature-csv-log-storage-efficiency.md`: source-only compact CSV numeric formatting with a non-zero significant-digit floor; not yet a candidate or live behavior.
- `docs/features/feature-host-operator-utilities.md`: planned portable thermal snapshot and report-only log evidence analyzer.
- `docs/features/feature-tailnet-fleet-view.md`: Option A phase 1 promoted to the SND-DESK runtime on 2026-10-27 (fleet poller boot, Machines panel, per-machine rendering) with regression tests and browser evidence. Listener port, panes, seeds, and live Serve changes are separate.
- `docs/features/feature-live-state-verification.md`: read-only, manifest-driven live-state verifier for the SND-HOST operational stack; report-only, no deployment authority.
- `docs/features/feature-native-ui-modernization.md`: phased native tree, graphics, graph, and Gadget 2.0 roadmap; the navigation packet (sensor filter and menus) is in implementation, the phases are not started.
- `docs/features/feature-local-release-system.md`: SND-DESK-only shallow runtime,
  publish/promotion/rollback, and launcher contract imported from the fetch-only
  upstream. Its production deployment and launcher paths fail closed to
  `snd-desk`; peer-safe non-live fixtures use isolated temporary roots. It is
  not the SND-HOST release path.
- `docs/architecture/repository-build-output-cleanup.md`: SND-DESK cleanup record and
  repeatable source-output inventory command. Its runtime and archive paths are
  peer-specific history, not SND-HOST authority.

Completed discovery and review evidence belongs in Git history. Keep unresolved
findings and current verification in the nearest feature spec instead of a
separate review archive.

When adding or changing a requirement, update the nearest feature spec, traceability note, or verification section in the same pass. A behavior change without acceptance criteria is unfinished.

## 3. Definition of ready for new features

A feature is ready for implementation only when its spec covers:

- problem and motivation;
- goals and non-goals;
- user-visible behavior, including edge cases and failure states;
- affected UI/menu paths, settings, API, logs, or data contracts;
- compatibility risks, especially upstream sync, `net472` vs `net10.0-windows`, admin rights, DPI, and hardware access;
- acceptance criteria;
- verification plan, including build commands and any manual launch/runtime checks.

## 4. During implementation

- Implement from the accepted spec, not from unstated assumptions.
- Keep edits scoped to the feature or bugfix.
- If implementation discovers the spec is wrong, update the spec before or with the code change.
- Preserve upstream compatibility unless the spec explicitly accepts a local-fork divergence. Record every accepted divergence in `docs/architecture/upstream-divergence.md`.
- Keep generated output, logs, and local scratch artifacts out of source.

Useful baseline commands:

```powershell
dotnet build LibreHardwareMonitor.Windows.Forms\LibreHardwareMonitor.Windows.Forms.csproj -c Release -f net10.0-windows -p:Platform=x64
dotnet build LibreHardwareMonitor.Windows.Forms\LibreHardwareMonitor.Windows.Forms.csproj -c Release -f net472 -p:Platform=x64
dotnet test LibreHardwareMonitor.Tests\LibreHardwareMonitor.Tests.slnf -p:Platform=x64
```

The Contracts suite includes the **data.json golden-master tests** (`DataJsonGoldenTests`): the data.json
payload is an external downstream contract, so any change touching
`WinFormsNodeSensorSnapshotSource.Capture`, `DataJsonProjection.Project`,
`HttpServer.BuildDataJsonObject`, or the serialization path must keep these green. The golden file embeds the
assembly version; after a version bump, delete
`LibreHardwareMonitor.Tests\LibreHardwareMonitor.Tests.Contracts\data.golden.json`, re-run
`dotnet test LibreHardwareMonitor.Tests\LibreHardwareMonitor.Tests.Contracts\LibreHardwareMonitor.Tests.Contracts.csproj -p:Platform=x64`
once to regenerate, and review the diff before committing.

## 5. Before handoff

For docs/spec edits:

- check that new docs are linked from the workflow or relevant spec;
- search for stale path/name claims in docs you changed;
- confirm acceptance criteria and verification sections are not empty.

For product-code edits:

- run the repo-appropriate build;
- if the edit touches a file that also exists in upstream LibreHardwareMonitor, update its row in `docs/architecture/upstream-divergence.md` and run `eng\ci\Test-LhmCiGates.ps1 -Filter Test-UpstreamDivergenceLedger`;
- launch or otherwise exercise the changed workflow when practical;
- update the spec verification log or implementation notes after the behavior is checked.

For commit, push, and live-testing handoff (owner workflow direction, 2026-11-10):

- commit validated work cleanly on `master` and push to `origin/master` plus the `librehw-host` fast-forward mirror (`git push librehw-host master:main`; never push to `upstream`), unless the maintainer explicitly asked to hold local commits;
- when handing off product-code changes for live operator testing on the active machine (for example `ops\deploy\snd-desk\Publish-LibreHardwareMonitor.ps1` and `Install-LibreHardwareMonitorRelease.ps1` on SND-DESK after `VERIFIED` machine identity), publish a candidate from the clean commit and promote it so the running deployment matches what the operator will test (if UAC blocks non-elevated stop/install, stage the candidate and provide a single elevated install command);
- do not re-publish or re-promote after docs-only or test-only follow-up commits so the previous product release stays intact in the rollback slot;
- clean disposable repository build outputs with `.\eng\Clear-LhmRepositoryBuildOutputs.ps1` (never `git clean -fdX`).

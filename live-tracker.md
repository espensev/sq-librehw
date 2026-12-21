# Campaign tracker

This tracker records source-campaign work. It does not describe or authorize a
live deployment, and a `Done` row is agent-level completion, not campaign
acceptance. Acceptance lives in `docs/campaign-history.md`.

## Plan-001 — fixture-only Avalonia sensor explorer

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| AVSPIKE-001 | Done | agent-a | package/project bootstrap and contracts | Fixture-only Avalonia explorer | Restored three isolated projects, passed the Core Release build, froze loader/snapshot interfaces, and passed 114/114 release-system assertions. Launch candidate creation internally verified clean/promotable state, but independent dual-shell current-source verification was not recorded before launch. |
| AVSPIKE-002 | Done | agent-b | bounded parser and fixtures | Fixture-only Avalonia explorer | Enforced every byte/depth/node/child/string/identity bound with atomic immutable projection; 49/49 parser and replacement cases passed. A reliable Windows ACL-denied test remains unavailable, although typed catches exist. A non-cooperative caller stream can outlive logical supersession; the app uses a bounded `FileStream`, and view-model request identity prevents stale publication. |
| AVSPIKE-003 | Done | agent-c | Avalonia shell and headless UI | Fixture-only Avalonia explorer | Covered explicit states, accessible labels, keyboard focus/navigation, cancellation, and safe errors; 19/19 UI/headless cases passed. Known `AVLN3001` source-build warning remains; attended smoke is pending. |
| AVSPIKE-004 | Done | agent-d | integration, verification, docs | Fixture-only Avalonia explorer | Added seven real parser-to-view-model cases (68 pre-D, 75/75 final) and passed 10/10 source/regression gates. Manager candidate `0.9.6-20260730-210528120-b466837` passed dual-shell exact-source verification and both package inventories contained zero Avalonia/spike entries. Attended smoke remains pending; read-only polling is worth a separate spec only. |

## Plan-002 — non-deploying CI gates and campaign history contract

Agent I is the only writer of this file. Every other Plan-002 agent returned its
row text in its result payload rather than editing here, because
`docs/README.md, live-tracker.md, data/plans/` is a declared conflict zone.

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| CIGATE-001 | Done | agent-e | non-deploying gate runner | Non-deploying CI gates | `eng/ci/Invoke-LhmGates.ps1` reads gate commands from `.codex/skills/project.toml` at run time and hard-codes none. Every configured gate must be explicitly classified or the run fails closed; a 27-pattern deny-list is applied to each resolved command immediately before execution, so a later configuration edit that adds a deploying command is still refused. Verified `-List`, `-All -DryRun`, single-gate, unknown-gate, excluded-gate, unclassified-gate, deny-list refusal, failing-gate, and `-FailFast` paths under both PowerShell engines. The full `-All` sweep passed 8/8 with the live process, root task, and CSV untouched. |
| CIGATE-002 | Done | agent-f | dispatcher and gate-runner suite | Non-deploying CI gates | `eng/ci/Test-LhmCiGates.ps1` runs every `eng/ci/tests/Test-*.ps1` in a child process of the same engine and exits 0 on an empty test root, so the `ci-gates` gate cannot fail on an unpopulated suite. `Test-GateRunner.ps1` covers all eleven required cases. Two initially passed for the wrong reason: `Set-Content -Encoding UTF8` writes a BOM that `tomllib` rejects, so fixtures failed to parse and the runner exited 2 before reaching the behavior under test, and a double-quoted Python key was stripped by native argument passing, leaving an empty expected set. Both are now asserted specifically rather than by bare exit code. |
| CIGATE-003 | Done | agent-g | read-only workflow delegation | Non-deploying CI gates | `.github/workflows/non-deploying-gates.yml` declares `permissions: contents: read` and nothing else, references no repository secret and no deployment, publish, or cloud-login action, and its single gate step delegates to the runner rather than duplicating any gate command. Eleven assertions pass. The three safety-critical ones were negative-tested: broadened permissions, an inline `dotnet test`, and an injected secret reference each failed the suite, after which the workflow was restored byte-identical. The workflow has never executed on a hosted runner because `origin` is deliberately unpushed; it is verified by YAML parse and structural inspection only. |
| CIGATE-004 | Done | agent-h | campaign-history transition contract | Non-deploying CI gates | Separated two axes that were previously conflated: plan lifecycle status answers whether the tooling registered and ran a campaign, ledger state answers whether a person accepted it. `executed` arrives the moment a plan is registered, with every criterion open, so no acceptance rule may key on plan status. `docs/campaign-history.md` adds four ledger states with named owners, a rule barring `accepted` or `closed` while any criterion is open, and five mandatory waiver fields. 31/31 campaign-control tests pass, nineteen new, eleven of which prove the rules reject broken fixtures. Plan-001 stays `partial` with criterion 9 open. Open question recorded there: criterion 1's pre-launch ordering clause was not satisfied, though its substance was verified afterwards. |
| CIGATE-005 | Done | agent-i | control-plane wiring and docs | Non-deploying CI gates | Registered the `ci` module, the `ci-gates` build gate, four smart-test mappings, and two new conflict zones in `.codex/skills/project.toml`, and claimed `scripts/Test-AvaloniaSpike.ps1` under `avalonia-tests` — the only real module-ownership gap behind the standing unassigned-files analyzer warning. Closed both open roadmap Phase 1 items, recorded the deliberate early adoption of the Phase 2 `eng/ci` path and the campaign ownership rules, and folded every still-live item from `docs/HANDOFF.md` into the roadmap and current-state docs. Retirement was initially held because `AGENTS.md` was outside this agent's ownership set; the maintainer then authorized that edit, so `AGENTS.md` now points at the roadmap and `docs/HANDOFF.md` was removed with `git rm`, the original staying recoverable at `HEAD`. |
| CIGATE-006 | Done | maintainer | post-campaign gap closure | Non-deploying CI gates | Three gaps reported by agents E, F, and I were closed under maintainer authorization. `AGENTS.md` source-of-truth map now names the roadmap as the continuation checkpoint and adds `docs/campaign-history.md` and `eng/ci/README.md`; `docs/HANDOFF.md` deleted. `Clear-LhmRepositoryBuildOutputs.ps1` gained the six Avalonia spike `bin`/`obj` paths, keeping its deliberately explicit list and passing its reparse-point and runtime-state guard suite unchanged. The analyzer `exclude-globs` gained root-relative `bin/**`, `obj/**`, `__pycache__/**`, and `.git/**`: the configured list replaces the defaults rather than extending them, and `fnmatch` gives `**` no special meaning, so `**/bin/**` never matched a repository-root `bin/`. Unassigned inventory fell 112 to 103 with zero build output remaining; the residue is three cross-cutting entry points already declared in `[smart-test.cross-cutting]`. |

## Plan-003 — Avalonia fixture explorer relocation

Agent N is the only writer of this file for Plan-003; agents J-M returned their
row text in their result payloads.

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| AVMOVE-001 | Done | agent-j | move spike projects | Avalonia fixture explorer relocation | Moved the three spike projects and the `.slnx` under `experiments/avalonia-fixture-explorer/` with `git mv`; the cluster's internal relative references resolved unchanged and the moved solution built clean in Release (0 errors). No inherited product root changed. |
| AVMOVE-002 | Done | agent-k | rewire spike config | Avalonia fixture explorer relocation | Rewired `.codex/skills/project.toml` (modules, smart-test mappings, gate commands, conflict zone, cross-cutting), relocated `Test-AvaloniaSpike.ps1` into the experiment root with fixed repository-root resolution, and updated the six Avalonia `bin`/`obj` paths in `Clear-LhmRepositoryBuildOutputs.ps1`. `Invoke-LhmGates.ps1` stayed byte-identical, proving configuration-only rewiring. |
| AVMOVE-003 | Done | agent-l | stale-reference gate | Avalonia fixture explorer relocation | Added the permanent `eng/ci/tests/Test-NoStaleReferences.ps1` with a data-driven move map and a centralized allow-list for immutable historical evidence. The CI dispatcher now discovers three test scripts. |
| AVMOVE-004 | Done | agent-m | spike-move docs | Avalonia fixture explorer relocation | Updated current path claims in `docs/README.md` and the Avalonia feature spec, and the one spike path in the structural discovery audit, so no current document references the old location. |
| AVMOVE-005 | Done | agent-n | spike-move close | Avalonia fixture explorer relocation | Added the Plan-003 ledger row and criterion evidence to `docs/campaign-history.md` without automatic acceptance, recorded the maintainer's honest deferral of the plan-001 attended smoke, closed the Phase 2 Avalonia roadmap item, and removed the completed Plan-003 section from the backlog. |

## Plan-004 — operations taxonomy

Agent U is the only writer of this file for Plan-004; agents O-T returned their
row text in their result payloads.

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| AVOPS-001 | Done | agent-o | move candidate ops | Operations taxonomy | Moved `ops/release/` to `ops/candidate/` with `git mv` (4 files, history preserved) and updated the synthetic `ops\release` mirror in `Test-LhmReleaseSystem.ps1` to `ops\candidate`. |
| AVOPS-002 | Done | agent-p | dissolve local-release | Operations taxonomy | Dissolved `scripts/local-release/` and relocated `ops/local-release/` (9 files to `ops/deploy/snd-desk/`), moved `Clear-LhmRepositoryBuildOutputs.ps1` to `eng/`, and fixed every internal `$PSScriptRoot`/repo-root/cleanup reference broken by the split. |
| AVOPS-003 | Done | agent-r | rewire config and gates | Operations taxonomy | Rewired `.codex/skills/project.toml` (modules, mappings, 4 gate commands), the spike gate's `ops\release` reference to `ops\candidate`, and extended the permanent stale-reference gate with the ops move-map and dissolved-path checks. `Invoke-LhmGates.ps1` stayed byte-identical. |
| AVOPS-004 | Done | agent-s | verify fail-closed | Operations taxonomy | Verified the relocated peer-safe fixture passes under `pwsh` (proving fail-closed guards hold on snd-host), the content-based deny-list still refuses deploying commands, and the extended stale-reference gate passes. |
| AVOPS-005 | Done | agent-t | ops-move docs | Operations taxonomy | Updated 45 path claims across 9 doc/eng files so no current document references a dissolved ops path; the stale-reference gate passes. |
| AVOPS-006 | Done | agent-u | ops-move close | Operations taxonomy | Added the Plan-004 ledger row and criterion evidence to `docs/campaign-history.md` without automatic acceptance, closed the Phase 2 operations-taxonomy roadmap item, advanced the backlog current position, and removed the completed Plan-004 section. |

## Plan-005 — documentation taxonomy

Agent X is the only writer of this file for Plan-005; agents V-W returned their
row text in their result payloads.

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| AVDOCS-001 | Done | agent-v | reorganize docs | Documentation taxonomy | Moved 13 feature specs to `docs/features/`, refactor-roadmap and repository-build-output-cleanup to `docs/architecture/`, and retired the 2 completed discovery reviews (findings folded into the roadmap). Tooling-coupled docs stay at `docs/` root. |
| AVDOCS-002 | Done | agent-w | rewire doc references | Documentation taxonomy | Updated 45 path references across AGENTS.md, docs/README, campaign-playbook, campaign-backlog, inter-doc links, the 2 deploy scripts, and extended the stale-reference gate with the doc move-map and a retired/bare-doc-path check. `scripts/task_manager.py` unchanged. |
| AVDOCS-003 | Done | agent-x | docs-move close | Documentation taxonomy | Added the Plan-005 ledger row and criterion evidence to `docs/campaign-history.md` without automatic acceptance, closed the Phase 2 documentation-grouping roadmap item (at its new `docs/architecture/` path), and removed the completed Plan-005 section from the backlog. |

## Plan-006 — verification suite boundaries

Agent AB is the only writer of this file for Plan-006; agents y, z, and aa
returned their row text in their result payloads.

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| SUITESPLIT-001 | Done | agent-y | move tests into boundary suites | Verification suite boundaries | Split the flat test project into `LibreHardwareMonitor.Tests.Library`/`.Application`/`.Contracts`/`.Attended` with 28 pure `git mv` renames (all R100, `data.golden.json` byte-identical at blob `05113704a`), retired the old csproj, added the four-project sln graph and the three-suite `LibreHardwareMonitor.Tests.slnf`, and widened both product `InternalsVisibleTo` groups to the four suite names. Per-suite totals 64/64/0, 131/130/1, and 64/64/0 sum to the exact 259/258/1 baseline with the single `LHM_LIVE_CONFIG_PATH` skip in Application; the slnf gate run reproduced 259/258/1 over exactly the three deterministic suites, both WinForms x64 Release targets built 0W/0E, and the Library suite's output contains no `LibreHardwareMonitor.Windows.Forms.dll`. Residuals for agents z/ab: `.codex/skills/project.toml` `test`/`test_fast` still invoke the deleted csproj, `Clear-LhmRepositoryBuildOutputs.ps1` lacks the four suite `bin`/`obj` paths, and ops scripts plus `AGENTS.md`/docs still name the old test paths. |
| SUITEWIRE-001 | Done | agent-z | rewire config and gates | Verification suite boundaries | Rewired every configuration and script reference to the retired flat test project: `project.toml` `test`/`test_fast` and the `winforms-net10` test command now run `LibreHardwareMonitor.Tests.slnf`, the `winforms-tests` module was renamed `dotnet-tests` (no live consumer of the old key), the data.json conflict zone and smart-test mappings point at the Contracts/Library/Application suites with a new WinForms mapping added, `New-LhmRelease.ps1` runs the slnf, `Publish-LibreHardwareMonitor.ps1` loops the three deterministic suites with per-suite OutputPath (a shared OutputPath across a multi-project invocation would collide outputs), `Test-AvaloniaSpike.ps1` runs the slnf and sums per-assembly totals via a new `-Sum` switch, and `Clear-LhmRepositoryBuildOutputs.ps1` lists the eight per-suite `bin`/`obj` paths. Extended `Test-NoStaleReferences.ps1` with 28 per-file move-map entries, dissolved-csproj/new-artifact existence checks, and a widened textual block covering `.csproj/.sln/.slnf/.json`; authored the permanent `Test-SuiteBoundaries.ps1` (13/13) pinning the Attended suite outside deterministic CI. `Invoke-LhmGates.ps1` byte-identical; dispatcher discovers 4 scripts (85/86 assertions). Known intermediate red: the widened stale check flags 12 doc files whose flat old test paths belong to agent ab's docs pass (ownership amended by the maintainer to cover all 12); everything else green. |
| SUITEVERIFY-001 | Done | agent-aa | verify suite boundaries | Verification suite boundaries | Independent verification of the y+z tree: `Invoke-LhmGates.ps1 -All` with sanitized process `PSModulePath` passed 7/8 (exit 1) — the only red is campaign-control's unittest step failing 2/31 assertions because `data/plans/plan-006.json` has no `docs/campaign-history.md` ledger row yet (ab-owned close artifact; all other gates green incl. the slnf winforms-net10 test, the 114-assertion release fixture, and `snd-desk-local-release-fixture` under powershell.exe); the dispatcher discovers 4 scripts under both pwsh 7 and PS 5.1 at 85 passed / 1 failed / 0 skipped with the single documented doc-staleness FAIL naming exactly AGENTS.md, docs/README.md, and 10 docs/features/*.md; per-suite totals 64/64/0 (Library), 131/130/1 (Application, skip = `SettingsPersistenceTests.LiveConfigCopy_LoadsAndCompactsWithinMemoryBudgets`), 64/64/0 (Contracts) sum to the recorded cae786c baseline 259/258/1 and the slnf run reproduces it over exactly the three deterministic assemblies; `data.golden.json` is a pure R100 rename (blob `05113704a`, 2015 bytes both sides, zero content hunks) with DataJsonGoldenTests 2/2 green; the product-root diff is limited to the two csproj InternalsVisibleTo ItemGroups (1 entry → 4 suite names each) plus the sln 39+/9- test-project-graph swap, with Aga.Controls/, Directory.Packages.props, and global.json untouched; the Library suite bin contains no `LibreHardwareMonitor.Windows.Forms.dll` or `Aga.Controls.dll` (Application bin does, as positive control) and its csproj references only LibreHardwareMonitorLib; the independent all-extension tracked-tree grep hits only the 12 ab-owned doc files outside the gate's immutable-history allow-list; and the live five-point proof is unchanged — one process (PID 32244) at the live exe, root task `\LibreHardwareMonitor` Running/267009 with matching action and working directory, `/`, `/data.json`, `/metrics` all HTTP 200 on 192.168.2.5:8080 (socket PID 4, localhost refused), and the 2026-08-01 CSV growing (+254,931 B in ~109 s). |
| SUITECLOSE-001 | Done | agent-ab | docs and campaign close | Verification suite boundaries | Updated all 15 stale path claims across the 12 gate-flagged current docs to the four-suite layout — the baseline/per-doc `dotnet test` commands now run `LibreHardwareMonitor.Tests\LibreHardwareMonitor.Tests.slnf -p:Platform=x64` (`AGENTS.md`, `docs/README.md`, nine feature docs), `docs/README.md` gained the three per-suite csproj commands as focused variants, the `AGENTS.md` golden-master procedure (deletion path and targeted regeneration re-run) and the `feature-host-operator-utilities.md` `DataJsonGoldenTests` filter command point at the Contracts suite, and the spike spec's avoid-list names the suite projects and slnf — after which `Test-NoStaleReferences.ps1` exits 0 (51/51) and the dispatcher reports 4 scripts at 86 passed / 0 failed. Added the Plan-006 ledger row (`executed`/`implemented`, Met 9 / Open 1 / Waived 0) and the verbatim 10-criterion table with y/z/aa evidence — criterion 8 stays honestly `open` because the full `-All` sweep from the final tree is the maintainer's post-close step (aa's 7/8 sole red was the campaign-control unittest requiring this very ledger row; it now passes 31/31) — and mechanically repaired the plan-004/005 ledger row malformation (plan-004's evidence cell had slid onto plan-005's row as a trailing column) plus the plan-005 evidence filename, which pointed at a nonexistent doc. Closed the three Phase 3 suite-split roadmap items with (Plan-006, 2026-08-01) tags leaving characterization open as plan-007, set the checkpoint queue to A1, A2, plan-007, deleted the backlog's plan-006 section, and advanced the current position (next campaign `plan-007`, next agent letter `ac`). Final verification: campaign-control unittest 31/31, stale gate exit 0, dispatcher 4 scripts 86/0/0, preflight ready with only the expected mid-campaign dirty-tree warning, and guarded cleanup (`-WhatIf` reviewed, exactly the 23 configured paths) after which `git clean -ndX` lists only `data/tasks.json` and `data/analysis-cache.json`; `git diff --check` is clean for every ab-owned file and clean tree-wide under `core.whitespace=cr-at-eol` — the literal run exits 2 solely on CR-at-EOL false positives on 40 added CRLF lines of `LibreHardwareMonitor.sln` (byte-proven: file is 116/116 CRLF with zero real trailing whitespace). |

## Plan-007 — characterization tests before extraction

Agent AF is the only writer of campaign truth. AC, AD, and AE returned committed
test-only results from isolated worktrees; AF independently verified the
integrated tree and recorded the result without accepting the campaign.

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| CHARLIFE-001 | Done | agent-ac | hardware lifetime characterization | Characterization tests before extraction | Source commit `f019266` integrated as `691c6dc`; one new Library file adds four facts for dynamic-group forwarding/detachment/reverse close, rollback/retry, NVIDIA partial-factory cleanup/lease release, and storage unsubscribe/device close. Focused result 4/4; full Library 68/68. |
| CHARORDER-001 | Done | agent-ad | ordered option/reset and shutdown characterization | Characterization tests before extraction | Source commit `f3ce3f7` integrated as `74592e4`; two existing Application files add four coordinator and four shutdown facts. Focused result 19/19; isolated Application result 139 discovered, 138 passed, and the one existing opt-in skip. |
| CHARSET-001 | Done | agent-ae | settings projection and persistence characterization | Characterization tests before extraction | Source commit `628debb` integrated as `ca5b471`; one new and two existing Application files add exactly eight facts. New-fact result 8/8; AF's settings regression passed 58 with the one existing opt-in skip, and the integrated Application suite was 147 discovered/146 passed/one skipped. |
| CHARCLOSE-001 | Done | agent-af | independent verification and campaign close | Characterization tests before extraction | This row's containing closure commit starts from integrated `ca5b471`; the returned handoff SHA is the non-self-referential commit identifier. AF reproduced focused 4/4, 19/19, and 58 passed/one existing skip; aggregate 279/278/1; both x64 Release builds 0W/0E; final CI 8/8 included; preflight and Git checks green. Read-only live proof found one exact-path process, matching Running task, and three HTTP 200s; CSV grew from 102,429,441 bytes at 12:50:40+01:00 to 103,246,180 at 12:59:02+01:00 (+816,739; +2,323,159 from the supplied before sample). Plan lifecycle remains `executed`; ledger state is `implemented`, not `accepted`. |

## Plan-008 — immutable sensor snapshot and data.json projection

Agent AI is the only writer of campaign truth. AG and AH returned committed
source/test results from isolated worktrees; AI independently verified the
integrated tree and recorded the result without accepting or deploying it.

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| SNAPCAP-001 | Done | agent-ag | immutable snapshot capture | Immutable sensor snapshot and data.json projection | Source `dbc7e5dd20b49ceba1f5827d4e2cb3e31158a856` integrated as `cbd1013c431cb745c6f30420755491963197c843`, stable patch-id `9b8bb96abbaffabc9fb75940c91f7deff9029345`; the three owned blobs match. Added detached internal snapshot/value/node types, recursive `Node.SyncRoot` capture, preserved order/hidden nodes/opaque IDs/formatted-raw triples/legacy images, and five focused Application facts. Independent result 5/5; integrated Application 152 discovered/151 passed/one established opt-in skip; WinForms net472 Release 0W/0E. The corrected planning baseline uses `ApplicationModel.Snapshots` after the original namespace caused 17 CS0234 collisions. |
| JSONPROJ-001 | Done | agent-ah | pure data.json projection | Immutable sensor snapshot and data.json projection | Source `215190f93a7494331a5d534e66fbff2b516f120d` integrated as `3a31eb59039a4ce51be642534d8ac9458e9441fd`, stable patch-id `a00a0babf9417a688fe5483d6fba0c644bdd5d24`; the three owned blobs match. Added the ordered pure projector and rewired only `BuildDataJsonObject` capture/projection while preserving `WriteDataJson` and all other HTTP paths. Independent results: projector 3/3, golden 2/2, Sensor plus Prometheus 47/47, Contracts 67/67, web 315/315 plus 18/18, both Release builds 0W/0E; golden blob `05113704acc6fefeb4128004b3f523d876fbcec4` and SHA-256 `BEBDE807A7F0037827E16CFBC1F41707701F2BEE7232385C3D2EAEBD2261D2F3`. |
| SNAPCLOSE-001 | Done | agent-ai | independent verification and campaign close | Immutable sensor snapshot and data.json projection | This row's containing closure commit starts from integrated `3a31eb59039a4ce51be642534d8ac9458e9441fd`; the returned handoff SHA is the non-self-referential commit identifier. AI reproduced all focused counts and exact 287/286/1 aggregate, both WinForms Release targets 0W/0E, Avalonia 75/75, web 315/315 plus 18/18, and final CI 8/8 included. Two read-only live samples retained PID 14876, exact Running task, and three HTTP 200s while CSV grew 118,509,168 to 119,129,453 bytes (+620,285). Phase 4 item 1 is complete/in progress, Plan-009/`aj` is next, A1 remains person-only, and ledger state is `implemented`, not `accepted`; no candidate or live change occurred. |

## Plan-009 — HTTP listener dispatch service extraction

Agent AL is the only writer of campaign truth. AJ and AK returned committed
test/source results from isolated worktrees; AL verified the integrated source
and records `implemented`, never accepted or deployed.

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| HTTPWIRE-001 | Done | agent-aj | HTTP wire characterization | HTTP listener dispatch service extraction | Planning baseline `a45790c646ce40be00c627dbcc1f99f681a3f639`; initial source `ad1cc8d7d41502e7a87e8940fbaaf08e2f62f192`, tightened and integrated as `0a35c488e25b1ab61a7849430eed4f970a0e81b3`. One new Contracts file contains exactly six facts for route/status/header, identity/gzip, mutation method/origin, Basic auth, fault closure, and lifecycle. It passed 6/6 before and after extraction; combined wire/lifetime/auth passed 12/12 and Contracts 73/73. HTTP.sys PID-4 listener snapshots were identical around the closure run, with zero new listener. |
| HTTPADAPT-001 | Done | agent-ak | extract listener dispatch adapter | HTTP listener dispatch service extraction | Source `263eef4f3773a1290f5751aa4b6b5afad25738ab` integrated as `b510f47deb06e561a9c17c9767f830282ed8a345`, stable patch-id `69703ba3d34bb0d773c39fa1c3abec495e7763b7`; both owned blobs match. Added the internal sealed net472-compatible listener service and moved only lifecycle/accept/pool/cancel/fault/close/drain mechanics while `HttpServer` retains its facade, auth, routes, mutations, resources, data.json, Prometheus, buffering/gzip, and writers. Wire 6/6, family 12/12, broader 68/68, Contracts 73/73, and both Release builds 0W/0E. |
| HTTPCLOSE-001 | Done | agent-al | independent verification and campaign close | HTTP listener dispatch service extraction | AL reproduced wire 6/6, family 12/12, broader 68/68, Contracts 73/73, aggregate 293/292/1, both WinForms Release targets 0W/0E, Avalonia 75/75 with established AVLN3001, release fixture 114/114, and web 315/315 plus 18/18. Golden blob/SHA remain exact. The post-ledger CI rerun passed all 8 included gates; campaign-control ran 35/35 and dispatcher 86/86. Authoritative-main validation/preflight passed, analyzer was high confidence with only the standing unassigned-inventory warning, and guarded cleanup left only the preserved ignored ledger/cache. All three campaign worktrees and branches were removed after ancestry or patch/blob proof. Read-only live proof retained PID 14876, exact Running task, three HTTP 200s, and CSV +10,848 bytes in six seconds. Plan status is `executed`, ledger `implemented` with all 12 criteria met, not `accepted`; no candidate or live change occurred. |

## Plan-010 — application lifecycle and polling coordinator

Agent AO is the only writer of campaign truth. AM and AN returned committed
source results; AO independently verified the integrated source and records
`implemented`, never accepted or deployed.

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| LIFECYCLE-001 | Done | agent-am | lifecycle and polling coordinator | Application lifecycle and polling coordinator | Initial source `6871323b915d1ef005dae4e52b6f9b5d27ee959e`, race fix/final integration `7fc7f77a7c0aac8f8e70f3ea330d266fd9b0e14b`; stable patch IDs `1aaf2562b203fd1b24456e15a83f4b58ba7506fb` and `0188d2b716d3859b9d33d54970f498c92feec7be`. Added only the internal coordinator and its eight-fact test file. Lifecycle passed 8/8, all coordinator families 27/27, Application 159 passed plus one established skip/160, and both Release targets 0W/0E. |
| LIFECYCLEWIRE-001 | Done | agent-an | wire MainForm lifecycle | Application lifecycle and polling coordinator | Source/integration `479c89b78bdac19983632c7729aaea6604d49947`, stable patch ID `3cee8c8bea11c02fb88a5be18d14e64d623ff54e`; owned blobs match integration. Rewired `MainForm` and changed only two comment lines in `UiShutdownCoordinator`. Coordinator families passed 27/27, lifetime 18/18, Application 159+1/160, and both Release targets 0W/0E. PawnIO policy and prompt/install-before-open order remain in `MainForm`; the sequence now starts after the lifecycle barrier rather than synchronously in construction, a reviewed policy-neutral timing deviation that lets shutdown track and drain it safely. |
| LIFECLOSE-001 | Done | agent-ao | independent verification and campaign close | Application lifecycle and polling coordinator | This row's containing closure commit starts from integrated `479c89b78bdac19983632c7729aaea6604d49947`; the returned handoff SHA is the non-self-referential commit identifier. AO reproduced lifecycle 8/8, coordinator families 27/27, lifetime 18/18, Application 159+1/160, Contracts 73/73, aggregate 300+1/301, both WinForms Release targets 0W/0E, Avalonia 75/75 with established AVLN3001, web 315/315 plus 18/18, and final CI 8/8 included. Golden blob/SHA and every protected diff remain exact; campaign tests passed 23/23 and 35/35, affirmative Plan-010 validation passed, analyzer was high confidence, and the generated plan rendered twice byte-identically at 17,217 bytes/SHA-256 `312C170A1261461E3455E387BDCA7098C2E9C6EF395DA8C32FC5EBE417AF2D1B`. Guarded AO cleanup removed only verified in-worktree reproducible outputs and left both ignored previews empty. Read-only live proof at 2026-08-01T21:19:37Z retained PID 11980, exact Running task, three HTTP 200s, and CSV growth of 12,781 bytes in seven seconds. Plan status remains `executed`, ledger `implemented` with all 12 criteria met, Plan-011/agent `ap` is next, A1 remains person-only, and no candidate or live change occurred. |

## Plan-011 — settings projection and persistence coordination

Agent AR is the only writer of campaign truth. AP and AQ returned committed
source results; AR independently verified the integrated source and records
`implemented`, never accepted or deployed.

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| SETPERSIST-001 | Done | agent-ap | settings persistence coordinator | Settings projection and persistence coordination | Source/integration `e58e38dc3ea4bd2fd43f066500546d9377df14da`, stable patch ID `4fd7e4935b7667f551afa2052cce77bbd6779fb1`; coordinator/test blobs `ccccdbd308d5fbc31c2a2a7acaef75fe06a1f1b8` and `bb1f0e8bbf49802ec8416ffaf4b1a81b82e0237b` match integration. Added only the internal delegate-driven coordinator and exactly seven deterministic facts. Coordinator passed 7/7, focused settings 65+1/66, Application 166+1/167, and both Release targets 0W/0E; barrier-backed ordering proves final save persists the latest projection without a hang. |
| SETWIRE-001 | Done | agent-aq | wire MainForm settings | Settings projection and persistence coordination | Source/integration `8f68c09c0a89bcd0424e88c97d054ba7a390ff97`, stable patch ID `32b27bfa0cc0431f0298f345cc560a57a9648140`, MainForm blob `13d2a728857fb647f9a426aaa66b6dae4635d2fb`. Modified only `MainForm` to compose the coordinator while retaining exact UI/server projection order, keys/values, autosave timer, debug policy, error messages, and final shutdown-save placement. Settings passed 65+1/66, lifecycle families 27/27, Application 166+1/167, Contracts 73/73, and both Release targets 0W/0E. |
| SETCLOSE-001 | Done | agent-ar | independent verification and campaign close | Settings projection and persistence coordination | This row's containing closure commit starts from integrated `8f68c09c0a89bcd0424e88c97d054ba7a390ff97`; the returned handoff SHA is the non-self-referential commit identifier. AR reproduced coordinator 7/7, settings 65+1/66, lifecycle 27/27, Application 166+1/167, Contracts 73/73, aggregate 307+1/308, both WinForms Release targets 0W/0E, Avalonia 75/75 with established AVLN3001, web 315/315 plus 18/18, and final CI 8/8 included. AP/AQ ancestry, patches, blobs, protected diff, golden blob/SHA, affirmative plan validation, high-confidence analyzer, docs/truth agreement, sanctioned render idempotence, Git checks, and guarded cleanup pass. Fresh read-only live proof at 2026-08-02T03:19:19+01:00 retained PID 11980, exact Running task/listener, three HTTP 200s, and CSV growth of 12,885 bytes in six seconds. Plan status remains `executed`, ledger `implemented` with all 11 criteria met, Plan-012/agent `as` is next, A1 remains person-only, and no candidate or live change occurred. |

## Plan-012 — WinForms presentation surface adapters

Agent AV is the only writer of campaign truth. AS, AT, and AU returned
committed source results; AV independently verified the integrated source and
records `implemented`, never accepted or deployed. This campaign ran inline in
the primary checkout in dependency order rather than in per-agent worktrees;
exclusive file ownership was preserved and no `merge` was run.

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| PRESCONTRACT-001 | Done | agent-as | presentation surface contract and twelve facts | WinForms presentation surface adapters | Source/integration `36c74675fa581ca44dd4519c6c461ab627b9c444`, stable patch ID `812a984a385e6efd4c2a43286e5a1f344ce39f84`; coordinator/test blobs `c456031b9b8565cf2685a81e9bc2f2804be7289c` and `3efdc4a5e2257375fa0d0fc609a6fcf38a030365`. Added only the four internal net472-compatible presentation ports, one internal sealed `PresentationSurfaceCoordinator`, and exactly twelve deterministic facts. Coordinator passed 12/12, Application 178+1/179, and both Release targets 0W/0E. An absent gadget is modelled as an absent port, so the coordinator reports it unavailable and no-ops instead of throwing. |
| PRESADAPT-001 | Done | agent-at | bind concrete WinForms surfaces | WinForms presentation surface adapters | Source/integration `7d2600bb38eb28c7f328eef07041755a4e854c16`, stable patch ID `b830c45cf28b1be82fd6e0484d6785fd2931bf02`, adapter blob `3788ebbcbdea0d8d6f65c3428b48a92b201289c8`. Added only thin one-for-one adapters over the existing `TreeViewAdv`, `PlotPanel`, `SystemTray`, and optional `SensorGadget`; event add/remove accessors delegate directly to the wrapped events so the raising surface stays the sender. No wrapped surface class changed. Coordinator 12/12, surface regression slice 52/52, Application 178+1/179, and both Release targets 0W/0E. Concern reported to the coordinator: the spec's "unavailable-gadget null object" is expressed as a factory returning an absent port, because a non-null null object would be reported available by the AS contract. |
| PRESWIRE-001 | Done | agent-au | wire MainForm presentation seam | WinForms presentation surface adapters | Source/integration `444dfd7107b6b2d137a2162f8b2746b545b934bc`, stable patch ID `f4291d4e50fb5646bb07847e35828e139db10144`, MainForm blob `9a8de7461319e2868799c6bcf3bda97bd2f362b3`. Modified only `MainForm.cs` (48 insertions, 47 deletions), replacing the three concrete presentation fields with one readonly coordinator while retaining construction phase, UI-thread policy, plot docking/parenting, menu policy, lifecycle, settings, and exact shutdown order. Coordinator 12/12, focused family 61/61, Application 178+1/179, Contracts 73/73, aggregate 319+1/320, both Release targets 0W/0E. Deliberate scope call: the layout and menu-policy `treeView.Invalidate()` calls in `ApplySensorTreeLayout`, `AutoFitTreeColumns`, `_showPlot.Changed`, and the plot-selection rebuild stay direct, per the criterion retaining direct tree interaction/layout in `MainForm`; only the post-poll tree redraw routes through the coordinator. |
| PRESCLOSE-001 | Done | agent-av | independent verification and campaign close | WinForms presentation surface adapters | This row's containing closure commit starts from integrated `444dfd7107b6b2d137a2162f8b2746b545b934bc`; the returned handoff SHA is the non-self-referential commit identifier. AV reproduced coordinator 12/12, focused family 61/61, Application 178+1/179, Contracts 73/73, Library 68/68, aggregate 319+1/320, both WinForms Release targets 0W/0E, Avalonia 75/75 with established AVLN3001, web 315/315 plus 18/18, release fixture 114/114, and CI gates passed 8, failed 0, refused 0 with only self-referential `ci-gates` skipped. AS/AT/AU ancestry, patch IDs, blobs, the four-file source-scope diff, the empty protected diff, and golden blob `05113704acc6fefeb4128004b3f523d876fbcec4` / SHA-256 `BEBDE807A7F0037827E16CFBC1F41707701F2BEE7232385C3D2EAEBD2261D2F3` all verify. Plan-012 validation has no errors with only standing unassigned-inventory warnings, preflight is ready, the analyzer covers 570 files and 166,867 lines, and campaign-runtime regression passed 35/35. Fresh read-only live proof at 2026-08-02T22:13:39Z is VERIFIED `snd-host` and retained PID 11980, the exact Running root task and working directory, three HTTP 200s on `192.168.2.5:8080`, and CSV growth of 9,279 bytes. Post-hoc truth review corrected the ledger to `implemented` with 11 met, criterion 10 open, and 0 waived: the inline run did not satisfy the required per-agent worktree/native-fast-forward clause, and no waiver exists. Phase 4 remains complete, Plan-013/agent `aw` followed historically, A1 remains person-only, and no candidate or live change occurred in this campaign. |
| PRESRECON-001 | Done | agent-review | post-hoc truth and visual reconciliation | WinForms presentation surface adapters | On 2026-08-05 the review corrected the Plan-012 ledger, plan backfill, backlog, roadmap, tracker, and brief without changing exit-criterion text or fabricating a waiver. Final Chrome inspection at 1440x900 and 390x844 covered top/middle/footer, all grid collapses, contained code scrolling, both accessible SVG names, all 6 fragment and 10 file links, reduced-motion behavior, zero console warnings/errors, and all 21 wide-layout keyboard focus stops with a visible 3px outline. There was no document-level horizontal overflow, clipping, overlap, duplicate ID, or missing image alternative. Mobile intentionally hides the five shortcut navigation links while retaining the skip link and all content; this is recorded as an informational tradeoff, not an acceptance claim. |

## Plan-013 — Hardware lifecycle seams

Agent AZ is the only writer of campaign truth. AW, AX, and AY returned
committed source results; AZ independently verified the integrated source and
records `implemented`, never accepted or deployed. This campaign ran inline in
the primary checkout in dependency order rather than in per-agent worktrees;
exclusive file ownership was preserved and no `merge` was run.

| ID | Status | Owner | Scope | Issue | Update |
|---|---|---|---|---|---|
| HWREG-001 | Done | agent-aw | extract Computer group registry | Hardware lifecycle seams | Source/integration `8745660e479f5a95d9758a6613ae73bc0ecc567a` touches exactly `Computer.cs`, the new internal sealed `HardwareGroupRegistry`, and its eleven-fact test file. The registry owns the group list and lock, Add/Remove/RemoveType, reverse-order drain, IHardwareChanged forwarding, notification ordering, and first-failure aggregation through `Func<HardwareEventHandler>` subscriber-presence accessors; `Computer` keeps lifecycle guards, retry/versioning, OpenDependencies, SMBios, and category policy with `_groups`/`_lock` aliased to the registry. Facts pin registration/dedupe, forwarding only while registered, reverse drain, notifications outside the lock, first-failure aggregation, AddGroups category order, the IntelGpu-depends-on-CpuGroup quirk, and AMD/Intel live-list Hardware semantics. Agent-reported: 11 new facts, Library 79/79, Application 178+1/179, Contracts 73/73, aggregate 330+1, both Release targets 0W/0E, no contract defects. |
| NVSEAM-001 | Done | agent-ax | NVIDIA lifecycle seams | Hardware lifecycle seams | Source/integration `ff5c9134fcb295029247ea104fbb7d106cea2e38` touches exactly `NvidiaGroup.cs`, the new `NvidiaGroupLifecycle.cs` carrying four internal collaborators (lifecycle, NVML lease tracker, monitor loop, discovery), and its six-fact characterization file. `NvidiaGroup` remains the IGroup facade; facts pin driver-restart lease-first ordering, late lease release on in-flight refresh, the bounded monitor error queue, handle-diff commit ordering, and the bounded monitor join that never runs on the monitor task. Agent-reported: 6 new facts pinned pre-extraction and green post-extraction unmodified, Library 85/85, Application 178+1/179, Contracts 73/73, aggregate 336+1, both Release targets 0W/0E; existing snapshot/lifetime tests unmodified. |
| STSEAM-001 | Done | agent-ay | storage lifecycle seams | Hardware lifecycle seams | Source/integration `5de63074004847f600305e2ee4667a71e8fdfe6e` touches exactly `StorageGroup.cs`, the new `StorageGroupLifecycle.cs` carrying the lifecycle collaborator plus the internal 256-cap `StorageInitializationChangeBuffer`, and its eight-fact characterization file. `StorageGroup` remains the IGroup facade; facts pin subscribe-before-enumerate, bounded pending-change coalescing, redundant late-add close, and unsubscribe-failure retry ownership. Agent-reported: 8 new facts pinned pre-extraction and green post-extraction unmodified, Library 93/93, Application 178+1/179, Contracts 73/73, aggregate 344+1, both Release targets 0W/0E; existing lifetime tests unmodified. |
| HWSEAMCLOSE-001 | Done | agent-az | independent verification and campaign close | Hardware lifecycle seams | This row's containing closure commit starts from integrated `5de63074004847f600305e2ee4667a71e8fdfe6e`; the returned handoff SHA is the non-self-referential commit identifier. AZ independently reproduced: source-scope `ce33b82..HEAD` exactly the three modified Lib files plus six new files with the explicit protected diff empty and `IComputer.cs` blob-identical (`d8933d84`); Library 93/93 (68+11+6+8), Application 178+1/179, Contracts 73/73, deterministic aggregate 344+1/345; both WinForms x64 Release targets 0W/0E; Avalonia 75/75 with only established AVLN3001; web 315/315 plus 18/18; release fixture 114/114; CI gates passed 8, failed 0, refused 0 with only self-referential `ci-gates` skipped (sanitized process PSModulePath for the documented PS 5.1 Get-FileHash condition; no gate or runner change). Golden blob `05113704acc6fefeb4128004b3f523d876fbcec4` / SHA-256 `BEBDE807A7F0037827E16CFBC1F41707701F2BEE7232385C3D2EAEBD2261D2F3` exact at both ends. Plan-013 validation has no errors with only standing unassigned-inventory warnings, preflight is ready, the analyzer is high confidence at 582 files/172,560 lines, campaign-runtime regression passed 35/35, `git diff --check` is clean, and the sanctioned render is byte-identical across three samples at 20,008 bytes/SHA-256 `2306DAEE4CB616209CA892D2194382F4559080A812B4133CFC459E39544F318B` with the plan JSON delta limited to `updated_at`. Guarded cleanup left `git clean -ndX` listing only the two ignored data files. Fresh read-only live proof at 2026-08-03T03:11:36Z is VERIFIED `snd-host` and retained PID 11980 at the exact live EXE, the Running root task with exact action/working directory, three HTTP 200s on `192.168.2.5:8080` (15,712/155,444/166,425 bytes), and current-day CSV growth of 19,290 bytes in eight seconds. Plan status remains `executed`, ledger `implemented` with all 12 criteria met, Phase 5 is complete, Plan-014 stays gated, agent `ba` is next, A1 remains person-only, and no candidate or live change occurred. |

## Handoff — upstream sync and UI navigation (2026-12-22)

Not a numbered campaign. **Nothing here is delivered yet.** `master`, `origin` and
`librehw-host` are still `26535aa6`. No branch below is pushed.

**Request:** sync the fork with official LibreHardwareMonitor, review it, then make
the web and native navigation more intuitive.

### Lanes

Both live under `%MACHINE_CODE_ROOT%DevHome\worktrees\sq-librehw\`.

| Lane | Branch | State |
|---|---|---|
| `upstream-sync-20261221` | `wt/upstream-sync-20261221` | Integration branch. Clean. |
| `native-nav-20261222` | `wt/native-nav-20261222` | `76b39a76` (wip). I stopped the builder at 87b005ee. Build, tests and captures are unverified. |

Commits on the integration branch:

- `4af851e9` merges upstream `ca275536` (0 behind).
- `354470e3` adds the navigation specs.
- `df02f717` fixes a test that failed between 00:00 and 01:00.
- `28d42a45` fixes every finding of an independent review that rejected the merge.
- `92314374` (wip) rebuilds web navigation.

Live SND-DESK runtime: still `b6ccb1dd`, healthy at 00:45.

### Checks

| Check | Result | Code checked |
|---|---|---|
| Library / Application / Contracts tests | 216/216, 427 + 1 skip, 150/150 | `28d42a45` |
| net472 app build; ledger gate | 0 warnings, 0 errors; 15/15 | `28d42a45` |
| All 11 gates; `Test-LhmCiGates` | passed; 126/0 | `4af851e9` only |
| Dashboard selftest; Node suites | 364/364; 87/87 | `92314374` |
| Browser check, fixture readings | 116/116 | `92314374` |
| Browser check, live readings | **not finished** (last full run 114/115; that check is since fixed) | |

No Windows build or Contracts run covers `92314374`. The exe embeds the web files.

### Next, in order

1. In the native lane: finish, build, run Application tests, review the captures.
2. Merge it into the integration branch. Expect conflicts in `MainForm.cs` and
   `upstream-divergence.md`.
3. Finish `docs/features/feature-dashboard-navigation.md`:
   - Section bar: section links first, `Layout` select at the right.
   - Groups: CPU, GPU, Memory, Storage, Motherboard, Power supply, Other, Network.
   - First-reading limits (1600 / 420 px): Standard 234/330, Studio 520/640, Workspace 340/480.
   - Tick only verified acceptance boxes, add the verification log, set the status.
4. Update docs that name moved menus: `feature-http-server-safety.md`
   ("Remote Web Server > Run") and `feature-upstream-sync-2026-10-19.md`
   ("Options > Hardware Driver").
5. Run all suites, both builds, all gates, and the browser check on both data sources.
6. Fast-forward `master`. Push `origin master` and `librehw-host master:main`. Never push `upstream`.
7. Publish and promote per `AGENTS.md`. Compare sensors with the baseline.
   Confirm the web server refuses a foreign `Host`. Run the browser check on it.
8. Record the promotion, clean build outputs, and remove both lanes with
   `New-DevHomeWorktree.ps1 -Remove`.

### Saved outside the repo

`E:\Monitoring\LibreHW\handoff-2026-12-22\` holds:

- `sensors-before.tsv` and `data-before-b6ccb1dd.json`: the 604 live sensors before the merge.
- `serve-live.mjs`: `node serve-live.mjs <lane>\dashboard\web` serves new web files with
  live readings. Then run `node tests/browser-check.mjs http://127.0.0.1:18999/`.
- `shellview\`: source of the native window capture harness (read its `README.txt`).

### Facts for the final report

- **HAWK** stays opt-in. It is Microsoft-signed, but 1.0.0 only since 2026-12-04. Upstream
  issue 2702 reports missing CPU readings and a restart on 9950X/X870. PawnIO 2.2.0 is default.
- **Real hardware:** the merged library keeps all 604 sensor ids, types and units. It adds
  43 CPU and 20 NIC sensors.
- **Web, before:** eight controls dead since `5cc2856a`. Clicking a reading threw the page
  thousands of pixels. Per-core groups closed themselves. Workspace sparklines never drew.
- **Web, after (1600 / 420 px):** header 98 px in every view (was 114/61 and varying).
  Phone pinned header 49 px (was 363–399). First reading: Standard 210/302 (was 234/512),
  Studio 480/634 (was 600/1021), Workspace 306/460 (was 996/2030).
- **Native, before:** values cut off at 150% in Compact Mode, two GPUs with the same
  shortened name, no search, scattered menus.
- **Live build:** `b6ccb1dd` predates the merged web-server host check. Promotion adds it.
- **SMBus:** the first hardware probe wrote registers at `0x49` and `0x61` through a package
  default. The fork turns that default off. Keep it off. The operator was told.
- A native test once raised an exception dialog on the desktop. The live app was not affected.
  **No test may show a window.**

**Not verified:** HAWK on hardware, driver switching on hardware, USB hot-plug, SND-HOST, Linux.

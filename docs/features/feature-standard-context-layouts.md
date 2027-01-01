# Feature Spec: Standard Dashboard Context Layouts

**Status:** source merged and browser-fixture-verified; PR #29 merged to master
2026-07-21 (merge `04a04aa`, selftest 306/306). No live runtime promotion was
performed in this packet.
**Updated:** 2026-12-22. The page labels a context `Layout` and shows the control
only in Standard; see [dashboard navigation](feature-dashboard-navigation.md).

## Problem

Standard keeps one global trim. Operators who alternate activities (desktop
monitoring, gaming, storage triage) either re-hide and re-pin sensors by hand on
every change or leave the union of everything visible.

The 2026-07-04 spike on `worktree-dashboard-templates` (PR #29) prototyped
per-route dashboard layouts, but it predates the `sq.dashboard.v1` state model,
the shipped Workspace view, and the current masthead. The original spike remains
only in the merged lineage: `0fde201` restored all three spike files to the
master baseline before the proper rebuild, so none of the spike content shipped.

## Relationship to shipped Workspace profiles

Workspace already ships host-neutral `Main`, `Gaming`, `Storage`, and `Thermal`
profiles. These are different mechanisms and both remain:

| Surface | Mechanism | What it holds |
|---------|-----------|---------------|
| Workspace profiles | Curated panel documents in their own root view | Named panels with exact SensorId membership |
| Standard contexts (this spec) | Alternate trims of the full Standard console | Hidden set, pins, primaries, order, styles |

The page calls it `Layout`, and it applies only to Standard; the spec reuses the
`Main`/`Gaming`/`Storage` names deliberately so both features share one mental
model of the operator's current activity.

## Decisions

| Choice | Decision | Reason |
|--------|----------|--------|
| Control | Dropdown in Standard's section bar, not the spike's tab bar | The tabs switch views; a layout only changes what Standard shows |
| Context set | Fixed `main` / `gaming` / `storage` | Matches the deferred lane; free-form named layouts are already served by Workspace |
| Storage | Materialize-swap: `sq.dashboard.v1` stays the single live authority; parked trims live in a new `sq.dashboard.contexts.v1` key | Zero change to every existing read/write/telemetry path; old tabs and old builds never touch the new key |
| Per-context fields | Exactly the 13 curation fields listed below | Telemetry caches, device prefs, and shared overrides must not fork |
| First entry to a context | Seed by copying the current trim | The feature is variant trims of the console, not rebuilds from scratch |
| Scope | Standard view only; the selector is absent under Studio/Workspace | No control where it has no effect |

## Goal

Add a `Context` selector to the masthead that switches the Standard dashboard
between three independently persisted trims (`Main`, `Gaming`, `Storage`)
without touching telemetry, global preferences, Studio, or Workspace.

Per-context fields (the curation subset of `sq.dashboard.v1`):
`hiddenSensorIds`, `pinnedCards`, `panelOrder`, `pinnedOrder`, `graphsEnabled`,
`collapsedPanels`, `cardStyle`, `primaryCards`, `primaryCardsCustomized`,
`cardOrder`, `rowOrder`, `netAdapterOrder`, `hiddenNetAdapters`.

Global fields (never forked): `paused`, `rate`, `theme`, `viewTheme`, all
`studio*` preferences, `sensorAliases`, `rangeOverrides`, and the telemetry
caches `observedMax` and `powerLimitSamples`.

## Non-goals

- No context name in the address. Views and sections have addresses; a context
  does not, and the spike's `#/main` router is not rebuilt.
- No cross-tab `storage`-event synchronization in this slice; the existing
  last-write-wins multi-tab caveat applies unchanged and stays documented.
- No contexts for Studio or Workspace, and no changes to shipped Workspace
  behavior, markup, or state.
- No renameable or user-defined contexts.
- No schema change to `sq.dashboard.v1` itself: no new fields, no version bump.
- No changes to `data.json`, CSV, Prometheus, routes, WMI, hardware access, or
  `AssemblyVersion`.

## State and behavior

New storage key `sq.dashboard.contexts.v1`:

```json
{
  "version": 1,
  "active": "main",
  "saved": {
    "gaming":  { "hiddenSensorIds": [], "...": "curation subset only" },
    "storage": { "hiddenSensorIds": [], "...": "curation subset only" }
  }
}
```

Invariants and behavior:

- `sq.dashboard.v1` always holds the **active** context's trim; `saved` holds
  only inactive contexts (normalization drops `saved[active]`), each entry
  normalized through the same cleaners as the live state and containing only the
  13 curation fields.
- Switching `A -> B`: park `A`'s curation subset under `saved[A]`; take
  `saved[B]` if present, otherwise seed from the current subset; apply onto the
  live state through `normalizeDashboardState`; persist the contexts key first,
  then `sq.dashboard.v1`; repaint and rerender. Same-context selection is a
  no-op with no storage writes.
- Stage the new contexts record with an extra `pending` copy of the incoming
  trim. This preserves both layouts until the dashboard write succeeds. Remove
  `pending` last. On reload replay an interrupted switch before normal saves.
  If staging fails, leave both durable keys unchanged. A failed write keeps the
  layout and dashboard together in memory for this page and warns the viewer.
  Later telemetry saves must not overwrite either durable key in that case.
- The selector is hidden whenever `viewTheme !== 'standard'` and repainted on
  every view change.
- Multi-tab: a tab running pre-context code keeps operating on `sq.dashboard.v1`
  (whatever trim is materialized) and cannot corrupt the contexts key. Two
  context-aware tabs share one active pointer last-write-wins, same class as the
  existing dashboard-state caveat: close stale tabs after deploying.

## Compatibility

Absent contexts key = exactly today's behavior (active `main`, live state
untouched). Old builds and old tabs ignore the new key. Deleting the key loses
parked trims only — never the live `sq.dashboard.v1` state. The change is
confined to embedded HTML/CSS/JS and browser-local storage; `net472` and
`net10.0-windows` hosts behave identically.

## Acceptance

- [x] Standard has a labelled layout selector with stable option values
  `main` / `gaming` / `storage`.
- [x] The selector does not apply under Studio and Workspace and is back on
  return to Standard.
- [x] The 13 curation fields isolate per context; hiding/pinning/starring in one
  context never leaks into another.
- [x] `theme`, `viewTheme`, `paused`, `rate`, Studio preferences, aliases,
  range overrides, `observedMax`, and `powerLimitSamples` survive every switch
  unchanged.
- [x] Trims persist across reload; first entry to a context seeds from the
  current trim; same-context selection writes nothing.
- [x] Malformed or throwing storage degrades to defaults without breaking the
  session (safe-storage path).
- [x] Node model tests cover normalize/extract/apply/switch including telemetry
  preservation; markup self-test asserts the selector; full self-test suite
  green (record the new total; was 285/285).
- [x] .NET suite passes and both x64 Release targets build clean from isolated
  outputs.
- [x] Browser-served fixture matrix passes in dark/light at desktop and 390 px:
  switch isolation, reload persistence, disabled gating, no console errors, and
  screenshots inspected during the verification session.
- [x] Card gauges (hero, primary, pinned, Studio and their expansion) resolve
  their range through `SQ.cardRangeFor`: operator range override, then a real
  hardware limit sensor (labelled "hardware limit"), then the unit-defined
  0-100 band for Load, Control and Level, and only then the card's `bounded`
  fallback. No range is invented (owner decision 2026-12-13, reversing the
  2026-07-04 card-truth spec that kept semantic temperature bands and estimated
  power limits): a temperature has a range only when the same hardware reports a
  critical-temperature limit sensor, even when that limit row is hidden, shown as `0 - crit` because no sensor
  reports a lower bound; there are no fixed CPU, GPU, junction, NVMe or DIMM
  bands. The client-side derived GPU power limit (`~` ceiling) is removed and
  no new `powerLimitSamples` are written; stored samples still normalize and
  prune. Without an override or limit, a temperature or power card shows the
  number with no gauge arc and no ceiling, as observed-peak ranges already do.
  `TEMPBANDS` status colours and `tempStatus` thresholds are status rules, not
  gauge ranges, and are unchanged. Limits for both ranges and status come from
  every sensor, so hiding a limit row keeps that hardware's warning and
  critical thresholds in status colour (as Workspace already did).

## Roadmap (deferred)

1. `storage`-event adoption of context switches across same-origin tabs.
2. A context in the address, such as `#standard?layout=gaming`, once cross-tab
   semantics are settled.
3. Evaluate per-context Studio preferences only if operators ask.

## Verification

```powershell
node --check dashboard\web\console.js
node --check dashboard\web\workspace.js
node dashboard\tests\selftest.node.js
node --test dashboard\tests\console.tests.js dashboard\tests\workspace.tests.js
dotnet test LibreHardwareMonitor.Tests\LibreHardwareMonitor.Tests.slnf -p:Platform=x64
dotnet build LibreHardwareMonitor.Windows.Forms\LibreHardwareMonitor.Windows.Forms.csproj -c Release -f net10.0-windows -p:Platform=x64
dotnet build LibreHardwareMonitor.Windows.Forms\LibreHardwareMonitor.Windows.Forms.csproj -c Release -f net472 -p:Platform=x64
```

Browser-served fixture matrix (both themes, desktop + 390 px): hide a sensor and
star a card in `Gaming`; verify `Main` unaffected; reload and verify both trims
persist; verify globals (theme, pause, rate, Studio prefs) survive switches;
verify the selector disables under Studio/Workspace; verify an empty console.

## Verification Log

- 2027-01-01. In a local model exercise, failing each switch write in turn
  preserved both sets of pins and graph settings after an automatic telemetry
  save and reload. A failed first write left Main active. Either later failure
  recovered Gaming. Dashboard self-test passed 372/372, Node 95/95 and the
  Chromium fixture 203/203.

- 2026-07-21 SND-DESK: PR #29 merged as `04a04aa` after exact-13-field and
  throwing-storage hardening. Node syntax passed, selftest passed 306/306, Node
  suites passed 18/18, .NET passed 150 with 1 skipped, and isolated x64 Release
  builds for net10.0-windows and net472 completed with 0 warnings and 0 errors.
  The dark/light desktop and 390 px browser-fixture matrix passed; screenshots
  were session-only. Final master multi-architecture/packaging run
  `29852462788` passed at `0b427c8`. This verifies source, not live promotion.
- 2026-12-13 SND-DESK: card range precedence fix. Selftest passed 355/355
  (342 before), Node suites 72/72, Contracts 124 passed, both x64 Release
  targets built with 0 errors. Headless fixture run: Drive Temp `/ 80` to
  `/ 89` ("hardware limit"); a CPU Temp 40-90 override now shows `/ 90`
  ("operator override"); all other hero ceilings unchanged. Independent
  review approved. Pinned and Studio views were checked by probe and string
  test, not in a browser. Not promoted to the live runtime.
- 2026-12-13 SND-DESK: invented gauge ranges removed. Selftest passed 352/352
  (355 before; derived-limit cases replaced by no-range, limit-range and
  legacy-sample cases), Node suites 72/72, Contracts 124 passed, and both x64
  Release targets built with 0 errors (2 existing NU1903 package-advisory
  warnings each). Headless Chrome fixture run with
  seeded legacy `powerLimitSamples` (12 x 500 W): CPU Temp `/ 95`, GPU Temp 1
  `/ 92`, GPU Mem Jct 1 `/ 105` and GPU Power 1 `/ ~500` (all with arcs)
  became number-only with no ceiling and no arc; Drive Temp stays `/ 89` from
  the NVMe critical limit, now on a 0-89 scale instead of 25-89; percent and
  fan cards unchanged. Studio focus cards show "no known range" for those
  temperatures instead of a "semantic band". Stored samples loaded without
  page errors. Not promoted to the live runtime.
- 2026-12-13 SND-DESK: promoted `b6ccb1dd` (the two range commits, a fix that
  derives limits from every sensor so a hidden limit row keeps the range, and
  invariant-culture pins for two Application tests that failed under en-SE).
  Selftest 353/353, Node 72/72, Application 413 passed plus the established
  skip; the publisher's gates and builds passed. Release
  `0.9.6_b6ccb1d.2026-12-13-b6ccb1dd76d4-20261213T004545Z` activated, rollback
  slot `caebd717`. The live server serves the new `model.js` (no fixed bands, no
  `derivedPowerLimit`) and `console.js`. No browser screenshot of the live page was taken; operator visual acceptance is open.

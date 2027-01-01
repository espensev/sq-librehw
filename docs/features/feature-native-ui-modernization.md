# Feature Roadmap: WinForms UI Modernization

**Status:** WinForms-first roadmap defined; navigation packet implemented;
Phase 0 implementation packet drafted
**Updated:** 2026-12-22

## Problem and motivation

The native application has a capable read-only sensor tree, graph, tray, and
desktop gadget, but their presentation has grown unevenly:

- the tree is always ordered by hardware type, sensor type, and sensor index;
- ordinary dragging selects rows, but users cannot deliberately reorder or
  group the sensors they care about;
- the theme/scaling foundations are stronger than the remaining icons, row
  treatment, graph controls, and empty/stale states;
- the Windows gadget is one bitmap-backed, vertically growing list with fixed
  ordering and one global configuration;
- advanced dashboard layout behavior exists in the web Workspace, but the
  native tree and gadget do not yet share a host-neutral presentation model.

The goal is a modern, calm monitoring UI that makes important sensors easier to
find, arrange, compare, and keep visible without changing hardware truth or any
downstream telemetry contract.

## Goals

- Add clear sensor search, Favorites, and user-controlled presentation order to
  the native tree.
- Modernize native graphics across Light, Dark, Black, and high-contrast modes.
- Improve graph selection, legibility, summaries, and honest missing/stale
  states without regressing its bounded update path.
- Replace the single legacy gadget experience incrementally with useful,
  reorderable compact-list, card, gauge, and mini-sparkline layouts.
- Support keyboard, UI Automation, text scaling, DPI, multi-monitor recovery,
  and bounded resource use as acceptance gates rather than follow-up polish.
- Create a read-only presentation seam that simplifies WinForms and can support
  tests, exports, or a future alternate host without making another UI stack a
  condition of success.

## Non-goals

- No change to sensor discovery, polling cadence, hardware access, controls, or
  write policy.
- No mutation of the canonical hardware/type/sensor hierarchy or its ordering.
- No change to `data.json`, CSV, Prometheus, routes, sensor identifiers, raw
  labels, value units, missing-value semantics, or `AssemblyVersion`.
- No full native rewrite, WebView2 shell, or Avalonia dependency/cutover. Any
  alternate-host prototype is a separately approved exploratory spike, not an
  implementation phase or promotion gate in this roadmap.
- No alert automation or automatic hardware action. Visual thresholds remain
  display-only until a separate feature spec says otherwise.
- No live runtime promotion as part of a source/spec packet.

## Current seams to reuse

| Surface | Current seam | Roadmap use |
|---|---|---|
| Sensor tree | `MainForm`, `TreeModel`, `HardwareNode`, `SensorNode` | Keep the canonical model; add a presentation-only order/filter adapter |
| Drag/drop | `Aga.Controls.Tree.TreeViewAdv` | Reuse drop validation, markers, autoscroll, and selected-node drag |
| Theme and scale | `Theme`, `UiScale`, `TextScaleSliderMenu` | Add semantic tokens and scalable assets without replacing independent text scales |
| Graph | `PlotPanel` / OxyPlot | Add accessible series controls and richer honest presentation while preserving bounded history/render paths |
| Gadget | `SensorGadget`, `GadgetWindow` | Preserve the layered-window compatibility path while extracting state, layout, and formatting |
| Web Workspace | `workspace.js` bounded profiles/panels | Reuse state and honesty semantics only; do not couple browser storage to native settings |
| Persistence | `PersistentSettings` and stable `Sensor.Identifier` | Add a dedicated bounded layout codec before storing a versioned native layout document; `/values` cleanup does not bound arbitrary layout JSON |
| Presentation forwarding | `PresentationSurfaceCoordinator` and `WinFormsPresentationAdapters` (Plan-012) | Reuse the existing operation boundary for tree/plot/tray/gadget forwarding; it is not the host-neutral model described in Phase 5 |

### The Plan-012 legacy adapter boundary is not the Phase-5 seam

Plan-012 introduced one internal `PresentationSurfaceCoordinator` and four
one-for-one adapters over the already-constructed `TreeViewAdv`, `PlotPanel`,
`SystemTray`, and optional `SensorGadget`. Its scope is deliberately narrow: it
owns operation forwarding, the ordered post-poll refresh with its
plot-visibility gate, tray/gadget command relay preserving the original sender,
and gadget-before-tray teardown. It owns no control, hardware, timer, settings,
persistence, or UI-thread policy.

Two boundaries are intentionally retained by `MainForm` rather than routed
through the coordinator:

- **Direct tree interaction and layout.** Columns, auto-fit, scaling, selection,
  keyboard and mouse hit testing, context-menu placement, expand/collapse state,
  themed scroll indicators, canonical `Node`/`TreeModel` order, and the UI
  Automation bridge stay direct. Only the post-poll tree redraw is forwarded;
  the layout- and menu-policy repaints remain unconditional control calls.
- **Plot docking and control parenting.** `MainForm` still chooses the parent
  and reparents the single `PlotPanel` instance between the split panel and the
  separate plot window; the coordinator only exposes that instance's identity.

This is a legacy WinForms adapter boundary, **not** the host-neutral immutable
presentation model in *Phase 5 — host-neutral presentation seam*. It converts
nothing to DTOs, introduces no alternate renderer, and makes no public
extensibility promise; every contract is `internal` and net472-compatible. A
later host-neutral seam must be designed on top of the canonical immutable
snapshot, not by widening these ports.

## Governing decisions

### Canonical truth stays immutable

The native `Node.Nodes` order also drives ordered `data.json` IDs/output and the
existing graph traversal/color assignment. User movement is therefore a
**presentation projection only**. The source tree remains machine → hardware →
sensor type → sensor in canonical order.

Cross-hardware organization starts with Favorites over stable sensor IDs. Named
virtual groups are deferred until a later bounded slice is specified. Neither
mechanism reparents a sensor under false hardware or type.

### Reorder and selection are distinct interactions

Ordinary row dragging continues to support swipe selection. Reordering is
available only through an explicit Organize mode or visible drag handle, with
equivalent `Move Earlier`, `Move Later`, `Move to Top`, `Move to Bottom`, and
`Reset Order` commands accessible from the keyboard and context menu.

### Layout state is bounded and recoverable

Each implementation slice must define a versioned settings document with hard
limits on profiles, groups, sensors, gadgets, strings, and import size. Known
sensor IDs retain their rank; newly discovered sensors use canonical fallback
order; absent sensors never become zero and never make the layout unloadable.
Malformed state falls back to a usable canonical view without corrupting the
last valid settings file.

### Visuals remain honest and efficient

- Colors supplement labels/icons; they never become the only status signal.
- Unlike units remain on separate axes or small multiples.
- Missing, warming, stale, and unsupported values are explicit, never `0`.
- Decorative motion respects reduced-motion/high-contrast behavior and is tied
  to real state changes. There is no permanent 60 FPS animation loop.
- New paints, fonts, icons, menus, bitmaps, handles, timers, and subscriptions
  have deterministic ownership and disposal.

### DPI, high contrast, and formatting stay explicit

- The application remains SystemAware in this roadmap. Mixed-monitor recovery
  and current scaling behavior are tested and documented, but switching the
  process to PerMonitorV2 is a separate compatibility project because it
  changes WinForms/Aga/OxyPlot coordinate, font, image, and window-lifetime
  behavior across both target frameworks.
- High contrast is a product-wide semantic-theme mode, not a scrollbar-only
  exception. New controls, owner drawing, dialogs, graph annotations, and
  gadgets must fall back to system colors/cues and remain operable without
  decorative fills or color alone.
- Shared presentation formatting owns units, unavailable/stale states, and
  value classification. Each surface retains an explicit precision profile;
  tree, graph, tray, CSV/data contracts, and compact gadget text are not forced
  into one lossy display string.
- Dialogs created after a theme change apply the current theme during their own
  initialization. The roadmap includes the currently inconsistent Auth,
  Interface/Port, and Parameter dialogs rather than relying only on
  `Theme.Current` walking forms that were already open.

## Phased roadmap

| Phase | Priority | Outcome | Depends on |
|---|---|---|---|
| 0. Foundation and interaction prototype | P0 | Accepted layout/theme contracts, bounded schemas, prototypes, and baselines | Current shipped UI |
| 1. Find and organize sensors | P0 | Search, Favorites, and presentation-only tree ordering | Phase 0 |
| 2. Native visual and graph polish | P1 | Coherent scalable graphics and clearer graph interaction | Phase 0; graph-only packet may overlap late Phase 1, while tree/theme/dialog integration waits |
| 3. Gadget 2.0 vertical slice | P1 | One modern, accessible, reorderable gadget backed by extracted state/layout | Phases 0–2 |
| 4. Multiple gadgets and portable layouts | P2 | Named gadget profiles, monitor recovery, bounded import/export | Phase 3 |
| 5. Host-neutral presentation seam | P3 | Reusable read-only contracts and fixtures; no alternate UI required | Stable Phases 1–4 |

Each phase receives a focused implementation/verification update in this spec
before product code starts. This roadmap is sequencing authority, not blanket
approval for all phases at once.

## Delivery model — semi-parallel and WinForms-first

The roadmap is intentionally split into narrow ownership lanes. Pure contracts,
tests, and visual foundations can advance beside hardware reliability work, but
shared WinForms integration points are serialized.

| Lane | Owns | Can start | Must wait for / conflict boundary |
|---|---|---|---|
| R. Reliability | `Computer`, dynamic groups, lifecycle coordination, failure reconciliation | Now | Owns `Computer`, `MainForm` lifecycle, and the reliability spec while active |
| P. Presentation contracts | Immutable sensor presentation items, layout schemas, projection/search/order logic, pure tests | After contract review | New presentation files only; may run beside Lane R |
| T. Tree and theme | Search/Favorites UI, organize interaction, semantic theme tokens, cached scalable assets | Theme proof may follow the baseline; tree integration follows Lane P | One owner at a time for `MainForm`, `TreeViewAdv`, and `Theme` |
| V. Graph and gadget | Graph summaries/actions, honest state visuals, Gadget 2.0 state/layout/editor | After shared formatter and theme-token contracts | Graph and gadget may run in parallel if they do not edit the shared formatter or `MainForm` |
| I. Integration and promotion | Settings migration, menu wiring, complete UI matrix, packaging/live smoke | After the contributing slice is green | Serial integration owner; never mixes source verification with runtime promotion |

Coordination rules:

- Lane R can proceed beside Phase 0 contract, baseline, and theme-proof work.
  UI integration that touches `MainForm` waits until the active lifecycle patch
  is merged and green.
- New UI code consumes immutable presentation snapshots. It does not enumerate
  live hardware-group collections or take hardware/process ownership.
- One packet owns each shared entry point. Parallel agents contribute new pure
  modules, tests, assets, or isolated controls and hand them to that owner.
- Every shipping phase or packet lands as a usable WinForms improvement. Phase
  0 contracts, baselines, and the non-shipping interaction harness are
  acceptance foundations; none is justified solely as preparation for Avalonia.

## First bounded implementation packet

Phase 0 should be delivered as four reviewable slices:

1. **0A — contracts and baselines:** specify bounded `SensorPresentationItem`
   and versioned native-layout documents; record migration/fallback rules and
   reproducible Light/Dark/Black/high-contrast, DPI, latency, allocation, and
   GDI/USER baselines. Define independent byte, string, profile, group, sensor,
   and gadget limits plus pure codec/migration tests before any layout payload
   reaches `PersistentSettings`. Record the current SystemAware DPI behavior;
   do not turn the baseline packet into a PerMonitorV2 switch. This is
   docs/tests only.
2. **0B — pure projection seam:** implement and test immutable presentation
   snapshots plus search, Favorites, canonical fallback, and presentation-order
   resolution. It has no controls, no hardware writes, and no persistence side
   effects.
3. **0C — visual foundation proof:** add semantic theme tokens and prove one
   cached scalable icon path across both target frameworks. This may run beside
   0B after 0A fixes the token/asset contract.
4. **0D — interaction harness:** exercise explicit Organize mode, drag handles,
   keyboard/context-menu parity, multi-selection, and focus against the pure
   projection in a non-shipping harness. It depends on 0B.

Only after 0A–0D pass should Phase 1 wire Favorites or ordering into `MainForm`
and `PersistentSettings`. Search ships first in the navigation packet below,
because it stores nothing. This keeps early work reversible and lets
reliability fixes continue semi-parallel without competing edits.

## Low-risk WinForms polish packet

After 0A records the baseline, these bounded improvements can be prepared
semi-parallel without waiting for tree projection or Gadget 2.0:

- apply the active theme when Auth, Interface/Port, and Parameter dialogs open;
- centralize high-contrast/system-color resolution and use it beyond the
  scrollbar indicators;
- complete accessible names, keyboard mnemonics, focus cues, and UI Automation
  roles for tree, graph, and dialog controls;
- scale custom ToolStrip checkmarks with UI text size and render genuine
  hover/pressed states for owner-drawn tree headers;
- add honest graph `empty`, `warming`, `paused`, `stale`, and `no data` overlays
  without another timer or telemetry mutation;
- add a pure monitor-bounds recovery helper with unit tests, then integrate it
  only after the active `MainForm` reliability lane is settled.

These remain separate review slices. Theme/high-contrast work shares one token
owner; graph overlays do not change history/series membership; monitor recovery
does not change the process DPI mode.

## Navigation packet

**Status:** live on SND-DESK since 2026-12-22.
Browser navigation is specified in
[dashboard navigation](feature-dashboard-navigation.md).

This packet delivers the search part of Phase 1 early, together with a menu
regroup. It stores no layout, so it does not need the Phase 0 contracts.
Favorites and ordering still wait for them.

### Problem

The merged build was captured at 150% display scaling, 115% text size, and
Compact Mode, which is how the operator runs it. The window lists 604 sensors.

- Nothing finds a sensor. About 60 network adapters fill half the tree.
- Values are cut off (`538 R...`, `1589 ...`). Compact Mode sizes the Value
  column for text scale but not for display scale.
- Both GPUs read `NVIDIA GeForce RTX 50...`, and nothing shows the full name.
- `Options` mixes window, driver, unit, theme, graph, storage, logging, polling,
  and web settings. Hardware choices are split between `File` and `Options`.
  S.M.A.R.T. throttling hides under `Update Interval`.
- `Reset` and `Run` do not say what they do. Only `Graph` has an access key.
- Nothing opens the web dashboard or the log folder.

### Sensor filter

- A filter box sits above the tree. `Ctrl+F` or `View > Find Sensor...` focuses
  it from anywhere in the main window.
- Every word must match somewhere in a sensor's path: hardware name, hardware
  type, sensor type, displayed name, original name, or identifier. Case and
  word order do not matter, so `5090 temp` works.
- Matching sensors stay in their normal place under their hardware and type, and
  those parents open. The box shows `<matches> of <total>`, where the total is
  what the tree lists without a filter.
- Hidden sensors stay hidden unless `Show Hidden Sensors` is on. When hidden
  sensors match, the count says how many: `3 of 579 + 2 hidden`.
- `Enter` or `Down` moves to the first match. `Escape` clears the filter in the
  box and in the tree, and restores the previous expansion, selection, and scroll
  position. A sensor selected while filtering stays selected and in view instead.
  If its group was closed before, the group closes again and is selected in its
  place.
- The menu of a sensor group acts on the sensors the filter finds there, also the
  hidden ones, and shows their number.
- `Auto-Fit Columns` measures every sensor the tree lists without the filter,
  because the widths are saved.
- Opening and closing nodes while filtering is never saved. Sensors that arrive
  or leave are filtered like the rest.
- The filter is presentation only. It is not saved, and it does not change
  hidden, graph, tray, gadget, or log membership, node order, or `data.json`.

### Menus

| Menu | Contents, in order; a bar separates groups |
|---|---|
| File | Save Report... \| Exit |
| View | Find Sensor... \| Expand All, Collapse All, Show Hidden Sensors \| Columns, Auto-Fit Columns, Compact Mode, Text Size \| Temperature Unit, Theme \| Show Gadget, Open Web Dashboard \| Reset Min/Max |
| Graph | As today, plus Panel Resizing (was `Options > Split Panel Scaling Mode`) |
| Hardware | The ten sensor categories \| Update Interval, Storage Options (wake-up, USB, S.M.A.R.T. throttling), Hardware Driver \| Rescan Hardware (was `File > Reset`) |
| Options | Start Minimized, Minimize To Tray, Minimize On Close, Run On Windows Startup \| Log Sensors to CSV File, Logging Interval, New Log File (per session or daily), Open Log Folder \| Web Dashboard: Run Web Server, Address and Port..., Authentication... |
| Help | About |

- Every existing command stays reachable exactly once. Setting keys, defaults,
  shortcuts, enabled rules, and platform visibility rules do not change.
- Every top-level menu and every item in it has an access key that is unique in
  its menu.
- The Hardware menu stays open while categories are ticked, as the old submenu
  did, and closes for other items.
- `Open Web Dashboard` opens the local address. When the server is off it asks
  before starting it. The browser and the log folder open through the desktop
  shell, so they do not inherit administrator rights.
- The regroup happens at run time in a fork-owned file. The designer file stays
  as upstream has it. A command that upstream adds later stays in its old menu
  until the layout names it.

### Readable rows

- Compact Mode scales the Value column with the display as well as the text.
- A name or value that does not fit shows its full text as a tooltip, before any
  other tooltip text.

### Acceptance

- [x] Pure tests cover matching, counts, hidden sensors, and structure changes
  while filtering.
- [x] Clearing the filter restores the exact earlier expansion, and filtering
  never writes an expansion setting.
- [x] `data.json`, graph membership, and canonical order are identical with and
  without a filter.
- [x] Filtering 600 sensors responds within 100 ms, and an empty filter adds no
  work per poll.
- [x] A test proves that every command from the old menus is present exactly once
  and that access keys are unique.
- [x] A captured window shows whole values at 150% scaling, the filter in use,
  and each menu, in dark and light themes.
- [x] `net10.0-windows` and `net472` build without warnings, and the Application
  and Contracts suites pass.

### Verification

2026-12-22, on SND-DESK, before the merge with the upstream sync:

- `net472` and `net10.0-windows` Release x64 rebuilds: 0 warnings, 0 errors.
- Contracts suite: 150 passed. Application suite: 498 passed, 1 failed, 1
  skipped. The failure is
  `PaneAxes_FollowTextScaleGridDensityLabelModeAndZoomOption`, which this packet
  does not touch. Between 00:00 and 01:00 it fails on a date separator. It passed
  after the merge, in the gates of `ad6ef91d`.
- The real window ran on a hidden desktop at 150% scaling, 115% text size, and
  Compact Mode, driven by window messages. All 29 checks passed. They cover
  focus, `Ctrl+F`, typing, `Down`, `Escape`, exact expansion, unchanged settings,
  `data.json`, and graph membership. They also cover category clicks, a rescan
  while filtering, and the web dashboard and log folder commands.
- Each filter change on 579 sensors took 29 ms or less.
- Not checked: the real start of the browser and of Explorer, and a live switch
  to high contrast.
- Known limit: the wider Value column leaves less room for names. In a sensor
  panel of 400 pixels, `Core #1 VID` now reads `Core #...`.
- An independent review later that day found four defects, now fixed. Clearing the
  filter forgot part of a selection and lost the scroll position. Auto-Fit measured
  the matches only. The group menu acted on sensors that were not listed. A check
  of these fixes found a fifth: a click on a match that was selected already did
  not count.
- As without a filter, a sensor that arrives or leaves clears the selection in its
  hardware.

## Phase 0 — foundation and interaction prototype

Deliverables:

- Define the presentation-order and gadget-profile schemas, bounds, migration,
  malformed-state behavior, and missing-sensor reconciliation.
- Prototype the tree Organize mode/handle and keyboard commands in an isolated,
  non-shipping harness without wiring persistence into the product or canonical
  node model.
- Extend the theme vocabulary for surface, muted text, accent, focus, warning,
  critical, hover, and pressed states.
- Choose a scalable, cached icon strategy that works on both target frameworks.
- Capture current Light/Dark/Black/high-contrast baselines at 100/150/200%
  Windows display scaling and the 75/100/150/200/250% UI/graph text-scale
  range, plus UI update latency and GDI/USER handle baselines for the tree,
  graph, and gadget.

Exit gate:

- [ ] Tree and gadget state contracts have explicit bounds and safe migration.
- [ ] The reorder prototype preserves swipe selection and has keyboard parity.
- [ ] Baselines and the visual/accessibility matrix are reproducible.
- [ ] No product behavior or live runtime changed in this phase.

## Phase 1 — find and organize sensors

User-visible behavior:

- Search is delivered by the navigation packet above.
- `View → Organize Sensors` exposes reorder handles and an explicit exit action.
- Sensors can move within their current type group by drag/drop or equivalent
  keyboard/context-menu commands.
- Favorites is a virtual, ordered view over sensor IDs. Adding a Favorite never
  removes or reparents the canonical row.
- Multi-select bulk hide, graph, tray, and gadget actions remain available.
- Reset restores canonical presentation order without deleting unrelated
  aliases, graph choices, gadget membership, or histories.

Acceptance:

- [ ] Order and Favorites persist across restart by stable sensor ID.
- [ ] Hot-plugged sensors merge deterministically; missing sensors do not crash,
  become zero, or block editing/reset.
- [ ] Search, drag, keyboard movement, focus, expansion, and multi-selection
  compose without lost selection or accidental moves.
- [ ] The fixed-fixture `data.json` golden payload stays byte-identical; runtime
  schema, IDs, canonical order, graph membership, and automatic graph colors
  remain unchanged.
- [ ] Malformed or oversized layout state falls back safely and remains bounded.

## Phase 2 — native visual and graph polish

User-visible behavior:

- Tree headers, rows, selection, focus, hierarchy, icons, density, and
  missing/stale states use one semantic theme system across all modes.
- Icons remain crisp at 100/150/200% and do not allocate per paint.
- Optional density presets compose with the existing independent UI and graph
  text scales.
- Auth, Interface/Port, Parameter, and future dialogs apply the active theme
  when opened, including after an automatic theme change.
- The existing keyboard-accessible Graph Inputs search/current-value/bulk
  selection surface remains the owning series editor. Extend it with isolate,
  color, reset, and current/min/max actions. The [optional graph legend](feature-graph-pane-controls.md#native-graph-persistence-and-readability)
  displays current and extreme values from the plotted sensors. The Graph menu
  also offers [named layouts and independent history retention](feature-graph-lanes.md#saved-layouts-and-retained-history-2027-01-01).
- Optional point markers, restrained fills, and display-only thresholds are
  disabled by default and preserve separate axes for incompatible units.
- Empty, warming, paused, stale, and no-data graph states are explicit.

Acceptance:

- [ ] Light, Dark, Black, and high-contrast states meet contrast, focus, and
  non-color-cue requirements at supported text scales; high contrast applies
  consistently to native controls, owner drawing, graph, dialogs, and gadget.
- [ ] Plot history bounds, zero-copy materialization, density decimation, zoom,
  time windows, and cosmetic-only invalidation remain intact.
- [ ] Theme/icon/graph changes do not introduce unbounded GDI/USER handles,
  steady-state allocations, timers, or redraw loops.
- [ ] Keyboard and UI Automation can identify and operate new controls.
- [ ] SystemAware DPI behavior is unchanged and verified. Any PerMonitorV2
  proposal remains outside this phase and requires its own compatibility spec.

## Phase 3 — Gadget 2.0 vertical slice

User-visible behavior:

- `View → Gadgets` opens a normal, accessible WinForms editor; the display
  window stays read-only.
- One migrated gadget supports ordered sensor membership and compact-list,
  number card, gauge, and mini-sparkline presentation.
- A profile controls theme, density, size, opacity, lock, topmost, sensor order,
  and per-sensor style without changing the main tree.
- Values reuse one shared formatter/presentation model with the tree and retain
  correct temperature, temperature-rate, throughput, and missing states.
- The existing layered gadget and custom background assets remain available as
  a compatibility fallback until the replacement clears lifecycle parity.

Acceptance:

- [ ] Existing gadget membership and global settings migrate without loss, or
  roll back to the legacy gadget when migration is invalid.
- [ ] Reorder, style, resize, lock, topmost, opacity, and restart persistence
  work with mouse and keyboard editing.
- [ ] Repeated resize/theme/profile/sensor churn stays within the established
  native-handle envelope and never blocks the hardware update thread.
- [ ] Stale, missing, and unsupported values are explicit; gauges never invent
  an unsafe range or combine incompatible units.

## Phase 4 — multiple gadgets and portable layouts

User-visible behavior:

- Operators can create, name, duplicate, reorder, and remove a bounded number
  of gadgets, each with its own ordered sensors and layout.
- Windows snap cleanly, remember monitor-relative placement, and recover onto a
  visible working area when a monitor disappears.
- Bounded JSON import/export supports backup and transfer. Unknown sensors stay
  as labelled missing entries in the editor until remapped or removed.
- Native and web layouts may share a future normalized document, but neither
  silently reads or overwrites the other's current storage key.

Acceptance:

- [ ] Window/profile counts, sensor counts, names, payloads, and history samples
  have tested hard bounds.
- [ ] Duplicate/import never overwrites an existing profile without an explicit
  choice and never performs hardware writes.
- [ ] Multi-monitor, minimize/restore, startup, lock/topmost, and process-exit
  behavior preserve the existing tray and `MainForm` lifecycle contract.
- [ ] Mixed-DPI monitor moves and runtime DPI changes are exercised on both
  net472 and net10.0-windows; unsupported per-monitor behavior is documented
  and never corrupts gadget size, position, or saved layout.

## Phase 5 — host-neutral presentation seam

- Stabilize, version, and expose the read-only sensor snapshot and bounded
  presentation-profile contracts proven in Phases 0–4; do not extract a second
  competing model.
- Keep the seam useful inside the current product: deterministic fixtures,
  formatter reuse, layout validation, import/export, and UI tests must justify
  it without another frontend.
- Do not add Avalonia packages, projects, packaging, or runtime ownership in
  this roadmap. A separately accepted feasibility spike may proceed beside
  Phase 0 or reliability work only when it consumes bounded recorded fixtures,
  stays outside shipping solutions/packages, and never opens hardware or writes
  current runtime settings. Live polling or shared-contract extraction waits
  for this phase's stabilized seam.
- WinForms and the existing sanctioned task remain the hardware/process owner.
  A cutover would require a separate migration spec and explicit approval.

Exit gate:

- [ ] The shared snapshot/profile contracts are versioned, bounded, and proven
  against native and web fixture data without coupling their storage keys.
- [ ] Existing WinForms tree, graph, gadget, and import/export tests consume the
  seam where it removes duplicate presentation logic.
- [ ] This roadmap introduces no alternate UI into the shipping product,
  hardware/task ownership, or promotion dependency. Any separately accepted
  feasibility spike remains outside the shipping solution and candidates.
- [ ] Any future prototype or cutover remains blocked behind a separate accepted
  spike or migration spec.

## Common rollback and promotion gate

- Parse, validate, bound, and migrate layout/profile documents into temporary
  state. Persist or swap only after the complete document passes; never
  overwrite the last valid settings with a partial or rejected migration.
- Phase 1 can bypass the projection and return to canonical node order while
  preserving older settings keys. Resetting presentation never mutates the
  source tree or downstream ordering.
- Phase 2 retains the current theme, icon, and graph paths if contrast,
  high-contrast, handle/allocation, keyboard, or UI Automation gates fail.
- Gadget work retains the legacy renderer until the new editor/profile path
  reaches parity. Import/export is validate-then-swap and collision-safe.
- Any `data.json` golden change, unbounded handle/allocation result, failed
  dual-target build, or failed attended accessibility/DPI matrix blocks
  promotion. Source rollback is a normal commit revert; runtime rollback uses
  the last separately accepted package and never an unverified build folder.

## Related roadmap boundaries

- `docs/features/feature-sensor-workspace.md` owns browser Workspace reflow, panel
  density, membership editing, and richer honest small multiples.
- `docs/features/feature-independent-text-scaling.md` owns the shipped independent UI,
  tracker, and graph-axis text scale contract.
- `docs/features/feature-memory-ui-reliability.md` owns lifecycle, handle, scrollbar,
  settings durability, and current accessibility baselines.

## Verification plan

Every implementation phase must add red-capable tests at the owning seam and
run the strongest applicable subset before the full gate.

Required automated coverage:

- pure presentation-order, search, Favorites, migration, malformed-state,
  bounds, and hot-plug reconciliation tests;
- unchanged `DataJsonGoldenTests` output and graph color/membership regression
  checks;
- gadget profile/layout/formatter tests plus repeated GDI/USER handle and
  allocation checks;
- graph option/state tests that preserve history and decimation behavior;
- UI Automation/name/role/keyboard checks for reorder controls, graph series,
  and the gadget editor.

Required attended matrix:

- Light, Dark, Black, and Windows high contrast;
- 75%, 100%, 150%, 200%, and 250% text scaling, with independent UI/graph text
  settings;
- mixed-DPI monitor moves and runtime DPI changes on both target frameworks,
  with current system-aware limitations recorded rather than hidden;
- keyboard-only, screen-reader/UI Automation, mouse, and touchpad interaction;
- sensor arrival/removal, hidden/missing/stale values, empty states, reset, and
  malformed settings;
- gadget resize, monitor disconnect/reconnect, minimize/restore, startup, and
  clean exit;
- source build versus live runtime promotion recorded separately.

Required final commands:

```powershell
dotnet test LibreHardwareMonitor.Tests\LibreHardwareMonitor.Tests.slnf -p:Platform=x64
dotnet build LibreHardwareMonitor.Windows.Forms\LibreHardwareMonitor.Windows.Forms.csproj -c Release -f net10.0-windows -p:Platform=x64
dotnet build LibreHardwareMonitor.Windows.Forms\LibreHardwareMonitor.Windows.Forms.csproj -c Release -f net472 -p:Platform=x64
```

The repository multi-architecture/packaging workflow must also pass for x64,
x86, and ARM64 before a phase is merged for promotion.

Any change near `WinFormsNodeSensorSnapshotSource.Capture`,
`DataJsonProjection.Project`, or the `HttpListenerDispatchService`/`HttpServer`
listener-to-route boundary must also review the golden payload byte-for-byte. Web
Workspace phases continue to run the Node checks listed in `docs/README.md`.

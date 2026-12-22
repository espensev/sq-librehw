# Feature Spec: Dashboard Navigation

**Status:** live on SND-DESK since 2026-12-22.
**Updated:** 2026-12-22
**Owns:** how the browser dashboard moves between views, sections, and sensors.
The three views keep their own specs:
[Standard contexts](feature-standard-context-layouts.md),
[Studio](feature-web-dashboard-studio-view.md), and
[Workspace](feature-sensor-workspace.md). Native window navigation is the
*Navigation packet* in [native UI modernization](feature-native-ui-modernization.md).

## Problem

A review of the live dashboard (`b6ccb1dd`, 604 sensors, 2026-12-21) measured
what a user has to do to reach a reading. Widths are 1600 px and 420 px.

| Finding | Desktop | Phone |
|---|---|---|
| First reading below the top, Standard | 234 px | 512 px |
| First reading below the top, Studio | 600 px | 1,021 px |
| First reading below the top, Workspace | 996 px | 2,030 px |
| Standard page length, with no way to jump | 5,487 px | 24,305 px |
| Header height, Standard / other views | 114 / 61 px | 399 / 363 px, always pinned |

- The view switch is a dropdown labelled `Dashboard`, the seventh of about 20
  equal-weight controls. It moves when the view changes, because the header
  changes height.
- The address never changes, so a view cannot be bookmarked and Back leaves the
  dashboard.
- `Context` is shown disabled in two of three views. `Hide toolbar` is the most
  prominent button. `Pages` links the current page to itself.
- The sensor list shows 200 of 604 sensors without saying so, unsorted by
  hardware, with the word `offscreen` for sensors that are not shown.
- Workspace puts four authoring blocks above the first reading.
- Headings use jargon: `Primary Flight Display`, `Subsystems`,
  `TEMPERATURERATE`.
- **Clicking a reading threw the page away.** At the next update the browser laid
  out the page while its panels were being replaced and cut the scroll position
  short: 904 became 3,491 px on a desktop, 16,568 became 5,746 px on a phone.
  Per-core groups closed again at the same moment.
- **Eight controls did nothing.** Since the source extraction (`5cc2856a`,
  2026-10-24) `console.js` called cleaning functions that exist only inside
  `model.js`. Poll rate, Studio accent, canvas, opacity, density, focus layout
  and focus count, and Workspace density all threw `ReferenceError` and never
  saved. The string-matching self-test could not see it.

## Goals

- Reach any view, any hardware group, and any sensor in one or two actions.
- Keep navigation in the same place, at the same size, in every view.
- Show readings before settings and authoring tools.
- Make views bookmarkable and make Back behave.
- Say plainly what is shown, what is not, and why.

## Non-goals

- No new view, no renamed stored values, and no storage schema change.
  `viewTheme` keeps `standard | cardTruth | workspace`.
- No context name in the address. That stays deferred in the contexts spec.
- No change to `data.json`, CSV, Prometheus, routes, sensor identifiers,
  polling, hardware access, or `AssemblyVersion`.
- No framework, bundler, or build step.

## Behaviour

### Header

One header, one row on desktop, identical in all three views:

1. Host name.
2. View tabs: `Standard`, `Studio`, `Workspace`. They are links with
   `aria-current="page"` on the active one, so middle-click and bookmarks work.
3. Freshness and `Pause`.
4. `Find sensor`, `Machines`, and `Settings`.

`Settings` holds what is changed rarely: refresh interval, graphs on cards
(Standard only), theme, the raw `data.json` and `metrics` links, and
`Hide toolbar`. Hiding the toolbar still removes the header from layout, also
hides the section bar, and leaves the existing `Show toolbar` control. `/` shows
the toolbar only while the finder is open.

### Section bar

A second row under the header lists where you can go inside the current view:

| View | Contents |
|---|---|
| Standard | `Pinned`, `Key readings`, and one link per hardware group present: CPU, GPU, Memory, Storage, Motherboard, Power supply, Other, Network. The `Layout` select (the former `Context`) sits at the right end |
| Studio | `Focus`, `Systems`, `Network`, for the sections that are switched on |
| Workspace | One link per profile |

- A group link shows its device count when there is more than one device. It
  shows a warning or critical mark, also in its accessible name, when a current
  reading in that group is over its band.
- Activating a link scrolls to the first matching panel, moves focus to it, and
  outlines it briefly. It does not change what is collapsed.
- Links for what is in the window are marked. Panels stand side by side, so more
  than one can be marked.
- Groups that do not exist are not listed. Before the first sample the bar is
  empty but keeps its height, so nothing jumps.
- On narrow screens the header scrolls away and the section bar stays pinned and
  scrolls sideways. It then starts with `Find`. A reading shows its move, pin,
  and hide buttons when it is opened or has keyboard focus, not on a second line
  of every row.

### Address

| Address | Result |
|---|---|
| `#standard`, `#studio`, `#workspace` | Opens that view |
| `#standard/<group>`, `#studio/<section>` | Opens the view and goes to the section once data has arrived |
| `#workspace/<profile id>` | Opens Workspace with that profile |
| none | Opens the last used view and records it in the address without a new history entry |
| unknown or malformed | Keeps the current view and corrects the address; it never throws |

The address wins over the stored preference when a page opens. Moving between
views, sections, and profiles adds history entries, so Back retraces them.
The page title is `<host> · <view>`.

### Find sensor

`Find sensor`, or `/` outside a text field, opens the panel with the search box
focused. Every word must match somewhere in the machine, hardware, sensor,
alias, type, or identifier.

- Results are grouped by hardware in dashboard order. A line always states how
  many there are, such as `26 of 604 sensors`. At most 200 rows are built at
  first; the line then reads `Showing 200 of 604`, and `Show all` lifts the limit.
- Filters: `All`, `Not shown`, `Pinned`.
- Choosing a sensor name goes to it: Standard opens, the panel and any per-core
  group open, the row scrolls into view, takes focus, and is outlined. Arrow
  keys move through the names, and `Enter` in the search box takes the first.
- The values are a snapshot, and the panel says from when. New readings do not
  rebuild the list, so rows stay in place and a selected identifier stays selected.
  That holds also when a reading makes an adapter idle or busy. A search, an action,
  or other sensors bring the list up to date.
- A sensor that Standard does not show says why (`hidden`, `hidden adapter`,
  `idle adapter`, `unknown traffic`, or `fixed reading`) and offers `Show` where that
  is possible.
- Existing pin, primary, hide, reset-hidden, and restore-adapter actions stay.
  Pinning means that a reading is wanted, so it takes back `Hide` and also shows
  a fixed reading.

### Standard

- Headings become `Key readings` and `Hardware`. Type headings use words, for
  example `Temperature rate`.
- `Collapse all` / `Expand all` sits beside `Hardware`. Panel titles are real
  buttons that expose their expanded state.
- Alert rows go to the sensor they name.
- A network adapter is in one of three states. `Network` counts them, such as
  `2 active · 10 idle · 1 unknown`, and stays on the page while there is an adapter.

| State | When | Standard and Studio | Finder |
|---|---|---|---|
| Active | It had traffic within the last minute | Has a panel or card | Goes to the reading |
| Idle | It had none, and every direction now measures zero | Counted | `idle adapter` |
| Unknown | It had none, and the reading of a direction is missing | Counted | `unknown traffic` |

- Traffic comes in bursts, so it counts for a minute. The panel does not come and go
  with each reading.
- The samples of the adapter's own machine tell the time. A sample without a reading
  moves it on as well as one with zero. A paused page gets no samples, so it turns no
  adapter idle.

### Studio

- System card titles open that hardware in Standard. Alert rows go to the sensor.
- When this machine stops answering, the health line says `Not current` instead
  of `All clear`, and no alert is announced as cleared.

### Workspace

- Both densities open for reading. The profile, panel, and per-panel editing
  tools appear after `Edit layout` and hide again with `Done editing`.
- `Edit layout` is not saved, as before. A profile without panels says so and
  offers the same action.
- A table that is wider than its panel scrolls sideways and stays where it was.

### Keyboard and focus

Escape closes an open menu and returns focus to the control that opened it.
Focus is always visible. Jumps are immediate, and the outline does not animate, so
there is nothing to switch off for reduced motion.

New readings never move what you are on. The focused row, card, or panel title
stays where it is when panels are rebuilt, appear, or go away. With nothing
focused, the first one in view does. Keyboard focus survives new readings, also
on a row's buttons, on alert rows, and on system titles. Folding a panel or a
per-core group leaves the clicked control in place. A resting pointer or a tap
does not change a row's height, and a card holds the space for its sparkline from
the first reading. Opening a reading can still rebalance the other columns.

New readings never undo what you are doing. A click, a tap, or a press of the
space bar counts when readings arrive during it. The page holds them back until
the release, for at most two seconds. While you edit the name or range of an
opened reading, its details stay as they are. In a hardware panel the whole panel
does. The rest of the page goes on.

A contrast theme marks the current view, section, and filter with its highlight
colour, and keeps the status lamps and load bars.

## Compatibility

The change stays inside `dashboard/web` and `dashboard/tests`. `navigation.js`
is a new DOM-free module and is embedded like the others. Both Windows targets
serve the same assets. Stored preferences load unchanged, and an older build
reads them unchanged. Peers, authentication, and the read-only contract are
untouched. Upstream does not own any of these files.

## Acceptance

- [x] The eight dead controls save and apply. A test fails when any dashboard
  script calls a function that nothing defines.
- [x] Header plus section bar have the same height in all three views and stay
  at or under 110 px at 1600 px. At 420 px the pinned part is at most 56 px.
- [x] First reading at 1600 / 420 px: Standard at most 200 / 330 px, Studio at
  most 480 / 640 px, Workspace at most 320 / 480 px.
- [x] Every view is one action away and every hardware group is one more.
- [x] Bookmarks, reload, Back, Forward, unknown addresses, and an address opened
  before the first sample behave as described.
- [x] The page stays where it is while readings change, also after a click on a
  reading, and per-core groups stay open.
- [x] The finder accounts for every sensor and reaches a chosen one, including
  one in a collapsed panel or a per-core group.
- [x] Layout switching, pins, order, hidden state, aliases, ranges, Studio
  settings, profiles, and Machines behave as before.
- [x] Keyboard-only use, focus return, dark and light themes, and 420 px without
  horizontal overflow pass in a browser.
- [x] New readings undo nothing: not the focus, a click in progress, text in a
  field, or the place a table was scrolled to.
- [x] An adapter counts as active for one minute of its machine's sample time, whether
  later samples are zero or missing. The page and the finder tell active, idle and
  unknown apart. Bursts and a paused page change nothing.
- [x] Node suites, Contracts tests, and both Windows builds pass.

## Verification

```powershell
node dashboard/tests/selftest.node.js
node --test dashboard/tests/*.tests.js
dotnet test LibreHardwareMonitor.Tests/LibreHardwareMonitor.Tests.Contracts/LibreHardwareMonitor.Tests.Contracts.csproj -p:Platform=x64
```

`node dashboard/tests/browser-check.mjs` drives the real page in an installed
Chromium browser against the fixture server. It operates the controls, fails on
any page error, and prints the layout measurements above. Pass a server address
as the first argument to run it against live readings, and `--only <part,part>` to
run single parts. It is separate from the gate because it needs a browser.

## Verification log

2026-12-22, on `SND-DESK`, in headless Chromium, against the fixture server and
against live readings (604 sensors) passed through from the running app.

First reading below the top, before and after, on live readings:

| Width | Standard | Studio | Workspace |
|---|---|---|---|
| 1600 px | 234 → 200 px | 600 → 470 px | 996 → 282 px |
| 420 px | 512 → 302 px | 1,021 → 634 px | 2,030 → 460 px |

- Header plus section bar: 98 px in every view at 1600 px. The pinned part is
  49 px at 420 px.
- `browser-check.mjs`: 136 of 136 on fixtures, 135 of 135 on live readings. One
  check needs a fixture alarm.
- `selftest.node.js`: 364 of 364. Node suites: 87 of 87.
- Light-theme screenshots were reviewed by eye.
- `Invoke-LhmGates.ps1 -All` passed, with 871 .NET tests and 1 skipped.
  `Test-LhmCiGates.ps1` passed 126 of 126.

The browser check found defects that the other suites could not see, all fixed:
dark themes drew white scrollbars, an opened or hovered row could throw the
page, and keyboard focus could be lost at an update.

`browser-check.mjs` passed 135 of 135 against the installed app after promotion.

### Independent review

Two reviewers read the finished code later the same day. Most of what they found
came from new readings replacing the part of the page that is in use. Each fix has
a browser check that fails without it:

- The focus left alert rows, Studio's system titles, and panels moved with their
  buttons.
- A click or a space bar press was lost when readings arrived during it.
- A field kept the whole page from updating, and for one more second afterwards.
  A view opened in that second stayed empty.
- `Move earlier` and `Move later` on an opened card did nothing, since `5cc2856a`.
- Pinning a hidden or fixed reading showed nothing.
- Studio said `All clear` when the server stopped answering.
- Workspace tables jumped back to their left edge at each update.
- `/` brought a hidden toolbar back for good.
- A contrast theme hid what is selected, the status lamps, and the load bars.

A second look at these fixes found two mistakes in them, corrected before release.
A wide table cut off its last column, and an opened card left the Tab order while
its name was edited.

`browser-check.mjs` passed 170 of 170 on fixtures, and 167 of 167 against the
installed `7f9f3569`. Three checks need an alarm, and only the fixtures have one.

### Adapters with little traffic (2026-12-22)

The check against the installed `9bbd74f7` passed once and failed the next time. On
SND-DESK the Wi-Fi adapter and its four filter drivers get a little traffic every few
seconds. Their five panels came and went with it. The open finder rebuilt itself 13
times in 50 seconds, and a selected identifier was gone after 0.7 seconds. The
recording has no such adapter.

The rules above now cover it. The `traffic` part of `browser-check.mjs` sets the
traffic itself, on the recording and on an installed page, and fails without the fix.

A review of candidate `7d353841` then found that one burst followed by two minutes of
missing readings still counted as active. The minute ran only with samples that had a
number. It also showed an adapter without a reading as idle. Both were found on
simulated samples. All 30 adapters of SND-DESK had a reading when this was checked.

Not checked: real touch screens, Firefox, and Safari. The contrast theme was
checked in the browser's emulation only.

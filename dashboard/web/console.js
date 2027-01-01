// Embedded dashboard composition and shared Standard, Studio, and Workspace views.
(function () {
  'use strict';
  const SQ = window.SQModel.create({pageOrigin:window.location?.origin});
  window.SQ = SQ;
  const $ = s => document.querySelector(s);
  const Workspace = window.SQWorkspace;
  const Nav = window.SQNavigation;
  const STLABEL = { ok:'OK', warn:'WATCH', crit:'CRIT', info:'INFO', off:'IDLE' };
  const STGLYPH = { ok:'●', warn:'▲', crit:'✕', info:'·', off:'○' };
  const CLASSLABEL = { cpu:'CPU', gpu:'GPU', igpu:'iGPU', mem:'MEMORY', dimm:'DIMM', nvme:'STORAGE', disk:'DISK', mb:'BOARD', psu:'PSU', nic:'NET', other:'MISC' };
  const TICONS = {
    temp:  '<path d="M8 3a2 2 0 0 1 4 0v7.3a4.5 4.5 0 1 1-4 0z" fill="none" stroke="currentColor" stroke-width="1.6"/><circle cx="10" cy="14" r="2" fill="currentColor"/>',
    load:  '<path d="M3 13a7 7 0 0 1 14 0" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M10 13 13.5 8" stroke="currentColor" stroke-width="1.6"/><circle cx="10" cy="13" r="1.4" fill="currentColor"/>',
    fan:   '<circle cx="10" cy="10" r="1.8" fill="currentColor"/><path d="M10 8.2C10 4 13 3 15 5c-1 2-3 3-5 3.2M11.8 10c4.2 0 5.2 3 3.2 5-2-1-3-3-3.2-5M10 11.8C10 16 7 17 5 15c1-2 3-3 5-3.2M8.2 10C4 10 3 7 5 5c2 1 3 3 3.2 5" fill="none" stroke="currentColor" stroke-width="1.4"/>',
    power: '<path d="M11 2 4 12h5l-1 6 7-10h-5z" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linejoin="round"/>',
    clock: '<circle cx="10" cy="10" r="7" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M10 6v4l3 2" fill="none" stroke="currentColor" stroke-width="1.6"/>',
    data:  '<path d="M2 11h4l2-5 4 9 2-5h4" fill="none" stroke="currentColor" stroke-width="1.6"/>'
  };
  const tIcon = kind => `<svg class="ticon" viewBox="0 0 20 20" aria-hidden="true">${TICONS[kind] || TICONS.data}</svg>`;
  // Why Standard does not show a sensor. The keys come from SQ.sensorPlacements.
  const AWAY = {
    hidden: ['hidden', 'You hid this sensor'],
    'adapter-hidden': ['hidden adapter', 'You hid this network adapter'],
    idle: ['idle adapter', 'This network adapter measures no traffic. Standard shows an adapter until it has had none for a minute'],
    unknown: ['unknown traffic', 'Standard has no traffic reading for this network adapter, so it cannot tell whether the adapter is in use'],
    fixed: ['fixed reading', 'This input has not changed since the page opened, so Standard leaves it out']
  };
  const isCoreRow = s => /\bcore\s*#?\d/i.test(s.text) && !/average|max|total/i.test(s.text);
  const storage = SQ.createSafeStorage(() => window.localStorage);
  const dashboard0 = SQ.migrateLegacyState(storage, SQ.loadDashboardState(storage));
  SQ.saveDashboardState(storage, dashboard0);
  const workspace0 = Workspace ? Workspace.load(storage) : null;
  let workspaceAuthoringOpen = false;
  let workspaceSensorReturnFocus = null;
  const state = {
    paused: dashboard0.paused,
    rate: dashboard0.rate,
    dragging: false,
    dashboard: dashboard0,
    contexts: SQ.loadContextState(storage),
    workspace: workspace0,
    workspaceSensorTargetId: null,
    workspaceSensorFilter: '',
    workspaceSensorSignature: null,
    workspaceNotice: null,
    lastData: null,
    hostLabel: null,
    sourceStates: [],
    sourceStatusSignature: null,
    staleSources: new Set(), // machines without contact; their last readings stay visible and labelled
    alerts: null,            // the last SQ.assessAlerts result
    spokenAlerts: null,      // the one Studio announced last
    localTicks: 0,
    fleetNotice: null,
    allSensors: [],
    visibleSensors: [],
    panelItems: [],
    adapters: {active:0, idle:0, unknown:0},
    limits: {},
    expanded: new Set(),
    openGroups: new Set(),   // per-core groups the user opened, by row group key
    finder: {query:'', filter:'all', all:false},
    finderSignature: null,
    finderOpener: null,      // gets the focus back when the finder closes
    pinnedCount: 0,
    arrival: null,           // where to scroll once the view has content: {section, y}
    outlined: null,          // what a jump points out for a moment: {selectors, until}
    toggled: false,          // true while a paint follows the user opening or closing a reading
    xpEnter: null,
    primaryIds: new Set(),
    pressedAt: 0,            // when a mouse button, finger, or the space bar went down; 0 once it is up
    paintOwed: false,        // a paint that waits for the release
    edited: null,            // the detail view a paint for new readings leaves alone
    toolbarPeek: false       // a hidden toolbar shows itself while the finder is open
  };
  const stableNodeSignatures = new WeakMap();
  const stableHtmlSignatures = new WeakMap();

  function esc(v) {
    return String(v ?? '').replace(/[&<>"']/g, ch => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[ch]));
  }
  // Machine attribution and freshness labels. Shown only while the fleet is
  // active so the single-machine layout stays byte-for-byte familiar.
  function sensorSourceStatus(s) {
    return state.staleSources.has(SQ.sensorSourceKey(s)) ? 'stale' : 'current';
  }
  function machineName(s) {
    return SQ.machineLabel(s, state.dashboard, state.hostLabel);
  }
  function machinePrefix(s) {
    return SQ.fleetActive(state.dashboard) ? machineName(s) + ' · ' : '';
  }
  function machineTag(s) {
    return SQ.fleetActive(state.dashboard) ? `<span class="machine" title="Machine">${esc(machineName(s))}</span>` : '';
  }
  function staleChip(s) {
    return sensorSourceStatus(s) === 'stale'
      ? '<span class="chip-state stale" title="Last reading from this machine is no longer current">stale</span>' : '';
  }
  function fleetSummaryText() {
    return SQ.fleetSummary(state.dashboard, state.sourceStates).text;
  }
  // The open detail view the user is typing in: a field has the focus, or holds text that is not saved yet.
  function editedDetail() {
    const at = document.activeElement, detail = at?.closest?.('.xp, .rowxp');
    if (!detail) return null;
    return at.matches('input, select') || [...detail.querySelectorAll('input')].some(input => input.value !== input.defaultValue)
      ? detail : null;
  }
  function captureStandardFocus(element) {
    const host = element?.closest?.(
      '.cell[data-sid], .row[data-sid], .xp-overlay[data-sid], .rowxp[data-sid], .panel[data-key]');
    const region = host?.closest?.('#pinned, #pfd, #panels, #netPanels');
    if (!host || !region) return null;
    let hostSelector = null;
    if (host.classList.contains('cell')) hostSelector = `.cell[data-sid="${CSS.escape(host.dataset.sid)}"]`;
    else if (host.classList.contains('row')) hostSelector = `.row[data-sid="${CSS.escape(host.dataset.sid)}"]`;
    else if (host.classList.contains('xp-overlay')) hostSelector = `.xp-overlay[data-sid="${CSS.escape(host.dataset.sid)}"]`;
    else if (host.classList.contains('rowxp')) hostSelector = `.rowxp[data-sid="${CSS.escape(host.dataset.sid)}"]`;
    else if (host.classList.contains('panel')) hostSelector = `.panel[data-key="${CSS.escape(host.dataset.key)}"]`;
    if (!hostSelector) return null;
    let controlSelector = null;
    if (element !== host) {
      if (element.classList?.contains('pin')) controlSelector = '.pin';
      else if (element.classList?.contains('nm')) controlSelector = '.nm';
      else if (element.classList?.contains('star')) controlSelector = '.star';
      else if (element.classList?.contains('row-grip')) controlSelector = '.row-grip';
      else if (element.classList?.contains('grip'))
        controlSelector = host.classList.contains('panel') ? '.panel-head > .grip' : '.grip';
      else if (element.dataset?.mv) controlSelector = `[data-mv="${CSS.escape(element.dataset.mv)}"]`;
      else if (element.dataset?.moreGroup)
        controlSelector = `[data-more-group="${CSS.escape(element.dataset.moreGroup)}"]`;
      else if (element.dataset?.act === 'pin' || element.dataset?.act === 'unpin')
        controlSelector = '[data-act="pin"], [data-act="unpin"]';
      else if (element.dataset?.act === 'primary-add' || element.dataset?.act === 'primary-remove')
        controlSelector = '[data-act="primary-add"], [data-act="primary-remove"]';
      else if (element.dataset?.act) controlSelector = `[data-act="${CSS.escape(element.dataset.act)}"]`;
    }
    const detail = host.matches('.xp-overlay, .rowxp');
    if (element !== host && !controlSelector && !detail) return null;
    return {
      element,
      regionId: region.id,
      hostSelector,
      controlSelector,
      // A detail view that closes leaves the focus on the card or row it belongs to.
      openerSelector: detail ? `:is(.cell, .row)[data-sid="${CSS.escape(host.dataset.sid)}"]` : null
    };
  }
  function restoreStandardFocus(focus) {
    if (!focus || document.activeElement === focus.element) return;
    // Its panel was moved. The browser takes the focus off an element that changes its place.
    if (focus.element?.isConnected) { focus.element.focus({ preventScroll: true }); return; }
    const region = document.getElementById(focus.regionId);
    if (!region) return;
    const host = region.querySelector(focus.hostSelector)
      || (focus.openerSelector && region.querySelector(focus.openerSelector));
    const target = focus.controlSelector ? host?.querySelector(focus.controlSelector) : host;
    // A row's actions show while it has focus, and a hidden button cannot take focus. So the row goes first.
    if (target && target !== host) host.focus({ preventScroll: true });
    (target || host)?.focus({ preventScroll: true });
  }
  // New readings put an equal control in the place of the focused one. The focus moves on to that one.
  function keepingFocus(host, build) {
    const old = host.contains(document.activeElement) ? document.activeElement : null;
    build();
    if (!old || document.activeElement === old) return;
    const same = old.isConnected ? old : [...host.querySelectorAll(old.tagName)]
      .find(el => JSON.stringify(el.dataset) === JSON.stringify(old.dataset));
    same?.focus({ preventScroll: true });
  }
  function ctlCluster(id, label, opts) {
    const pinned = SQ.isPinned(state.dashboard, id);
    const primary = state.primaryIds.has(id);
    const star = `<button class="ctl star${primary ? ' on' : ''}" data-act="${primary ? 'primary-remove' : 'primary-add'}" data-id="${esc(id)}" aria-label="${primary ? 'Remove from key readings:' : 'Add to key readings:'} ${esc(label)}" title="${primary ? 'Remove from key readings' : 'Add to key readings'}">${primary ? '&#9733;' : '&#9734;'}</button>`;
    const pin = `<button class="ctl pin${pinned ? ' on' : ''}" data-act="${pinned ? 'unpin' : 'pin'}" data-id="${esc(id)}" aria-label="${pinned ? 'Unpin' : 'Pin'} ${esc(label)}" title="${pinned ? 'Unpin' : 'Pin'}">&#128204;</button>`;
    const hide = opts && opts.hide ? `<button class="ctl hide" data-act="hide" data-id="${esc(id)}" aria-label="Hide ${esc(label)}" title="Hide">&#8856;</button>` : '';
    return star + pin + hide;
  }
  function countOf(n, noun) {
    return `${n} ${noun}${n === 1 ? '' : 's'}`;
  }
  function rootNode(data) {
    return data.Children && data.Children[0] ? data.Children[0] : data;
  }
  function saveDashboard() {
    state.dashboard = SQ.saveDashboardState(storage, state.dashboard);
    SQ.acknowledgeTelemetrySave(state);
    paintGraphs();
  }
  function saveTelemetryDashboard(ingestion) {
    state.dashboard = SQ.saveTelemetryState(storage, state.dashboard, ingestion?.removals);
    SQ.acknowledgeTelemetrySave(state);
    paintGraphs();
  }
  // Repaints never ingest telemetry: they read the per-source sensors that the
  // poller's onSample seam stored through SQ.ingestSourceTelemetry.
  // `forReadings` marks a paint the user did not ask for. It leaves the detail view alone that is being edited.
  // A paint replaces nodes, and a click is lost when its node goes between press and release. So a paint
  // waits for the release, but not longer than two seconds: the page may never see it.
  function paint(forReadings) {
    if (Date.now() - state.pressedAt < 2000) { state.paintOwed = true; return; }
    state.paintOwed = false;
    state.edited = forReadings ? editedDetail() : null;
    try { render(); } catch (error) { console.error('Dashboard paint failed', error); }
  }
  function rerender(forReadings) {
    if (state.dragging) return;
    if (SQ.hasTelemetry(state)) paint(forReadings);
  }
  function commitDashboard() {
    saveDashboard();
    rerender();
  }
  function rowGroupKey(panelKey, type) {
    return `${panelKey}|${type}`;
  }
  function orderedRows(panelKey, type, rows) {
    const key = rowGroupKey(panelKey, type);
    return SQ.applyOrder(rows, state.dashboard.rowOrder[key] || [], s => s.id);
  }
  function moveRow(groupKey, id, delta) {
    const group = Array.from(document.querySelectorAll('[data-row-group]'))
      .find(el => el.dataset.rowGroup === groupKey &&
        Array.from(el.querySelectorAll('.row')).some(row => row.dataset.key === id));
    if (!group) return;
    const rows = Array.from(group.querySelectorAll('.row'))
      .map(el => el.dataset.key)
      .filter(k => typeof k === 'string' && k.length);
    state.dashboard.rowOrder[groupKey] = SQ.moveKey(SQ.mergeOrder(state.dashboard.rowOrder[groupKey], rows), id, delta);
    commitDashboard();
  }
  function movePanel(key, delta) {
    const merged = SQ.mergeOrder(state.dashboard.panelOrder, state.panelItems.filter(i => !i.net).map(i => i.key));
    const next = SQ.moveKey(merged, key, delta);
    if (next === merged) return;   // out-of-bounds (top ▲ / bottom ▼): don't dirty panelOrder
    state.dashboard.panelOrder = next;
    commitDashboard();
  }
  function resetPanelOrder() {
    state.dashboard.panelOrder = [];
    commitDashboard();
  }
  function moveAdapter(key, delta) {
    const merged = SQ.mergeOrder(state.dashboard.netAdapterOrder, state.panelItems.filter(i => i.net).map(i => i.key));
    const next = SQ.moveKey(merged, key, delta);
    if (next === merged) return;   // §12.2: top-▲ / bottom-▼ must not dirty netAdapterOrder
    state.dashboard.netAdapterOrder = next;
    commitDashboard();
  }
  function hideAdapter(key) {
    if (state.dashboard.hiddenNetAdapters.includes(key)) return;
    state.dashboard.hiddenNetAdapters = state.dashboard.hiddenNetAdapters.concat(key);
    commitDashboard();
  }
  function showAdapter(key) {
    state.dashboard.hiddenNetAdapters = state.dashboard.hiddenNetAdapters.filter(k => k !== key);
    commitDashboard();
  }
  function setSensorHidden(id, hidden) {
    const cfg = state.dashboard;
    cfg.hiddenSensorIds = cfg.hiddenSensorIds.filter(x => x !== id);
    if (hidden) cfg.hiddenSensorIds.push(id);
    commitDashboard();
  }
  // A pin is a wish to see the reading, so it also takes back an earlier Hide.
  function pinSensor(id) {
    state.dashboard.hiddenSensorIds = state.dashboard.hiddenSensorIds.filter(x => x !== id);
    if (!state.dashboard.pinnedCards.some(c => c.id === id))
      state.dashboard.pinnedCards.push({ id, title: '' });
    if (!state.dashboard.pinnedOrder.includes(id))
      state.dashboard.pinnedOrder.push(id);
    commitDashboard();
  }
  function unpinSensor(id) {
    state.dashboard.pinnedCards = state.dashboard.pinnedCards.filter(c => c.id !== id);
    state.dashboard.pinnedOrder = state.dashboard.pinnedOrder.filter(x => x !== id);
    commitDashboard();
  }
  function setPrimaryCardState(id, enabled) {
    state.dashboard = SQ.setPrimaryCard(state.dashboard, id, enabled, state.allSensors);
    commitDashboard();
  }
  function resetPrimaryCardsState() {
    state.dashboard = SQ.resetPrimaryCards(state.dashboard);
    commitDashboard();
  }
  function render() {
    const host = state.hostLabel || 'Sensor';
    const version = state.lastData?.Version ?? '—';
    // Paint only. Fresh samples are ingested exactly once in the poller's
    // onSample seam; this composes the stored per-source sensors in order.
    const allSensors = SQ.composeSensors(state, state.dashboard);
    allSensors.forEach(sensor => {
      sensor.presetType = SQ.isLimitSensor(sensor) || SQ.isStaticDriveAuxTemp(sensor) || SQ.isStaticMbTemp(sensor)
        ? 'Auxiliary'
        : sensor.type;
    });
    const sensors = SQ.visibleSensors(allSensors, state.dashboard);
    // Limits come from every sensor, so hiding a limit row never drops the
    // real hardware range from a card (Workspace already does this).
    const limits = SQ.deriveLimits(allSensors);
    sensors.forEach(s => s.status = SQ.statusOf(s, limits));
    state.allSensors = allSensors;
    state.visibleSensors = sensors;
    state.adapters = SQ.countNetAdapters(sensors, state.dashboard);
    state.primaryIds = new Set(SQ.primaryCardIds(sensors, state.dashboard));
    state.limits = limits;
    state.alerts = SQ.assessAlerts(state.alerts, {sensors, dashboard:state.dashboard, states:state.sourceStates, now:Date.now()});
    state.staleSources = new Set(state.alerts.lost.keys());
    const place = placeInView();
    if (state.dashboard.viewTheme === 'workspace') {
      const workspaceLimits = SQ.deriveLimits(allSensors);
      allSensors.forEach(s => s.status = SQ.statusOf(s, workspaceLimits));
      state.limits = workspaceLimits;
      renderWorkspace(host, allSensors, workspaceLimits, version);
    } else if (state.dashboard.viewTheme === 'cardTruth') {
      state.panelItems = SQ.buildPanelItems(sensors, state.dashboard);
      renderStudio(host, sensors, limits, version);
    } else {
      const standardFocus = captureStandardFocus(document.activeElement);
      renderPinnedCards(sensors, limits);
      renderPFD(sensors, limits);
      renderPlacard();
      renderPanels(sensors);
      restoreStandardFocus(standardFocus);
    }
    keepPlace(place);
    renderFinder();
    renderMachinesPanel();
    paintAges();
    $('#host').textContent = host;
    document.title = `${host} · ${Nav.viewOf(state.dashboard.viewTheme).label}`;
    paintSectionBar();
    paintOutline();
    settleArrival();
    const summary = SQ.fleetSummary(state.dashboard, state.sourceStates).text;
    $('#foot-left').textContent = `LibreHardwareMonitor ${version} · host ${host} · GET /data.json · ${state.rate}s poll${summary ? ' · ' + summary : ''}`;
  }
  // Throttled persistence so observed peaks survive reloads without per-tick
  // localStorage writes. Removals flush immediately (including pruned legacy
  // powerLimitSamples); otherwise save every 30 local samples. The cadence
  // counts local samples so adding peers does not multiply writes.
  function persistTelemetry(ingestion, isLocal) {
    if (!ingestion || !ingestion.ingested) return;
    const removals = ingestion.removals || {observedMax:[], powerLimitSamples:[]};
    if (removals.observedMax.length || removals.powerLimitSamples.length) {
      saveTelemetryDashboard(ingestion);
      return;
    }
    if (!isLocal) return;
    state.localTicks++;
    if (state.localTicks % 30 === 0) saveTelemetryDashboard(ingestion);
  }

  function arcSVG(id, frac) {
    const R = 30, C = 2 * Math.PI * R, len = C * 0.75;
    const f = SQ.smoothFraction(id, frac, state.rate);
    const off = len * (1 - f);
    return `<svg class="arc" viewBox="0 0 78 78" aria-hidden="true"><g transform="rotate(135 39 39)">
      <circle cx="39" cy="39" r="${R}" fill="none" stroke="var(--line-soft)" stroke-width="6"
        stroke-linecap="round" stroke-dasharray="${len} ${C}"/>
      <circle cx="39" cy="39" r="${R}" fill="none" stroke="var(--c)" stroke-width="6" stroke-linecap="round"
        stroke-dasharray="${len} ${C}" stroke-dashoffset="${off}"/></g></svg>`;
  }
  function sparkAreaSVG(sensor, bounded) {
    const hist = SQ.historyFor(sensor.id).filter(p => Number.isFinite(p.raw));
    if (hist.length < 2) return '<div class="spark empty"></div>';
    const values = hist.map(p => p.raw);
    let min = bounded ? bounded[0] : Math.min(...values);
    let max = bounded ? bounded[1] : Math.max(...values);
    if (!(max > min)) { min -= 1; max += 1; }
    const w = 120, h = 28;
    const runs = [];
    let points = [];
    hist.forEach((p, i) => {
      const x = ((i / (hist.length - 1)) * w).toFixed(1);
      const y = Math.max(0, Math.min(h, h - ((p.raw - min) / (max - min)) * h)).toFixed(1);
      points.push(`${x},${y}`);
      if (!p.gapAfter && i !== hist.length - 1) return;
      if (points.length === 1) {
        runs.push(`<circle cx="${x}" cy="${y}" r="1.2" fill="var(--tc,currentColor)"/>`);
      } else {
        const start = points[0].split(',')[0];
        const line = points.join(' ');
        runs.push(`<polygon points="${start},${h} ${line} ${x},${h}" fill="var(--tc)" opacity="0.18"/>
          <polyline points="${line}" fill="none" stroke="var(--tc)" stroke-width="1.6" vector-effect="non-scaling-stroke"/>`);
      }
      points = [];
    });
    return `<svg class="spark" viewBox="0 0 ${w} ${h}" preserveAspectRatio="none" aria-hidden="true">
      ${runs.join('')}</svg>`;
  }
  function rangeMarkup(s) {
    const rmin = SQ.splitValue(s.min).n, rmax = SQ.splitValue(s.max).n;
    const badTempMin = s.type === 'Temperature' && !(parseFloat(rmin) > 0);
    if (s.min == null || s.min === '') return '';
    return badTempMin ? `<div class="range">peak <b>${esc(rmax)}</b></div>` :
      `<div class="range"><b>${esc(rmin)}</b> &rarr; <b>${esc(rmax)}</b></div>`;
  }
  function rangeDetailText(s, rr) {
    const ctrl = SQ.fanControlFor(s, state.allSensors);
    const effective = ctrl ? { lo: 0, hi: 100, source: 'control' } : rr;
    if (!effective) return SQ.rangeSourceLabel(null);
    return SQ.graphScaleText(effective, ctrl || s).replace(/^Scale /, '');
  }
  function xpEl(s, rr, opts) {
    const ov = state.dashboard.rangeOverrides[s.id];
    const alias = SQ.sensorAlias(state.dashboard, s.id);
    const pinned = SQ.isPinned(state.dashboard, s.id);
    const isPrimary = state.primaryIds.has(s.id);
    const rawMin = s.min == null || s.min === '' ? '—' : s.min;
    const rawMax = s.max == null || s.max === '' ? '—' : s.max;
    const value = s.value ?? '—';
    const styleSel = opts.style
      ? `<select class="style-select" data-act="style" data-id="${esc(s.id)}" aria-label="Card style">
          ${['auto','gauge','number','graph'].map(v =>
            `<option value="${v}"${(state.dashboard.cardStyle[s.id] || 'auto') === v ? ' selected' : ''}>${v}</option>`).join('')}
        </select>` : '';
    const moveButtons = opts.movable
      ? `<button class="iconbtn" data-act="${opts.rowGroup ? 'row-up' : 'move-left'}" data-id="${esc(s.id)}"${opts.rowGroup ? ` data-row-group="${esc(opts.rowGroup)}"` : ''} aria-label="Move earlier" title="Move earlier">&#9650;</button>
         <button class="iconbtn" data-act="${opts.rowGroup ? 'row-down' : 'move-right'}" data-id="${esc(s.id)}"${opts.rowGroup ? ` data-row-group="${esc(opts.rowGroup)}"` : ''} aria-label="Move later" title="Move later">&#9660;</button>` : '';
    const el = document.createElement('div');
    el.className = opts.cls;
    el.dataset.sid = s.id;
    el.innerHTML = `
      <div class="xp-grid">
        <div><span>label</span><b>${esc(SQ.sensorDisplayText(s, state.dashboard, opts.fallbackLabel))}</b></div>
        <div><span>raw label</span><b>${esc(s.text)}</b></div>
        <div><span>source</span><b>${esc(s.hw || '—')}</b></div>
        <div><span>machine</span><b>${esc(SQ.machineLabel(s, state.dashboard, state.hostLabel))}</b></div>
        <div><span>hardware id</span><b>${esc((s.sourceKey ? s.rawHardwareId : s.hwid) || '—')}</b></div>
        <div><span>type</span><b>${esc(SQ.typeLabel(SQ.displayType(s)))}</b></div>
        <div><span>current</span><b class="num">${esc(value)}</b></div>
        <div><span>raw min/max</span><b class="num">${esc(rawMin)} / ${esc(rawMax)}</b></div>
        <div><span>range</span><b class="num">${esc(rangeDetailText(s, rr))}</b></div>
        <div class="xp-id"><span>sensor id</span><code>${esc(s.id)}</code></div>
      </div>
      <div class="xp-actions">
        <label class="alias">alias <input class="alias-input" data-act="alias" data-id="${esc(s.id)}" value="${esc(alias)}" placeholder="${esc(s.text)}"></label>
        <button class="iconbtn" data-act="alias-clear" data-id="${esc(s.id)}" ${alias ? '' : 'disabled'}>Clear alias</button>
        <button class="iconbtn" data-act="${pinned ? 'unpin' : 'pin'}" data-id="${esc(s.id)}">${pinned ? 'Unpin' : 'Pin'}</button>
        <button class="iconbtn" data-act="${isPrimary ? 'primary-remove' : 'primary-add'}" data-id="${esc(s.id)}">${isPrimary ? 'Remove from key readings' : 'Add to key readings'}</button>
        ${opts.style ? `<button class="iconbtn" data-act="go" data-id="${esc(s.id)}">Show in hardware list</button>` : ''}
        <button class="iconbtn" data-act="hide" data-id="${esc(s.id)}">Hide</button>
        ${styleSel}
        <label class="ov">max <input class="ov-max" inputmode="decimal" value="${ov ? esc(String(ov.max)) : ''}" placeholder="${rr && rr.source !== 'override' ? esc(String(rr.hi)) : 'max'}"></label>
        <label class="ov">min <input class="ov-min" inputmode="decimal" value="${ov?.min != null ? esc(String(ov.min)) : ''}" placeholder="0"></label>
        <button class="iconbtn" data-act="set-range" data-id="${esc(s.id)}">Set range</button>
        ${ov ? `<button class="iconbtn" data-act="clear-range" data-id="${esc(s.id)}">Clear range</button>` : ''}
        ${moveButtons}
      </div>`;
    return el;
  }
  function cardRange(h) {
    return SQ.cardRangeFor(h, state.limits, state.dashboard);
  }
  function cardEl(h, pinned) {
    const { n, unit } = h.s.raw == null ? { n: '—', unit: '' } : SQ.splitValue(h.s.value);
    const u = unit || h.unit || '';
    const st = h.status;
    const kind = SQ.kindOf(h.s.type);
    const styleVal = state.dashboard.cardStyle[h.s.id];
    const rr = cardRange(h);
    const range = rr ? [rr.lo, rr.hi] : null;
    const ctrl = kind === 'fan' ? SQ.fanControlFor(h.s, state.allSensors) : null;
    const gaugeRange = SQ.gaugeRangeFor(rr, h.s, ctrl);
    const fx = SQ.cardStyleFor(styleVal, !!gaugeRange && h.s.raw != null, state.dashboard.graphsEnabled);
    const arcTarget = SQ.arcTargetFor(h.s, ctrl, gaugeRange, fx.arc);
    const arc = arcTarget == null ? '' : arcSVG(h.s.id, arcTarget);
    const isHealth = (h.s.type === 'Temperature' && !SQ.isLimitSensor(h.s)) ||
                     (h.s.type === 'Level' && (h.s.text || '').toLowerCase().includes('life'));
    const chip = isHealth && (st === 'ok' || st === 'warn' || st === 'crit')
      ? `<span class="chip-state g-${st}">${STGLYPH[st]} ${STLABEL[st]}</span>` : '';
    const trend = SQ.trendFor(h.s.id, kind);
    let trendHtml = '<span class="trend"></span>';
    if (trend) {
      const trendArrow = trend.direction === 'rising' ? '&#8599;' : '&#8600;';
      const trendRate = `${Math.abs(trend.rate).toFixed(Math.abs(trend.rate) >= 10 ? 0 : 2)} ${esc(trend.rateUnit)}`;
      // Arc cards have a narrow readout (the arc takes ~half the card), so range + full rate can
      // clip: show the direction arrow only, with the rate in a tooltip. Number-only cards have the
      // full card width, so keep the inline rate there.
      trendHtml = fx.arc
        ? `<span class="trend" title="${trendArrow} ${trendRate}">${trendArrow}</span>`
        : `<span class="trend">${trendArrow} ${trendRate}</span>`;
    }
    const ceilLabel = fx.arc && !ctrl ? SQ.rangeLabelFor(gaugeRange, h.s) : null;
    const ceil = ceilLabel ? `<span class="ceil">/ ${esc(ceilLabel)}</span>` : '';
    const cell = document.createElement('div');
    cell.className = `cell s-${st}${pinned ? ' pinned' : ''}${fx.spark ? ' graph-on' : ''}`;
    cell.style.setProperty('--tc', `var(--t-${kind})`);
    cell.dataset.key = h.s.id;
    cell.dataset.sid = h.s.id;
    cell.dataset.sourceStatus = sensorSourceStatus(h.s);
    cell.tabIndex = 0;
    cell.setAttribute('aria-expanded', state.expanded.has('c:' + h.s.id) ? 'true' : 'false');
    const source = (h.s.hw || '').split(' ').slice(0, 3).join(' ');
    const label = SQ.sensorDisplayText(h.s, state.dashboard, h.label);
    const showHide = !pinned;
    const ctlHtml = `<button class="grip" aria-label="Drag to reorder ${esc(label)}" title="Drag to reorder">&#8942;&#8942;</button>` +
      ctlCluster(h.s.id, label, { hide: showHide });
    cell.innerHTML =
      `<div class="chead"><div class="ktext">
         <div class="k"><span class="name">${esc(label)}</span>${chip}${staleChip(h.s)}</div>
         <div class="k2"><span class="src">${machineTag(h.s)}${esc(source)}</span>${tIcon(kind)}</div>
       </div><div class="cell-ctl">${ctlHtml}</div></div>
       <div class="body">${arc}<div class="readout">
         <div class="big"><span class="v">${esc(n)}</span><span class="u">${esc(u)}</span>${ceil}${ctrl ? `<span class="vcmd" title="Commanded speed">at ${esc(ctrl.value)}</span>` : ''}</div>
         <div class="meta">${rangeMarkup(h.s) || '<div class="range"></div>'}${trendHtml}</div>
       </div></div>${fx.spark ? sparkAreaSVG(h.s, range) : ''}`;
    if (state.expanded.has('c:' + h.s.id)) cell.classList.add('expanded');
    return cell;
  }
  function placeCardOverlay(grid, cards) {
    let ov = grid.querySelector('.xp-overlay');
    const h = cards.find(c => state.expanded.has('c:' + c.s.id));
    const cell = h && grid.querySelector(`.cell[data-sid="${CSS.escape(h.s.id)}"]`);
    if (ov && !(cell && ov === state.edited && ov.dataset.sid === h.s.id)) { ov.remove(); ov = null; }
    if (!cell) return;
    if (!ov) {
      ov = xpEl(h.s, cardRange(h), { cls: 'xp xp-overlay', style: true, movable: true, fallbackLabel: h.label });
      if (state.xpEnter === 'c:' + h.s.id) ov.classList.add('enter');
      cell.after(ov);
    }
    ov.style.top = (cell.offsetTop + cell.offsetHeight + 6) + 'px';
  }
  function renderPinnedCards(sensors, limits) {
    const cards = SQ.resolvePinnedCards(sensors, state.dashboard, limits);
    const sec = $('#pinnedsec'), grid = $('#pinned');
    sec.style.display = cards.length ? '' : 'none';
    state.pinnedCount = cards.length;
    syncKeyedRegion(grid, cards, h => h.s.id, standardCardSignature, h => cardEl(h, true));
    placeCardOverlay(grid, cards);
    $('#pinnedtag').textContent = `${cards.length} pinned`;
  }
  function renderPFD(sensors, limits) {
    const custom = state.dashboard.primaryCardsCustomized;
    const base = custom ? SQ.resolvePrimaryCards(sensors, state.dashboard, limits)
                        : SQ.pickHero(sensors, limits);
    const H = SQ.applyOrder(
      base.map((h, index) => Object.assign(h, { index })),
      state.dashboard.cardOrder, h => h.s.id);
    const pfd = $('#pfd');
    syncKeyedRegion(pfd, H, h => h.s.id, standardCardSignature, h => cardEl(h, false));
    placeCardOverlay(pfd, H);
    const reset = $('#pfdReset');
    if (reset) reset.style.display = custom ? '' : 'none';
    $('#pfdtag').textContent = custom ? `${H.length} selected` : `${H.length} auto-selected`;
  }
  // The sensor of an alert: its name, machine and hardware. One that is gone has no place to go to.
  function alertSource(s, title) {
    const name = `${esc(SQ.sensorDisplayText(s, state.dashboard, s.text))} <small>${esc(machinePrefix(s))}${esc(s.hw)}</small>`;
    return state.alerts.hasValue.has(s.id)
      ? `<button class="who go-link" type="button" data-goto-sensor="${esc(s.id)}" title="${title}">${name}</button>` : `<span class="who">${name}</span>`;
  }
  // The last reading of an alarm that went silent. It says how old it is and why there is no newer one.
  function heldReading({sensor, at, contact, reason}) {
    return `<span class="held"><span class="chip-state stale">${contact ? esc(reason) : 'stale'}</span> last ${esc(sensor.value)}
      <small><span data-since="${at ?? ''}"></span>${contact ? '' : ' · ' + esc(reason)}</small></span>`;
  }
  // Changes the text and nothing around it, so that a focused control or a selection next to it stays.
  function setText(el, text) {
    if (el.textContent === text) return;
    if (el.firstChild) el.firstChild.data = text;
    else el.textContent = text;
  }
  function paintAges() {
    const now = Date.now();
    document.querySelectorAll('[data-since]').forEach(el => setText(el, SQ.sourceAgeText(el.dataset.since ? Number(el.dataset.since) : null, now)));
  }
  function renderPlacard() {
    const {alarms, held} = state.alerts;
    const ps = $('#placardsec');
    ps.style.display = alarms.length || held.length ? '' : 'none';
    if (!alarms.length && !held.length) { setStableHtml(ps, ''); return; }
    const crit = alarms.some(s => s.status === 'crit');
    keepingFocus(ps, () => setStableHtml(ps, `<div class="placard ${crit ? 'crit' : ''}">
      <div class="placard-head"><span class="lamp ${crit ? 's-crit' : 's-warn'}"></span>
        <h3>${crit ? 'Thermal Alert' : alarms.length ? 'Thermal Watch' : 'Last known alerts'}</h3>
        <span class="tag">${[alarms.length && `${alarms.length} over band`, held.length && `${held.length} not current`].filter(Boolean).join(' · ')}</span></div>
      <ul>${alarms.map(s => `<li><span class="glyph-stat g-${s.status}">${STGLYPH[s.status]}</span>
        ${alertSource(s, 'Go to this sensor')}
        <span class="val g-${s.status}">${esc(s.value)}</span></li>`).join('')}${held.map(item => `<li><span class="glyph-stat g-off">${STGLYPH.off}</span>
        ${alertSource(item.sensor, 'Go to this sensor')}${heldReading(item)}</li>`).join('')}</ul></div>`));
  }
  function studioCardsFor(sensors, limits) {
    const custom = state.dashboard.primaryCardsCustomized;
    const base = custom ? SQ.resolvePrimaryCards(sensors, state.dashboard, limits)
                        : SQ.pickHero(sensors, limits);
    return SQ.applyOrder(
      base.map((h, index) => Object.assign(h, { index })),
      state.dashboard.cardOrder, h => h.s.id)
      .slice(0, state.dashboard.studioFocusCount);
  }
  function studioFocusCardEl(h) {
    const { n, unit } = h.s.raw == null ? { n: '—', unit: '' } : SQ.splitValue(h.s.value);
    const kind = SQ.kindOf(h.s.type);
    const status = h.status || 'info';
    const range = cardRange(h);
    const trend = SQ.trendFor(h.s.id, kind);
    const label = SQ.sensorDisplayText(h.s, state.dashboard, h.label);
    const article = document.createElement('article');
    article.className = `studio-focus-card s-${status}`;
    article.style.setProperty('--tc', `var(--studio-${kind})`);
    article.dataset.sid = h.s.id;
    article.dataset.sourceStatus = sensorSourceStatus(h.s);
    const stale = sensorSourceStatus(h.s) === 'stale';
    article.innerHTML = `<div class="studio-card-head">
        <div><span>${esc(machinePrefix(h.s))}${esc(h.s.hw || 'Sensor')}</span><h3>${esc(label)}</h3></div>
        <div class="studio-card-actions"><span class="studio-status g-${status}">${stale ? 'STALE · ' : ''}${STLABEL[status]}</span>
        <button class="studio-star" data-studio-act="primary-remove" data-id="${esc(h.s.id)}"
          aria-label="Remove ${esc(label)} from focus" title="Remove from focus">&#9733;</button></div>
      </div>
      <div class="studio-card-reading"><strong>${esc(n)}</strong><span>${esc(unit || h.unit || '')}</span></div>
      <div class="studio-card-meta"><span>${esc(rangeDetailText(h.s, range))}</span>
        <span>${h.s.raw == null ? 'unavailable' : trend ? `${trend.direction === 'rising' ? '&#8599;' : '&#8600;'} ${esc(Math.abs(trend.rate).toFixed(Math.abs(trend.rate) >= 10 ? 0 : 2))} ${esc(trend.rateUnit)}` : 'live'}</span></div>
      ${state.dashboard.studioShowSparklines ? sparkAreaSVG(h.s, range ? [range.lo, range.hi] : null) : ''}`;
    return article;
  }
  function studioSensorPriority(s) {
    const order = ['Temperature','TemperatureRate','Load','Power','Fan','Control','Clock','Throughput','Data','SmallData','Level'];
    const typeRank = order.indexOf(s.type);
    return (SQ.RANK[s.status] + 1) * 100 - (typeRank < 0 ? 99 : typeRank);
  }
  function studioSystemEl(item) {
    let worst = 'info';
    item.ss.forEach(s => { if (SQ.RANK[s.status] > SQ.RANK[worst]) worst = s.status; });
    const cls = item.ss[0]?.cls || 'other';
    const useful = item.ss.filter(s => !SQ.isLimitSensor(s));
    const sorted = (useful.length ? useful : item.ss).slice()
      .sort((a, b) => studioSensorPriority(b) - studioSensorPriority(a));
    const readings = [], seenTypes = new Set();
    sorted.forEach(s => {
      const type = SQ.displayType(s);
      if (readings.length < 4 && !seenTypes.has(type)) { readings.push(s); seenTypes.add(type); }
    });
    sorted.forEach(s => { if (readings.length < 4 && !readings.includes(s)) readings.push(s); });
    const article = document.createElement('article');
    article.className = `studio-system-card s-${worst}`;
    article.dataset.sourceStatus = sensorSourceStatus(item.ss[0]);
    article.innerHTML = `<div class="studio-system-head"><div><span>${esc(machinePrefix(item.ss[0]))}${esc(CLASSLABEL[cls] || 'SYSTEM')}${sensorSourceStatus(item.ss[0]) === 'stale' ? ' · stale' : ''}</span>
        <h3><button class="go-link" type="button" data-goto-panel="${esc(item.key)}" title="Open in Standard">${esc(item.label || item.hw)}</button></h3></div><span class="lamp s-${worst}" title="${STLABEL[worst]}"></span></div>
      <div class="studio-readings">${readings.map(s => `<div><span>${esc(SQ.sensorDisplayText(s, state.dashboard, s.text))}</span>
        <strong class="g-${s.status}">${esc(s.raw == null ? '—' : (s.value ?? '—'))}</strong></div>`).join('')}</div>`;
    return article;
  }
  function sensorRenderSignature(s) {
    return [s.id, s.hwid, s.cls, s.type, s.raw, s.rawMin, s.rawMax, s.value, s.min, s.max, s.status, s.text, s.hw,
      SQ.sensorAlias(state.dashboard, s.id), machinePrefix(s), sensorSourceStatus(s)].join('\u001f');
  }
  function standardCardSignature(h) {
    const s = h.s;
    const kind = SQ.kindOf(s.type);
    const ctrl = kind === 'fan' ? SQ.fanControlFor(s, state.allSensors) : null;
    const range = cardRange(h);
    const gaugeRange = SQ.gaugeRangeFor(range, s, ctrl);
    const style = state.dashboard.cardStyle[s.id] || 'auto';
    const effects = SQ.cardStyleFor(style, !!gaugeRange && s.raw != null, state.dashboard.graphsEnabled);
    const trend = SQ.trendFor(s.id, kind);
    const arcTarget = SQ.arcTargetFor(s, ctrl, gaugeRange, effects.arc);
    return JSON.stringify([sensorRenderSignature(s), h.label, h.unit, h.bounded, h.status,
      style, state.dashboard.graphsEnabled, SQ.isPinned(state.dashboard, s.id), state.primaryIds.has(s.id),
      state.expanded.has('c:' + s.id), state.dashboard.rangeOverrides[s.id] || null,
      SQ.rangeRenderSignature(range), SQ.rangeRenderSignature(gaugeRange), effects.arc, effects.spark,
      arcTarget, arcTarget == null ? null : SQ.smoothedFraction(s.id),
      ctrl ? [ctrl.raw, ctrl.value] : null,
      trend ? [trend.direction, trend.rate, trend.rateUnit] : null,
      effects.spark ? SQ.historyFor(s.id).map(p => [p.t, p.raw, p.gapAfter]) : null]);
  }
  function panelSignature(item) {
    const collapsed = SQ.isPanelCollapsed(state.dashboard, item.key, item.hw, item.collapsed);
    const rowOrderKeys = Object.keys(state.dashboard.rowOrder)
      .filter(k => k.startsWith(item.key + '|'))
      .map(k => k + ':' + state.dashboard.rowOrder[k].join(','));
    const openGroups = [...state.openGroups].filter(k => k.startsWith(item.key + '|'));
    return JSON.stringify([item.key, item.label, item.net, collapsed, openGroups,
      item.ss.map(s => {
        const expanded = state.expanded.has('r:' + s.id);
        const control = s.type === 'Fan' ? SQ.fanControlFor(s, state.allSensors) : null;
        return [sensorRenderSignature(s), expanded, state.dashboard.rangeOverrides[s.id] || null,
          SQ.isPinned(state.dashboard, s.id), state.primaryIds.has(s.id),
          expanded ? SQ.rangeRenderSignature(SQ.rangeFor(s, state.limits, state.dashboard)) : null,
          control ? [control.raw, control.value] : null];
      }),
      rowOrderKeys]);
  }
  function syncKeyedRegion(host, items, keyFor, signatureFor, createNode) {
    const current = new Map([...host.children]
      .filter(node => node.dataset.renderKey)
      .map(node => [node.dataset.renderKey, node]));
    let changed = false;
    const wanted = items.map(item => {
      const key = String(keyFor(item));
      const signature = signatureFor(item);
      let node = current.get(key);
      if (!node || (stableNodeSignatures.get(node) !== signature && !node.contains(state.edited))) {
        node = createNode(item);
        node.dataset.renderKey = key;
        stableNodeSignatures.set(node, signature);
        changed = true;
      }
      return node;
    });
    const wantedSet = new Set(wanted);
    const outdated = [...host.children].filter(node => !wantedSet.has(node) && node !== state.edited);
    // Removing the focused node makes the browser lay out the page at once. The region keeps its
    // height until the new nodes are in. Otherwise that layout would cut the scroll position short.
    if (outdated.length) { host.style.minHeight = host.offsetHeight + 'px'; changed = true; }
    outdated.forEach(node => node.remove());
    // The opened card that is being edited stays where it is, so its own cell goes in front of it and the next
    // cells behind it. Tab follows this order.
    let at = host.firstElementChild, behind = false;
    wanted.forEach(node => {
      if (behind && at === state.edited) at = at.nextElementSibling;
      if (node === at) at = at.nextElementSibling;
      else { host.insertBefore(node, at); changed = true; }
      behind ||= node.dataset.renderKey === state.edited?.dataset.sid;
    });
    if (outdated.length) host.style.minHeight = '';
    return changed;
  }
  function setStableHtml(host, html) {
    if (stableHtmlSignatures.get(host) === html) return;
    host.innerHTML = html;
    stableHtmlSignatures.set(host, html);
  }
  function renderStudio(host, sensors, limits, version) {
    const activeAction = document.activeElement?.closest?.('#studioFocus [data-studio-act]');
    const activeActionId = activeAction?.dataset.id || null;
    const activeActionIndex = activeAction
      ? [...$('#studioFocus').querySelectorAll('[data-studio-act]')].indexOf(activeAction)
      : -1;
    const focus = studioCardsFor(sensors, limits);
    const focusHost = $('#studioFocus');
    const focusItems = focus.length ? focus : [{empty:true, s:{id:'__empty'}}];
    const focusChanged = syncKeyedRegion(focusHost, focusItems, h => h.s.id, h => h.empty ? 'empty' :
      JSON.stringify([state.dashboard.studioShowSparklines, sensorRenderSignature(h.s),
        h.label, h.unit, h.bounded, SQ.rangeRenderSignature(cardRange(h)), SQ.historyFor(h.s.id).map(p => [p.t, p.raw, p.gapAfter])]), h => {
        if (!h.empty) return studioFocusCardEl(h);
        const empty = document.createElement('div');
        empty.className = 'studio-empty';
        empty.innerHTML = '<b>No focus sensors selected</b><span>Use Choose sensors and mark the ones you want as key readings.</span>';
        return empty;
      });
    if (activeActionId && focusChanged) {
      const nextAction = focusHost.querySelector(`[data-studio-act][data-id="${CSS.escape(activeActionId)}"]`);
      const remainingActions = [...focusHost.querySelectorAll('[data-studio-act]')];
      const fallbackAction = remainingActions[Math.min(activeActionIndex, remainingActions.length - 1)]
        || $('#studioOpenSensors');
      (nextAction || fallbackAction).focus({ preventScroll: true });
    }

    const {alarms, held, lost, waiting, missing, verdict} = state.alerts;
    const crit = alarms.filter(s => s.status === 'crit').length;
    const warn = alarms.length - crit;
    const unavailable = sensors.filter(s => s.raw == null).length;
    const fleet = SQ.fleetSummary(state.dashboard, state.sourceStates);
    const fleetPill = fleet.peers
      ? `<span class="studio-health-pill ${fleet.stale || fleet.unavailable ? 'warn' : ''}"><b>${fleet.peers + 1}</b> machines${fleet.stale ? ` · ${fleet.stale} stale` : ''}${fleet.unavailable ? ` · ${fleet.unavailable} unavailable` : ''}</span>`
      : '';
    const machineOf = key => SQ.machineLabel(key, state.dashboard, state.hostLabel);
    const [tone, head, detail] = {
      alarm:[crit ? 'crit' : 'warn', alarms.length, alarms.length === 1 ? 'needs attention' : 'need attention'],
      lost:['warn', 'Not current', `no contact with ${[...lost.keys()].map(machineOf).join(', ')}`],
      waiting:state.paused ? ['off', 'Paused', 'readings stay as they are'] : ['off', 'Connecting', `to ${waiting.map(machineOf).join(', ')}`],
      partial:['off', 'Telemetry partial', `${countOf(missing, 'monitored reading')} missing`],
      clear:['ok', 'All clear', 'monitored bands nominal']
    }[verdict];
    $('#studioHost').textContent = host;
    $('#studioSummary').textContent = `${sensors.length} visible readings · ${unavailable} unavailable · ${focus.length} focus cards · read-only telemetry${fleet.text ? ' · ' + fleet.text : ''}`;
    setStableHtml($('#studioHealth'), `<span class="studio-health-pill ${tone}"><b>${head}</b> ${esc(detail)}</span>
      <span class="studio-health-pill"><b>${crit}</b> critical</span>
      <span class="studio-health-pill"><b>${warn}</b> watch</span>
      <span class="studio-health-pill"><b>${unavailable}</b> unavailable</span>
      <span class="studio-health-pill"><b>${state.dashboard.pinnedCards.length}</b> pinned</span>${fleetPill}`);

    const alerts = $('#studioAlerts');
    const rows = [...alarms.map(s => `${alertSource(s, 'Go to this sensor in Standard')}<strong class="g-${s.status}">${esc(s.value)}</strong>`),
      ...held.map(item => alertSource(item.sensor, 'Go to this sensor in Standard') + heldReading(item))];
    alerts.style.display = rows.length ? '' : 'none';
    keepingFocus(alerts, () => setStableHtml(alerts, rows.length ? `<div><span>${alarms.length ? 'Attention' : 'Not current'}</span>
      <b>${crit ? 'Critical telemetry' : warn ? 'Watch telemetry' : 'Last known alerts'}</b></div>
      <ul>${rows.slice(0, 4).map(row => `<li>${row}</li>`).join('')}${rows.length > 4 ? `<li>and ${rows.length - 4} more</li>` : ''}</ul>` : ''));
    const said = SQ.alertAnnouncement(state.spokenAlerts, state.alerts,
      s => machinePrefix(s) + SQ.sensorDisplayText(s, state.dashboard, s.text), machineOf);
    state.spokenAlerts = state.alerts;
    if (said) $('#studioAlertStatus').textContent = said;

    const hardwareItems = SQ.applyOrder(state.panelItems.filter(item => !item.net), state.dashboard.panelOrder, item => item.key);
    const systemsSection = $('#studioSystemsSection');
    systemsSection.hidden = !state.dashboard.studioShowSystems;
    $('#studioSystemsCount').textContent = `${hardwareItems.length} systems`;
    const systems = $('#studioSystems');
    const visibleHardwareItems = state.dashboard.studioShowSystems ? hardwareItems : [];
    keepingFocus(systems, () => syncKeyedRegion(systems, visibleHardwareItems, item => item.key,
      item => JSON.stringify([item.label, item.ss.map(sensorRenderSignature)]), studioSystemEl));

    const networkItems = state.panelItems.filter(item => item.net);
    const networkSection = $('#studioNetworkSection');
    networkSection.hidden = !state.dashboard.studioShowNetwork || !hasAdapters();
    $('#studioNetworkCount').textContent = adapterStates();
    const network = $('#studioNetwork');
    const visibleNetworkItems = state.dashboard.studioShowNetwork ? networkItems : [];
    keepingFocus(network, () => syncKeyedRegion(network, visibleNetworkItems, item => item.key,
      item => JSON.stringify([item.label, item.ss.map(sensorRenderSignature)]), studioSystemEl));
    $('#studioFootLeft').textContent = `LibreHardwareMonitor ${version} · ${host} · ${state.rate}s poll${fleet.text ? ' · ' + fleet.text : ''}`;
  }
  function activeWorkspaceProfile() {
    if (!Workspace || !state.workspace || !Array.isArray(state.workspace.profiles)) return null;
    return state.workspace.profiles.find(profile => profile.id === state.workspace.activeProfileId)
      || state.workspace.profiles[0] || null;
  }
  function workspacePanel(profile, panelId) {
    return profile && profile.panels.find(panel => panel.id === panelId) || null;
  }
  function paintWorkspaceStatus(message, tone) {
    const status = $('#workspaceStatus');
    if (!status) return;
    const nextTone = ['ok','warn','crit','error','info','off'].includes(tone) ? tone : 'info';
    if (status.textContent === message && status.dataset.tone === nextTone) return;
    status.textContent = message;
    status.dataset.tone = nextTone;
  }
  function announceWorkspace(message, tone, durationMs) {
    state.workspaceNotice = {
      message,
      tone: tone || 'info',
      until: Date.now() + (Number(durationMs) || 6000)
    };
    paintWorkspaceStatus(message, tone);
  }
  function captureWorkspaceFocus() {
    const active = document.activeElement;
    if (!active || !active.closest || !active.closest('#workspaceView')) return null;
    const keys = ['workspaceAct','panelId','sensorId','workspaceSensor','workspaceField'];
    const data = {};
    keys.forEach(key => {
      if (typeof active.dataset?.[key] === 'string') data[key] = active.dataset[key];
    });
    return {id:active.id || '', data};
  }
  function restoreWorkspaceFocus(token) {
    if (!token) return;
    let target = token.id ? document.getElementById(token.id) : null;
    const keys = Object.keys(token.data || {});
    const candidates = [...document.querySelectorAll('#workspaceView [data-workspace-act], #workspaceView [data-workspace-sensor], #workspaceView [data-workspace-field]')];
    const findData = data => {
      const wanted = Object.keys(data);
      return candidates.find(candidate => wanted.every(key => candidate.dataset?.[key] === data[key]));
    };
    if (!target && keys.length) target = findData(token.data);
    if (target?.disabled && token.data?.workspaceAct) {
      const opposite = {
        'panel-up':'panel-down', 'panel-down':'panel-up',
        'sensor-up':'sensor-down', 'sensor-down':'sensor-up'
      }[token.data.workspaceAct];
      if (opposite) target = findData({...token.data, workspaceAct:opposite}) || target;
    }
    if (target?.disabled && token.data?.sensorId) {
      target = candidates.find(candidate => candidate.dataset?.workspaceSensor === token.data.sensorId) || target;
    }
    if (target?.disabled && token.data?.panelId) {
      target = findData({workspaceAct:'manage', panelId:token.data.panelId}) || target;
    }
    if (target?.disabled && token.id) {
      const fallbackId = {
        workspaceAddPanel:'workspacePanelTitle',
        workspaceProfileNew:'workspaceProfileSelect',
        workspaceProfileDuplicate:'workspaceProfileSelect',
        workspaceProfileDelete:'workspaceProfileSelect'
      }[token.id];
      if (fallbackId) target = document.getElementById(fallbackId) || target;
    }
    if (!target || target.disabled || typeof target.focus !== 'function') return;
    try { target.focus({preventScroll:true}); } catch { target.focus(); }
  }
  function commitWorkspace(next, message, tone) {
    if (!Workspace) return;
    const focus = captureWorkspaceFocus();
    const result = Workspace.saveResult(storage, next);
    state.workspace = result.state;
    state.workspaceSensorSignature = null;
    if (!result.ok) {
      state.workspaceNotice = {
        message: 'Browser storage is unavailable; this change is temporary for this page.',
        tone: 'warn',
        until: Date.now() + 9000
      };
    } else if (message) {
      state.workspaceNotice = {
        message,
        tone: tone || 'ok',
        until: Date.now() + 6000
      };
    }
    followActiveProfile();
    paintWorkspaceControls();
    rerender();
    restoreWorkspaceFocus(focus);
  }
  function paintWorkspaceControls(paintFallbackStatus = true) {
    const profileSelect = $('#workspaceProfileSelect');
    const profileName = $('#workspaceProfileName');
    const targetSelect = $('#workspaceSensorTarget');
    const interactive = [
      '#workspaceProfileNew','#workspaceProfileDuplicate','#workspaceProfileDelete',
      '#workspaceImport','#workspaceExport','#workspaceReset','#workspacePanelTitle',
      '#workspacePanelKind','#workspaceAddPanel','#workspaceSensorSearch','#workspaceChooseSensors'
    ].map($).filter(Boolean);
    if (!Workspace || !state.workspace) {
      interactive.forEach(control => { control.disabled = true; });
      if (profileSelect) profileSelect.disabled = true;
      if (profileName) profileName.disabled = true;
      if (targetSelect) targetSelect.disabled = true;
      paintWorkspaceStatus('Workspace model unavailable. Standard and Studio remain usable.', 'error');
      return;
    }

    const profile = activeWorkspaceProfile();
    const profiles = state.workspace.profiles;
    $('#workspaceCompactProfile').textContent = profile ? profile.name : 'Workspace';
    setStableHtml(profileSelect, profiles.map(item =>
      '<option value="' + esc(item.id) + '">' + esc(item.name) + '</option>').join(''));
    profileSelect.disabled = !profiles.length;
    if (profile) profileSelect.value = profile.id;
    profileName.disabled = !profile;
    if (profile && document.activeElement !== profileName) profileName.value = profile.name;
    $('#workspaceProfileDuplicate').disabled = !profile || profiles.length >= Workspace.LIMITS.profiles;
    $('#workspaceProfileDelete').disabled = !profile || profiles.length <= 1;
    $('#workspaceExport').disabled = !profile || (!state.lastData && profile.panels.some(panel => panel.preset));
    $('#workspaceProfileNew').disabled = profiles.length >= Workspace.LIMITS.profiles;

    const panels = profile ? profile.panels : [];
    if (!panels.some(panel => panel.id === state.workspaceSensorTargetId))
      state.workspaceSensorTargetId = panels[0]?.id || null;
    setStableHtml(targetSelect, panels.length
      ? panels.map(panel => '<option value="' + esc(panel.id) + '">' + esc(panel.title) + '</option>').join('')
      : '<option value="">Choose a panel</option>');
    targetSelect.disabled = !panels.length;
    targetSelect.value = state.workspaceSensorTargetId || '';
    $('#workspaceSensorSearch').disabled = !panels.length;
    const chooseSensors = $('#workspaceChooseSensors');
    chooseSensors.disabled = !panels.length;
    chooseSensors.title = panels.length ? 'Choose sensors for the first panel'
      : 'Open Edit layout and add a panel first';
    chooseSensors.setAttribute('aria-expanded', String($('#workspaceSensorManager').open));
    $('#workspaceAddPanel').disabled = !profile || panels.length >= Workspace.LIMITS.panelsPerProfile;

    if (state.workspaceNotice && state.workspaceNotice.until > Date.now())
      paintWorkspaceStatus(state.workspaceNotice.message, state.workspaceNotice.tone);
    else if (paintFallbackStatus) {
      state.workspaceNotice = null;
      paintWorkspaceStatus(profile ? countOf(panels.length, 'panel') : 'No profile is available.', profile ? 'info' : 'off');
    }
    if ($('#workspaceSensorManager')?.open) renderWorkspaceSensorList();
  }
  function workspaceStatusClass(sensor) {
    const status = sensor?.status || 'off';
    return 'is-' + (['ok','warn','crit','info','off'].includes(status) ? status : 'off');
  }
  function workspaceSensorHeadMarkup(sensor) {
    const label = SQ.sensorDisplayText(sensor, state.dashboard, sensor.text);
    const raw = label !== sensor.text ? ' · raw ' + sensor.text : '';
    const stale = sensorSourceStatus(sensor) === 'stale';
    const statusLabel = (stale ? 'Stale · ' : '') + (STLABEL[sensor.status] || 'Unavailable');
    return '<div class="workspace-sensor-head"><div class="workspace-sensor-copy"><strong>' + esc(label) + '</strong>' +
      '<span>' + esc(machinePrefix(sensor)) + esc(sensor.hw || 'Sensor') + ' · ' + esc(sensor.type || 'Unknown') + esc(raw) +
      '</span></div><div class="workspace-sensor-state"><span class="lamp s-' + esc(sensor.status || 'off') +
      '" aria-hidden="true"></span><span>' + esc(statusLabel) + '</span></div></div>';
  }
  function workspaceReadingMarkup(sensor) {
    if (sensor.raw == null)
      return '<div class="workspace-reading"><strong>—</strong><span>unavailable</span></div>';
    const split = SQ.splitValue(sensor.value ?? String(sensor.raw));
    return '<div class="workspace-reading"><strong>' + esc(split.n) + '</strong><span>' +
      esc(split.unit || '') + '</span></div>';
  }
  function workspaceRangeMarkup(sensor, limits) {
    const range = SQ.rangeFor(sensor, limits, state.dashboard);
    return '<span>' + esc(range ? SQ.graphScaleText(range, sensor).replace(/^Scale /, '')
      : SQ.rangeSourceLabel(null)) + '</span>';
  }
  function workspaceMissingSummary(ids) {
    if (!ids.length) return '';
    return '<div class="workspace-missing"><strong>' + ids.length + ' saved sensor' +
      (ids.length === 1 ? '' : 's') + ' unavailable</strong><span>' +
      ids.map(id => '<code>' + esc(id) + '</code>').join(' · ') +
      '</span><span>The SensorIds remain in this profile and reconnect when the hardware returns.</span></div>';
  }
  function workspaceCardsMarkup(sensors, limits) {
    return '<div class="workspace-card-grid">' + sensors.map(sensor => {
      const range = SQ.rangeFor(sensor, limits, state.dashboard);
      return '<article class="workspace-sensor-card ' + workspaceStatusClass(sensor) + '">' +
        workspaceSensorHeadMarkup(sensor) + workspaceReadingMarkup(sensor) +
        '<div class="workspace-sensor-meta">' + workspaceRangeMarkup(sensor, limits) + '</div>' +
        sparkAreaSVG(sensor, range ? [range.lo, range.hi] : null) +
        '</article>';
    }).join('') + '</div>';
  }
  function workspaceTableMarkup(sensors) {
    return '<div class="workspace-table-wrap"><table class="workspace-table"><thead><tr>' +
      '<th>Sensor</th><th>Hardware</th><th>Type</th><th>Minimum</th><th>Maximum</th><th>Current</th>' +
      '</tr></thead><tbody>' + sensors.map(sensor => {
        const label = SQ.sensorDisplayText(sensor, state.dashboard, sensor.text);
        return '<tr class="' + workspaceStatusClass(sensor) + '"><td><strong>' + esc(label) +
          '</strong><br><code>' + esc(sensor.id) + '</code></td><td>' + esc(machinePrefix(sensor)) + esc(sensor.hw || '—') +
          (sensorSourceStatus(sensor) === 'stale' ? ' <small>(stale)</small>' : '') +
          '</td><td>' + esc(sensor.type || '—') + '</td><td>' + esc(sensor.min == null || sensor.min === '' ? '—' : sensor.min) +
          '</td><td>' + esc(sensor.max == null || sensor.max === '' ? '—' : sensor.max) + '</td><td>' + workspaceReadingMarkup(sensor) +
          '</td></tr>';
      }).join('') + '</tbody></table></div>';
  }
  function workspaceGraphsMarkup(sensors, limits) {
    return '<div class="workspace-trend-grid">' + sensors.map(sensor => {
      const range = SQ.rangeFor(sensor, limits, state.dashboard);
      const history = SQ.historyFor(sensor.id);
      const scale = SQ.graphScaleFor(range, history);
      const chart = history.length > 1
        ? sparkAreaSVG(sensor, scale ? [scale.lo, scale.hi] : null)
        : '<div class="workspace-trend-chart workspace-empty"><span>Collecting live history…</span></div>';
      return '<article class="workspace-trend ' + workspaceStatusClass(sensor) + '">' +
        workspaceSensorHeadMarkup(sensor) + workspaceReadingMarkup(sensor) +
        '<div class="workspace-sensor-meta"><span>' + esc(SQ.graphScaleText(scale, sensor)) + '</span></div>' +
        chart + '</article>';
    }).join('') + '</div>';
  }
  function workspacePanelEl(profile, panel, index) {
    const article = document.createElement('article');
    const titleId = 'workspace-panel-title-' + profile.id + '-' + panel.id;
    article.className = 'workspace-panel workspace-panel-' + panel.type;
    article.dataset.panelId = panel.id;
    article.setAttribute('aria-labelledby', titleId);
    article.innerHTML = '<div class="workspace-panel-head">' +
      '<h2 class="workspace-panel-title workspace-panel-title-display" id="' + esc(titleId) + '">' +
      esc(panel.title) + '</h2>' +
      '<input id="workspace-panel-title-input-' + esc(profile.id + '-' + panel.id) + '" name="workspacePanelTitle"' +
      ' class="workspace-panel-title" data-workspace-field="title" data-panel-id="' + esc(panel.id) +
      '" maxlength="80" value="' + esc(panel.title) + '" aria-label="Panel title">' +
      '<div class="workspace-panel-actions">' +
      '<select id="workspace-panel-type-' + esc(profile.id + '-' + panel.id) + '" name="workspacePanelType"' +
      ' data-workspace-field="type" data-panel-id="' + esc(panel.id) +
      '" aria-label="Presentation for ' + esc(panel.title) + '">' +
      Workspace.PANEL_TYPES.map(type => '<option value="' + type + '"' +
        (panel.type === type ? ' selected' : '') + '>' +
        (type === 'card' ? 'Cards' : type === 'table' ? 'Table' : 'Graphs') + '</option>').join('') +
      '</select><button class="iconbtn" data-workspace-act="manage" data-panel-id="' + esc(panel.id) +
      '">Sensors</button><button class="iconbtn" data-workspace-act="panel-up" data-panel-id="' +
      esc(panel.id) + '" aria-label="Move ' + esc(panel.title) + ' earlier"' +
      (index === 0 ? ' disabled' : '') + '>▲</button><button class="iconbtn" data-workspace-act="panel-down" data-panel-id="' +
      esc(panel.id) + '" aria-label="Move ' + esc(panel.title) + ' later"' +
      (index === profile.panels.length - 1 ? ' disabled' : '') +
      '>▼</button><button class="iconbtn workspace-danger" data-workspace-act="panel-remove" data-panel-id="' +
      esc(panel.id) + '" aria-label="Remove ' + esc(panel.title) + '">Remove</button></div></div>' +
      '<div class="workspace-panel-body"></div>';
    return article;
  }
  function paintWorkspacePanelBody(node, panel, sensors, limits) {
    const result = Workspace.resolvePanel(panel, sensors);
    const missing = workspaceMissingSummary(result.missingSensorIds);
    let content = '';
    if (!result.sensors.length) {
      const preset = result.source === 'preset';
      content = '<div class="workspace-empty"><strong>' +
        (result.missingSensorIds.length ? 'All selected sensors are unavailable'
          : preset ? 'No live sensors match this preset' : 'No sensors selected') +
        '</strong><span>' + (result.missingSensorIds.length
          ? 'The saved SensorIds are retained above and will reconnect automatically.'
          : preset
          ? 'The host-neutral preset will populate when matching hardware is available.'
          : 'Choose the sensors this panel should show.') + '</span>' +
        (preset || result.missingSensorIds.length ? '' : '<button class="btn workspace-primary" type="button" data-workspace-act="manage" data-panel-id="' +
          esc(panel.id) + '">Choose sensors</button>') + '</div>';
    } else if (panel.type === 'card') content = workspaceCardsMarkup(result.sensors, limits);
    else if (panel.type === 'graph') content = workspaceGraphsMarkup(result.sensors, limits);
    else content = workspaceTableMarkup(result.sensors);
    setStableHtml(node.querySelector('.workspace-panel-body'), missing + content);
  }
  function renderWorkspace(host, sensors, limits, version) {
    paintWorkspaceControls(false);
    const panelsHost = $('#workspacePanels');
    if (!Workspace || !state.workspace) {
      setStableHtml(panelsHost, '<div class="workspace-error"><strong>Workspace unavailable</strong>' +
        '<span>The profile model did not load. Standard and Studio are unaffected.</span></div>');
      return;
    }
    const profile = activeWorkspaceProfile();
    if (!profile) {
      setStableHtml(panelsHost, '<div class="workspace-empty"><strong>No profile available</strong>' +
        '<span>Create or import a profile to begin.</span></div>');
      return;
    }

    if (!profile.panels.length) {
      setStableHtml(panelsHost, '<div class="workspace-empty"><strong>This profile has no panels</strong>' +
        '<span>Add a card, table, or graph panel.</span>' +
        '<button class="btn workspace-primary" type="button" data-workspace-edit>Edit layout</button></div>');
    } else {
      stableHtmlSignatures.delete(panelsHost);
      syncKeyedRegion(panelsHost, profile.panels,
        panel => profile.id + ':' + panel.id,
        panel => JSON.stringify([
          profile.id, panel.id, panel.title, panel.type, panel.preset, panel.sensorIds,
          profile.panels.indexOf(panel), profile.panels.length
        ]),
        panel => workspacePanelEl(profile, panel, profile.panels.indexOf(panel)));
      const nodes = new Map([...panelsHost.children].map(node => [node.dataset.panelId, node]));
      profile.panels.forEach(panel => {
        const node = nodes.get(panel.id);
        if (node) paintWorkspacePanelBody(node, panel, sensors, limits);
      });
    }

    renderWorkspaceSensorList();
    const selectedCount = profile.panels.reduce((count, panel) =>
      count + Workspace.resolvePanel(panel, sensors).sensorIds.length, 0);
    const fleet = fleetSummaryText();
    $('#workspaceFootLeft').textContent = `LibreHardwareMonitor ${version} · ${host} · ${state.rate}s poll · ${selectedCount} panel entries${fleet ? ' · ' + fleet : ''}`;
    if (!state.workspaceNotice || state.workspaceNotice.until <= Date.now()) {
      state.workspaceNotice = null;
      paintWorkspaceStatus(`${countOf(profile.panels.length, 'panel')} · ${countOf(selectedCount, 'reading')}`,
        sensors.length ? 'info' : 'off');
    }
  }
  function renderWorkspaceSensorList() {
    const manager = $('#workspaceSensorManager');
    const list = $('#workspaceSensorList');
    if (!manager || !list || !manager.open || !Workspace || !state.workspace) {
      state.workspaceSensorSignature = null;
      return;
    }
    const profile = activeWorkspaceProfile();
    const panel = workspacePanel(profile, state.workspaceSensorTargetId);
    if (!profile || !panel) {
      setStableHtml(list, '<div class="workspace-empty"><strong>Choose a target panel</strong>' +
        '<span>Available live sensors will be listed here.</span></div>');
      return;
    }

    const resolved = Workspace.resolvePanel(panel, state.allSensors);
    const selected = new Map(resolved.sensorIds.map((id, index) => [id, index]));
    const liveById = new Map();
    state.allSensors.forEach(sensor => { if (sensor.id && !liveById.has(sensor.id)) liveById.set(sensor.id, sensor); });
    const rows = resolved.sensorIds.map(id => ({ id, sensor: liveById.get(id) || null, selected: true }));
    [...liveById.values()]
      .filter(sensor => !selected.has(sensor.id))
      .sort((a, b) => {
        const al = SQ.sensorDisplayText(a, state.dashboard, a.text).toLowerCase();
        const bl = SQ.sensorDisplayText(b, state.dashboard, b.text).toLowerCase();
        return al.localeCompare(bl) || String(a.id).localeCompare(String(b.id));
      })
      .forEach(sensor => rows.push({ id: sensor.id, sensor, selected: false }));
    const filter = (state.workspaceSensorFilter || '').trim().toLowerCase();
    const filtered = rows.filter(row => {
      if (!filter) return true;
      const sensor = row.sensor;
      const text = sensor
        ? [machinePrefix(sensor), SQ.sensorDisplayText(sensor, state.dashboard, sensor.text), sensor.text, sensor.hw, sensor.type, row.id].join(' ')
        : ['unavailable', machinePrefix({id:row.id}), row.id].join(' ');
      return text.toLowerCase().includes(filter);
    });
    const signature = JSON.stringify([
      profile.id, panel.id, panel.preset, resolved.sensorIds, filter,
      rows.map(row => row.sensor
        ? [row.id, row.sensor.text, row.sensor.hw, row.sensor.type, SQ.sensorAlias(state.dashboard, row.id), machinePrefix(row.sensor)]
        : [row.id, null])
    ]);
    if (signature === state.workspaceSensorSignature) return;
    state.workspaceSensorSignature = signature;
    const full = resolved.sensorIds.length >= Workspace.LIMITS.sensorIdsPerPanel;
    const html = filtered.map(row => {
      const sensor = row.sensor;
      const index = selected.get(row.id);
      const label = sensor ? SQ.sensorDisplayText(sensor, state.dashboard, sensor.text) : 'Unavailable SensorId';
      const detail = sensor ? machinePrefix(sensor) + (sensor.hw || 'Sensor') + ' · ' + (sensor.type || 'Unknown') : 'Saved membership · hardware not present';
      return '<div class="workspace-sensor-choice' + (sensor ? '' : ' workspace-missing') + '">' +
        '<input type="checkbox" data-workspace-sensor="' + esc(row.id) + '"' +
        (row.selected ? ' checked' : '') + (!row.selected && full ? ' disabled' : '') +
        ' aria-label="' + esc((row.selected ? 'Remove ' : 'Add ') + label) + '">' +
        '<div><strong>' + esc(label) + '</strong><span>' + esc(detail) +
        '</span><code>' + esc(row.id) + '</code></div><div class="workspace-sensor-actions">' +
        (row.selected
          ? '<span>#' + (index + 1) + '</span><button class="iconbtn" data-workspace-act="sensor-top" data-sensor-id="' +
            esc(row.id) + '" aria-label="Move ' + esc(label) + ' to top"' + (index === 0 ? ' disabled' : '') +
            '>Top</button><button class="iconbtn" data-workspace-act="sensor-up" data-sensor-id="' +
            esc(row.id) + '" aria-label="Move ' + esc(label) + ' earlier"' + (index === 0 ? ' disabled' : '') +
            '>▲</button><button class="iconbtn" data-workspace-act="sensor-down" data-sensor-id="' + esc(row.id) +
            '" aria-label="Move ' + esc(label) + ' later"' +
            (index === resolved.sensorIds.length - 1 ? ' disabled' : '') + '>▼</button>'
          : '') + '</div></div>';
    }).join('');
    setStableHtml(list, html || '<div class="workspace-empty"><strong>No matching sensors</strong>' +
      '<span>Try another name, hardware label, type, or SensorId.</span></div>');
  }
  function rowEl(s, type, groupKey) {
    const st = s.status, showBar = (s.type === 'Load' || s.type === 'Level' || s.type === 'Control') && s.raw != null;
    const mm = (s.min != null && s.min !== '' && type === 'Temperature')
      ? (parseFloat(s.min) > 0 ? `<span class="mm">${esc(s.min)} / ${esc(s.max)}</span>` : `<span class="mm">peak ${esc(s.max)}</span>`)
      : '';
    const r = document.createElement('div'); r.className = `row ${st}`;
    r.dataset.key = s.id;
    r.dataset.sid = s.id;
    r.dataset.rowGroup = groupKey;
    r.tabIndex = 0;
    r.setAttribute('aria-expanded', state.expanded.has('r:' + s.id) ? 'true' : 'false');
    const fanCtl = s.type === 'Fan' ? SQ.fanControlFor(s, state.allSensors) : null;
    const label = SQ.sensorDisplayText(s, state.dashboard, s.text);
    r.innerHTML = `<button class="grip row-grip" aria-label="Drag to reorder ${esc(label)}" title="Drag to reorder">&#8942;&#8942;</button>
      <span class="glyph-stat g-${st}" title="${STLABEL[st]}">${st === 'info' ? '' : STGLYPH[st]}</span>
      <span class="rn">${esc(label)}${mm}</span><span class="rv">${esc(s.raw == null ? '—' : (s.value ?? '-'))}${fanCtl ? ` <small class="rvcmd">· ${esc(fanCtl.value)}</small>` : ''}</span>
      ${showBar ? `<div class="bar ${st==='warn'?'warn':st==='crit'?'crit':''}"><i style="width:${Math.max(0,Math.min(100,s.raw))}%"></i></div>` : ''}`;
    const rctl = document.createElement('span');
    rctl.className = 'row-ctl';
    rctl.innerHTML = `<button class="ctl" data-act="row-up" data-id="${esc(s.id)}" data-row-group="${esc(groupKey)}" aria-label="Move ${esc(label)} up" title="Move up">&#9650;</button>` +
      `<button class="ctl" data-act="row-down" data-id="${esc(s.id)}" data-row-group="${esc(groupKey)}" aria-label="Move ${esc(label)} down" title="Move down">&#9660;</button>` +
      ctlCluster(s.id, label, { hide: true });
    r.appendChild(rctl);
    return r;
  }
  function appendRow(container, s, type, groupKey) {
    container.appendChild(rowEl(s, type, groupKey));
    if (state.expanded.has('r:' + s.id))
      container.appendChild(xpEl(s, SQ.rangeFor(s, state.limits, state.dashboard),
        { cls: 'rowxp', style: false, movable: true, rowGroup: groupKey, fallbackLabel: s.text }));
  }
  function panelEl(item) {
    const { hw, label, ss, collapsed } = item;
    let worst = 'info'; ss.forEach(s => { if (SQ.RANK[s.status] > SQ.RANK[worst]) worst = s.status; });
    const cls = ss[0].cls;
    const startCollapsed = SQ.isPanelCollapsed(state.dashboard, item.key, hw, collapsed);
    const p = document.createElement('div'); p.className = 'panel' + (startCollapsed ? ' collapsed' : '');
    p.dataset.key = item.key;
    p.dataset.sourceStatus = sensorSourceStatus(ss[0]);
    const temps = ss.filter(s => s.type === 'Temperature' && s.raw != null && !SQ.isLimitSensor(s)).sort((a,b)=>b.raw-a.raw);
    const head = temps[0] ? temps[0].value : (ss.find(s => s.type === 'Load')?.value ?? '');
    const h = document.createElement('div'); h.className = 'panel-head';
    const netHide = item.net
      ? `<button class="ctl" data-mv="hide" aria-label="Hide adapter ${esc(label)}" title="Hide adapter">&#8856;</button>`
      : '';
    h.innerHTML = `<span class="panel-move"><button class="ctl" data-mv="up" aria-label="Move ${esc(label)} up" title="Move up">&#9650;</button><button class="ctl" data-mv="down" aria-label="Move ${esc(label)} down" title="Move down">&#9660;</button>${netHide}</span>` +
      `<button class="grip" aria-label="Drag to reorder ${esc(label)}" title="Drag to reorder">&#8942;&#8942;</button>` +
      `<span class="lamp s-${worst}"></span><button class="nm" type="button" aria-expanded="${!startCollapsed}">${esc(label)}</button>${machineTag(ss[0])}${staleChip(ss[0])}` +
      `<span class="cls">${CLASSLABEL[cls] || ''}</span>` +
      `<span class="head-stat">${esc(head)}<span class="chev">&#9656;</span></span>`;
    h.querySelectorAll('.panel-move .ctl').forEach(b => b.onclick = e => {
      e.stopPropagation();
      if (b.dataset.mv === 'hide') { hideAdapter(item.key); return; }
      (item.net ? moveAdapter : movePanel)(item.key, b.dataset.mv === 'up' ? -1 : 1);
    });
    h.onclick = () => {
      holdingPlace(h, () => {
        const collapse = p.classList.toggle('collapsed');
        h.querySelector('.nm').setAttribute('aria-expanded', String(!collapse));
        state.dashboard.collapsedPanels[item.key] = collapse;
      });
      saveDashboard();
      paintPanelToggles();
      markOnScreen();
    };
    p.appendChild(h);
    const body = document.createElement('div'); body.className = 'panel-body';
    const byType = new Map(); ss.forEach(s => { const t = SQ.displayType(s); (byType.get(t) || byType.set(t, []).get(t)).push(s); });
    [...byType.entries()].sort((a,b) => SQ.typeRank(a[0]) - SQ.typeRank(b[0])).forEach(([type, list]) => {
      body.appendChild(Object.assign(document.createElement('div'), { className: 'tg', textContent: SQ.typeLabel(type) }));
      list = orderedRows(item.key, type, list);
      const groupKey = rowGroupKey(item.key, type);
      const group = document.createElement('div');
      group.className = 'row-group';
      group.dataset.rowGroup = groupKey;
      const primary = [], extra = [];
      list.forEach(s => (cls === 'cpu' && isCoreRow(s) ? extra : primary).push(s));
      primary.forEach(s => appendRow(group, s, type, groupKey));
      body.appendChild(group);
      if (extra.length) {
        const box = document.createElement('div'); box.className = 'extra'; box.dataset.rowGroup = groupKey;
        extra.forEach(s => appendRow(box, s, type, groupKey));
        const btn = document.createElement('button'); btn.className = 'morebtn'; btn.type = 'button';
        btn.dataset.moreGroup = groupKey;
        // The panel is rebuilt whenever a reading changes, so an open group is remembered outside it.
        const paintGroup = () => {
          const open = state.openGroups.has(groupKey), what = SQ.typeLabel(type).toLowerCase();
          box.classList.toggle('open', open);
          btn.setAttribute('aria-expanded', String(open));
          btn.textContent = open ? `Hide per-core ${what}` : `Show ${extra.length} per-core ${what}`;
        };
        paintGroup();
        btn.onclick = e => {
          e.stopPropagation();
          holdingPlace(btn, () => {
            if (!state.openGroups.delete(groupKey)) state.openGroups.add(groupKey);
            paintGroup();
          });
        };
        body.appendChild(btn); body.appendChild(box);
      }
    });
    p.appendChild(body); return p;
  }
  // An active adapter has a panel. The others are only counted, and the finder names them.
  function adapterStates() {
    const {active, idle, unknown} = state.adapters;
    return [`${active} active`, idle && `${idle} idle`, unknown && `${unknown} unknown`].filter(Boolean).join(' · ');
  }
  function hasAdapters() {
    const {active, idle, unknown} = state.adapters;
    return active + idle + unknown > 0;
  }
  function renderPanels(sensors) {
    const panels = $('#panels');
    state.panelItems = SQ.buildPanelItems(sensors, state.dashboard);
    const hwItems = state.panelItems.filter(i => !i.net);
    const netItems = state.panelItems.filter(i => i.net);
    const ordered = SQ.applyOrder(hwItems, state.dashboard.panelOrder, item => item.key);
    syncKeyedRegion(panels, ordered, item => item.key, panelSignature, panelEl);
    $('#subtag').textContent = `${ordered.length} components`;
    const preset = $('#panelsReset');
    if (preset) preset.style.display = state.dashboard.panelOrder.length ? '' : 'none';
    const netPanels = $('#netPanels');
    syncKeyedRegion(netPanels, netItems, item => item.key, panelSignature, panelEl);
    const hiddenCount = SQ.countNetAdapters(state.allSensors, state.dashboard).hidden;
    $('#netsec').style.display = hasAdapters() || hiddenCount ? '' : 'none';
    $('#nettag').textContent = adapterStates();
    const netHidden = $('#netHidden');
    netHidden.hidden = !hiddenCount;
    netHidden.textContent = `${hiddenCount} hidden`;
    paintPanelToggles();
  }
  function panelsAreOpen(net) {
    return state.panelItems.some(item => !!item.net === net && !SQ.isPanelCollapsed(state.dashboard, item.key, item.hw, item.collapsed));
  }
  function paintPanelToggles() {
    [['#panelsToggle', false], ['#netToggle', true]].forEach(([selector, net]) => {
      const button = $(selector);
      button.hidden = state.panelItems.filter(item => !!item.net === net).length < 2;
      button.textContent = panelsAreOpen(net) ? 'Collapse all' : 'Expand all';
    });
  }
  function togglePanels(net) {
    const collapse = panelsAreOpen(net);
    state.panelItems.filter(item => !!item.net === net).forEach(item => { state.dashboard.collapsedPanels[item.key] = collapse; });
    commitDashboard();
  }

  // --- Sensor finder --------------------------------------------------------------
  function finderRowMarkup(row) {
    const pinned = SQ.isPinned(state.dashboard, row.id), primary = state.primaryIds.has(row.id);
    const shown = row.placement === 'shown';
    const id = `data-id="${esc(row.id)}"`, about = `aria-label="LABEL ${esc(row.label)}"`;
    const name = `<b>${esc(row.label)}</b>${row.label !== row.rawLabel ? ` <small>${esc(row.rawLabel)}</small>` : ''}`;
    const [reason, hint] = AWAY[row.placement] || [];
    return `<div class="finder-row${shown ? '' : ' is-away'}">
      ${shown ? `<button class="finder-name" type="button" data-action="go" ${id} title="Go to this sensor in Standard">${name}</button>`
        : `<div class="finder-name">${name} <span class="vis-chip" title="${esc(hint)}">${esc(reason)}</span></div>`}
      <span class="finder-value num">${esc(row.value)}</span>
      <div class="finder-detail"><span>${esc(SQ.typeLabel(row.type))}</span> <code>${esc(row.id)}</code></div>
      <div class="finder-actions">
        ${shown ? `<button class="iconbtn" type="button" data-action="${primary ? 'primary-remove' : 'primary-add'}" ${id} aria-pressed="${primary}" ${about.replace('LABEL', 'Key reading:')} title="Show in key readings">${primary ? '&#9733;' : '&#9734;'} Key</button>` : ''}
        <button class="iconbtn" type="button" data-action="${pinned ? 'unpin' : 'pin'}" ${id} ${about.replace('LABEL', pinned ? 'Unpin' : 'Pin')}>${pinned ? 'Unpin' : 'Pin'}</button>
        ${row.placement === 'adapter-hidden' ? '' : `<button class="iconbtn" type="button" data-action="${row.placement === 'hidden' ? 'show' : 'hide'}" ${id} ${about.replace('LABEL', row.placement === 'hidden' ? 'Show' : 'Hide')}>${row.placement === 'hidden' ? 'Show' : 'Hide'}</button>`}
      </div>
    </div>`;
  }
  function renderFinder() {
    const menu = $('#sensorsMenu'), list = $('#sensorsList');
    if (!menu.open) { state.finderSignature = null; return; } // rendered only while open; a reopen rebuilds it
    const {query, filter, all} = state.finder, cfg = state.dashboard;
    // Only a search, an action, or other sensors rebuild the list. Readings do not, even when they
    // make an adapter idle or choose another key reading. So a row stays under the pointer and a
    // selected SensorId stays selected. This is for finding and arranging, the dashboard behind it stays live.
    const signature = JSON.stringify([query, filter, all, cfg.hiddenSensorIds, cfg.hiddenNetAdapters, cfg.pinnedCards,
      cfg.primaryCardsCustomized && cfg.primaryCards, cfg.sensorAliases, cfg.fleet,
      state.allSensors.map(s => [s.id, s.hw, s.text, s.sourceLabel])]);
    if (signature === state.finderSignature) return;
    state.finderSignature = signature;
    const result = SQ.findSensors(state.allSensors, cfg, {query, filter, limit:all ? Infinity : 200});
    $('#finderAsOf').textContent = result.total ? `Snapshot: values as of ${new Date().toLocaleTimeString()}` : '';
    const fleetOn = SQ.fleetActive(state.dashboard);
    const focused = list.contains(document.activeElement) ? document.activeElement : null;
    list.innerHTML = result.groups.map(group => `<section class="finder-group">
        <div class="finder-head"><h3>${esc(group.label)}</h3>${fleetOn ? `<span class="machine">${esc(group.machine || machineName({id:group.rows[0].id}))}</span>` : ''}
        ${group.adapterHidden ? `<button class="iconbtn" type="button" data-action="net-show" data-key="${esc(group.key)}">Show adapter</button>` : ''}</div>
        ${group.rows.map(finderRowMarkup).join('')}
      </section>`).join('') || `<div class="empty-note">${!result.total ? 'Waiting for the first readings.'
        : filter === 'pinned' && !result.pinned ? 'Nothing is pinned yet.' : 'No sensor matches. Try fewer or shorter words.'}</div>`;
    if (focused?.dataset.id && !focused.isConnected) {
      const same = [...list.querySelectorAll('[data-id]')].filter(el => el.dataset.id === focused.dataset.id);
      const opposite = {pin:'unpin', unpin:'pin', hide:'show', show:'hide', 'primary-add':'primary-remove', 'primary-remove':'primary-add'}[focused.dataset.action];
      (same.find(el => el.dataset.action === focused.dataset.action || el.dataset.action === opposite) || same[0] || $('#sensorsSearch')).focus({preventScroll:true});
    }
    const everything = result.matched === result.total, capped = result.listed < result.matched;
    $('#finderCount').textContent = capped ? `Showing ${result.listed} of ${result.matched}${everything ? '' : ' matches'}`
      : everything ? countOf(result.total, 'sensor') : `${result.matched} of ${countOf(result.total, 'sensor')}`;
    $('#finderAll').hidden = result.listed === result.matched;
    $('#finderNotShown').textContent = result.notShown || '';
    $('#finderPinned').textContent = result.pinned || '';
    $('#finderResetHidden').hidden = filter !== 'not-shown' || !state.dashboard.hiddenSensorIds.length;
    document.querySelectorAll('[data-finder-filter]').forEach(button =>
      button.setAttribute('aria-pressed', String(button.dataset.finderFilter === filter)));
  }
  function setFinderFilter(filter) {
    state.finder.filter = filter;
    state.finder.all = false;
    renderFinder();
  }
  function openFinder(filter) {
    const menu = $('#sensorsMenu');
    closeMenus(menu);
    const from = document.activeElement;
    if (!menu.open) state.finderOpener = from === document.body ? null : {element:from, standard:captureStandardFocus(from)};
    if (state.dashboard.toolbarCollapsed) { state.toolbarPeek = true; paintToolbarPreferences(); }
    if (filter) state.finder.filter = filter;
    menu.open = true;
    renderFinder();
    $('#sensorsSearch').focus();
    $('#sensorsSearch').select();
  }
  function paintGraphs() {
    const btn = $('#graphs');
    btn.textContent = state.dashboard.graphsEnabled ? 'On' : 'Off';
    btn.setAttribute('aria-pressed', state.dashboard.graphsEnabled ? 'true' : 'false');
    btn.classList.toggle('active', state.dashboard.graphsEnabled);
  }

  // --- Machines panel: browser-local fleet configuration ---------------------
  // Every edit is validated against the active dashboard, parked Standard
  // contexts, and Workspace profiles so a key with saved references can never
  // be rebound to another origin. Apply, save, acknowledge, then configure.
  const Fleet = window.SQFleet;
  const STATUS_LAMP = {current:'ok', stale:'warn', unavailable:'crit', paused:'off', pending:'info'};
  function fleetOptions() {
    return SQ.fleetSourceOptions(state.dashboard, state.contexts, state.workspace);
  }
  function showFleetNotice(message, tone) {
    state.fleetNotice = message ? {message, tone:tone || 'error'} : null;
    paintFleetNotice();
  }
  function paintFleetNotice() {
    const el = $('#fleetError');
    if (!el) return;
    const stored = state.dashboard.fleetError;
    const notice = state.fleetNotice ||
      (stored ? {message:'Stored machine list was invalid; peers are disabled until it is corrected. ' + stored, tone:'error'} : null);
    el.hidden = !notice;
    el.textContent = notice ? notice.message : '';
    el.dataset.tone = notice ? notice.tone : '';
  }
  function commitFleet(nextFleet, message) {
    try {
      state.dashboard = SQ.applyFleetState(state.dashboard, nextFleet, state.contexts, state.workspace);
    } catch (error) {
      showFleetNotice(error?.message || 'Invalid machine configuration.', 'error');
      return false;
    }
    saveDashboard();                              // persists and acknowledges the telemetry save
    poller.configure(state.dashboard.fleet);      // only then does polling follow the new list
    showFleetNotice(message || null, 'ok');
    renderMachinesPanel(true);
    rerender();
    return true;
  }
  function fleetEdit(operation, message) {
    try { return commitFleet(operation(fleetOptions()), message); }
    catch (error) {
      showFleetNotice(error?.message || 'Invalid machine configuration.', 'error');
      return false;
    }
  }
  function machineRowMarkup(source, index, count) {
    const local = source.key === 'local';
    const label = local ? (state.hostLabel || 'This machine') : source.label;
    const main = local
      ? `<b>${esc(label)}</b><span>local · GET data.json</span>`
      : `<input class="machine-label" data-fleet-act="rename" data-key="${esc(source.key)}" value="${esc(source.label)}" maxlength="80" aria-label="Label for ${esc(source.label)}"><code>${esc(source.url)}</code>`;
    const actions = local ? '' : `<div class="machine-actions">
        <button class="iconbtn" data-fleet-act="up" data-key="${esc(source.key)}" aria-label="Move ${esc(label)} earlier"${index === 0 ? ' disabled' : ''}>&#9650;</button>
        <button class="iconbtn" data-fleet-act="down" data-key="${esc(source.key)}" aria-label="Move ${esc(label)} later"${index === count - 1 ? ' disabled' : ''}>&#9660;</button>
        <button class="iconbtn" data-fleet-act="replace" data-key="${esc(source.key)}">Replace endpoint</button>
        <button class="iconbtn workspace-danger" data-fleet-act="remove" data-key="${esc(source.key)}">Remove</button>
      </div>`;
    return `<div class="machine-row" data-key="${esc(source.key)}">
      <div class="machine-main">${main}</div>
      <span class="machine-status"><span class="lamp" aria-hidden="true"></span><span class="machine-state"><span></span><span></span><span></span></span></span>
      ${actions}
    </div>`;
  }
  // A status changes all the time. It changes in its row, so that a name being typed, a focused button or a selected address stays.
  function paintMachineStatuses(list) {
    const statuses = SQ.sourceStatusMap(state.sourceStates), now = Date.now();
    list.querySelectorAll('.machine-row').forEach(row => {
      const off = row.dataset.key !== 'local' && !state.dashboard.fleet.enabled;
      const status = statuses.get(row.dataset.key) || {status:'pending'};
      const parts = off ? ['peer monitoring off', '', ''] : SQ.sourceStatusParts(status, now);
      row.className = `machine-row is-${status.status}`;
      row.querySelector('.lamp').className = `lamp s-${STATUS_LAMP[status.status] || 'info'}`;
      row.querySelector('.machine-status').title = status.error || '';
      row.querySelectorAll('.machine-state > span').forEach((el, i) => setText(el, parts[i]));
    });
  }
  function renderMachinesPanel(force) {
    const fleet = state.dashboard.fleet;
    const countEl = $('#machinesCount');
    if (countEl) countEl.textContent = fleet.enabled && fleet.sources.length ? String(fleet.sources.length) : '';
    const enabled = $('#fleetEnabled');
    if (enabled && document.activeElement !== enabled) enabled.checked = fleet.enabled;
    paintFleetNotice();
    const menu = $('#machinesMenu'), list = $('#machinesList');
    if (!menu || !list || !menu.open) { state.machinesSig = null; return; }
    const rows = [{key:'local'}, ...fleet.sources];
    const sig = JSON.stringify([fleet.enabled, state.hostLabel, rows.map(s => [s.key, s.label, s.url])]);
    const typing = list.contains(document.activeElement) && document.activeElement.matches('input');
    if (!force && (typing || sig === state.machinesSig)) { paintMachineStatuses(list); return; }
    state.machinesSig = sig;
    keepingFocus(list, () => { list.innerHTML = rows.map((s, i) => machineRowMarkup(s, i - 1, fleet.sources.length)).join(''); });
    paintMachineStatuses(list);
    $('#fleetAddForm').hidden = fleet.sources.length >= Fleet.LIMITS.sources;
    $('#fleetExport').disabled = !fleet.sources.length;
    $('#machinesNote').textContent = fleet.enabled
      ? 'Peers are read with credential-free GET data.json only. Up to eight HTTPS origins; labels are shown as text.'
      : 'Peer monitoring is off. The list and its preferences are kept; enable it to resume read-only polling.';
  }
  function downloadJson(name, json) {
    const blob = new Blob([json], {type:'application/json'});
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = name;
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 0);
  }
  $('#machinesMenu').addEventListener('toggle', () => { if ($('#machinesMenu').open) renderMachinesPanel(true); });
  $('#fleetEnabled').onchange = e => {
    commitFleet({enabled:e.target.checked, sources:state.dashboard.fleet.sources},
      e.target.checked ? 'Peer monitoring enabled.' : 'Peer monitoring paused; the machine list is kept.');
  };
  $('#fleetAddForm').onsubmit = e => {
    e.preventDefault();
    const label = $('#fleetAddLabel').value.trim(), url = $('#fleetAddUrl').value.trim();
    if (fleetEdit(options => Fleet.addSource(state.dashboard.fleet, {label, url}, options), `Added ${label}.`)) {
      $('#fleetAddLabel').value = '';
      $('#fleetAddUrl').value = '';
      $('#fleetAddLabel').focus();
    }
  };
  $('#machinesList').addEventListener('change', e => {
    const input = e.target.closest('input[data-fleet-act="rename"]');
    if (!input) return;
    const key = input.dataset.key;
    if (!fleetEdit(options => Fleet.renameSource(state.dashboard.fleet, key, input.value, options), 'Machine renamed.'))
      input.value = state.dashboard.fleet.sources.find(s => s.key === key)?.label ?? input.value;
  });
  $('#machinesList').addEventListener('keydown', e => {
    if (e.key === 'Enter' && e.target.matches('input[data-fleet-act="rename"]')) { e.preventDefault(); e.target.blur(); }
  });
  $('#machinesList').addEventListener('click', e => {
    const btn = e.target.closest('button[data-fleet-act]');
    if (!btn) return;
    const key = btn.dataset.key;
    const source = state.dashboard.fleet.sources.find(s => s.key === key);
    if (!source) return;
    const index = state.dashboard.fleet.sources.indexOf(source);
    switch (btn.dataset.fleetAct) {
      case 'up':
      case 'down':
        fleetEdit(options => Fleet.moveSource(state.dashboard.fleet, key,
          index + (btn.dataset.fleetAct === 'up' ? -1 : 1), options), 'Machine order saved.');
        break;
      case 'replace': {
        const url = window.prompt(`New HTTPS origin for “${source.label}”.\n\nReplacing the endpoint gives this machine a new identity: its cached readings and history are cleared, and pins, aliases, hidden state and Workspace selections for the old endpoint become unavailable references.`, source.url);
        if (url == null) return;
        fleetEdit(options => Fleet.replaceSource(state.dashboard.fleet, key, url.trim(), options), `Endpoint replaced for ${source.label}.`);
        break;
      }
      case 'remove':
        if (!window.confirm(`Remove “${source.label}”?\n\nIts cached readings and history are cleared. Pins, aliases, hidden state and Workspace selections for it remain as unavailable references and are never rebound to another machine.`)) return;
        fleetEdit(options => Fleet.removeSource(state.dashboard.fleet, key, options), `Removed ${source.label}.`);
        break;
    }
  });
  $('#fleetImport').onclick = () => $('#fleetImportFile').click();
  $('#fleetImportFile').onchange = async event => {
    const input = event.currentTarget;
    const file = input.files && input.files[0];
    if (!file) return;
    try {
      if (file.size > Fleet.LIMITS.documentBytes) {
        showFleetNotice('Import rejected: the machine list exceeds 32 KiB.', 'error');
        return;
      }
      const text = await file.text();
      const next = Fleet.importSources(text, state.dashboard.fleet, fleetOptions());
      const preview = next.sources.length ? next.sources.map(s => `• ${s.label} — ${s.url}`).join('\n') : '(no peers)';
      const count = next.sources.length;
      if (!window.confirm(`Replace the machine list with ${count} machine${count === 1 ? '' : 's'}?\n\n${preview}\n\nPeer monitoring stays ${state.dashboard.fleet.enabled ? 'enabled' : 'disabled'}; Workspace profiles and other settings are unchanged.`)) return;
      commitFleet(next, 'Machine list imported.');
    } catch (error) {
      showFleetNotice('Import rejected: ' + (error?.message || 'the file could not be read.'), 'error');
    } finally {
      input.value = '';
    }
  };
  $('#fleetExport').onclick = () => {
    try {
      downloadJson('sq-fleet-sources.json', Fleet.exportSources(state.dashboard.fleet, fleetOptions()));
      showFleetNotice('Machine list exported: keys, labels and origins only.', 'ok');
    } catch (error) {
      showFleetNotice('Export failed: ' + (error?.message || 'unknown error'), 'error');
    }
  };

  // Freshness is per source. The header lamp follows the local machine; the
  // text adds the peer summary when the fleet is enabled.
  function paintFreshness() {
    const local = SQ.sourceStatusMap(state.sourceStates).get('local');
    let cls = 's-ok', text = 'live';
    if (state.paused) { cls = 's-off'; text = 'paused'; }
    else if (!local || local.status === 'pending') { cls = 's-info'; text = 'connecting'; }
    else if (local.status === 'current') text = 'updated ' + new Date(local.lastSuccess).toLocaleTimeString();
    else if (local.status === 'stale') { cls = 's-warn'; text = 'stale - retrying'; }
    else if (local.status === 'unavailable') { cls = 's-warn'; text = 'unavailable - retrying'; }
    else if (local.status === 'paused') { cls = 's-info'; text = 'resuming'; } // cached until the next fresh sample
    const summary = SQ.fleetSummary(state.dashboard, state.sourceStates);
    if (summary.peers) text += ' · ' + summary.text;
    $('#freshdot').className = 'lamp ' + cls;
    $('#freshtxt').textContent = text;
    document.body.classList.toggle('stale',
      !state.paused && !!local && (local.status === 'stale' || local.status === 'unavailable'));
  }
  // One independent request lifecycle per configured source. Peer requests are
  // credential-free GET data.json only (see fleet-poller.js); nothing else is
  // fetched from a peer origin.
  const poller = window.SQFleetPoller.create({
    fleet:state.dashboard.fleet,
    pageOrigin:window.location?.origin,
    intervalMs:state.rate * 1000,
    timeoutMs:15000,
    paused:state.paused,
    hidden:document.hidden === true,
    onSample:(source, data, receipt) => {
      const isLocal = source.key === 'local';
      const machine = isLocal ? {key:'local', label:rootNode(data).Text || 'Local'} : source;
      if (isLocal) { state.lastData = data; state.hostLabel = machine.label; }
      const ingestion = SQ.ingestSourceTelemetry(state, machine, data, receipt);
      persistTelemetry(ingestion, isLocal);
      state.sourceStates = poller.states(); // a paint must not show new readings next to the old status of their machine
      if (!state.dragging) paint(true); // a drag keeps its DOM; the sample is already ingested
    },
    onGap:source => SQ.resetSourceDerivatives(source.key),
    onRemove:source => {
      saveTelemetryDashboard(SQ.removeSourceTelemetry(state, source.key));
      if (!state.dragging) paint();
    },
    onState:states => {
      state.sourceStates = states;
      paintFreshness();
      renderMachinesPanel();
      paintAges();
      const signature = states.map(item => item.source.key + ':' + item.status).join(',');
      if (signature !== state.sourceStatusSignature) {
        state.sourceStatusSignature = signature;
        rerender(true);
      }
    }
  });
  document.addEventListener('visibilitychange', () => poller.setHidden(document.hidden === true));
  window.addEventListener('pagehide', () => poller.stop());
  window.addEventListener('pageshow', () => {
    poller.setHidden(document.hidden === true);
    poller.start(true);
  });

  function paintStudioPreferences() {
    const cfg = state.dashboard;
    document.documentElement.setAttribute('data-studio-accent', cfg.studioAccent);
    document.documentElement.setAttribute('data-studio-canvas', cfg.studioCanvas);
    document.documentElement.style.setProperty('--studio-canvas-opacity', String(cfg.studioCanvasOpacity / 100));
    document.documentElement.setAttribute('data-studio-density', cfg.studioDensity);
    document.documentElement.setAttribute('data-studio-focus-layout', cfg.studioFocusLayout);
    document.documentElement.setAttribute('data-studio-sparklines', String(cfg.studioShowSparklines));
    $('#studioAccent').value = cfg.studioAccent;
    $('#studioCanvas').value = cfg.studioCanvas;
    $('#studioCanvasOpacity').value = String(cfg.studioCanvasOpacity);
    $('#studioCanvasOpacity').setAttribute('aria-valuetext', `${cfg.studioCanvasOpacity}%`);
    $('#studioCanvasOpacityValue').textContent = `${cfg.studioCanvasOpacity}%`;
    $('#studioDensity').value = cfg.studioDensity;
    $('#studioFocusLayout').value = cfg.studioFocusLayout;
    $('#studioFocusCount').value = String(cfg.studioFocusCount);
    $('#studioShowSparklines').checked = cfg.studioShowSparklines;
    $('#studioShowSystems').checked = cfg.studioShowSystems;
    $('#studioShowNetwork').checked = cfg.studioShowNetwork;
  }
  function paintWorkspacePreferences() {
    const cfg = state.dashboard;
    const authoring = SQ.workspaceAuthoringPresentation(workspaceAuthoringOpen);
    document.documentElement.setAttribute('data-workspace-density', cfg.workspaceDensity);
    document.documentElement.setAttribute('data-workspace-authoring', authoring.state);
    $('#workspaceDensity').value = cfg.workspaceDensity;
    const authoringToggle = $('#workspaceAuthoringToggle');
    authoringToggle.setAttribute('aria-expanded', String(authoring.expanded));
    authoringToggle.textContent = authoring.label;
  }
  function paintToolbarPreferences() {
    const collapsed = state.dashboard.toolbarCollapsed && !state.toolbarPeek;
    document.documentElement.setAttribute('data-toolbar', collapsed ? 'collapsed' : 'expanded');
    const collapse = $('#toolbarCollapse');
    const restore = $('#toolbarRestore');
    collapse.setAttribute('aria-expanded', String(!collapsed));
    restore.setAttribute('aria-expanded', String(!collapsed));
    restore.hidden = !collapsed;
  }
  function paintViewTheme() {
    const view = state.dashboard.viewTheme;
    document.documentElement.setAttribute('data-view-theme', view);
    document.querySelectorAll('#viewTheme a').forEach(link => {
      if (link.dataset.view === view) link.setAttribute('aria-current', 'page');
      else link.removeAttribute('aria-current');
    });
    $('#standardView').hidden = view !== 'standard';
    $('#studioView').hidden = view !== 'cardTruth';
    $('#workspaceView').hidden = view !== 'workspace';
    paintStudioPreferences();
    paintWorkspacePreferences();
    paintToolbarPreferences();
    if (view === 'workspace') paintWorkspaceControls();
    paintDashContext();
    paintSectionBar();
  }
  function paintDashContext() {
    $('#dashContext').value = state.contexts.active;
    $('#layoutPick').hidden = state.dashboard.viewTheme !== 'standard';
    $('#layoutTemporary').hidden = !SQ.hasTemporaryLayout(storage);
  }

  // --- Navigation: views, sections, and single sensors ------------------------------
  // The address says where the user is. Links, bookmarks, Back, and Forward all end in
  // applyAddress(). navigate() makes a move that Back can undo.

  // Focus goes back to where the menu was opened from. New readings may have rebuilt that element since.
  function returnFocus(menu) {
    const opener = state.finderOpener;
    if (opener?.element.isConnected) opener.element.focus({preventScroll:true});
    else restoreStandardFocus(opener?.standard);
    if (menu.contains(document.activeElement) || document.activeElement === document.body)
      menu.querySelector('summary').focus({preventScroll:true});
  }
  function closeMenus(except) {
    document.querySelectorAll('details.menu[open]').forEach(menu => {
      if (menu === except) return;
      const inside = menu.contains(document.activeElement);
      menu.open = false;
      if (inside) returnFocus(menu);
      state.finderOpener = null;
    });
    endToolbarPeek();
  }
  // The finder lives in the toolbar. A hidden toolbar goes again once the finder, or a menu opened next, is closed.
  function endToolbarPeek() {
    if (!state.toolbarPeek || $('.topbar details.menu[open]')) return;
    const leaving = $('.topbar').contains(document.activeElement);
    state.toolbarPeek = false;
    paintToolbarPreferences();
    if (leaving) $('#toolbarRestore').focus({preventScroll:true});
  }
  function rememberScroll() {
    window.history.replaceState({y:window.scrollY}, '');
  }
  // Corrects the address without adding a history entry.
  function writeAddress(view, section) {
    const address = Nav.formatAddress(view, section);
    if (address !== window.location.hash) window.history.replaceState(window.history.state, '', address);
  }
  function navigate(view, section, always) {
    const address = Nav.formatAddress(view, section);
    if (always || address !== window.location.hash) {
      rememberScroll();
      window.history.pushState(null, '', address);
    }
    applyAddress();
  }
  // `y` is the scroll position to return to. Without it the section, or the top, is shown.
  function applyAddress(y) {
    const route = Nav.parseAddress(window.location.hash);
    const view = route ? route.view : state.dashboard.viewTheme;
    let section = route ? route.section : null;
    if (view === 'workspace' && section) {
      if (!state.workspace?.profiles.some(profile => profile.id === section)) section = null;
      else if (section !== state.workspace.activeProfileId) {
        state.workspaceSensorTargetId = null;
        commitWorkspace(Workspace.setActiveProfile(state.workspace, section));
      }
    }
    if (view !== state.dashboard.viewTheme) {
      closeMenus();
      state.dashboard.viewTheme = view;
      paintViewTheme();
      saveDashboard();
    }
    writeAddress(view, section);
    state.arrival = {section:view === 'workspace' ? null : section, y:Number.isFinite(y) ? y : null};
    rerender();
    settleArrival();
  }
  // An address with a profile follows the active profile when that changes in another way.
  function followActiveProfile() {
    const route = Nav.parseAddress(window.location.hash);
    if (route?.view === 'workspace' && route.section && route.section !== state.workspace.activeProfileId)
      writeAddress('workspace', state.workspace.activeProfileId);
  }
  // The first sample can arrive after the address, so every paint tries again.
  function settleArrival() {
    const arrival = state.arrival;
    if (!arrival || state.paintOwed || !SQ.hasTelemetry(state)) return;
    state.arrival = null;
    const targets = arrival.y == null && arrival.section ? sectionTargets(arrival.section) : [];
    if (targets.length) { showTargets(targets); return; }
    if (arrival.y == null && arrival.section) writeAddress(state.dashboard.viewTheme, null); // nothing here by that name
    window.scrollTo(0, arrival.y ?? 0);
  }
  function sectionTargets(section) {
    const regions = state.dashboard.viewTheme === 'cardTruth'
      ? {focus:'#studioFocusSection', systems:'#studioSystemsSection', network:'#studioNetworkSection'}
      : {pinned:'#pinnedsec', 'key-readings':'#keysec', network:'#netsec'};
    if (Object.hasOwn(regions, section)) return [$(regions[section])].filter(el => el.getClientRects().length);
    if (state.dashboard.viewTheme !== 'standard') return [];
    const keys = new Set(state.panelItems.filter(item => !item.net && Nav.groupOf(item.ss[0].cls) === section).map(item => item.key));
    return [...$('#panels').children].filter(panel => keys.has(panel.dataset.key));
  }
  // How much of the window the bars that stay in place cover.
  function pinnedHeight() {
    return Math.max(0, ...[...document.querySelectorAll('.topbar, .section-bar')]
      .filter(el => getComputedStyle(el).position === 'sticky').map(el => el.offsetHeight));
  }
  // The browser keeps the page steady when something above grows, but not when the nodes in view
  // are replaced, which is what a paint does. So the page notes where things are beforehand and
  // puts them back afterwards: the focused row, card, or panel title, else the first one in view.
  // The focused one matters because panels stand in columns, which rebalance when a reading opens.
  function placeInView() {
    if (window.scrollY < 1 && !state.toggled) return []; // at the top, new content belongs in view
    const edge = pinnedHeight() + 1, inView = el => el.getBoundingClientRect().bottom > edge, marks = [];
    const mark = (find, wanted) => {
      const node = find();
      if (node && (!wanted || wanted(node))) marks.push({find, top:node.getBoundingClientRect().top});
    };
    const focus = captureStandardFocus(document.activeElement);
    if (focus) mark(() => document.getElementById(focus.regionId)?.querySelector(focus.hostSelector),
      node => inView(node) && node.getBoundingClientRect().top < window.innerHeight);
    const block = [...$('main:not([hidden])').querySelectorAll('[data-render-key]')].find(inView);
    if (!block) return marks;
    const region = block.parentElement, key = block.dataset.renderKey;
    const sid = [...block.querySelectorAll('.row[data-sid]')].find(inView)?.dataset.sid;
    mark(() => {
      const now = [...region.children].find(node => node.dataset.renderKey === key);
      return sid ? now?.querySelector(`.row[data-sid="${CSS.escape(sid)}"]`) : now;
    });
    return marks;
  }
  function keepPlace(marks) {
    for (const {find, top} of marks) {
      const now = find();
      if (!now) continue; // the focused one can be gone, such as a detail view that has just closed
      const moved = now.getBoundingClientRect().top - top;
      if (Math.abs(moved) >= 1) window.scrollTo(0, window.scrollY + moved);
      return;
    }
  }
  // Folding changes the page in place, so no paint is there to restore it. The browser's scroll anchoring
  // can pick something below the fold inside columns and carry the clicked control off, so it is turned
  // off for the fold and the page holds the control itself.
  function holdingPlace(control, fold) {
    const root = document.documentElement, top = control.getBoundingClientRect().top;
    root.style.overflowAnchor = 'none';
    fold();
    window.scrollBy(0, control.getBoundingClientRect().top - top);
    requestAnimationFrame(() => { root.style.overflowAnchor = ''; });
  }
  // Goes to the first target, moves focus there, and outlines all of them for a moment.
  function showTargets(targets, focusTarget) {
    window.scrollTo(0, Math.max(0, targets[0].getBoundingClientRect().top + window.scrollY - pinnedHeight() - 12));
    const focus = focusTarget || targets[0].querySelector('button.nm, h2') || targets[0];
    if (focus.tabIndex < 0) focus.tabIndex = -1;
    focus.focus({preventScroll:true});
    state.outlined = {until:Date.now() + 1800, selectors:targets.map(el => el.id ? '#' + el.id
      : el.dataset.sid ? `.row[data-sid="${CSS.escape(el.dataset.sid)}"]` : `.panel[data-key="${CSS.escape(el.dataset.key)}"]`)};
    paintOutline();
    setTimeout(paintOutline, 1850);
  }
  function paintOutline() {
    if (state.outlined && state.outlined.until <= Date.now()) state.outlined = null;
    const wanted = new Set(state.outlined ? document.querySelectorAll(state.outlined.selectors.join(',')) : []);
    document.querySelectorAll('.nav-target').forEach(el => { if (!wanted.has(el)) el.classList.remove('nav-target'); });
    wanted.forEach(el => el.classList.add('nav-target'));
  }
  // Opens Standard with one panel open, and returns its element.
  function openPanel(key) {
    closeMenus();
    state.dashboard.collapsedPanels[key] = false;
    saveDashboard();
    navigate('standard', null, true);
    state.arrival = null;
    return document.querySelector(`.panel[data-key="${CSS.escape(key)}"]`);
  }
  function goToPanel(key) {
    const panel = openPanel(key);
    if (panel) showTargets([panel]);
  }
  function goToSensor(id) {
    const item = SQ.buildPanelItems(state.visibleSensors, state.dashboard).find(panel => panel.ss.some(s => s.id === id));
    // The reading has left the page since the finder listed it. Its row can say why.
    if (!item) { state.finderSignature = null; renderFinder(); return; }
    const sensor = item.ss.find(s => s.id === id);
    if (sensor.cls === 'cpu' && isCoreRow(sensor)) state.openGroups.add(rowGroupKey(item.key, SQ.displayType(sensor)));
    const row = openPanel(item.key)?.querySelector(`.row[data-sid="${CSS.escape(id)}"]`);
    if (row) showTargets([row], row);
  }
  function sectionsNow() {
    const cfg = state.dashboard;
    if (cfg.viewTheme === 'workspace') return Nav.profileSections(state.workspace?.profiles, state.workspace?.activeProfileId);
    if (!SQ.hasTelemetry(state)) return [];
    if (cfg.viewTheme === 'cardTruth') return Nav.studioSections({
      systems:cfg.studioShowSystems, network:cfg.studioShowNetwork && hasAdapters()});
    return Nav.standardSections({pinned:state.pinnedCount > 0, items:state.panelItems,
      alarmsOf:item => SQ.currentAlarms(item.ss, state.staleSources)});
  }
  function paintSectionBar() {
    const links = $('#sectionLinks');
    keepingFocus(links, () => setStableHtml(links, sectionsNow().map(section => {
      const name = Nav.sectionName(section);
      return `<a href="${esc(Nav.formatAddress(state.dashboard.viewTheme, section.id))}" data-section="${esc(section.id)}"` +
        `${section.current ? ' aria-current="page"' : ''}${name === section.label ? '' : ` aria-label="${esc(name)}"`}>` +
        `${section.status ? `<span class="glyph-stat g-${section.status}">${STGLYPH[section.status]}</span>` : ''}${esc(section.label)}` +
        `${section.count > 1 ? `<span class="count">${section.count}</span>` : ''}</a>`;
    }).join('')));
    markOnScreen();
  }
  // Marks the sections in the window. Hardware panels stand side by side, so there can be several.
  function markOnScreen() {
    const links = $('#sectionLinks'), top = pinnedHeight(), profiles = state.dashboard.viewTheme === 'workspace';
    let first = null;
    [...links.children].forEach(link => {
      const on = profiles ? link.hasAttribute('aria-current') : sectionTargets(link.dataset.section).some(el => {
        const box = el.getBoundingClientRect();
        return box.bottom > top + 8 && box.top < window.innerHeight - 8;
      });
      link.classList.toggle('is-onscreen', on && !profiles);
      if (on && !first) first = link;
    });
    // On a narrow window the bar itself scrolls. Keep the current place in it.
    if (first && first.dataset.section !== state.sectionInBar && links.scrollWidth > links.clientWidth) links.scrollLeft = first.offsetLeft - 12;
    state.sectionInBar = first?.dataset.section ?? null;
  }
  function paintTheme() {
    const light = state.dashboard.theme === 'light';
    document.documentElement.setAttribute('data-theme', state.dashboard.theme);
    const button = $('#theme');
    button.textContent = light ? 'Light' : 'Dark';
    button.setAttribute('aria-pressed', light ? 'true' : 'false');
    button.setAttribute('aria-label', `Switch to ${light ? 'dark' : 'light'} theme`);
    button.title = `Current theme: ${light ? 'light' : 'dark'}`;
  }
  paintTheme();
  paintViewTheme();
  function setToolbarCollapsed(collapsed) {
    closeMenus();
    state.toolbarPeek = false;
    state.dashboard.toolbarCollapsed = collapsed;
    paintToolbarPreferences();
    saveDashboard();
  }
  $('#toolbarCollapse').onclick = () => { setToolbarCollapsed(true); $('#toolbarRestore').focus(); };
  $('#toolbarRestore').onclick = () => { setToolbarCollapsed(false); $('#settingsSummary').focus(); };
  document.querySelectorAll('.topbar details.menu').forEach(menu => menu.addEventListener('toggle', endToolbarPeek));
  $('#theme').onclick = () => {
    const t = state.dashboard.theme === 'dark' ? 'light' : 'dark';
    state.dashboard.theme = t;
    paintTheme();
    saveDashboard();
  };
  $('#dashContext').onchange = e => {
    const result = SQ.switchDashboardContext(storage, state.dashboard, e.target.value);
    state.dashboard = result.dashboard;
    state.contexts = result.contexts;
    paintDashContext();
    paintGraphs();
    rerender();
  };
  $('#studioAccent').onchange = e => {
    state.dashboard.studioAccent = SQ.clean.studioAccent(e.target.value);
    paintStudioPreferences();
    commitDashboard();
  };
  $('#studioCanvas').onchange = e => {
    state.dashboard.studioCanvas = SQ.clean.studioCanvas(e.target.value);
    paintStudioPreferences();
    commitDashboard();
  };
  $('#studioCanvasOpacity').oninput = e => {
    state.dashboard.studioCanvasOpacity = SQ.clean.studioCanvasOpacity(e.target.value);
    paintStudioPreferences();
    saveDashboard();
  };
  $('#studioDensity').onchange = e => {
    state.dashboard.studioDensity = SQ.clean.studioDensity(e.target.value);
    paintStudioPreferences();
    commitDashboard();
  };
  $('#workspaceDensity').onchange = e => {
    state.dashboard.workspaceDensity = SQ.clean.workspaceDensity(e.target.value);
    paintWorkspacePreferences();
    commitDashboard();
  };
  $('#workspaceAuthoringToggle').onclick = () => {
    workspaceAuthoringOpen = !workspaceAuthoringOpen;
    paintWorkspacePreferences();
  };
  $('#studioFocusLayout').onchange = e => {
    state.dashboard.studioFocusLayout = SQ.clean.studioFocusLayout(e.target.value);
    paintStudioPreferences();
    commitDashboard();
  };
  $('#studioFocusCount').onchange = e => {
    state.dashboard.studioFocusCount = SQ.clean.studioFocusCount(e.target.value);
    paintStudioPreferences();
    commitDashboard();
  };
  $('#studioShowSparklines').onchange = e => {
    state.dashboard.studioShowSparklines = e.target.checked;
    paintStudioPreferences();
    commitDashboard();
  };
  $('#studioShowSystems').onchange = e => {
    state.dashboard.studioShowSystems = e.target.checked;
    commitDashboard();
  };
  $('#studioShowNetwork').onchange = e => {
    state.dashboard.studioShowNetwork = e.target.checked;
    commitDashboard();
  };
  $('#studioReset').onclick = () => {
    const defaults = SQ.defaultDashboardState();
    state.dashboard.studioAccent = defaults.studioAccent;
    state.dashboard.studioCanvas = defaults.studioCanvas;
    state.dashboard.studioCanvasOpacity = defaults.studioCanvasOpacity;
    state.dashboard.studioDensity = defaults.studioDensity;
    state.dashboard.studioFocusLayout = defaults.studioFocusLayout;
    state.dashboard.studioFocusCount = defaults.studioFocusCount;
    state.dashboard.studioShowSparklines = defaults.studioShowSparklines;
    state.dashboard.studioShowSystems = defaults.studioShowSystems;
    state.dashboard.studioShowNetwork = defaults.studioShowNetwork;
    paintStudioPreferences();
    commitDashboard();
  };
  $('#studioFocus').addEventListener('click', e => {
    const btn = e.target.closest('[data-studio-act="primary-remove"]');
    if (btn) setPrimaryCardState(btn.dataset.id, false);
  });
  $('#studioOpenSensors').onclick = () => openFinder('all');
  $('#workspaceChooseSensors').onclick = () => {
    const profile = activeWorkspaceProfile();
    const panelId = profile?.panels[0]?.id;
    if (!panelId) return;
    const manager = $('#workspaceSensorManager');
    workspaceSensorReturnFocus = $('#workspaceChooseSensors');
    state.workspaceSensorTargetId = panelId;
    state.workspaceSensorSignature = null;
    manager.open = true;
    paintWorkspaceControls();
    renderWorkspaceSensorList();
    manager.scrollIntoView({block:'start'});
    setTimeout(() => $('#workspaceSensorSearch').focus(), 0);
  };
  $('#workspaceProfileSelect').onchange = event => {
    if (!Workspace) return;
    navigate('workspace', event.target.value);
  };
  $('#workspaceProfileName').onchange = event => {
    if (!Workspace) return;
    const profile = activeWorkspaceProfile();
    if (!profile) return;
    commitWorkspace(Workspace.renameProfile(state.workspace, profile.id, event.target.value),
      'Profile name saved.', 'ok');
  };
  $('#workspaceProfileName').onkeydown = event => {
    if (event.key === 'Enter') event.currentTarget.blur();
  };
  $('#workspaceProfileNew').onclick = () => {
    if (!Workspace) return;
    const before = state.workspace.profiles.length;
    const next = Workspace.createProfile(state.workspace, 'New profile', {
      panels: [{ title:'Overview', type:'card', preset:null, sensorIds:[] }]
    });
    if (next.profiles.length === before) {
      announceWorkspace('The profile limit has been reached.', 'warn');
      return;
    }
    state.workspaceSensorTargetId = next.profiles.find(profile => profile.id === next.activeProfileId)?.panels[0]?.id || null;
    commitWorkspace(next, 'New profile created. Name it and choose sensors.', 'ok');
    setTimeout(() => { $('#workspaceProfileName').focus(); $('#workspaceProfileName').select(); }, 0);
  };
  $('#workspaceProfileDuplicate').onclick = () => {
    if (!Workspace) return;
    const profile = activeWorkspaceProfile();
    if (!profile) return;
    const before = state.workspace.profiles.length;
    const next = Workspace.duplicateProfile(state.workspace, profile.id);
    if (next.profiles.length === before) {
      announceWorkspace('The profile limit has been reached.', 'warn');
      return;
    }
    state.workspaceSensorTargetId = next.profiles.find(item => item.id === next.activeProfileId)?.panels[0]?.id || null;
    commitWorkspace(next, 'Profile duplicated with its panel and sensor order.', 'ok');
  };
  $('#workspaceProfileDelete').onclick = () => {
    if (!Workspace) return;
    const profile = activeWorkspaceProfile();
    if (!profile || state.workspace.profiles.length <= 1) return;
    if (!window.confirm(`Delete the “${profile.name}” profile? This cannot be undone.`)) return;
    state.workspaceSensorTargetId = null;
    commitWorkspace(Workspace.deleteProfile(state.workspace, profile.id), 'Profile deleted.', 'ok');
  };
  $('#workspaceReset').onclick = () => {
    if (!Workspace || !window.confirm('Reset Workspace to Main, Gaming, and Storage defaults? Local profiles and edits will be removed.')) return;
    state.workspaceSensorTargetId = null;
    state.workspaceSensorFilter = '';
    $('#workspaceSensorSearch').value = '';
    commitWorkspace(Workspace.createDefaults(), 'Workspace reset to host-neutral defaults.', 'ok');
  };
  $('#workspaceImport').onclick = () => $('#workspaceImportFile').click();
  $('#workspaceImportFile').onchange = async event => {
    if (!Workspace) return;
    const input = event.currentTarget;
    const file = input.files && input.files[0];
    if (!file) return;
    try {
      if (file.size > Workspace.LIMITS.profileDocumentBytes) {
        announceWorkspace('Import rejected: the profile document exceeds 256 KiB.', 'error');
        return;
      }
      const text = await file.text();
      const result = Workspace.importProfile(state.workspace, text);
      if (!result.ok) {
        announceWorkspace('Import rejected: ' + result.error.message, 'error', 9000);
        return;
      }
      state.workspaceSensorTargetId = result.state.profiles.find(profile => profile.id === result.profileId)?.panels[0]?.id || null;
      commitWorkspace(result.state, 'Profile imported without overwriting local profiles.', 'ok');
    } catch {
      announceWorkspace('Import failed while reading the selected file.', 'error', 9000);
    } finally {
      input.value = '';
    }
  };
  $('#workspaceExport').onclick = () => {
    if (!Workspace) return;
    const profile = activeWorkspaceProfile();
    if (!profile) return;
    if (!state.lastData && profile.panels.some(panel => panel.preset)) {
      announceWorkspace('Export needs one live snapshot to resolve adaptive presets safely.', 'warn', 9000);
      return;
    }
    try {
      const materialized = Workspace.materializeProfile(state.workspace, profile.id, state.allSensors);
      const exactProfile = materialized.profiles.find(item => item.id === profile.id);
      const json = Workspace.exportProfile(materialized, exactProfile.id, true);
      const blob = new Blob([json], {type:'application/json'});
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = (exactProfile.name.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '') || 'sensor-profile') + '.json';
      document.body.appendChild(link);
      link.click();
      link.remove();
      setTimeout(() => URL.revokeObjectURL(url), 0);
      announceWorkspace('Profile exported with exact ordered SensorIds; local adaptive presets were preserved.', 'ok');
    } catch (error) {
      announceWorkspace('Export failed: ' + (error?.message || 'unknown error'), 'error', 9000);
    }
  };
  $('#workspaceAddPanel').onclick = () => {
    if (!Workspace) return;
    const profile = activeWorkspaceProfile();
    if (!profile) return;
    const titleInput = $('#workspacePanelTitle');
    const title = titleInput.value.trim() || 'New panel';
    const before = profile.panels.map(panel => panel.id);
    const next = Workspace.addPanel(state.workspace, profile.id, {
      title,
      type: $('#workspacePanelKind').value,
      preset: null,
      sensorIds: []
    });
    const nextProfile = next.profiles.find(item => item.id === profile.id);
    const added = nextProfile?.panels.find(panel => !before.includes(panel.id));
    if (!added) {
      announceWorkspace('This profile already has the maximum number of panels.', 'warn');
      return;
    }
    state.workspaceSensorTargetId = added.id;
    titleInput.value = '';
    commitWorkspace(next, 'Panel added. Open Sensors to choose exact readings.', 'ok');
  };
  $('#workspacePanels').addEventListener('click', event => {
    if (!Workspace) return;
    if (event.target.closest('[data-workspace-edit]')) {
      if (!workspaceAuthoringOpen) $('#workspaceAuthoringToggle').click();
      $('#workspacePanelTitle').focus();
      return;
    }
    const button = event.target.closest('[data-workspace-act]');
    if (!button) return;
    const profile = activeWorkspaceProfile();
    const panel = workspacePanel(profile, button.dataset.panelId);
    if (!profile || !panel) return;
    const index = profile.panels.findIndex(item => item.id === panel.id);
    switch (button.dataset.workspaceAct) {
      case 'manage':
        workspaceSensorReturnFocus = button;
        state.workspaceSensorTargetId = panel.id;
        paintWorkspaceControls();
        $('#workspaceSensorManager').open = true;
        renderWorkspaceSensorList();
        $('#workspaceSensorSearch').focus();
        break;
      case 'panel-up':
      case 'panel-down':
        commitWorkspace(Workspace.movePanel(state.workspace, profile.id, panel.id,
          index + (button.dataset.workspaceAct === 'panel-up' ? -1 : 1)), 'Panel order saved.', 'ok');
        break;
      case 'panel-remove':
        if (!window.confirm(`Remove the “${panel.title}” panel?`)) return;
        if (state.workspaceSensorTargetId === panel.id) state.workspaceSensorTargetId = null;
        commitWorkspace(Workspace.removePanel(state.workspace, profile.id, panel.id), 'Panel removed.', 'ok');
        setTimeout(() => $('#workspaceAddPanel').focus(), 0);
        break;
    }
  });
  $('#workspacePanels').addEventListener('change', event => {
    if (!Workspace) return;
    const field = event.target.dataset.workspaceField;
    const panelId = event.target.dataset.panelId;
    if (!field || !panelId) return;
    const profile = activeWorkspaceProfile();
    if (!profile) return;
    const patch = field === 'title' ? {title:event.target.value} : {type:event.target.value};
    commitWorkspace(Workspace.updatePanel(state.workspace, profile.id, panelId, patch, state.allSensors),
      field === 'title' ? 'Panel title saved.' : 'Panel presentation changed.', 'ok');
  });
  $('#workspacePanels').addEventListener('keydown', event => {
    if (event.key === 'Enter' && event.target.matches('[data-workspace-field="title"]')) event.target.blur();
  });
  $('#workspaceSensorManager').addEventListener('toggle', () => {
    const manager = $('#workspaceSensorManager');
    state.workspaceSensorSignature = null;
    $('#workspaceChooseSensors').setAttribute('aria-expanded', String(manager.open));
    if (!manager.open) workspaceSensorReturnFocus = null;
    if (manager.open) {
      paintWorkspaceControls();
      renderWorkspaceSensorList();
    }
  });
  $('#workspaceSensorManager').addEventListener('keydown', event => {
    const manager = $('#workspaceSensorManager');
    if (event.key !== 'Escape' || !manager.open) return;
    event.preventDefault();
    const focusTarget = workspaceSensorReturnFocus;
    workspaceSensorReturnFocus = null;
    manager.open = false;
    if (focusTarget?.isConnected) focusTarget.focus();
    else $('#workspaceChooseSensors').focus();
  });
  $('#workspaceSensorTarget').onchange = event => {
    state.workspaceSensorTargetId = event.target.value || null;
    state.workspaceSensorSignature = null;
    renderWorkspaceSensorList();
  };
  $('#workspaceSensorSearch').oninput = event => {
    state.workspaceSensorFilter = event.target.value;
    state.workspaceSensorSignature = null;
    renderWorkspaceSensorList();
  };
  $('#workspaceSensorList').addEventListener('change', event => {
    if (!Workspace || !event.target.matches('[data-workspace-sensor]')) return;
    const profile = activeWorkspaceProfile();
    const panel = workspacePanel(profile, state.workspaceSensorTargetId);
    if (!profile || !panel) return;
    try {
      commitWorkspace(Workspace.togglePanelSensor(state.workspace, profile.id, panel.id,
        event.target.dataset.workspaceSensor, event.target.checked, state.allSensors),
        event.target.checked ? 'Sensor added to the panel.' : 'Sensor removed from the panel.', 'ok');
    } catch (error) {
      event.target.checked = !event.target.checked;
      announceWorkspace(error.message, 'error');
    }
  });
  $('#workspaceSensorList').addEventListener('click', event => {
    if (!Workspace) return;
    const button = event.target.closest('[data-workspace-act="sensor-top"], [data-workspace-act="sensor-up"], [data-workspace-act="sensor-down"]');
    if (!button) return;
    const profile = activeWorkspaceProfile();
    const panel = workspacePanel(profile, state.workspaceSensorTargetId);
    if (!profile || !panel) return;
    const ids = Workspace.resolvePanel(panel, state.allSensors).sensorIds;
    const index = ids.indexOf(button.dataset.sensorId);
    if (index < 0) return;
    const nextIndex = button.dataset.workspaceAct === 'sensor-top' ? 0
      : index + (button.dataset.workspaceAct === 'sensor-up' ? -1 : 1);
    commitWorkspace(Workspace.movePanelSensor(state.workspace, profile.id, panel.id,
      button.dataset.sensorId, nextIndex, state.allSensors), 'Sensor order saved.', 'ok');
  });
  const rate = $('#rate'); rate.value = state.rate; $('#ratev').textContent = state.rate + 's';
  rate.setAttribute('aria-valuetext', `${state.rate} seconds`);
  rate.oninput = e => {
    state.rate = SQ.clean.rate(e.target.value);
    state.dashboard.rate = state.rate;
    $('#ratev').textContent = state.rate + 's';
    rate.setAttribute('aria-valuetext', `${state.rate} seconds`);
    saveDashboard(); poller.setInterval(state.rate * 1000);
  };
  const pause = $('#pause');
  function paintPause() { pause.textContent = state.paused ? 'Resume' : 'Pause';
    pause.setAttribute('aria-pressed', state.paused ? 'true' : 'false');
    paintFreshness(); }
  pause.onclick = () => {
    state.paused = !state.paused;
    state.dashboard.paused = state.paused;
    saveDashboard(); paintPause();
    poller.setPaused(state.paused);
  };
  $('#graphs').onclick = () => { state.dashboard.graphsEnabled = !state.dashboard.graphsEnabled; commitDashboard(); };
  $('#pfdReset').onclick = resetPrimaryCardsState;
  $('#panelsReset').onclick = resetPanelOrder;
  document.querySelectorAll('[data-toggle-panels]').forEach(button => {
    button.onclick = () => togglePanels(button.dataset.togglePanels === 'network');
  });
  $('#netHidden').onclick = () => openFinder('not-shown');
  $('#sectionFind').onclick = () => openFinder();
  $('#sensorsSearch').oninput = e => { state.finder.query = e.target.value; state.finder.all = false; renderFinder(); };
  $('#sensorsMenu').addEventListener('toggle', () => {
    if (!$('#sensorsMenu').open) { state.finderOpener = null; return; }
    renderFinder();
    if (!$('#sensorsMenu').contains(document.activeElement) || document.activeElement === $('#sensorsSummary')) $('#sensorsSearch').focus();
  });
  // Arrow keys move from the search box through the names; Enter in the box takes the first one.
  $('#sensorsMenu').addEventListener('keydown', e => {
    const names = [...document.querySelectorAll('#sensorsList button.finder-name')];
    const at = names.indexOf(document.activeElement), inSearch = document.activeElement === $('#sensorsSearch');
    if (!names.length || (at < 0 && !inSearch)) return;
    if (e.key === 'Enter' && inSearch) { e.preventDefault(); names[0].click(); }
    else if (e.key === 'ArrowDown') { e.preventDefault(); names[Math.min(names.length - 1, at + 1)].focus(); }
    else if (e.key === 'ArrowUp' && !inSearch) { e.preventDefault(); (names[at - 1] || $('#sensorsSearch')).focus(); }
  });
  document.querySelectorAll('[data-finder-filter]').forEach(button => {
    button.onclick = () => setFinderFilter(button.dataset.finderFilter);
  });
  $('#finderAll').onclick = () => { state.finder.all = true; renderFinder(); $('#sensorsSearch').focus(); };
  $('#finderResetHidden').onclick = () => {
    state.dashboard.hiddenSensorIds = [];
    commitDashboard();
    renderFinder();
    $('#sensorsSearch').focus();
  };
  $('#sensorsList').addEventListener('click', e => {
    const btn = e.target.closest('[data-action]');
    if (!btn) return;
    const id = btn.dataset.id;
    switch (btn.dataset.action) {
      case 'go': goToSensor(id); return;
      case 'hide': setSensorHidden(id, true); break;
      case 'show': setSensorHidden(id, false); break;
      case 'pin': pinSensor(id); break;
      case 'unpin': unpinSensor(id); break;
      case 'primary-add': setPrimaryCardState(id, true); break;
      case 'primary-remove': setPrimaryCardState(id, false); break;
      case 'net-show': showAdapter(btn.dataset.key); break;
    }
    renderFinder();
  });
  // Links between views and sections. A plain click moves within the page; the browser keeps
  // its own meaning for new-tab clicks.
  document.addEventListener('click', e => {
    const jump = e.target.closest('[data-goto-sensor], [data-goto-panel]');
    if (jump?.dataset.gotoSensor) { goToSensor(jump.dataset.gotoSensor); return; }
    if (jump) { goToPanel(jump.dataset.gotoPanel); return; }
    if (e.target.closest('[data-menu-close]')) { closeMenus(); return; }
    const link = e.target.closest('#viewTheme a, #sectionLinks a');
    if (!link || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
    const route = Nav.parseAddress(link.hash);
    e.preventDefault();
    navigate(route.view, route.section);
  });
  window.addEventListener('popstate', e => applyAddress(e.state?.y));
  window.addEventListener('pagehide', rememberScroll);
  let marking = false;
  const markSoon = () => {
    if (marking) return;
    marking = true;
    requestAnimationFrame(() => { marking = false; markOnScreen(); });
  };
  window.addEventListener('scroll', markSoon, {passive:true});
  window.addEventListener('resize', markSoon);
  document.addEventListener('keydown', e => {
    if (e.key === 'Escape' && document.querySelector('details.menu[open]')) {
      closeMenus();
      e.stopImmediatePropagation(); // one Escape closes one thing: leave an open card open
      return;
    }
    const typing = e.target.closest?.('input:not([type="checkbox"]):not([type="range"]), textarea, select, [contenteditable]');
    if (e.key === '/' && !typing && !e.ctrlKey && !e.metaKey && !e.altKey) { e.preventDefault(); openFinder(); }
  });
  // Capture phase: this must see the clicked element before a list handler rebuilds the list
  // and detaches it. Otherwise every Pin or Hide click would read as a click outside.
  document.addEventListener('click', e => {
    document.querySelectorAll('details.menu[open]').forEach(menu => { if (!menu.contains(e.target)) menu.open = false; });
    if (!e.target.closest('.topbar')) endToolbarPeek(); // now, so that a link outside arrives with the toolbar gone
  }, true);
  // Capture phase, and deliberately blind to clicks on any card/row/control
  // surface: card-to-card switching belongs to toggleExpand's single-open
  // logic, and a bubble-phase rebuild must never make a control click read
  // as "outside" (same race as the sensors-popover lesson above).
  document.addEventListener('click', e => {
    const open = [...state.expanded].filter(k => k.startsWith('c:'));
    if (!open.length) return;
    if (e.target.closest('.cell, .xp-overlay, .row, .rowxp, .panel-head, button, input, select, a, code, label, details')) return;
    open.forEach(k => state.expanded.delete(k));
    rerender();
  }, true);
  function toggleExpand(key) {
    if (state.expanded.has(key)) state.expanded.delete(key);
    else {
      if (key.startsWith('c:')) {
        [...state.expanded].filter(k => k.startsWith('c:')).forEach(k => state.expanded.delete(k));
        state.xpEnter = key;
      }
      state.expanded.add(key);
    }
    state.toggled = true;
    rerender();
    state.toggled = false;
    state.xpEnter = null;
  }
  function handleAct(btn) {
    const id = btn.dataset.id;
    switch (btn.dataset.act) {
      case 'go': goToSensor(id); break;
      case 'pin': pinSensor(id); break;
      case 'unpin': unpinSensor(id); break;
      case 'primary-add': setPrimaryCardState(id, true); break;
      case 'primary-remove': setPrimaryCardState(id, false); break;
      case 'hide': setSensorHidden(id, true); break;
      case 'alias-clear':
        state.dashboard = SQ.updateSensorAlias(state.dashboard, id, '');
        commitDashboard();
        break;
      case 'set-range': {
        const xp = btn.closest('.xp, .rowxp');
        state.dashboard.rangeOverrides = SQ.updateRangeOverride(
          state.dashboard.rangeOverrides, id,
          xp?.querySelector('.ov-max')?.value ?? '', xp?.querySelector('.ov-min')?.value ?? '');
        commitDashboard();
        break;
      }
      case 'clear-range':
        state.dashboard.rangeOverrides = SQ.updateRangeOverride(state.dashboard.rangeOverrides, id, '', '');
        commitDashboard();
        break;
      case 'move-left':
      case 'move-right': {
        const container = btn.closest('#pinned, #pfd'); // an open card lies beside its cell, not in it
        if (!container) break;
        const order = container.id === 'pinned' ? 'pinnedOrder' : 'cardOrder';
        state.dashboard[order] = SQ.moveKey(SQ.mergeOrder(state.dashboard[order], orderedKeysFor(container)),
          id, btn.dataset.act === 'move-left' ? -1 : 1);
        commitDashboard();
        break;
      }
      case 'row-up':
      case 'row-down':
        moveRow(btn.dataset.rowGroup, id, btn.dataset.act === 'row-up' ? -1 : 1);
        break;
    }
  }
  ['#pfd', '#pinned', '#panels'].forEach(sel => {
    const host = $(sel);
    if (!host) return;
    host.addEventListener('click', e => {
      const btn = e.target.closest('[data-act]');
      if (btn && host.contains(btn) && btn.tagName === 'BUTTON') {
        e.stopPropagation();
        handleAct(btn);
        return;
      }
      if (e.target.closest('input, select, button, a, code, .xp, .rowxp')) return;
      const cell = e.target.closest('.cell');
      if (cell && host.contains(cell) && cell.dataset.sid) { toggleExpand('c:' + cell.dataset.sid); return; }
      const row = e.target.closest('.row');
      if (row && host.contains(row) && row.dataset.sid) toggleExpand('r:' + row.dataset.sid);
    });
    host.addEventListener('change', e => {
      const field = e.target.closest('[data-act]');
      if (field?.dataset.act === 'style') {
        if (field.value === 'auto') delete state.dashboard.cardStyle[field.dataset.id];
        else state.dashboard.cardStyle[field.dataset.id] = field.value;
      } else if (field?.dataset.act === 'alias') {
        state.dashboard = SQ.updateSensorAlias(state.dashboard, field.dataset.id, field.value);
        field.defaultValue = field.value; // it is saved now, see editedDetail()
        field.closest('.xp, .rowxp').querySelector('[data-act="alias-clear"]').disabled = !field.value;
      } else return;
      saveDashboard();
      // Tab and a click move the focus right after this event. The paint waits until the focus has arrived.
      setTimeout(() => rerender(true), 0);
    });
  });
  // Press and release, for paint(). The click follows the release at once and ends the wait itself, so what its
  // handlers paint shows without delay. The same goes for a choice from a list, which can swallow the release.
  // A button is pressed by the space bar as well.
  window.addEventListener('pointerdown', () => { state.pressedAt = Date.now(); }, true);
  window.addEventListener('keydown', ev => {
    if (ev.key === ' ' && !ev.repeat && ev.target.closest?.('button, summary, input')) state.pressedAt = Date.now();
  }, true);
  window.addEventListener('click', () => { state.pressedAt = 0; }, true);
  window.addEventListener('change', ev => { if (ev.target.matches('select')) state.pressedAt = 0; }, true);
  ['pointerup', 'pointercancel', 'keyup'].forEach(type => window.addEventListener(type, () => setTimeout(() => {
    state.pressedAt = 0;
    if (state.paintOwed) rerender(true);
  }, 0), true));

  const drag = { active: null };
  function orderedKeysFor(container) {
    return Array.from(container.children).map(el => el.dataset.key).filter(k => typeof k === 'string' && k.length);
  }
  function dragSiblings(container, movedKey) {
    return Array.from(container.children).filter(el => el.dataset.key && el.dataset.key !== movedKey);
  }
  function dropIndex(sibs, clientX, clientY, columnMajor) {
    for (let i = 0; i < sibs.length; i++) {
      const r = sibs[i].getBoundingClientRect();
      if (columnMajor) {
        // #panels CSS multi-column masonry: columns left->right, items top->bottom.
        if (clientX < r.left) return i;
        if (clientX <= r.right && clientY < r.top + r.height / 2) return i;
      } else {
        // #pinned row-major grid: rows top->bottom, items left->right.
        if (clientY < r.top) return i;
        if (clientY <= r.bottom && clientX < r.left + r.width / 2) return i;
      }
    }
    return sibs.length;
  }
  function placeIndicator(a, sibs) {
    const ind = a.ind;
    if (!sibs.length) { ind.style.display = 'none'; return; }
    const crect = a.container.getBoundingClientRect();
    const before = sibs[a.dropIdx]; // insert-before sibling, or undefined for end-drop
    const anchor = before || sibs[sibs.length - 1];
    const r = anchor.getBoundingClientRect();
    ind.style.display = 'block';
    if (a.isPanel || a.isRow) {
      // horizontal bar above the anchor (below the last panel for end-drop)
      ind.style.left = (r.left - crect.left) + 'px';
      ind.style.width = r.width + 'px';
      ind.style.height = '2px';
      ind.style.top = ((before ? r.top : r.bottom) - crect.top - 1) + 'px';
    } else {
      // vertical bar left of the anchor (right of the last card for end-drop)
      ind.style.top = (r.top - crect.top) + 'px';
      ind.style.height = r.height + 'px';
      ind.style.width = '2px';
      ind.style.left = ((before ? r.left : r.right) - crect.left - 1) + 'px';
    }
  }
  function moveGhost(ev) {
    const a = drag.active; if (!a) return;
    a.ghost.style.left = (ev.clientX + 12) + 'px';
    a.ghost.style.top = (ev.clientY + 12) + 'px';
    const sibs = dragSiblings(a.container, a.key);
    a.dropIdx = dropIndex(sibs, ev.clientX, ev.clientY, a.isPanel || a.isRow);
    placeIndicator(a, sibs);
  }
  function startDrag(grip, ev) {
    if (drag.active) return;
    const el = grip.closest('.row') || grip.closest('.panel') || grip.closest('.cell');
    if (!el || !el.dataset.key) return;
    ev.preventDefault();
    const nameEl = el.querySelector('.rn') || el.querySelector('.nm') || el.querySelector('.k .name');
    state.dragging = true;
    const ghost = document.createElement('div');
    ghost.className = 'drag-ghost';
    ghost.textContent = nameEl ? nameEl.textContent : el.dataset.key;
    document.body.appendChild(ghost);
    const ind = document.createElement('div');
    ind.className = 'drop-ind';
    el.parentElement.appendChild(ind);
    const isRow = el.classList.contains('row');
    drag.active = { container: el.parentElement, el, key: el.dataset.key,
      isPanel: el.classList.contains('panel'), isRow, rowGroup: el.dataset.rowGroup, ghost, ind, grip, pointerId: ev.pointerId };
    el.classList.add('dragging');
    moveGhost(ev);
    try { grip.setPointerCapture(ev.pointerId); } catch (e) {}
  }
  function endDrag(commit) {
    const a = drag.active; if (!a) return;
    drag.active = null; state.dragging = false;
    a.el.classList.remove('dragging');
    a.ghost.remove(); a.ind.remove();
    try { a.grip.releasePointerCapture(a.pointerId); } catch (e) {}
    if (commit && typeof a.dropIdx === 'number') {
      const next = SQ.reorderByDrop(orderedKeysFor(a.container), a.key, a.dropIdx);
      if (a.container.id === 'panels') state.dashboard.panelOrder = next;
      else if (a.container.id === 'netPanels') state.dashboard.netAdapterOrder = next;
      else if (a.container.id === 'pinned') state.dashboard.pinnedOrder = next;
      else if (a.container.id === 'pfd') state.dashboard.cardOrder = next;
      else if (a.isRow) state.dashboard.rowOrder[a.rowGroup] = next;
      commitDashboard();
    } else {
      rerender();
    }
  }
  document.addEventListener('pointerdown', ev => {
    const grip = ev.target.closest && ev.target.closest('.grip');
    if (grip) { ev.stopPropagation(); startDrag(grip, ev); }
  });
  document.addEventListener('pointermove', ev => { if (drag.active) moveGhost(ev); });
  document.addEventListener('pointerup', () => { if (drag.active) endDrag(true); });
  document.addEventListener('pointercancel', () => { if (drag.active) endDrag(false); });
  document.addEventListener('keydown', ev => {
    if (ev.key === 'Escape') {
      if (drag.active) { endDrag(false); return; }
      if (state.expanded.size) { state.expanded.clear(); rerender(); }
      return;
    }
    if (ev.key !== 'Enter' && ev.key !== ' ') return;
    if (ev.target.closest && ev.target.closest('input, select, textarea, button, a, code, .xp, .rowxp')) return;
    const cell = ev.target.closest && ev.target.closest('.cell');
    if (cell && cell.dataset.sid) { ev.preventDefault(); toggleExpand('c:' + cell.dataset.sid); return; }
    const row = ev.target.closest && ev.target.closest('.row');
    if (row && row.dataset.sid) { ev.preventDefault(); toggleExpand('r:' + row.dataset.sid); }
  });
  document.addEventListener('click', ev => {
    const grip = ev.target.closest && ev.target.closest('.grip');
    if (grip) { ev.preventDefault(); ev.stopPropagation(); }
  }, true);
  window.addEventListener('resize', () => {
    ['#pfd', '#pinned'].forEach(sel => {
      const grid = $(sel);
      const ov = grid && grid.querySelector('.xp-overlay');
      const cell = grid && grid.querySelector('.cell.expanded');
      if (ov && cell) ov.style.top = (cell.offsetTop + cell.offsetHeight + 6) + 'px';
    });
  });

  paintPause();
  paintGraphs();
  window.history.scrollRestoration = 'manual';
  applyAddress(window.history.state?.y);
  window.SQ._STLABEL = STLABEL;
  poller.start(true);
})();

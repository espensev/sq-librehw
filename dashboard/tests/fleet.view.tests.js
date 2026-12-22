// Fleet session composition, source status, attribution, and alarm gating.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const web = path.join(__dirname, '../web');
const P = require(path.join(web, 'fleet-poller.js'));
const pageOrigin = 'https://dashboard.example';
const S = require(path.join(web, 'model.js')).create({pageOrigin});
const fixture = JSON.parse(fs.readFileSync(path.join(__dirname, 'fixture.data.json')));
const peerFixture = JSON.parse(fs.readFileSync(path.join(__dirname, 'fixture.peer.data.json')));
const local = {key:'local', label:'SND-DESK'};
const peers = Array.from({length:8}, (_, i) => ({key:'peer' + i, label:'Peer ' + i, url:'https://peer' + i + '.example'}));
function dashboard(sources, enabled = true, extra = {}) {
  return S.normalizeDashboardState({fleet:{enabled, sources}, ...extra});
}
function stateOf(source, status, extra = {}) {
  return {source, status, lastGood:status === 'pending' || status === 'unavailable' ? null : {}, lastSuccess:1000,
    error:null, generation:1, ingestionGeneration:1, active:false, scheduled:false, ...extra};
}
function ingestAll(runtime, sources, data = peerFixture) {
  sources.forEach((source, i) => S.ingestSourceTelemetry(runtime, source, data, {generation:1, completedAt:1000 + i}));
}

test('composition follows configured order with local first and honours the enabled flag', () => {
  S.resetTelemetryCaches();
  const runtime = {dashboard:dashboard(peers)};
  S.ingestSourceTelemetry(runtime, local, fixture, {generation:1, completedAt:1});
  ingestAll(runtime, peers);
  const sensors = S.composeSensors(runtime, runtime.dashboard);
  const order = [...new Set(sensors.map(S.sensorSourceKey))];
  assert.deepEqual(order, ['local', ...peers.map(p => p.key)]);
  assert.equal(sensors.length, S.flatten(fixture.Children[0]).length + 8 * S.flatten(peerFixture.Children[0]).length);
  assert.equal(new Set(sensors.map(s => s.id)).size, sensors.length, 'persistence keys stay unique across eight peers');
  const disabled = S.composeSensors(runtime, dashboard(peers, false));
  assert.deepEqual([...new Set(disabled.map(S.sensorSourceKey))], ['local']);
  assert.equal(runtime.sourceSensors.size, 9, 'disabling keeps retained peer telemetry');
  assert.deepEqual(S.composeSensors({}, runtime.dashboard), []);
  assert.equal(S.hasTelemetry(runtime), true);
  assert.equal(S.hasTelemetry({}), false);
  assert.equal(S.fleetActive(dashboard([])), false);
  assert.equal(S.fleetActive(dashboard(peers.slice(0, 1))), true);
  assert.equal(S.fleetActive(dashboard(peers.slice(0, 1), false)), false);
});

test('a reordered machine list changes composition without touching stored identities', () => {
  S.resetTelemetryCaches();
  const two = peers.slice(0, 2);
  const runtime = {dashboard:dashboard(two)};
  S.ingestSourceTelemetry(runtime, local, fixture, {generation:1, completedAt:1});
  ingestAll(runtime, two);
  const before = S.composeSensors(runtime, runtime.dashboard).map(s => s.id);
  const reordered = dashboard([two[1], two[0]]);
  const after = S.composeSensors(runtime, reordered).map(s => s.id);
  assert.deepEqual(new Set(after), new Set(before));
  assert.notDeepEqual(after, before);
  assert.equal(S.sensorSourceKey({id:'fleet:peer1|/x'}), 'peer1');
  assert.equal(S.sensorSourceKey({id:'/x'}), 'local');
});

test('zero peers and a valid empty machine both compose cleanly', () => {
  S.resetTelemetryCaches();
  const runtime = {dashboard:dashboard([])};
  S.ingestSourceTelemetry(runtime, local, fixture, {generation:1, completedAt:1});
  assert.equal(S.composeSensors(runtime, runtime.dashboard).length, S.flatten(fixture.Children[0]).length);
  const empty = {Text:'Sensor', Children:[{Text:'EMPTY', Children:[]}]};
  P.validateTelemetry(empty);
  const one = peers.slice(0, 1);
  const runtime2 = {dashboard:dashboard(one)};
  S.ingestSourceTelemetry(runtime2, local, fixture, {generation:1, completedAt:1});
  const result = S.ingestSourceTelemetry(runtime2, one[0], empty, {generation:1, completedAt:2});
  assert.equal(result.ingested, true);
  assert.deepEqual(runtime2.sourceSensors.get('peer0'), []);
  const statuses = S.sourceStatusMap([stateOf(local, 'current'), stateOf(one[0], 'current', {lastGood:empty})]);
  assert.equal(statuses.get('peer0').status, 'current');
  assert.equal(statuses.get('peer0').hasData, true);
});

test('source status map and status text describe each machine independently', () => {
  const now = 61000;
  const states = [
    stateOf(local, 'current', {lastSuccess:58000}),
    stateOf(peers[0], 'stale', {lastSuccess:1000, error:'Telemetry request timeout.'}),
    stateOf(peers[1], 'unavailable', {lastSuccess:null, error:'HTTP 404'}),
    stateOf(peers[2], 'pending', {lastSuccess:null}),
    stateOf(peers[3], 'paused', {lastSuccess:1000}),
    {source:{key:'', label:'bad'}, status:'current'},
    {source:{key:peers[4].key, label:'Odd'}, status:'nonsense', lastSuccess:'x'}
  ];
  const map = S.sourceStatusMap(states);
  assert.deepEqual([...map.keys()], ['local', 'peer0', 'peer1', 'peer2', 'peer3', 'peer4']);
  assert.equal(map.get('peer4').status, 'pending');
  assert.equal(map.get('peer4').lastSuccess, null);
  const text = item => S.sourceStatusParts(item, now).join('');
  assert.equal(text(map.get('local')), 'current · 3s ago');
  assert.equal(text(map.get('peer0')), 'stale · 1m ago · Telemetry request timeout.');
  assert.equal(text(map.get('peer1')), 'unavailable · HTTP 404');
  assert.equal(text(map.get('peer2')), 'connecting…');
  assert.equal(text(map.get('peer3')), 'paused · last 1m ago');
  assert.equal(text(null), 'unknown');
  assert.deepEqual(S.sourceStatusParts(map.get('peer0'), now), ['stale · ', '1m ago', ' · Telemetry request timeout.'], 'the age stands alone');
  assert.equal(S.sourceAgeText(null), 'no sample yet');
  assert.equal(S.sourceAgeText(0, 2 * 3600 * 1000), '2h ago');
  assert.deepEqual(S.sourceStatusMap(null), new Map());
});

test('stale readings keep their severity but are excluded from current alarms', () => {
  const cpu = {id:'/intelcpu/0/temperature/0', cls:'cpu', type:'Temperature', text:'CPU Package', raw:99, hwid:'/intelcpu/0'};
  const peerCpu = {...cpu, id:'fleet:peer0|' + cpu.id, sourceKey:'peer0', sourceLabel:'Peer 0', rawId:cpu.id};
  const sensors = [cpu, peerCpu].map(s => ({...s, status:S.statusOf(s, {})}));
  assert.deepEqual(sensors.map(s => s.status), ['crit', 'crit'], 'classification is unchanged by the namespace');
  const stale = new Set(['peer0']);
  assert.deepEqual(S.currentAlarms(sensors, stale).map(s => s.id), [cpu.id]);
  assert.equal(S.isStaleSensor(peerCpu, stale), true);
  assert.equal(S.isStaleSensor(cpu, stale), false);
  assert.deepEqual(S.currentAlarms(sensors, new Set()).length, 2);
  const paused = [stateOf(local, 'paused'), stateOf(peers[0], 'paused')];
  assert.equal(S.assessAlerts(null, {sensors, dashboard:dashboard(peers.slice(0, 1)), states:paused, now:0}).alarms.length, 2,
    'paused sources keep the existing alarm presentation');
  assert.deepEqual(S.currentAlarms([{status:'info'}, {status:'off'}, null], new Set()), []);
  assert.deepEqual(S.currentAlarms(null, new Set()), []);
});

// The page as far as alerts go: each call is one paint with new readings, and `said` is what a screen reader hears.
const RAW_ID = '/amdcpu/0/temperature/2';
function alertPage(cfg) {
  let alerts = null, spoken = null;
  const nameOf = s => S.machineLabel(s, cfg, 'SND-DESK') + ' ' + s.text, machineOf = key => S.machineLabel(key, cfg, 'SND-DESK');
  return (readings, states, now, dashboard = cfg) => {
    const sensors = S.visibleSensors(readings.map(([key, raw, text = 'CPU']) => {
      const id = text === 'CPU' ? RAW_ID : '/amdcpu/0/temperature/' + text;
      const s = {id:key === 'local' ? id : `fleet:${key}|${id}`, sourceKey:key, cls:'cpu', type:'Temperature', text, raw,
        value:raw == null ? '-' : raw + ' °C', hw:'CPU', hwid:'/amdcpu/0'};
      return {...s, status:S.statusOf(s, {})};
    }), dashboard);
    alerts = S.assessAlerts(alerts, {sensors, dashboard, states, now});
    const said = S.alertAnnouncement(spoken, alerts, nameOf, machineOf);
    spoken = alerts;
    return {verdict:alerts.verdict, said, missing:alerts.missing, alarms:alerts.alarms.map(nameOf),
      held:alerts.held.map(h => [nameOf(h.sensor), h.sensor.value, h.at, h.reason])};
  };
}
const TIMEOUT = 'Telemetry request timeout.';

test('losing the only machine in alarm is neither an alarm nor a recovery', () => {
  const page = alertPage(dashboard(peers.slice(0, 1)));
  const seen = (peer, at, extra) => [stateOf(local, 'current', {lastSuccess:at}), stateOf(peers[0], peer, {lastSuccess:at, ...extra})];
  assert.deepEqual(page([['local', 40], ['peer0', 50]], seen('current', 1000), 1000),
    {verdict:'clear', said:'', missing:0, alarms:[], held:[]});
  // Current and critical. The local machine reports the same sensor ID and is fine.
  assert.deepEqual(page([['local', 41], ['peer0', 99]], seen('current', 2000), 2000),
    {verdict:'alarm', said:'Studio telemetry alert: 1 critical, 0 watch. Peer 0 CPU.', missing:0, alarms:['Peer 0 CPU'], held:[]});
  // Timeout. The local readings go on.
  const lost = page([['local', 42], ['peer0', 99]], seen('stale', 2000, {error:TIMEOUT}), 17000);
  assert.deepEqual(lost, {verdict:'lost', said:'No contact with Peer 0. Last known: Peer 0 CPU 99 °C.', missing:0, alarms:[],
    held:[['Peer 0 CPU', '99 °C', 2000, TIMEOUT]]});
  assert.deepEqual(page([['local', 43], ['peer0', 99]], seen('stale', 2000, {error:TIMEOUT}), 18000), {...lost, said:''}, 'said once');
  // Fresh but still critical.
  assert.deepEqual(page([['local', 44], ['peer0', 98]], seen('current', 19000), 19000), {verdict:'alarm', missing:0, held:[], alarms:['Peer 0 CPU'],
    said:'Contact restored with Peer 0. Studio telemetry alert: 1 critical, 0 watch. Peer 0 CPU.'});
  // Fresh and healthy.
  const clear = page([['local', 45], ['peer0', 60]], seen('current', 20000), 20000);
  assert.deepEqual(clear, {verdict:'clear', said:'Studio telemetry alerts cleared.', missing:0, alarms:[], held:[]});
  assert.deepEqual(page([['local', 46], ['peer0', 61]], seen('current', 21000), 21000), {...clear, said:''}, 'cleared once');
});

test('a machine that returns healthy clears its last known alarm once', () => {
  const page = alertPage(dashboard(peers.slice(0, 1)));
  const states = peer => [stateOf(local, 'current'), stateOf(peers[0], peer, peer === 'stale' ? {error:'HTTP 503'} : {})];
  page([['local', 40], ['peer0', 99]], states('current'), 1000);
  page([['local', 40], ['peer0', 99]], states('stale'), 2000);
  assert.equal(page([['local', 40], ['peer0', 50]], states('current'), 3000).said, 'Contact restored with Peer 0. Studio telemetry alerts cleared.');
  assert.equal(page([['local', 40], ['peer0', 50]], states('current'), 4000).said, '');
});

test('the all-clear waits for every machine that is monitored', () => {
  const cfg = dashboard(peers.slice(0, 1));
  const verdict = (localStatus, peerStatus, peerReadings = []) =>
    alertPage(cfg)([['local', 40], ...peerReadings], [stateOf(local, localStatus), stateOf(peers[0], peerStatus)], 1000).verdict;
  assert.equal(verdict('current', 'current', [['peer0', 50]]), 'clear');
  assert.equal(verdict('stale', 'current', [['peer0', 50]]), 'lost');
  assert.equal(verdict('current', 'stale', [['peer0', 50]]), 'lost', 'its last readings were fine, but they are old');
  assert.equal(verdict('current', 'unavailable'), 'lost', 'it never answered');
  assert.equal(verdict('current', 'pending'), 'waiting');
  assert.equal(verdict('paused', 'paused', [['peer0', 50]]), 'waiting');
  assert.equal(verdict('current', 'current', [['peer0', null]]), 'partial');
  const off = alertPage(dashboard(peers.slice(0, 1), false));
  assert.equal(off([['local', 40]], [stateOf(local, 'current'), stateOf(peers[0], 'stale')], 1000).verdict, 'clear', 'a peer that is switched off is not monitored');
});

test('only a reading with a band can keep the all-clear away by having no value', () => {
  // An idle virtual adapter always reports a utilization of "NaN %". It could never raise an alarm.
  const sensors = [{id:'/nic/a/load/1', cls:'nic', type:'Load', text:'Network Utilization', raw:null},
    {id:'/amdcpu/0/temperature/2', cls:'cpu', type:'Temperature', text:'CPU', raw:40}].map(s => ({...s, status:S.statusOf(s, {})}));
  const assess = list => S.assessAlerts(null, {sensors:list, dashboard:dashboard([]), states:[stateOf(local, 'current')], now:0});
  assert.equal(assess(sensors).verdict, 'clear');
  assert.equal(S.isMonitored(sensors[0]), false);
  assert.equal(S.isMonitored({...sensors[1], raw:null, status:'off'}), true);
  assert.equal(S.isMonitored({id:'/nvme/0/level/1', cls:'nvme', type:'Level', text:'Life', raw:null}), true);
  assert.equal(S.isMonitored({id:'/nvme/0/temperature/11', cls:'nvme', type:'Temperature', text:'Critical Temperature', raw:null}), false, 'a limit is no reading');
});

test('an alarm without a new value stays open, and one missed poll is not worth a word', () => {
  const page = alertPage(dashboard([])), states = at => [stateOf(local, 'current', {lastSuccess:at})];
  page([['local', 99], ['local', 40, '3']], states(1000), 1000);
  const missed = page([['local', null], ['local', 40, '3']], states(2000), 2000);
  assert.deepEqual(missed, {verdict:'partial', said:'', missing:1, alarms:[], held:[['SND-DESK CPU', '99 °C', 1000, 'no reading']]});
  assert.equal(page([['local', 99], ['local', 40, '3']], states(3000), 3000).said, '', 'and neither is its return');
  // The whole sensor can disappear, for example when a device drops off its bus.
  page([['local', 40, '3']], states(4000), 4000);
  const silent = page([['local', 40, '3']], states(14000), 14000);
  assert.deepEqual(silent, {verdict:'partial', said:'No reading from SND-DESK CPU.', missing:1, alarms:[], held:[['SND-DESK CPU', '99 °C', 3000, 'no reading']]});
  assert.equal(page([['local', 40, '3']], states(15000), 15000).said, '', 'said once');
  assert.deepEqual(page([['local', 50], ['local', 40, '3']], states(16000), 16000),
    {verdict:'clear', said:'Studio telemetry alerts cleared.', missing:0, alarms:[], held:[]});
});

test('pausing does not turn the last alarm of a lost machine into a current one', () => {
  const page = alertPage(dashboard(peers.slice(0, 1))), readings = [['local', 40], ['peer0', 99]];
  const states = (own, peer) => [stateOf(local, own), stateOf(peers[0], peer, {error:peer === 'current' ? null : 'HTTP 503'})];
  page(readings, states('current', 'current'), 1000);
  const lost = page(readings, states('current', 'stale'), 2000);
  assert.deepEqual(page(readings, states('paused', 'paused'), 3000), {...lost, said:''});
  assert.deepEqual(page(readings, states('current', 'stale'), 4000), {...lost, said:''}, 'nor is the loss announced again');
});

test('an alert that clears elsewhere does not speak for the machine without contact', () => {
  const page = alertPage(dashboard(peers.slice(0, 1))), states = peer => [stateOf(local, 'current'), stateOf(peers[0], peer)];
  page([['local', 99], ['peer0', 90]], states('current'), 1000);
  assert.deepEqual(page([['local', 99], ['peer0', 90]], states('stale'), 2000).alarms, ['SND-DESK CPU']);
  const own = page([['local', 40], ['peer0', 90]], states('stale'), 3000);
  assert.equal(own.said, 'Studio telemetry alerts cleared. Still no contact with Peer 0.');
  assert.equal(own.verdict, 'lost');
  assert.equal(own.held.length, 1);
});

test('hiding a reading or removing its machine drops the alarm without calling it cleared', () => {
  const cfg = dashboard(peers.slice(0, 1)), states = peer => [stateOf(local, 'current'), stateOf(peers[0], peer)];
  const readings = [['local', 40], ['peer0', 99]], id = 'fleet:peer0|' + RAW_ID;
  for (const [name, list, next] of [['hidden', readings, S.normalizeDashboardState({...cfg, hiddenSensorIds:[id]})],
    ['removed', readings.slice(0, 1), dashboard([])], ['switched off', readings.slice(0, 1), dashboard(peers.slice(0, 1), false)]]) {
    for (const contact of ['current', 'stale']) {
      const page = alertPage(cfg);
      page(readings, states('current'), 1000);
      page(readings, states(contact), 2000);
      const after = page(list, name === 'hidden' ? states('current') : [stateOf(local, 'current')], 3000, next);
      assert.deepEqual([after.alarms, after.held, after.verdict, /cleared/.test(after.said)], [[], [], 'clear', false], `${name}, ${contact}`);
    }
  }
});

test('machine labels come from the host for local and the configured label for peers', () => {
  const cfg = dashboard(peers.slice(0, 2));
  assert.equal(S.machineLabel('local', cfg, 'SND-DESK'), 'SND-DESK');
  assert.equal(S.machineLabel({id:'/x', sourceLabel:'Local'}, cfg, null), 'Local');
  assert.equal(S.machineLabel({id:'/x'}, cfg, '  '), 'Local');
  assert.equal(S.machineLabel({id:'fleet:peer1|/x'}, cfg, 'SND-DESK'), 'Peer 1');
  assert.equal(S.machineLabel('peer1', cfg), 'Peer 1');
  assert.equal(S.machineLabel({id:'fleet:gone|/x', sourceLabel:'Old'}, cfg), 'Old');
  assert.equal(S.machineLabel('gone', cfg), 'gone');
  const flat = S.flatten(peerFixture.Children[0], peers[0]);
  assert.equal(S.machineLabel(flat[0], cfg), 'Peer 0');
  assert.equal(S.machineLabel(flat[0], dashboard([{...peers[0], label:'Renamed'}])), 'Renamed', 'renames keep the key');
});

test('fleet summary counts peers by status only while the fleet is enabled', () => {
  const states = [stateOf(local, 'current'), stateOf(peers[0], 'current'), stateOf(peers[1], 'stale'),
    stateOf(peers[2], 'unavailable'), stateOf(peers[3], 'pending'), stateOf(peers[4], 'paused')];
  const five = peers.slice(0, 5);
  const summary = S.fleetSummary(dashboard(five), states);
  assert.equal(summary.text, '5 peers · 1 current · 1 stale · 1 unavailable · 1 connecting · 1 paused');
  assert.equal(S.fleetSummary(dashboard(five, false), states).text, '');
  assert.equal(S.fleetSummary(dashboard([]), states).text, '');
  assert.equal(S.fleetSummary(dashboard(peers.slice(0, 1)), []).text, '1 peer · 1 connecting');
  assert.equal(S.fleetSummary(dashboard(peers.slice(0, 1)), states).text, '1 peer · 1 current');
});

test('panels and adapters group by machine before hardware class and carry the source key', () => {
  S.resetTelemetryCaches();
  const runtime = {dashboard:dashboard(peers.slice(0, 1))};
  S.ingestSourceTelemetry(runtime, local, fixture, {generation:1, completedAt:1});
  S.ingestSourceTelemetry(runtime, peers[0], peerFixture, {generation:1, completedAt:2});
  const sensors = S.composeSensors(runtime, runtime.dashboard);
  S.trackSensorMotion(sensors);
  const items = S.buildPanelItems(sensors, runtime.dashboard);
  const hardware = items.filter(item => !item.net);
  const firstPeer = hardware.findIndex(item => item.sourceKey === 'peer0');
  assert.ok(firstPeer > 0);
  assert.ok(hardware.slice(0, firstPeer).every(item => item.sourceKey === 'local'));
  assert.ok(hardware.slice(firstPeer).every(item => item.sourceKey === 'peer0'));
  const order = ['cpu','gpu','igpu','mem','dimm','nvme','disk','mb','other'];
  const peerClasses = hardware.slice(firstPeer).map(item => order.indexOf(item.ss[0].cls));
  assert.deepEqual(peerClasses, peerClasses.slice().sort((a, b) => a - b), 'class order holds within a machine');
  items.filter(item => item.net).forEach(item => assert.ok(['local', 'peer0'].includes(item.sourceKey)));
  const found = S.findSensors(sensors, runtime.dashboard, {query:'peer 0', limit:Infinity});
  assert.ok(found.matched > 0);
  assert.ok(found.groups.every(group => group.sourceKey === 'peer0' && group.machine === 'Peer 0'));
  const machines = S.findSensors(sensors, runtime.dashboard, {limit:Infinity}).groups.map(group => group.sourceKey);
  assert.deepEqual([...new Set(machines)], ['local', 'peer0']);
  assert.equal(machines.lastIndexOf('local') < machines.indexOf('peer0'), true, 'machines stay together, local first');
});

test('finder groups expose the machine for search and labelling without changing local identities', () => {
  const sensors = S.flatten(fixture.Children[0]);
  const {groups} = S.findSensors(sensors, S.defaultDashboardState(), {limit:Infinity});
  assert.ok(groups.length > 0);
  assert.ok(groups.every(group => group.sourceKey === 'local' && group.machine === ''));
  assert.deepEqual(groups.flatMap(group => group.rows.map(row => row.id)).sort(), sensors.map(s => s.id).sort());
});

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const Nav = require('../web/navigation.js');
const model = require('../web/model.js');
const Workspace = require('../web/workspace.js');

const fixture = JSON.parse(fs.readFileSync(path.join(__dirname, 'fixture.data.json'), 'utf8'));
const nic = (n, raw) => ({id:`/nic/%7B${n}%7D/throughput/8`, hwid:`/nic/%7B${n}%7D`, hw:'Ethernet', cls:'nic',
  type:'Throughput', text:'Download Speed', raw, value:raw + ' KB/s'});

test('every view has one address and keeps its stored value', () => {
  assert.deepEqual(Nav.VIEWS.map(view => [view.id, Nav.formatAddress(view.id)]),
    [['standard', '#standard'], ['cardTruth', '#studio'], ['workspace', '#workspace']]);
  const S = model.create();
  Nav.VIEWS.forEach(view => {
    assert.equal(S.normalizeViewTheme(view.id), view.id);
    assert.deepEqual(Nav.parseAddress(Nav.formatAddress(view.id)), {view:view.id, section:null});
    assert.deepEqual(Nav.parseAddress(Nav.formatAddress(view.id, 'a/b c%')), {view:view.id, section:'a/b c%'});
  });
});

test('addresses that name no view or no readable section never throw', () => {
  ['', '#', '#nope', '#nope/cpu', '#cardTruth', undefined, null, 7].forEach(hash => assert.equal(Nav.parseAddress(hash), null));
  assert.deepEqual(Nav.parseAddress('#STANDARD/cpu'), {view:'standard', section:'cpu'});
  ['#standard/', '#standard/%E0%A4%A', '#standard/' + 'x'.repeat(201)].forEach(hash =>
    assert.deepEqual(Nav.parseAddress(hash), {view:'standard', section:null}));
  assert.equal(Nav.formatAddress('junk'), '#standard');
});

test('Standard lists each hardware group that has panels, in page order, with devices and alarms', () => {
  const S = model.create();
  const sensors = S.flatten(fixture.Children[0]).concat([nic('A', 5), nic('B', 9)]);
  const items = S.buildPanelItems(S.visibleSensors(sensors, S.defaultDashboardState()), S.defaultDashboardState());
  const sections = Nav.standardSections({items, alarmsOf:() => []});
  assert.deepEqual(sections.map(section => section.id).slice(0, 2), ['key-readings', 'cpu']);

  // Every panel belongs to exactly one listed group, and no group is empty.
  assert.equal(sections.reduce((sum, section) => sum + section.count, 0), items.length);
  assert.ok(sections.slice(1).every(section => section.count > 0));
  assert.equal(sections.find(section => section.id === 'network').count, 2);

  // The links follow the panels' own order.
  const pageOrder = [...new Set(items.map(item => Nav.groupOf(item.ss[0].cls)))];
  assert.deepEqual(sections.slice(1).map(section => section.id), pageOrder);
  assert.equal(Nav.standardSections({pinned:true, items})[0].id, 'pinned');
  assert.deepEqual(Nav.standardSections().map(section => section.id), ['key-readings']);
});

test('a group shows its worst current alarm, also in its name', () => {
  const items = [{ss:[{cls:'nvme'}], alarms:['warn']}, {ss:[{cls:'disk'}], alarms:['crit', 'warn']}, {ss:[{cls:'cpu'}], alarms:[]}];
  const sections = Nav.standardSections({items, alarmsOf:item => item.alarms.map(status => ({status}))});
  const storage = sections.find(section => section.id === 'storage');
  assert.equal(storage.status, 'crit');
  assert.equal(Nav.sectionName(storage), 'Storage, 2 devices, critical reading');
  assert.equal(Nav.sectionName(sections.find(section => section.id === 'cpu')), 'CPU');
});

test('an unknown sensor class still has a group', () => {
  assert.equal(Nav.groupOf('something-new'), 'other');
});

test('Studio lists only sections that are switched on; Workspace lists profiles', () => {
  assert.deepEqual(Nav.studioSections({systems:true}).map(section => section.id), ['focus', 'systems']);
  assert.deepEqual(Nav.studioSections().map(section => section.id), ['focus']);
  const state = Workspace.createDefaults();
  const sections = Nav.profileSections(state.profiles, state.activeProfileId);
  assert.deepEqual(sections.map(section => section.label), state.profiles.map(profile => profile.name));
  assert.equal(sections.filter(section => section.current).length, 1);
  sections.forEach(section => assert.equal(Nav.parseAddress(Nav.formatAddress('workspace', section.id)).section, section.id));
  assert.deepEqual(Nav.profileSections(null), []);
});

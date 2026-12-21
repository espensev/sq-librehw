// Views, sections, and addresses of the dashboard. No DOM and no storage.
(function (root, factory) {
  'use strict';
  const api = factory();
  if (root) root.SQNavigation = api;
  if (typeof module === 'object' && module.exports) module.exports = api;
})(typeof window !== 'undefined' ? window : globalThis, function () {
  'use strict';
  const freeze = list => Object.freeze(list.map(item => Object.freeze(item)));
  // `id` is the stored viewTheme value. `route` is what the address shows.
  const VIEWS = freeze([
    {id:'standard', route:'standard', label:'Standard'},
    {id:'cardTruth', route:'studio', label:'Studio'},
    {id:'workspace', route:'workspace', label:'Workspace'}
  ]);
  // Hardware groups of the Standard view, in the order their panels appear.
  const GROUPS = freeze([
    {id:'cpu', label:'CPU', classes:['cpu']},
    {id:'gpu', label:'GPU', classes:['gpu', 'igpu']},
    {id:'memory', label:'Memory', classes:['mem', 'dimm']},
    {id:'storage', label:'Storage', classes:['nvme', 'disk']},
    {id:'motherboard', label:'Motherboard', classes:['mb']},
    {id:'power-supply', label:'Power supply', classes:['psu']},
    {id:'other', label:'Other', classes:['other']},
    {id:'network', label:'Network', classes:['nic']}
  ]);
  const SECTION_LIMIT = 200;
  const STATUS_RANK = {warn:1, crit:2};

  function viewOf(id) {
    return VIEWS.find(view => view.id === id) || VIEWS[0];
  }
  function groupOf(sensorClass) {
    return (GROUPS.find(group => group.classes.includes(sensorClass)) || GROUPS.find(group => group.id === 'other')).id;
  }
  // Returns {view, section}, or null when the address names no view. A section that cannot be read is dropped.
  function parseAddress(hash) {
    if (typeof hash !== 'string') return null;
    const text = hash.replace(/^#/, '');
    const cut = text.indexOf('/');
    const route = (cut < 0 ? text : text.slice(0, cut)).toLowerCase();
    const view = VIEWS.find(item => item.route === route);
    if (!view) return null;
    let section = null;
    if (cut >= 0) {
      try { section = decodeURIComponent(text.slice(cut + 1)); } catch { section = null; }
      if (!section || section.length > SECTION_LIMIT) section = null;
    }
    return {view:view.id, section};
  }
  function formatAddress(viewId, section) {
    return '#' + viewOf(viewId).route + (section ? '/' + encodeURIComponent(section) : '');
  }
  function worstOf(statuses) {
    return statuses.reduce((worst, status) =>
      (STATUS_RANK[status] || 0) > (STATUS_RANK[worst] || 0) ? status : worst, null);
  }
  // `items` are the hardware panels on the page. `alarmsOf` returns the readings of a panel that are over their band now.
  function standardSections({pinned = false, items = [], alarmsOf = () => []} = {}) {
    const sections = [];
    if (pinned) sections.push({id:'pinned', label:'Pinned', count:0, status:null});
    sections.push({id:'key-readings', label:'Key readings', count:0, status:null});
    GROUPS.forEach(group => {
      const own = items.filter(item => groupOf(item.ss[0].cls) === group.id);
      if (!own.length) return;
      sections.push({id:group.id, label:group.label, count:own.length,
        status:worstOf(own.flatMap(item => alarmsOf(item).map(sensor => sensor.status)))});
    });
    return sections;
  }
  function studioSections({systems = false, network = false} = {}) {
    return [{id:'focus', label:'Focus', on:true}, {id:'systems', label:'Systems', on:systems}, {id:'network', label:'Network', on:network}]
      .filter(section => section.on).map(({id, label}) => ({id, label, count:0, status:null}));
  }
  function profileSections(profiles, activeId) {
    return (Array.isArray(profiles) ? profiles : []).map(profile =>
      ({id:profile.id, label:profile.name, count:0, status:null, current:profile.id === activeId}));
  }
  // What a screen reader says for a link whose count and status are shown as a number and a mark.
  function sectionName(section) {
    return [section.label, section.count > 1 ? section.count + ' devices' : '',
      section.status === 'crit' ? 'critical reading' : section.status === 'warn' ? 'reading to watch' : '']
      .filter(Boolean).join(', ');
  }
  return Object.freeze({VIEWS, GROUPS, viewOf, groupOf, parseAddress, formatAddress,
    standardSections, studioSections, profileSections, sectionName});
});

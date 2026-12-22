// Drives the real dashboard page in an installed Chromium browser: operates every control,
// follows every link, and fails on any page error. The Node suites never run the page, so a
// control can break without them noticing.
//
//   node tests/browser-check.mjs                    recorded readings, made to change
//   node tests/browser-check.mjs http://host:port/  a page that is already served
//
// SQ_BROWSER can name the browser. The check uses a new browser profile, sends only GET
// requests, and removes the profile afterwards. --shots <folder> also saves pictures, and
// --only updates,finder runs just those parts.
import { spawn } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const { createFixtureServer } = createRequire(import.meta.url)('./serve-fixture.cjs');
const args = process.argv.slice(2);
const option = name => { const at = args.indexOf(name); return at >= 0 ? args.splice(at, 2)[1] : null; };
const shots = option('--shots'), only = option('--only')?.split(',');
if (shots) mkdirSync(shots, {recursive:true});
const sleep = ms => new Promise(done => setTimeout(done, ms));
const HOT = '/nvme/1/temperature/0', PER_CORE = '/amdcpu/0/load/5', FIXED = '/lpc/nct6701d/0/temperature/5', CPU = '/amdcpu/0';

function findBrowser() {
  const roots = [process.env.ProgramFiles, process.env['ProgramFiles(x86)'], process.env.LOCALAPPDATA].filter(Boolean);
  const found = [process.env.SQ_BROWSER,
    ...roots.flatMap(root => ['Microsoft/Edge/Application/msedge.exe', 'Google/Chrome/Application/chrome.exe'].map(name => join(root, name))),
    '/usr/bin/chromium', '/usr/bin/chromium-browser', '/usr/bin/google-chrome', '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'
  ].filter(Boolean).find(path => existsSync(path));
  if (!found) throw new Error('No Chromium browser found. Set SQ_BROWSER to its path.');
  return found;
}
// Changes a few readings on every request, as real hardware does, and puts one drive over its band.
function changeReadings(data, sample) {
  (function walk(node) {
    const set = value => { node.RawValue = value; node.Value = String(node.Value).replace(/^[-\d.,]+/, value.toFixed(1)); };
    if (node.SensorId === HOT) set(95 + sample % 2);
    else if (/^\/amdcpu\/0\/(load|temperature)\//.test(node.SensorId) && Number.isFinite(node.RawValue)) set(20 + (sample * 7) % 40);
    else if (/^\/nic\/%7B260FD2B9.*\/throughput\//.test(node.SensorId)) set(100 * sample);
    (node.Children || []).forEach(walk);
  })(data);
  return data;
}
async function openBrowser() {
  const profile = mkdtempSync(join(tmpdir(), 'sq-dashboard-check-'));
  const child = spawn(findBrowser(), ['--headless=new', '--remote-debugging-port=0', `--user-data-dir=${profile}`, '--no-first-run',
    '--no-default-browser-check', '--disable-sync', '--disable-extensions', '--disable-background-networking', '--disable-component-update',
    '--disable-background-timer-throttling', '--disable-backgrounding-occluded-windows', '--disable-renderer-backgrounding', 'about:blank'], {stdio:'ignore'});
  // Also when the check is interrupted or its output is cut off, or the hidden browser would keep running.
  // The program started here can hand over to another process and end, so the browser is stopped by its own id.
  let running = 0;
  for (const signal of ['SIGINT', 'SIGTERM', 'SIGHUP']) process.once(signal, () => process.exit(1));
  process.once('exit', () => {
    child.kill();
    try { if (running) process.kill(running); } catch { }
    // The browser can hold a file for a moment longer. A profile left behind must not lose the result.
    try { rmSync(profile, {recursive:true, force:true, maxRetries:25, retryDelay:200}); }
    catch (error) { console.log(`The browser profile stayed at ${profile} (${error.code})`); }
  });
  const portFile = join(profile, 'DevToolsActivePort');
  for (let i = 0; i < 150 && !existsSync(portFile); i++) await sleep(100);
  await sleep(150);
  const [port, path] = readFileSync(portFile, 'utf8').split('\n').map(line => line.trim());
  const browser = await connect(`ws://127.0.0.1:${port}${path}`);
  running = (await browser.send('SystemInfo.getProcessInfo')).processInfo.find(({type}) => type === 'browser').id;
  return {
    // A page with its own storage, so parts of the check cannot disturb each other.
    page:async () => {
      const {browserContextId} = await browser.send('Target.createBrowserContext');
      const {targetId} = await browser.send('Target.createTarget', {url:'about:blank', browserContextId, newWindow:true});
      return openPage(await connect(`ws://127.0.0.1:${port}/devtools/page/${targetId}`));
    },
    close:async () => {
      try { await browser.send('Browser.close'); running = 0; } catch { }
      await sleep(500);
    }
  };
}
async function connect(url) {
  const socket = new WebSocket(url), waiting = new Map(), handlers = new Map(), errors = [];
  let id = 0;
  await new Promise((open, fail) => { socket.onopen = open; socket.onerror = fail; });
  socket.onmessage = message => {
    const data = JSON.parse(message.data), call = waiting.get(data.id);
    if (call) { waiting.delete(data.id); data.error ? call.fail(new Error(data.error.message)) : call.done(data.result); }
    handlers.get(data.method)?.(data.params);
    if (data.method === 'Runtime.exceptionThrown') errors.push((data.params.exceptionDetails.exception?.description || data.params.exceptionDetails.text).split('\n').slice(0, 2).join(' '));
    if (data.method === 'Runtime.consoleAPICalled' && data.params.type === 'error') errors.push(data.params.args.map(arg => arg.description || arg.value).join(' '));
  };
  return {errors, on:(method, handler) => handlers.set(method, handler), send:(method, params = {}) => new Promise((done, fail) => { waiting.set(++id, {done, fail}); socket.send(JSON.stringify({id, method, params})); })};
}
async function openPage({errors, on, send}) {
  await send('Page.enable'); await send('Runtime.enable'); await send('Emulation.setFocusEmulationEnabled', {enabled:true});
  const run = async code => {
    const result = await send('Runtime.evaluate', {expression:`(async()=>{const $=s=>document.querySelector(s),$$=s=>[...document.querySelectorAll(s)],` +
      `saved=()=>JSON.parse(localStorage.getItem('sq.dashboard.v1')||'{}'),wait=ms=>new Promise(r=>setTimeout(r,ms));${code}})()`, awaitPromise:true, returnByValue:true, userGesture:true});
    if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description || result.exceptionDetails.text);
    return result.result.value;
  };
  // Waits for the first painted reading. Workspace lists its profiles before any reading arrives.
  const ready = `for(let i=0;i<600&&(window.__old||document.title==='SQ Telemetry Console'||!$('#sectionLinks')?.children.length);i++) await wait(50); await wait(60);`;
  const b = {errors, on, send, run,
    // Whether the page reaches a state, given as an expression, within some seconds.
    until:(state, seconds = 6) => run(`for(let i=0;i<${seconds * 20};i++){if(${state}) return true; await wait(50);} return false`),
    pointer:(x, y) => send('Input.dispatchMouseEvent', {type:'mouseMoved', x, y}),
    button:(type, x, y) => send('Input.dispatchMouseEvent', {type, x, y, button:'left', clickCount:1}),
    media:(name, value) => send('Emulation.setEmulatedMedia', {features:value ? [{name, value}] : []}),
    online:async on => { await send('Network.enable'); await send('Network.emulateNetworkConditions', {offline:!on, latency:0, downloadThroughput:-1, uploadThroughput:-1}); },
    // Waits until the page has received new readings this many times.
    fresh:(times = 2) => run(`for(let n=0;n<${times};n++){const was=$('#freshtxt').textContent; for(let i=0;i<200&&$('#freshtxt').textContent===was;i++) await wait(50);} await wait(80)`),
    tap:async (x, y) => { for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased'])
      await send('Input.dispatchMouseEvent', {type, x, y, button:type === 'mouseMoved' ? 'none' : 'left', clickCount:1}); await sleep(80); },
    size:async (width, height) => { await send('Emulation.setDeviceMetricsOverride', {width, height, deviceScaleFactor:1, mobile:false}); await sleep(120); },
    goto:async address => { await send('Page.navigate', {url:'about:blank'}); await send('Page.navigate', {url:base + address}); await run(ready); },
    reload:async () => { await run('window.__old=true'); await send('Page.reload'); await sleep(100); await run(ready); },
    key:async (key, text) => { for (const type of [text ? 'keyDown' : 'rawKeyDown', 'keyUp']) await send('Input.dispatchKeyEvent', {type, key, code:key,
      windowsVirtualKeyCode:{Escape:27, Enter:13, Tab:9, ArrowDown:40, ArrowUp:38}[key] || 0, ...(text && type === 'keyDown' ? {text} : {})}); await sleep(50); },
    shot:async name => { if (shots) writeFileSync(join(shots, name + '.png'), Buffer.from((await send('Page.captureScreenshot', {format:'png'})).data, 'base64')); },
    at:() => run(`return {hash:location.hash, view:document.documentElement.dataset.viewTheme, y:Math.round(scrollY), title:document.title,
      current:$('#viewTheme a[aria-current]').dataset.view, shown:$$('main').filter(m=>!m.hidden).map(m=>m.id).join()}`),
    open:async view => { await run(`$('#viewTheme a[data-view="${view}"]').click(); await wait(60);`); },
    set:(id, value, event = 'change') => run(`const e=$('#${id}'); e.value=${JSON.stringify(value)}; e.dispatchEvent(new Event('${event}',{bubbles:true}))`),
    // True when the focused element's panel or section starts just below the bars that stay in place.
    arrived:() => run(`for(let i=0,still=0,y=scrollY;i<60&&still<4;i++){await wait(50);still=y===scrollY?still+1:0;y=scrollY;}
      const pinned=Math.max(0,...$$('.topbar,.section-bar').filter(e=>getComputedStyle(e).position==='sticky').map(e=>e.offsetHeight));
      const el=document.activeElement, host=el.closest('.row,.panel,section'), top=host.getBoundingClientRect().top, end=Math.ceil(scrollY+innerHeight)>=document.documentElement.scrollHeight-2;
      return {ok:(top>=pinned-1&&top<pinned+40)||(end&&top>=pinned-1&&top<innerHeight), top:Math.round(top), pinned, focus:el.tagName+'.'+el.className, text:host.textContent.trim().slice(0,40)}`)};
  return b;
}

let failed = 0, passed = 0;
function check(name, ok, detail = '') {
  ok ? passed++ : failed++;
  if (!ok || process.env.SQ_VERBOSE) console.log(`${ok ? 'ok  ' : 'FAIL'}  ${name}${ok ? '' : '  ' + (typeof detail === 'string' ? detail : JSON.stringify(detail))}`);
}

const server = args[0] ? null : createFixtureServer({transform:changeReadings});
const base = args[0] || await new Promise(done => server.listen(0, '127.0.0.1', () => done(`http://127.0.0.1:${server.address().port}/`)));
const ROUTES = [['standard', '#standard', 'standardView', 'Standard'], ['cardTruth', '#studio', 'studioView', 'Studio'], ['workspace', '#workspace', 'workspaceView', 'Workspace']];
const layout = [];

const parts = {
  // Every control changes its setting, and the setting survives a reload.
  async settings(b) {
    for (const [id, event, value, want = value] of [['rate', 'input', '5', 5], ['studioAccent', 'change', 'plum'], ['studioCanvas', 'change', 'plain'],
      ['studioCanvasOpacity', 'input', '20', 20], ['studioDensity', 'change', 'compact'], ['studioFocusLayout', 'change', 'grid'],
      ['studioFocusCount', 'change', '12', 12], ['workspaceDensity', 'change', 'compact']]) {
      await b.set(id, value, event);
      const got = await b.run(`return saved().${id}`);
      check(`${id} saves`, got === want, got);
    }
    for (const id of ['studioShowSparklines', 'studioShowSystems', 'studioShowNetwork']) {
      await b.run(`$('#${id}').click()`);
      check(`${id} saves`, await b.run(`return saved().${id}`) === false);
    }
    await b.run(`$('#theme').click(); $('#graphs').click(); $('#pause').click()`);
    check('theme, graphs, and pause save', await b.run(`const s=saved(); return s.theme==='light'&&s.graphsEnabled&&s.paused`));
    await b.reload();
    check('settings survive a reload and are painted', await b.run(`return $('#rate').value==='5'&&$('#studioAccent').value==='plum'&&$('#workspaceDensity').value==='compact'
      &&document.documentElement.dataset.theme==='light'&&$('#graphs').textContent==='On'&&$('#pause').textContent==='Resume'&&$('#ratev').textContent==='5s'`));
    await b.run(`$('#studioReset').click()`);
    check('Studio settings reset', await b.run(`const s=saved(); return s.studioAccent==='coral'&&s.studioFocusCount===6&&s.studioShowNetwork`));
    await b.set('dashContext', 'gaming');
    check('the layout switches', await b.run(`return JSON.parse(localStorage.getItem('sq.dashboard.contexts.v1')).active`) === 'gaming');

    await b.run(`$('#settingsSummary').click(); $('#toolbarCollapse').click()`);
    check('Hide toolbar removes both bars and leaves a way back', await b.run(`return $('.topbar').getClientRects().length===0&&document.activeElement.id==='toolbarRestore'`));
    await b.key('/', '/');
    check('/ also works with the toolbar hidden', await b.run(`return $('#sensorsMenu').open&&document.activeElement.id==='sensorsSearch'&&document.activeElement.getClientRects().length>0`));
    await b.key('Escape'); await sleep(80);
    check('and the toolbar hides again afterwards', await b.run(`return $('.topbar').getClientRects().length===0&&saved().toolbarCollapsed&&document.activeElement.id==='toolbarRestore'`), await b.run(`return document.activeElement.id`));
    const middle = await b.run(`const rows=$$('#panels .row').filter(r=>r.getClientRects().length); return rows[Math.floor(rows.length/2)].dataset.sid`);
    await b.key('/', '/'); await b.set('sensorsSearch', middle, 'input'); await b.key('Enter', '\r');
    const found = await b.arrived();
    check('a sensor found with the toolbar hidden is reached', found.ok && found.pinned === 0, found);
    await b.run(`$('#toolbarRestore').click()`);
    check('Show toolbar brings it back for good', await b.run(`return $('.topbar').getClientRects().length>0&&!saved().toolbarCollapsed`));
    await b.run(`$('#settingsSummary').click()`); await b.run(`$('#machinesSummary').click()`); await sleep(50);
    const menus = await b.run(`return $$('details.menu[open]').map(d=>d.id).join()`);
    check('only one menu is open at a time', menus === 'machinesMenu', menus);
    await b.run(`$('#fleetEnabled').focus()`); await b.key('Escape');
    check('Escape returns to the menu that was open', await b.run(`return document.activeElement.id==='machinesSummary'&&!$('details.menu[open]')`), await b.run('return document.activeElement.id'));

  },

  // Names, ranges, order, and the machine list work as they did before the page was rearranged.
  async arrange(b) {
    const id = await b.run(`const row=$$('#panels .row').find(r=>r.getClientRects().length); row.click(); await wait(100); return row.dataset.sid`);
    await b.run(`const input=$('#panels .rowxp .alias-input'); input.value='Renamed reading'; input.dispatchEvent(new Event('change',{bubbles:true})); await wait(100)`);
    check('a name typed for a sensor is saved and shown', await b.run(`return saved().sensorAliases['${id}']==='Renamed reading'&&$('#panels .row[data-sid="${id}"] .rn').textContent.startsWith('Renamed reading')`));
    await b.run(`const card=$('#panels .rowxp'); card.querySelector('.ov-max').value='90'; card.querySelector('.ov-min').value='10'; card.querySelector('[data-act="set-range"]').click(); await wait(100)`);
    check('a range typed for a sensor is saved', await b.run(`const o=saved().rangeOverrides['${id}']; return !!o&&o.max===90&&o.min===10`), await b.run(`return saved().rangeOverrides`));
    const panels = await b.run(`const keys=()=>$$('#panels .panel').map(p=>p.dataset.key), before=keys(); $('#panels .panel [data-mv="down"]').click(); await wait(100); return {before, after:keys(), saved:saved().panelOrder}`);
    check('a panel moves down and the order is saved', panels.after[0] === panels.before[1] && panels.after[1] === panels.before[0] && panels.saved[1] === panels.before[0], panels);
    const rows = await b.run(`const groups=()=>$$('#panels div[data-row-group]:not(.row)'), ids=g=>[...g.querySelectorAll(':scope>.row')].map(r=>r.dataset.sid);
      const group=groups().find(g=>g.getClientRects().length&&g.querySelectorAll(':scope>.row').length>1), key=group.dataset.rowGroup, before=ids(group);
      group.querySelector(':scope>.row [data-act="row-down"]').click(); await wait(100);
      return {before, after:ids(groups().find(g=>g.dataset.rowGroup===key)), saved:saved().rowOrder[key]}`);
    check('a reading moves down and the order is saved', rows.after[0] === rows.before[1] && rows.after[1] === rows.before[0] && rows.saved?.[1] === rows.before[0], rows);
    const cards = await b.run(`const keys=()=>$$('#pfd .cell').map(c=>c.dataset.key), before=keys(); $('#pfd .cell').click(); await wait(100);
      const later=$('.xp-overlay [data-act="move-right"]'); later.focus(); later.click(); await wait(100);
      return {before, after:keys(), saved:saved().cardOrder, focus:document.activeElement.dataset.act}`);
    check('a card moves later, the order is saved, and the button keeps the focus', cards.after[0] === cards.before[1] && cards.after[1] === cards.before[0]
      && cards.saved?.[1] === cards.before[0] && cards.focus === 'move-right', cards);
    await b.key('Escape');
    const card = await b.run(`const r=$('#pfd .cell').getBoundingClientRect(); return {x:r.left+r.width/2, y:r.top+r.height/2}`);
    await b.pointer(card.x, card.y); await sleep(200);
    const drag = await b.run(`const r=$('#pfd .cell .grip').getBoundingClientRect(), to=$$('#pfd .cell')[2].getBoundingClientRect();
      return {x:r.left+r.width/2, y:r.top+r.height/2, toX:to.right-8, toY:to.top+to.height/2, before:$$('#pfd .cell').map(c=>c.dataset.key)}`);
    await b.button('mousePressed', drag.x, drag.y); await b.pointer(drag.toX, drag.toY); await b.button('mouseReleased', drag.toX, drag.toY); await sleep(100);
    const dropped = await b.run(`return {after:$$('#pfd .cell').map(c=>c.dataset.key), saved:saved().cardOrder}`);
    check('a card dragged with the mouse goes where it is dropped, and the order is saved', dropped.after[2] === drag.before[0] && dropped.after[0] === drag.before[1]
      && dropped.saved[2] === drag.before[0], {drag, dropped});
    await b.pointer(1, 1);
    await b.run(`window.confirm=()=>true; $('#machinesSummary').click(); await wait(60); $('#fleetEnabled').click(); $('#fleetAddLabel').value='Bench'; $('#fleetAddUrl').value='https://127.0.0.1:9'; $('#fleetAddForm').requestSubmit(); await wait(150)`);
    check('a machine can be added', await b.run(`const f=saved().fleet; return f.enabled&&f.sources.length===1&&f.sources[0].label==='Bench'&&$$('#machinesList [data-fleet-act="remove"]').length===1`), await b.run(`return saved().fleet`));
    await b.run(`$('#machinesList [data-fleet-act="remove"]').click(); await wait(150)`);
    check('and removed again', await b.run(`return saved().fleet.sources.length`) === 0, await b.run(`return saved().fleet`));
  },

  async addresses(b) {
    for (const [view, hash, main, label] of ROUTES) {
      await b.open(view);
      const now = await b.at();
      check(`${label} opens with one click`, now.view === view && now.current === view && now.hash === hash && now.shown === main && now.title.endsWith('· ' + label), now);
    }
    await b.run('history.back(); await wait(150)');
    check('Back returns to the previous view', (await b.at()).view === 'cardTruth', await b.at());
    await b.run('history.forward(); await wait(150)');
    check('Forward goes there again', (await b.at()).view === 'workspace', await b.at());
    await b.reload();
    check('a reload keeps the view', (await b.at()).view === 'workspace', await b.at());
    await b.open('standard');
    await b.run(`$('#sectionLinks a[data-section="storage"]').click()`); await b.arrived();
    await b.run('scrollBy(0,37); await wait(60)');
    const left = await b.at();
    await b.open('cardTruth'); await b.run('history.back(); await wait(200)');
    const back = await b.at();
    check('Back returns to the scroll position', Math.abs(back.y - left.y) <= 2 && back.hash === '#standard/storage', [left, back]);
    await b.reload();
    check('a reload keeps the scroll position', Math.abs((await b.at()).y - left.y) <= 2, [left, await b.at()]);
    for (const [hash, view, end] of [['#studio', 'cardTruth', '#studio'], ['#workspace/gaming', 'workspace', '#workspace/gaming'], ['#standard/memory', 'standard', '#standard/memory'],
      ['#standard/nothing', 'standard', '#standard'], ['#workspace/nothing', 'workspace', '#workspace'], ['#standard/%E0%A4%A', 'standard', '#standard'], ['#nope', 'standard', '#standard'], ['', 'standard', '#standard']]) {
      await b.goto(hash);
      const now = await b.at();
      check(`opening ${hash || 'no address'} shows ${end}`, now.view === view && now.hash === end, now);
    }
    await b.goto('#standard/memory');
    const fresh = await b.arrived();
    check('a section address opened fresh goes to its section', fresh.ok && (await b.at()).hash === '#standard/memory', fresh);
    await b.run(`location.hash='#standard/gpu'; await wait(60)`);
    const typed = await b.arrived();
    check('an address typed by hand works', typed.ok && (await b.at()).hash === '#standard/gpu', typed);
  },

  // Every section link arrives, on a desktop and on a phone.
  async sections(b) {
    for (const [width, height] of [[1600, 1000], [420, 900]]) {
      await b.size(width, height);
      for (const [view] of ROUTES.slice(0, 2)) {
        await b.open(view);
        for (const section of await b.run(`return $$('#sectionLinks a').map(a=>a.dataset.section)`)) {
          await b.run(`$('#sectionLinks a[data-section="${section}"]').click()`);
          const now = await b.arrived();
          check(`${width} px: ${view} › ${section}`, now.ok, now);
        }
      }
      for (const [view, , main] of ROUTES) {
        await b.open(view);
        check(`${width} px: ${view} fits the width`, await b.run(`return document.documentElement.scrollWidth<=innerWidth && $('#${main}').scrollWidth<=innerWidth`));
      }
    }
    await b.size(1600, 1000); await b.open('standard');
    if (!args[0]) check('a group shows its alarm', /critical/.test(await b.run(`return $('#sectionLinks a[data-section="storage"]').getAttribute('aria-label')`)));
    // Changing readings must not move what the user is looking at.
    const tops = [];
    for (let i = 0; i < 6; i++) { tops.push(await b.run(`return Math.round($('#hardwaresec').getBoundingClientRect().top+scrollY)`)); await sleep(1000); }
    check('the page holds still while readings change', new Set(tops).size === 1, tops);
    const height = () => b.run(`return document.documentElement.scrollHeight`), before = await height();
    const jumpy = await b.run(`const out=[]; for (const name of $$('#panels .panel .nm')) { name.focus({preventScroll:true}); if (document.documentElement.scrollHeight!==${before}) out.push(name.textContent); } document.activeElement.blur(); return out`);
    check('focus on a panel title does not move the page', jumpy.length === 0, jumpy);
    // Clicking a reading used to throw the page thousands of pixels away at the next update. Opening one can
    // also rebalance the columns and carry it off the screen, so rows at several depths cover every column.
    for (const [width, height] of [[420, 900], [1600, 1000]]) {
      await b.size(width, height);
      const places = [];
      for (const share of [.15, .45, .7, .85, .95]) {
        await b.pointer(1, 1);
        const start = await b.run(`const rows=$$('#panels .row').filter(r=>r.getClientRects().length), id=rows[Math.floor(rows.length*${share})].dataset.sid;
          const row=()=>$('#panels .row[data-sid="'+id+'"]'); row().scrollIntoView({block:'center'}); await wait(80);
          const name=row().querySelector('.rn').getBoundingClientRect();
          return {id, x:name.left+8, y:name.top+name.height/2, before:Math.round(row().getBoundingClientRect().top)}`);
        // New readings can replace a row at any time, so it is looked up again each time.
        const row = `$('#panels .row[data-sid="${start.id}"]')`, top = () => b.run(`return Math.round(${row}.getBoundingClientRect().top)`);
        await b.tap(start.x, start.y);
        const opened = await b.run(`return ${row}.getAttribute('aria-expanded')`), later = [await top()];
        for (let i = 0; i < 3; i++) { await sleep(700); later.push(await top()); }
        await b.tap(start.x, start.y);
        places.push({id:start.id, opened, before:start.before, later, shut:await b.run(`return ${row}.getAttribute('aria-expanded')`), closed:await top()});
      }
      check(`${width} px: a clicked reading stays where it is while readings change`,
        places.every(p => p.opened === 'true' && p.shut === 'false' && [...p.later, p.closed].every(top => Math.abs(top - p.before) <= 2)), places);
      await b.pointer(1, 1);
      const folds = await b.run(`const keys=$$('#panels .panel').map(p=>p.dataset.key), groups=$$('#panels .morebtn').map(m=>m.dataset.moreGroup), out=[];
        const targets=[.3,.6,.8].map(share=>'.panel[data-key="'+CSS.escape(keys[Math.floor(keys.length*share)])+'"] > .panel-head')
          .concat(groups.slice(0,3).map(g=>'.morebtn[data-more-group="'+CSS.escape(g)+'"]'));
        for (const target of targets) {
          const el=()=>$('#panels '+target), top=()=>Math.round(el().getBoundingClientRect().top);
          if (!el().getClientRects().length) continue;
          el().scrollIntoView({block:'center'}); await wait(80); const before=top(); el().click(); await wait(80);
          const after=top(); el().click(); await wait(80); out.push({target, before, after, again:top()});
        } return out;`);
      check(`${width} px: folding a panel or a per-core group leaves it where it is`,
        folds.length >= 4 && folds.every(f => Math.abs(f.after - f.before) <= 2 && Math.abs(f.again - f.before) <= 2), folds);
    }
    // A pointer resting on a reading must not change its size. The drag handle once pushed the value onto a
    // second line, and the columns rebalanced under the pointer.
    for (const [width, height] of [[420, 900], [1600, 1000]]) {
      await b.size(width, height);
      const rests = [];
      for (const share of [.2, .55, .9]) {
        await b.pointer(1, 1);
        const before = await b.run(`const rows=$$('#panels .row').filter(r=>r.getClientRects().length), id=rows[Math.floor(rows.length*${share})].dataset.sid;
          const row=()=>$('#panels .row[data-sid="'+id+'"]'); row().scrollIntoView({block:'center'}); await wait(80);
          const box=row().getBoundingClientRect(); return {id, x:box.left+box.width/2, y:box.top+box.height/2, height:box.height}`);
        await b.pointer(before.x, before.y); await sleep(150);
        const over = await b.run(`const row=$('#panels .row[data-sid="${before.id}"]');
          return {hovered:row.matches(':hover'), height:row.getBoundingClientRect().height}`);
        rests.push({id:before.id, over, before});
      }
      check(`${width} px: a pointer on a reading changes nothing's size`,
        rests.every(r => r.over.hovered && Math.abs(r.over.height - r.before.height) < 1), rests);
    }
    await b.pointer(1, 1);
    await b.size(420, 900);
    // Keyboard focus shows a row's actions, so drop any focus the steps above left behind.
    const actions = await b.run(`const shown=()=>$$('#panels .row-ctl').filter(e=>e.getClientRects().length).map(e=>{const row=e.closest('.row'); return row.dataset.sid+' expanded='+row.getAttribute('aria-expanded')+(row.matches(':focus-within')?' focus':'')+(row.matches(':hover')?' hover':'')}); document.activeElement.blur(); await wait(80); const before=shown(); $('#panels .row').click(); await wait(80); return {before, after:shown()}`);
    check('a phone shows row actions only for the tapped row', actions.before.length === 0 && actions.after.length === 1, actions);
    await b.run(`$('#panels .row').click()`);
    // The keyboard reaches the actions of a closed row, and keeps its place there while new readings rebuild it.
    const focused = () => b.run(`const a=document.activeElement, row=a.closest('.row'); return a.closest('.row-ctl')?'action '+a.dataset.act+' '+row.dataset.sid:a.matches('.row')?'row':a.tagName`);
    await b.run(`document.activeElement.blur(); $('#panels .panel .nm').focus()`);
    const stops = [];
    for (let i = 0; i < 12 && !String(stops.at(-1)).startsWith('action'); i++) { await b.key('Tab', '\t'); stops.push(await focused()); }
    // New readings rebuild the row. The mark goes with the old button, so the wait ends when they have.
    const rebuilt = await b.run(`document.activeElement.dataset.mark='1'; for(let i=0;i<150&&$('[data-mark]');i++) await wait(100); await wait(60); return !$('[data-mark]')`);
    const kept = await focused();
    check('Tab reaches a row action on a phone, and new readings leave the focus on it',
      rebuilt && String(stops.at(-1)).startsWith('action') && kept === stops.at(-1), {stops, rebuilt, kept});
    await b.run(`document.activeElement.blur()`); await b.size(1600, 1000);
    check('no card cuts off its text', await b.run(`return $$('#pfd .cell').every(c=>c.scrollHeight<=c.clientHeight+1)`), await b.run(`return $$('#pfd .cell').filter(c=>c.scrollHeight>c.clientHeight+1).map(c=>c.textContent.replace(/\\s+/g,' ').slice(0,60)+' '+c.scrollHeight+'>'+c.clientHeight)`));
  },

  async finder(b) {
    const search = text => b.set('sensorsSearch', text, 'input');
    await b.run(`$('.morebtn').click()`); await sleep(2300);
    check('a per-core group stays open while readings change', await b.run(`return $$('.extra.open').length===1&&$('.morebtn').getAttribute('aria-expanded')==='true'`));
    await b.run(`$('.morebtn').click(); $('#panelsToggle').click()`);
    check('Collapse all collapses every hardware panel', await b.run(`return $$('#panels .panel').every(p=>p.classList.contains('collapsed')&&p.querySelector('.nm').getAttribute('aria-expanded')==='false')&&$('#panelsToggle').textContent==='Expand all'`));
    await b.run(`$('#panels .panel .nm').focus()`); await b.key('Enter', '\r');
    check('a panel title opens its panel from the keyboard', await b.run(`return !$('#panels .panel').classList.contains('collapsed')`));

    await b.key('/', '/');
    check('/ opens the finder with the search focused', await b.run(`return $('#sensorsMenu').open&&document.activeElement.id==='sensorsSearch'`));
    const counts = await b.run(`return {text:$('#finderCount').textContent, rows:$$('.finder-row').length}`);
    check('the finder says how many sensors it leaves out', /^Showing 200 of \d+$/.test(counts.text) && counts.rows === 200, counts);
    await b.run(`$('#finderAll').click()`);
    const all = await b.run(`return {text:$('#finderCount').textContent, rows:$$('.finder-row').length}`);
    check('Show all lists every sensor', all.rows > 200 && all.text === `${all.rows} sensors`, all);
    // The list keeps the values it was made with, so it has to say so.
    const listed = () => b.run(`return {label:$('#finderAsOf').textContent, values:$$('.finder-value').map(e=>e.textContent).join(), selected:String(getSelection())}`);
    await b.run(`getSelection().selectAllChildren($('.finder-row code'))`);
    const snapshot = await listed(); await b.fresh();
    check('the finder calls its values a snapshot and leaves a selection alone', /^Snapshot: values as of \d/.test(snapshot.label) && snapshot.selected.startsWith('/') && JSON.stringify(await listed()) === JSON.stringify(snapshot), [snapshot.label, snapshot.selected]);
    await search('zzz');
    check('a search without matches says so', await b.run(`return $('#sensorsList').textContent.includes('No sensor matches')`));
    await sleep(2500); // new readings rebuild the panels behind the open finder
    await b.key('Escape');
    check('Escape closes the finder and gives the focus back', await b.run(`return !$('#sensorsMenu').open&&document.activeElement.classList.contains('nm')`), await b.run(`return document.activeElement.outerHTML.slice(0,90)`));
    const hot = await b.run(`return window.SQ&&(${JSON.stringify(HOT)})`);
    for (const [name, id] of [['a sensor in a collapsed panel', hot], ['a sensor in a per-core group', PER_CORE]]) {
      await b.open('workspace'); await b.run(`$('#sensorsSummary').click(); await wait(60)`);
      await search(id); await b.run(`$('#sensorsSearch').focus()`); await b.key('Enter');
      const now = await b.arrived();
      check(`the finder goes to ${name}`, await b.run(`const r=document.activeElement, t=r.getBoundingClientRect().top; return r.dataset.sid===${JSON.stringify(id)}&&r.getClientRects().length>0&&t>=90&&t<innerHeight&&document.documentElement.dataset.viewTheme==='standard'`), now);
      await sleep(1300);
      check(`${name} keeps the focus while readings change`, await b.run(`return document.activeElement.dataset.sid===${JSON.stringify(id)}`));
    }
    await b.run(`$('#sensorsSummary').click()`); await search(HOT);
    await b.run(`$('.finder-row [data-action="hide"]').click()`);
    check('a hidden sensor says so and can be shown again', await b.run(`return $('.finder-row .vis-chip').textContent==='hidden'&&document.activeElement.dataset.action!=='hide'&&!!$('.finder-row [data-action="show"]')`), await b.run(`return $('.finder-row').textContent`));
    await b.run(`$('[data-finder-filter="not-shown"]').click()`); await search('');
    check('Not shown lists the reasons', await b.run(`return $$('.finder-row').length>1&&$$('.finder-row').every(r=>r.querySelector('.vis-chip'))`));
    await b.run(`$('#finderResetHidden').click()`);
    check('hidden sensors come back together', await b.run(`return saved().hiddenSensorIds.length`) === 0);
    await b.run(`$('[data-finder-filter="all"]').click()`); await search(HOT);
    await b.run(`$('.finder-row [data-action="pin"]').click(); $('[data-finder-filter="pinned"]').click()`);
    check('Pinned lists the pinned sensor', await b.run(`return $$('.finder-row').length`) === 1);
    await b.run(`$('[data-finder-filter="all"]').click(); document.body.click()`);
    check('a click outside closes the finder', await b.run(`return !$('#sensorsMenu').open`));
    check('a pinned card adds its section', await b.run(`return $('#sectionLinks a').dataset.section`) === 'pinned');
    await b.run(`$('#pinned .cell').click(); await wait(100); $('.xp-overlay [data-act="go"]').click()`);
    check('a card leads to its row', (await b.arrived()).focus.startsWith('DIV.row'), await b.arrived());

    if (!args[0]) {
      await b.run(`scrollTo(0,0); $('.placard [data-goto-sensor]').click(); await wait(200)`);
      check('an alert leads to its sensor', await b.run(`return document.activeElement.dataset.sid`) === HOT);
      await b.open('cardTruth'); await b.run(`$('#studioAlerts [data-goto-sensor]').click(); await wait(200)`);
      check('a Studio alert leads to its sensor', await b.run(`return document.activeElement.dataset.sid`) === HOT);
    }
    await b.open('cardTruth'); await b.run(`$('#studioSystems [data-goto-panel]').click()`);
    const system = await b.arrived();
    check('a Studio system opens its panel in Standard', system.ok && system.focus === 'BUTTON.nm' && (await b.at()).view === 'standard', system);
    await b.open('cardTruth'); await b.run(`$('#studioOpenSensors').focus(); $('#studioOpenSensors').click()`);
    check('Choose sensors opens the finder', await b.run(`return $('#sensorsMenu').open`));
    await b.key('Escape');
    check('and Escape returns to it', await b.run(`return document.activeElement.id`) === 'studioOpenSensors');
  },

  async workspace(b) {
    await b.open('workspace');
    const tools = `return ['.workspace-command-bar','.workspace-add-panel','.workspace-panel-actions'].filter(s=>$(s).getClientRects().length).length`;
    for (const density of ['comfortable', 'compact']) {
      await b.set('workspaceDensity', density);
      check(`${density}: editing tools stay out of the way`, await b.run(tools) === 0);
      await b.run(`$('#workspaceAuthoringToggle').click()`);
      check(`${density}: Edit layout shows them`, await b.run(tools) === 3);
      await b.run(`$('#workspaceAuthoringToggle').click()`);
    }
    await b.run(`$('#sectionLinks a[data-section="thermal"]').click(); await wait(60)`);
    check('a profile opens with one click and has an address', await b.run(`return $('#workspaceCompactProfile').textContent==='Thermal'&&location.hash==='#workspace/thermal'&&$('#sectionLinks a[aria-current]').dataset.section==='thermal'`));
    await b.run(`$('#workspaceAuthoringToggle').click(); $('#workspaceProfileDuplicate').click(); await wait(60)`);
    const active = `const s=JSON.parse(localStorage.getItem('sq.workspace.v1')), id=s.activeProfileId;`;
    check('the address follows a new profile', await b.run(`${active} return id!=='thermal'&&location.hash==='#workspace/'+encodeURIComponent(id)`), await b.at());
    await b.run(`window.confirm=()=>true; $$('[data-workspace-act="panel-remove"]').forEach(()=>$('[data-workspace-act="panel-remove"]').click()); $('#workspaceAuthoringToggle').click(); await wait(60); $('[data-workspace-edit]').click()`);
    check('an empty profile offers the editor', await b.run(`return $('#workspaceAuthoringToggle').getAttribute('aria-expanded')==='true'&&document.activeElement.id==='workspacePanelTitle'`));
    await b.run(`$('#workspaceAddPanel').click(); await wait(60); $('#workspacePanels .workspace-empty [data-workspace-act="manage"]').click()`);
    check('an empty panel offers its sensors', await b.run(`return $('#workspaceSensorManager').open&&document.activeElement.id==='workspaceSensorSearch'`));
    await b.key('Escape');
    await b.run(`$('#workspaceProfileDelete').click(); await wait(60)`);
    check('the address follows a deletion', await b.run(`${active} return s.profiles.length===4&&location.hash==='#workspace/'+encodeURIComponent(id)`), await b.at());
  },

  // New readings arrive while the user is in the middle of something. They must not undo it.
  async updates(b) {
    const held = () => b.run(`const a=document.activeElement; return a.tagName+' '+JSON.stringify(a.dataset)`);
    for (const [name, view, selector] of [['an alert', 'standard', '.placard [data-goto-sensor]'], ['a Studio alert', 'cardTruth', '#studioAlerts [data-goto-sensor]'],
      ['a Studio system title', 'cardTruth', `#studioSystems [data-goto-panel="${CPU}"]`]]) {
      await b.open(view);
      if (args[0] && !await b.run(`return !!$('${selector}')`)) continue; // live readings can be without an alarm
      await b.run(`$('${selector}').focus()`);
      const before = await held(); await b.fresh();
      check(`${name} keeps the focus while readings change`, await held() === before, [before, await held()]);
    }
    await b.open('standard');
    const moved = await b.run(`const up=$$('#panels [data-mv="up"]')[1]; up.focus(); return up.closest('.panel').dataset.key`);
    await b.key('Enter', '\r');
    check('a panel moved up from the keyboard keeps the focus', await b.run(`const a=document.activeElement; return a.dataset.mv==='up'&&a.closest('.panel')===$('#panels .panel')&&$('#panels .panel').dataset.key===${JSON.stringify(moved)}`), await held());

    // Readings replace the row between the press and the release of a slow click.
    await b.set('rate', '1', 'input'); await b.fresh(1);
    const row = `$('#panels .row[data-sid^="${CPU}/temperature/"]')`;
    const spot = await b.run(`const row=${row}; row.scrollIntoView({block:'center'}); await wait(80); const box=row.querySelector('.rn').getBoundingClientRect();
      return {x:box.left+8, y:box.top+box.height/2, received:$('#freshtxt').textContent}`);
    await b.pointer(spot.x, spot.y); await b.button('mousePressed', spot.x, spot.y); await sleep(1400);
    const received = await b.run(`return $('#freshtxt').textContent`);
    await b.button('mouseReleased', spot.x, spot.y); await sleep(80);
    check('a click counts when readings arrive during it', received !== spot.received && await b.run(`return ${row}.getAttribute('aria-expanded')`) === 'true', [spot.received, received]);
    await b.key('Escape'); await b.pointer(1, 1);
    const title = `$('#panels .panel[data-key="${CPU}"] .nm')`, folded = () => b.run(`return ${title}.getAttribute('aria-expanded')`), space = {key:' ', code:'Space', windowsVirtualKeyCode:32};
    await b.run(`${title}.focus()`); const unfolded = await folded();
    await b.send('Input.dispatchKeyEvent', {type:'keyDown', text:' ', ...space}); await sleep(1400);
    await b.send('Input.dispatchKeyEvent', {type:'keyUp', ...space}); await sleep(80);
    check('and so does a slow press of the space bar', unfolded === 'true' && await folded() === 'false', [unfolded, await folded()]);
    await b.run(`${title}.click()`);

    const readings = where => b.run(`return $('${where}').textContent.split(/\\s+/).join(' ').trim()`), field = `$('#pfd .cell').click(); await wait(80); $('.xp-overlay .alias-input').focus();`;
    await b.goto('#standard'); await b.run(field);
    for (const letter of 'Ab') await b.key(letter, letter);
    const first = await readings('#panels'); await b.fresh();
    check('readings go on while a field has the focus', await readings('#panels') !== first);
    check('and the field keeps the focus and its text', await b.run(`const a=document.activeElement; return a.matches('.xp-overlay .alias-input')&&a.value==='Ab'`), await held());
    const order = await b.run(`return $$('#pfd > *').slice(0,4).map(e=>e.className)`);
    check('and Tab still goes from the opened card to the next one', await b.run(`return $('#pfd .cell.expanded').nextElementSibling.matches('.xp-overlay')`), order);
    await b.key('Tab');
    check('Tab out of a changed name shows it and moves on', await b.run(`const a=document.activeElement; return $('#pfd .cell .k').textContent.includes('Ab')&&!!a.closest('.xp-overlay')&&!a.matches('.alias-input')`), await held());
    await b.run(`const max=$('.xp-overlay .ov-max'); max.focus(); max.value='77'; $('.xp-overlay [data-act="set-range"]').focus()`); await b.fresh();
    check('a range typed but not set survives the way to its button', await b.run(`return $('.xp-overlay .ov-max').value==='77'&&document.activeElement.dataset.act==='set-range'`), await held());
    await b.run(`const style=$('.xp-overlay .style-select'); style.focus(); style.value='graph'; style.dispatchEvent(new Event('change',{bubbles:true})); await wait(80)`);
    check('a card style applies at once', await b.run(`return $('#pfd .cell.expanded').classList.contains('graph-on')`));
    await b.run(`$('.xp-overlay .alias-input').focus()`); await b.key('Escape');
    check('Escape in a field closes the card and leaves the focus on it', await b.run(`return !$('.xp-overlay')&&document.activeElement===$('#pfd .cell')`), await held());

    // Paused, so nothing but the click itself can paint the view.
    await b.goto('#standard'); await b.run(`$('#pause').click(); ${field}`);
    const tab = await b.run(`const box=$('#viewTheme a[data-view="cardTruth"]').getBoundingClientRect(); return {x:box.left+box.width/2, y:box.top+box.height/2}`);
    await b.tap(tab.x, tab.y);
    check('a view opened straight from a field is complete', await b.run(`return $$('#studioFocus .studio-focus-card').length`) > 0, await readings('#studioSummary'));
    await b.run(`$('#pause').click()`);
    await b.goto('#workspace'); await b.open('standard'); await b.run(`${field} history.back(); await wait(200)`);
    const old = await readings('#workspacePanels'); await b.fresh();
    check('Back from a field shows live readings', (await b.at()).view === 'workspace' && await readings('#workspacePanels') !== old);

    // A pin is a wish to see the reading, so it wins over the rules that leave readings out.
    await b.goto('#standard'); await b.run(`$('#sensorsSummary').click(); await wait(60)`);
    const find = id => b.set('sensorsSearch', id, 'input'), press = action => b.run(`$('.finder-row [data-action="${action}"]').click(); await wait(80)`);
    const card = id => b.run(`return !!$('#pinned .cell[data-sid="${id}"]')&&!$('.finder-row .vis-chip')`);
    await find(FIXED);
    check('a fixed reading is not shown by itself', await b.run(`return $('.finder-row .vis-chip')?.textContent`) === 'fixed reading');
    await press('pin');
    check('pinning a fixed reading shows it', await card(FIXED));
    await find(HOT); await press('hide'); await press('pin');
    check('pinning a hidden sensor shows it again', await card(HOT) && await b.run(`return saved().hiddenSensorIds.length`) === 0);
    await press('hide');
    check('hiding a pinned sensor hides its card', !await b.run(`return !!$('#pinned .cell[data-sid="${HOT}"]')`));

    await b.size(420, 900); await b.goto('#workspace/storage');
    const table = `$$('#workspacePanels .workspace-panel-table, #workspacePanels .workspace-panel-table *').find(e=>e.scrollWidth>e.clientWidth+1&&['auto','scroll'].includes(getComputedStyle(e).overflowX))`;
    const sideways = await b.run(`const box=${table}; if (!box) return null; box.scrollLeft=150; return box.scrollLeft`); await b.fresh();
    check('a table scrolled sideways stays there', sideways === 150 && await b.run(`return ${table}.scrollLeft`) === 150, [sideways, await b.run(`return ${table}?.scrollLeft`)]);

    // The last column is the reading itself. It must be in reach however wide the names make the table.
    const inReach = () => b.run(`return $$('#workspacePanels .workspace-table').map(table=>{const cell=table.querySelector('tbody td:last-child'), clips=[];
      for (let e=cell.parentElement; e.id!=='workspaceView'; e=e.parentElement) { const flow=getComputedStyle(e).overflowX; if (flow==='visible') continue;
        if (flow==='auto'||flow==='scroll') e.scrollLeft=1e6; clips.push(e); }
      return Math.round(Math.max(...clips.map(e=>cell.getBoundingClientRect().right-e.getBoundingClientRect().right)))})`);
    const hidden = {};
    for (const profile of ['main', 'storage']) { await b.goto('#workspace/' + profile); hidden[profile] = await inReach(); }
    await b.run(`localStorage.setItem('sq.dashboard.v1', JSON.stringify({...saved(), sensorAliases:{'/nvme/0/temperature/0':'${'long_name_'.repeat(9)}'}}))`);
    await b.size(900, 900); await b.goto('#workspace/storage'); hidden.longName = await inReach();
    check('the reading at the end of a wide table is in reach', Object.values(hidden).every(list => list.length > 0 && list.every(px => px <= 1)), hidden);

    await b.size(1600, 1000); await b.goto('#studio'); await b.fresh(1); await b.online(false);
    await b.run(`for(let i=0;i<120&&!document.body.classList.contains('stale');i++) await wait(50); await wait(100)`);
    const quiet = await b.run(`return {stale:document.body.classList.contains('stale'), health:$('#studioHealth').textContent.trim().slice(0,60), said:$('#studioAlertStatus').textContent}`);
    check('Studio does not call old readings clear', quiet.stale && /^Not current/.test(quiet.health) && !/cleared/.test(quiet.said), quiet);
    await b.online(true); await b.fresh(1);
    check('and goes on when the server is back', !/Not current/.test(await readings('#studioHealth')), await readings('#studioHealth'));
  },

  // The only machine in alarm stops answering. Both machines report the same sensor ID, and the local readings go on.
  // The browser itself answers for the peer, so this needs no certificate and reaches no real machine.
  async fleet(b) {
    const ORIGIN = 'https://peer.example:8443', ID = '/amdcpu/0/temperature/2', asked = [];
    let raw = 50, mode = 'answer';
    const unanswered = [];
    const answer = (requestId, value) => {
      const data = JSON.parse(readFileSync(new URL('./fixture.peer.data.json', import.meta.url), 'utf8'));
      (function walk(node) { if (node.SensorId === ID) Object.assign(node, {RawValue:value, Value:`${value.toFixed(1)} °C`}); (node.Children || []).forEach(walk); })(data);
      return b.send('Fetch.fulfillRequest', {requestId, responseCode:200, body:Buffer.from(JSON.stringify(data)).toString('base64'),
        responseHeaders:[{name:'Content-Type', value:'application/json'}, {name:'Access-Control-Allow-Origin', value:'*'}]});
    };
    b.on('Fetch.requestPaused', ({requestId, request}) => {
      asked.push(request);
      if (mode === 'silence') { unanswered.push(requestId); return; }
      (mode === 'redirect' ? b.send('Fetch.fulfillRequest', {requestId, responseCode:302, responseHeaders:[
        {name:'Location', value:'https://elsewhere.example/data.json'}, {name:'Access-Control-Allow-Origin', value:'*'}]}) : answer(requestId, raw)).catch(() => {});
    });
    await b.send('Fetch.enable', {patterns:[{urlPattern:'https://*'}]});
    await b.run(`localStorage.setItem('sq.dashboard.v1', JSON.stringify({...saved(), hiddenSensorIds:['${HOT}']}))`);
    await b.goto('#studio'); await b.set('rate', '1', 'input');
    await b.run(`$('#machinesSummary').click(); $('#fleetAddLabel').value='Living room'; $('#fleetAddUrl').value='${ORIGIN}'; $('#fleetAddForm').requestSubmit(); $('#fleetEnabled').click(); await wait(80);
      window.said=[]; new MutationObserver(()=>said.push($('#studioAlertStatus').textContent)).observe($('#studioAlertStatus'),{childList:true,characterData:true,subtree:true})`);
    await b.key('Escape');
    const key = await b.run(`return saved().fleet.sources[0].key`);
    const health = () => b.run(`return {pill:$('#studioHealth').textContent.replace(/\\s+/g,' ').trim(), rows:$$('#studioAlerts li').map(e=>e.textContent.replace(/\\s+/g,' ').trim()), title:$('#studioAlerts b')?.textContent||''}`);
    const showsPill = text => `$('#studioHealth').textContent.trim().startsWith('${text}')`;
    check('two healthy machines give the all-clear', await b.until(showsPill('All clear')), await health());

    raw = 99;
    await b.until(showsPill('1 needs attention'));
    let now = await health();
    check('a critical reading of the peer is one alarm with its name', /^1 needs attention 1 critical 0 watch/.test(now.pill) && now.rows.length === 1 &&
      /Living room · .*99\.0 °C$/.test(now.rows[0]) && now.title === 'Critical telemetry', now);
    await b.shot('fleet-alarm-studio');
    // Both processors report the same sensor IDs, so only the machine name keeps their readings apart.
    const owners = {};
    for (const [view, where] of [['standard', '#pfd .cell'], ['cardTruth', '#studioSystems .studio-system-card'], ['workspace', '#workspacePanels .workspace-sensor-card']]) {
      await b.open(view);
      owners[view] = await b.run(`return [['AMD Ryzen 9',$('#host').textContent],['AMD Ryzen 7','Living room']].map(([hardware,machine])=>{
        const own=$$('${where}').filter(e=>e.textContent.includes(hardware)); return machine.length>1&&own.length>0&&own.every(e=>e.textContent.includes(machine))})`);
    }
    check('every view names the machine of a reading', Object.values(owners).flat().every(Boolean), owners);
    await b.open('standard');
    check('the placard names it too', await b.run(`return $$('.placard li').length===1&&/Living room/.test($('.placard li').textContent)&&$('.placard h3').textContent==='Thermal Alert'`), await b.run(`return $('#placardsec').textContent`));
    await b.shot('fleet-alarm-standard');

    // The peer goes silent while its address is selected and a button has the focus.
    await b.open('cardTruth');
    await b.run(`$('#machinesSummary').click(); await wait(80); const row=$('.machine-row[data-key="${key}"]'); getSelection().selectAllChildren(row.querySelector('code')); row.querySelector('[data-fleet-act="replace"]').focus()`);
    const held = () => b.run(`return {selected:String(getSelection()), focus:document.activeElement.dataset.fleetAct, status:$('.machine-row[data-key="${key}"] .machine-status').textContent}`);
    mode = 'silence';
    const lost = await b.until(showsPill('Not current') + `&&/timeout/.test($('#studioAlerts').textContent)`, 20);
    const row = await held(); now = await health();
    check('a machine that stops answering withholds the all-clear', lost && /^Not current no contact with Living room 0 critical 0 watch/.test(now.pill), now);
    check('its last alarm stays, marked stale with age and reason', now.rows.length === 1 && now.title === 'Last known alerts' &&
      /Living room · .*stale last 99\.0 °C \d+s ago · Telemetry request timeout\.$/.test(now.rows[0]), now);
    check('its status changes next to a selected address and a focused button', row.selected === ORIGIN && row.focus === 'replace' && /^stale · \d+s ago · Telemetry request timeout\.$/.test(row.status), row);
    await b.fresh(2); const older = await held();
    check('and so does its age', older.selected === ORIGIN && older.focus === 'replace' && older.status !== row.status, [row, older]);
    await b.shot('fleet-lost-studio'); await b.key('Escape'); await b.open('standard'); await b.shot('fleet-lost-standard');
    check('Standard keeps it apart from the current alarms', await b.run(`return $('.placard h3').textContent==='Last known alerts'&&/stale last 99\.0/.test($('.placard li').textContent.replace(/\\s+/g,' '))`), await b.run(`return $('#placardsec').textContent`));

    // It answers again while its name is being typed. The answer to the old request comes last and must not count.
    await b.open('cardTruth');
    await b.run(`$('#machinesSummary').click(); await wait(80); const name=$('.machine-label'); name.focus(); name.value='Living r'; name.setSelectionRange(2,5)`);
    raw = 98; mode = 'answer'; await answer(unanswered.pop(), raw); // the request that waits now; the one before it has timed out
    await b.until(showsPill('1 needs attention'));
    const typed = await b.run(`const e=document.activeElement; return [e.className, e.value, e.selectionStart, e.selectionEnd, $('.machine-row[data-key="${key}"] .machine-status').textContent]`);
    check('its status changes next to a name being typed', typed.slice(0, 4).join() === 'machine-label,Living r,2,5' && /^current/.test(typed[4]), typed);
    await b.run(`$('.machine-label').value='Living room'`); await b.key('Escape');
    raw = 97; await answer(unanswered[0], 40).catch(() => {}); await b.fresh(2); now = await health();
    check('a fresh critical reading is one alarm again, whatever the old request says', /^1 needs attention 1 critical/.test(now.pill) && now.rows.length === 1 && /97\.0 °C$/.test(now.rows[0]), now);

    raw = 60;
    check('two healthy machines give the all-clear again', await b.until(showsPill('All clear')) && (await health()).rows.length === 0, await health());
    raw = 99; await b.until(showsPill('1 needs attention'));
    mode = 'redirect';
    check('a redirect of the peer is an error', await b.until(showsPill('Not current')), await health());
    raw = 50; mode = 'answer';
    check('a machine that returns healthy gives the all-clear at once', await b.until(showsPill('All clear')), await health());
    await b.fresh(2);
    const name = 'Living room · Core (Tctl/Tdie)', alarm = `Studio telemetry alert: 1 critical, 0 watch. ${name}.`, gone = `No contact with Living room. Last known: ${name} 99.0 °C.`;
    const back = 'Contact restored with Living room.', cleared = 'Studio telemetry alerts cleared.', said = await b.run('return said');
    check('each change is announced once', JSON.stringify(said) === JSON.stringify([alarm, gone, `${back} ${alarm}`, cleared, alarm, gone, `${back} ${cleared}`]), said);
    check('the peer only gets GET data.json without credentials', asked.length > 5 && asked.every(({method, url, headers, postData}) =>
      method === 'GET' && url === ORIGIN + '/data.json' && !postData && !Object.keys(headers).some(header => /^(cookie|authorization)$/i.test(header))),
      [...new Set(asked.map(({method, url}) => method + ' ' + url))]);
  },

  // A contrast theme replaces most colours. What is chosen, and what is wrong, must still show.
  async contrast(b) {
    await b.media('forced-colors', 'active');
    const marked = (chosen, other) => b.run(`const back=e=>getComputedStyle(e).backgroundColor, sample=document.body.appendChild(document.createElement('i'));
      sample.style.cssText='forced-color-adjust:none;background:Highlight'; const mark=back(sample); sample.remove(); return back($('${chosen}'))===mark&&back($('${other}'))!==mark`);
    check('a contrast theme marks the current view', await marked('#viewTheme a[aria-current]', '#viewTheme a:not([aria-current])'));
    await b.run(`$('#sensorsSummary').click(); await wait(60)`);
    check('a contrast theme marks the chosen filter', await marked('[data-finder-filter][aria-pressed="true"]', '[data-finder-filter][aria-pressed="false"]'));
    await b.key('Escape');
    check('a contrast theme shows the status lamps', await b.run(`return getComputedStyle($('#freshdot')).backgroundColor!==getComputedStyle(document.body).backgroundColor`));
    await b.shot('contrast-standard');
    await b.open('workspace');
    check('a contrast theme marks the current profile', await marked('#sectionLinks a[aria-current]', '#sectionLinks a:not([aria-current])'));
    await b.shot('contrast-workspace');
  },

  // Traffic comes in bursts, also on an adapter that nobody uses. Neither the page nor an open finder may change with each one.
  async traffic(b) {
    let bytes = 0;
    b.on('Fetch.requestPaused', async ({requestId, request}) => {
      const data = await (await fetch(request.url)).json();
      (function walk(node) { if (/^\/nic\/.*\/throughput\//.test(node.SensorId)) node.RawValue = bytes; (node.Children || []).forEach(walk); })(data);
      b.send('Fetch.fulfillRequest', {requestId, responseCode:200, body:Buffer.from(JSON.stringify(data)).toString('base64'),
        responseHeaders:[{name:'Content-Type', value:'application/json'}]}).catch(() => {});
    });
    await b.send('Fetch.enable', {patterns:[{urlPattern:'*/data.json'}]});
    // The page's clock can be put forward, so the check need not wait for a minute.
    await b.send('Page.addScriptToEvaluateOnNewDocument', {source:'const clock=Date.now; window.ahead=0; Date.now=()=>clock()+window.ahead'});
    await b.goto('#standard'); await b.set('rate', '1', 'input'); await b.fresh();
    const panels = () => b.run(`return $$('#netPanels .panel').length`);
    const chips = text => `$$('.finder-row .vis-chip').filter(e=>e.textContent==='${text}').length`;
    const list = () => b.run(`return {built:window.built, asOf:$('#finderAsOf').textContent, selected:String(getSelection()),
      rows:$$('.finder-row').length, idle:${chips('idle adapter')}, unknown:${chips('unknown traffic')}}`);
    const states = () => b.run(`return $('#nettag').textContent`);
    const aMinuteLater = () => b.run('window.ahead+=61000');
    const quiet = await panels(), all = Number(/^0 active · (\d+) idle$/.exec(await states())?.[1]);
    check('adapters that measure no traffic count as idle', all > 0, await states());
    await b.run(`$('#sensorsSummary').click(); await wait(60); $('#finderAll').click(); await wait(60); getSelection().selectAllChildren($('.finder-row code'));
      window.built=0; new MutationObserver(()=>window.built++).observe($('#sensorsList'),{childList:true})`);
    const before = await list(); bytes = 5000; await b.fresh();
    const during = await list(), busy = await panels();
    check('an adapter gets its panel with its first traffic', quiet === 0 && busy === all && await states() === `${all} active`, {quiet, busy, all, states:await states()});
    check('the open finder stays as it is', before.idle > 0 && before.selected.startsWith('/') && JSON.stringify(during) === JSON.stringify(before), {before, during});
    await b.set('sensorsSearch', '/nic/ throughput', 'input');
    const searched = await list();
    check('a search brings it up to date', searched.rows > 0 && searched.idle === 0, searched);
    bytes = 0; await b.fresh();
    check('a pause in the traffic leaves the panel in place', await panels() === busy, {busy, now:await panels()});
    await aMinuteLater(); await b.fresh();
    check('after a minute without traffic it goes', await panels() === 0 && await states() === `0 active · ${all} idle`, {panels:await panels(), states:await states()});
    await b.run(`$('#sensorsList button.finder-name').click(); await wait(60)`);
    const asked = await list();
    check('going to a reading that has lost its panel says why it is not there', asked.rows === searched.rows && asked.idle === asked.rows, {searched, asked});

    // A reading that goes missing is not a measured zero.
    bytes = 5000; await b.fresh(); bytes = null; await b.fresh();
    check('missing readings leave the panel in place for a minute', await panels() === busy, {busy, now:await panels()});
    await aMinuteLater(); await b.fresh();
    check('after that the page says that it does not know', await panels() === 0 && await states() === `0 active · ${all} unknown`, {panels:await panels(), states:await states()});
    await b.set('sensorsSearch', '/nic/ throughput up', 'input');
    const missing = await list();
    check('so does the finder', missing.rows > 0 && missing.unknown === missing.rows && missing.idle === 0, missing);
    await b.shot('traffic-unknown'); await b.size(400, 900); await b.key('Escape'); await b.run(`$('#netsec').scrollIntoView()`);
    check('a narrow window shows the states in full', await b.run(`const e=$('#nettag'); return e.scrollWidth<=e.clientWidth&&e.getClientRects().length===1`)); await b.shot('traffic-unknown-narrow');
    await b.size(1400, 900); await b.open('cardTruth');
    check('and Studio', await b.run(`return $('#studioNetworkCount').textContent==='0 active · ${all} unknown'&&$('#studioNetworkCount').getClientRects().length===1&&$$('#sectionLinks a').some(a=>a.dataset.section==='network')`));
    await b.open('standard');

    // A paused page gets no samples, so the minute stands still.
    bytes = 5000; await b.fresh(); bytes = 0; await b.run(`$('#pause').click(); await wait(300)`); await aMinuteLater();
    await b.run(`$('#theme').click(); $('#panelsToggle').click(); await wait(300)`);
    check('a paused page keeps its adapters', await panels() === busy && await states() === `${all} active`, {busy, panels:await panels(), states:await states()});
    await b.run(`$('#pause').click()`); await b.fresh();
    check('and learns the news when it goes on', await panels() === 0 && await states() === `0 active · ${all} idle`, {panels:await panels(), states:await states()});
  },

  // Sparklines need two readings. Nothing may move when the second one arrives.
  async settling(b) {
    for (const [width, height] of [[1600, 1000], [420, 900]]) {
      await b.size(width, height);
      for (const [view, hash, main, label] of ROUTES) {
        await b.goto(hash);
        const tops = () => b.run(`return $$('#${main} .cell .big, #${main} .studio-card-reading, #${main} .workspace-reading').slice(0,6).map(e=>Math.round(e.getBoundingClientRect().top))`);
        const before = await tops(); await sleep(2500);
        const after = await tops();
        check(`${width} px: ${label} holds still as history arrives`, before.length > 0 && JSON.stringify(before) === JSON.stringify(after), {before, after});
      }
    }
  },

  async layout(b) {
    for (const [width, height] of [[1600, 1000], [420, 900]]) {
      await b.size(width, height);
      for (const [view, , main, label] of ROUTES) {
        await b.open(view); await b.run('scrollTo(0,0); await wait(120)');
        layout.push({width, view:label, ...await b.run(`const pinned=e=>getComputedStyle(e).position==='sticky';
          const first=$$('#${main} .cell .big, #${main} .studio-alerts li, #${main} .studio-card-reading, #${main} .workspace-reading').find(e=>e.getClientRects().length);
          return {bars:Math.round($('#sectionBar').getBoundingClientRect().bottom), pinned:Math.max(0,...$$('.topbar,.section-bar').filter(pinned).map(e=>e.offsetHeight)),
            firstReading:Math.round(first.getBoundingClientRect().top+scrollY), pageHeight:document.documentElement.scrollHeight}`)});
        await b.shot(`${width}-${label.toLowerCase()}`);
      }
    }
    const desktop = layout.slice(0, 3), phone = layout.slice(3);
    check('the bars have one height in every view', new Set(desktop.map(row => row.bars)).size === 1 && new Set(phone.map(row => row.bars)).size === 1, layout);
    check('the bars leave room for readings', desktop[0].pinned <= 110 && phone[0].pinned <= 56, layout);
    // Studio's status takes one more line on a phone while a reading is missing, which happens on an installed page.
    const limits = {Standard:[200, 330], Studio:[480, 680], Workspace:[320, 480]};
    layout.forEach((row, i) => check(`${row.width} px: ${row.view} shows a reading early`, row.firstReading <= limits[row.view][i < 3 ? 0 : 1], row));
    if (!shots) return;
    await b.size(1600, 1000); await b.open('standard'); await b.run(`$('#sectionLinks a[data-section="memory"]').click()`); await b.arrived(); await b.shot('jump');
    await b.run(`$('#sensorsSummary').click()`); await b.set('sensorsSearch', 'temperature', 'input'); await b.shot('finder');
    await b.key('Escape'); await b.run(`$('#theme').click(); $('#settingsSummary').click()`); await b.shot('settings-light');
    await b.key('Escape'); await b.open('workspace'); await b.shot('workspace-light'); await b.run(`$('#workspaceAuthoringToggle').click(); await wait(60)`); await b.shot('workspace-edit-light');
    await b.open('cardTruth'); await b.shot('studio-light');
    await b.size(420, 900); await b.open('standard'); await b.run(`$('#sectionLinks a[data-section="gpu"]').click()`); await b.arrived(); await b.shot('phone-jump-light');
    await b.run(`$('#sectionFind').click()`); await b.set('sensorsSearch', 'gpu', 'input'); await b.shot('phone-finder-light');
  }
};

const browser = await openBrowser();
try {
  await Promise.all(Object.entries(parts).filter(([name]) => !only || only.includes(name)).map(async ([name, part]) => {
    try {
      const b = await browser.page();
      await b.size(1600, 1000);
      await b.goto('');
      await part(b);
      check(`${name}: the page reported no error`, b.errors.length === 0, [...new Set(b.errors)].join('\n        '));
    } catch (error) {
      check(`${name}: ran to the end`, false, error.stack);
    }
  }));
} finally {
  await browser.close();
  server?.close(); server?.closeAllConnections();
}
if (layout.length) console.table(layout);
console.log(`BROWSER CHECK ${failed ? 'FAILED' : 'PASS'} ${passed}/${passed + failed}`);
process.exitCode = failed ? 1 : 0;

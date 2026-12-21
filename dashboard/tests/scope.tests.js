// Every function a dashboard script calls by name must exist where it is called.
// Moving the cleaning functions into model.js left eight controls in console.js
// calling names that nothing there defined. Each one threw as soon as it was used,
// and no test ran those handlers.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const WEB = path.resolve(__dirname, '../web');
const KEYWORDS = new Set(['if', 'for', 'while', 'switch', 'catch', 'function', 'return', 'typeof', 'await', 'async', 'new',
  'throw', 'delete', 'void', 'in', 'of', 'do', 'else', 'case', 'yield', 'super', 'import']);
// Browser and language names the scripts may use without declaring them.
const GLOBALS = new Set(['Array', 'Boolean', 'Date', 'Error', 'IntersectionObserver', 'Map', 'Math', 'Number', 'Object', 'Promise',
  'RangeError', 'RegExp', 'ResizeObserver', 'Set', 'String', 'Symbol', 'TypeError', 'URL', 'Uint8Array', 'WeakMap', 'Blob',
  'clearInterval', 'clearTimeout', 'decodeURIComponent', 'encodeURIComponent', 'fetch', 'getComputedStyle', 'isFinite', 'isNaN',
  'matchMedia', 'parseFloat', 'parseInt', 'requestAnimationFrame', 'require', 'setInterval', 'setTimeout']);

// Removes comments, strings, regular expressions and template text. Code inside ${...} stays.
function codeOnly(source) {
  let out = '', i = 0;
  const templates = [];
  const endsExpression = () => /[\w$)\]}]$/.test(out.trimEnd()) && !/\b(?:return|typeof|case|in|of|void|delete|throw|new)$/.test(out.trimEnd());
  const skipTemplate = () => {
    while (i < source.length) {
      if (source[i] === '\\') i += 2;
      else if (source[i] === '`') { i++; out += ' "" '; return; }
      else if (source[i] === '$' && source[i + 1] === '{') { i += 2; templates.push(0); out += ' ('; return; }
      else i++;
    }
  };
  while (i < source.length) {
    const c = source[i], next = source[i + 1];
    if (c === '/' && next === '/') { while (i < source.length && source[i] !== '\n') i++; }
    else if (c === '/' && next === '*') { i = source.indexOf('*/', i + 2) + 2; }
    else if (c === '"' || c === "'") {
      for (i++; source[i] !== c; i++) if (source[i] === '\\') i++;
      i++; out += ' "" ';
    }
    else if (c === '`') { i++; skipTemplate(); }
    else if (c === '/' && !endsExpression()) {
      for (let inClass = false; ; ) {
        i++;
        if (source[i] === '\\') i++;
        else if (source[i] === '[') inClass = true;
        else if (source[i] === ']') inClass = false;
        else if (source[i] === '/' && !inClass) break;
      }
      for (i++; /[a-z]/.test(source[i] || ''); i++);
      out += ' "" ';
    }
    else if (templates.length && c === '{') { templates[templates.length - 1]++; out += c; i++; }
    else if (templates.length && c === '}') {
      if (templates[templates.length - 1] === 0) { templates.pop(); out += ') '; i++; skipTemplate(); }
      else { templates[templates.length - 1]--; out += c; i++; }
    }
    else { out += c; i++; }
  }
  return out;
}

function undefinedCalls(source) {
  const code = codeOnly(source);
  const names = text => text.match(/[A-Za-z_$][\w$]*/g) || [];
  const declared = new Set();
  const declare = text => names(text).forEach(name => declared.add(name));
  for (const m of code.matchAll(/\bfunction\s*([A-Za-z_$][\w$]*)?\s*\(([^)]*)\)/g)) { declare(m[1] || ''); declare(m[2]); }
  for (const m of code.matchAll(/\b(?:const|let|var|class)\s+([A-Za-z_$][\w$]*)/g)) declare(m[1]);
  for (const m of code.matchAll(/\b(?:const|let|var)\s*[[{]([^=;]*?)[\]}]\s*=/g)) declare(m[1]);
  for (const m of code.matchAll(/\b(?:const|let|var)\s([^;]*);/g))
    for (const n of m[1].matchAll(/,\s*([A-Za-z_$][\w$]*)\s*=/g)) declare(n[1]);
  for (const m of code.matchAll(/\(([^()]*)\)\s*=>/g)) declare(m[1]);
  for (const m of code.matchAll(/([A-Za-z_$][\w$]*)\s*=>/g)) declare(m[1]);
  const missing = new Set();
  for (const m of code.matchAll(/(?<![\w$.])([A-Za-z_$][\w$]*)\s*\(([^()]*)(\)\s*\{)?/g)) {
    const [, name, , method] = m;
    if (method && !KEYWORDS.has(name)) continue;          // shorthand method definition
    if (!KEYWORDS.has(name) && !GLOBALS.has(name) && !declared.has(name)) missing.add(name);
  }
  return [...missing].sort();
}

test('the check itself reports a function that nothing defines', () => {
  assert.deepEqual(undefinedCalls('const a = 1; function ok(b) { return b(a); } ok(x => x()); clampRate(e.target.value);'), ['clampRate']);
  assert.deepEqual(undefinedCalls('const s = `text(1) ${missing(`in ${deep()}`)} more(2)`; // comment(3)\nconst r = /call(4)/.test(s);'), ['deep', 'missing']);
  assert.deepEqual(undefinedCalls('const {one, two:three} = load; const api = {run(x) { return one(x); }}; three(); SQ.other(); String(1);'), []);
});

for (const file of fs.readdirSync(WEB).filter(name => name.endsWith('.js')))
  test(`${file} calls only functions it can reach`, () => {
    assert.deepEqual(undefinedCalls(fs.readFileSync(path.join(WEB, file), 'utf8')), []);
  });

// Test: <zero-counter> (samples/ZeroCounter.cs or .fs through web/zero-dom.js) under
// Node, with the little of the DOM zero-dom.js uses faked here. ./test.sh
// --wasm runs it: node tests/web-counter.mjs bin/wasm/ZeroCounter.wasm.
// Prints what it checks; exit code = number of failed checks.

import { readFile } from 'node:fs/promises';

// --- A fake DOM: elements, shadow roots, attributes, events, custom elements.
class FakeNode {
  constructor() { this.children = []; this.parentNode = null; this.listeners = new Map(); this.text = ''; }
  get isConnected() {
    for (let n = this; n; n = n.parentNode ?? n.host)
      if (n === document.body) return true;
    return false;
  }
  append(child) {
    child.parentNode?.removeChild(child);
    child.parentNode = this;
    this.children.push(child);
    if (child.isConnected) connect(child);
  }
  removeChild(child) {
    const wasConnected = child.isConnected;
    this.children.splice(this.children.indexOf(child), 1);
    child.parentNode = null;
    if (wasConnected) disconnect(child);
  }
  remove() { this.parentNode?.removeChild(this); }
  replaceChildren() { for (const c of [...this.children]) this.removeChild(c); }
  set textContent(value) { this.replaceChildren(); this.text = value; }
  get textContent() { return this.text + this.children.map(c => c.textContent).join(''); }
  querySelectorAll() {
    const all = [];
    const walk = n => { for (const c of n.children) { all.push(c); walk(c); } };
    walk(this);
    return all;
  }
  addEventListener(type, f) { (this.listeners.get(type) ?? this.listeners.set(type, []).get(type)).push(f); }
  dispatchEvent(event) {
    for (let n = this; n; n = n.parentNode ?? (event.composed ? n.host : null)) {
      for (const f of n.listeners.get(event.type) ?? []) f(event);
      if (!event.bubbles) break;
    }
  }
}
class HTMLElement extends FakeNode {
  constructor() { super(); this.attributes = new Map(); this.shadowRoot = null; }
  setAttribute(name, value) { this.attributes.set(name, String(value)); }
  getAttribute(name) { return this.attributes.get(name) ?? null; }
  attachShadow() { this.shadowRoot = new FakeNode(); this.shadowRoot.host = this; return this.shadowRoot; }
  click() { this.dispatchEvent({ type: 'click', bubbles: true, composed: true }); }
}
const registry = new Map();
const each = (n, f) => { f(n); for (const c of n.children) each(c, f); if (n.shadowRoot) each(n.shadowRoot, f); };
const connect = n => each(n, e => e.connectedCallback?.());
const disconnect = n => each(n, e => e.disconnectedCallback?.());
const document = {
  body: new HTMLElement(),
  createElement(tag) {
    const Kind = registry.get(tag) ?? HTMLElement;
    const e = new Kind();
    e.tagName = tag.toUpperCase();
    return e;
  },
};
class CustomEvent {
  constructor(type, { detail, bubbles, composed }) { Object.assign(this, { type, detail, bubbles, composed }); }
}
Object.assign(globalThis, {
  HTMLElement, CustomEvent, document,
  customElements: { define: (tag, Kind) => registry.set(tag, Kind) },
});

// --- The module, loaded as the page loads it.
const bytes = await readFile(process.argv[2]);
globalThis.fetch = async () => new Response(bytes, { headers: { 'content-type': 'application/wasm' } });
const { load } = await import('../web/zero-dom.js');
const said = [];
await load('ZeroCounter.wasm', { log: line => said.push(line) });

let failures = 0;
function check(name, ok) {
  console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}`);
  if (!ok) failures++;
}
const counter = start => {
  const e = document.createElement('zero-counter');
  if (start !== undefined) e.setAttribute('start', start);
  document.body.append(e);
  return e;
};
const label = e => e.shadowRoot.children.find(c => c.tagName === 'SPAN')?.textContent;
const button = (e, name) => e.shadowRoot.children.find(c => c.getAttribute('aria-label') === name);

check('Main ran: zero-counter defined', said.includes('zero-counter defined') && registry.has('zero-counter'));

const a = counter('5');
check('start="5" shows 5', label(a) === '5');
const changes = [];
document.body.addEventListener('change', event => changes.push(event.detail));
button(a, 'increment').click();
button(a, 'increment').click();
button(a, 'decrement').click();
check('+ + - shows 6', label(a) === '6');
check('each click is a change event out of the shadow root: 6 7 6', changes.join(' ') === '6 7 6');

const b = counter('-3');
button(b, 'increment').click();
check('a second counter keeps its own value', label(b) === '-2' && label(a) === '6');

check('no start counts from 0', label(counter()) === '0');
check('start="abc" counts from 0', label(counter('abc')) === '0');
check('a start longer than any int counts from 0', label(counter('000000000042junk')) === '0');

// Elements put in the page while the module is busy (here in a change
// listener, which runs inside its click) are connected when it returns;
// one taken out again before then is never connected at all.
const c = counter('10');
let kept, dropped;
c.addEventListener('change', () => {
  if (kept) return;
  kept = counter('20');
  dropped = counter('30');
  dropped.remove();
});
button(c, 'increment').click();
check('connected after the busy module returned', label(kept) === '20');
check('taken out while waiting: never connected',
  dropped.shadowRoot.children.length === 0 && dropped.zeroInstance === undefined);

a.remove();
check('removed: its shadow root is emptied', a.shadowRoot.children.length === 0);
document.body.append(a);
check('put back: it starts again from start="5"', label(a) === '5');

// A counter removed while the module is busy, with a click on its old
// button queued behind it: the click must not reach the counter that took
// its slot (the queue drops events of elements that are gone).
const old = counter('100');
let replacement;
old.addEventListener('change', () => {
  if (replacement) return;
  const stale = button(old, 'increment');
  old.remove();
  replacement = counter('200');
  stale.click();
});
button(old, 'increment').click();
check('a click from a removed counter reaches no other counter', label(replacement) === '200');

// Thousands of elements added during one call wait in the queue; draining
// it must not take a stack frame each.
let many = [];
const busyHost = counter('0');
busyHost.addEventListener('change', () => {
  if (many.length) return;
  for (let i = 0; i < 20000; i++) many.push(counter('1'));
});
let drained = true;
try { button(busyHost, 'increment').click(); } catch { drained = false; }
check('20,000 connects queued in one call drain without a stack overflow', drained && label(many[0]) === '1');
many.forEach(e => e.remove());
many = [];

// An element removed while zero_connected runs (here when the module reads
// its start attribute) is disconnected as soon as the call returns.
const leaving = document.createElement('zero-counter');
leaving.getAttribute = function (name) {
  this.remove();
  return HTMLElement.prototype.getAttribute.call(this, name);
};
document.body.append(leaving);
check('removed during its connect: disconnected after it',
  leaving.zeroInstance === undefined && leaving.shadowRoot.children.length === 0);

// MaxCounters is 64: elements that come and go must give their slots back.
let fresh = 0;
for (let i = 0; i < 200; i++) {
  const e = counter(String(i));
  if (label(e) === String(i)) fresh++;
  e.remove();
}
check('200 counters, one at a time, all get a slot', fresh === 200);

console.log(failures === 0 ? 'All checks passed.' : `${failures} checks FAILED.`);
process.exit(failures);

import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { once } from 'node:events';
import { gzipSync } from 'node:zlib';
import { pathToFileURL } from 'node:url';

// Exercise the page loader, WASM imports and Fetch over loopback.
// Resolve page-relative URLs against the local test server, as a browser would.
const dir = pathToFileURL(process.argv[2] + '/');
const { load } = await import(new URL('zero-dom.js', dir));
const { http } = await import(new URL('zero-http.js', dir));
// Only the DOM surface used by the fixture. Events come from Node's
// EventTarget, and the callbacks come from the real custom element class.
let Probe;
globalThis.HTMLElement = class extends EventTarget {
  attachShadow() { return this.shadowRoot = { replaceChildren() {} }; }
  connect() { this.isConnected = true; this.connectedCallback(); }
  disconnect() { this.isConnected = false; this.disconnectedCallback(); }
  click() { this.dispatchEvent(new Event('click')); }
};
globalThis.customElements = {
  define(tag, kind) { assert.equal(tag, 'http-probe'); Probe = kind; }
};

let pause;
const paused = new Promise(resolve => { pause = resolve; });
let requests = 0;
const server = createServer(async (req, res) => {
  if (req.url === '/http.wasm') {
    res.writeHead(200, { 'content-type': 'application/wasm' });
    res.end(await readFile(new URL('http.wasm', dir)));
    return;
  }
  assert.equal(req.headers['x-test'], 'yes');
  if (req.url === '/hold') {
    if (++requests === 1) pause(res);
    else res.end('next');
  } else if (req.url === '/gzip') {
    res.writeHead(200, { 'content-encoding': 'gzip' });
    res.end(gzipSync('hello'));
  } else if (req.url === '/move' || req.url === '/manual') {
    res.writeHead(302, { location: './get?q=1' });
    res.end('ignored');
  } else if (req.url === '/replay') {
    assert.equal(req.method, 'POST');
    req.resume();
    res.writeHead(307, { location: '/post' });
    res.end();
  } else if (req.url === '/get?q=1') {
    assert.equal(req.method, 'GET');
    res.write('he');
    setTimeout(() => res.end('llo'), 5);
  } else if (req.url === '/post') {
    assert.equal(req.method, 'POST');
    let text = '';
    req.setEncoding('utf8');
    for await (const part of req) text += part;
    assert.equal(text, 'héllo');
    res.writeHead(201, { 'x-reply': 'ok' });
    res.end('pong');
  } else if (req.url === '/head' || req.url === '/cached') {
    const head = req.url === '/head';
    assert.equal(req.method, head ? 'HEAD' : 'GET');
    res.writeHead(head ? 200 : 304, { 'content-length': '123', 'content-encoding': 'gzip' });
    res.end();
  } else {
    assert.equal(req.url, '/missing');
    res.writeHead(404);
    res.end('missing');
  }
});
server.listen(0, '127.0.0.1');
await once(server, 'listening');
const origin = 'http://127.0.0.1:' + server.address().port;
const fetch = globalThis.fetch;
let manualMode;
globalThis.fetch = (url, init) => {
  if (url === '/manual') manualMode = init.redirect;
  return fetch(new URL(url, origin), init);
};
try {
  const lines = [];
  const module = await load(origin + '/http.wasm', { http, log: line => lines.push(line) });
  assert.deepEqual(lines, ['HTTP passed']);
  assert.equal(manualMode, 'manual');
  const element = new Probe();
  element.connect();
  await module.zero_idle();
  const handles = [...element.zeroOwner.handles].sort();
  element.click();
  const held = await paused;
  element.click(); // queued, then stale before the module can process it
  element.disconnect();
  element.connect();
  const idle = module.zero_idle();
  await new Promise(resolve => setImmediate(resolve));
  assert.deepEqual(lines.slice(1), ['connected', 'started']);
  held.end('resumed');
  await idle;
  assert.deepEqual(lines.slice(1), ['connected', 'started', 'resumed', 'disconnected', 'connected']);
  assert.equal(requests, 1);
  assert.deepEqual([...element.zeroOwner.handles].sort(), handles);
  element.click(); // the replacement has exactly one active listener
  await module.zero_idle();
  assert.equal(requests, 2);
  assert.deepEqual(lines.slice(-2), ['started', 'next']);
  console.log(lines[0]);
} finally {
  server.close();
  server.closeAllConnections();
}

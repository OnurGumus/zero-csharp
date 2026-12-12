import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { once } from 'node:events';
import { pathToFileURL } from 'node:url';

// Exercise the page loader, WASM imports and Fetch over loopback.
// Resolve page-relative URLs against the local test server, as a browser would.
const dir = pathToFileURL(process.argv[2] + '/');
const { load } = await import(new URL('zero-dom.js', dir));
const { http } = await import(new URL('zero-http.js', dir));
const server = createServer(async (req, res) => {
  if (req.url === '/http.wasm') {
    res.writeHead(200, { 'content-type': 'application/wasm' });
    res.end(await readFile(new URL('http.wasm', dir)));
    return;
  }
  assert.equal(req.headers['x-test'], 'yes');
  if (req.url === '/get?q=1') {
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
globalThis.fetch = (url, init) => fetch(new URL(url, origin), init);
try {
  const lines = [];
  await load(origin + '/http.wasm', { http, log: line => lines.push(line) });
  assert.deepEqual(lines, ['HTTP passed']);
  console.log(lines[0]);
} finally {
  server.close();
}

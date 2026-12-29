// Check the canvas contract against real WASM without a browser or a server.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const bytes = readFileSync('bin/wasm/PixelPost/PixelPost.wasm');
const module = new WebAssembly.Module(bytes);
assert.deepEqual(WebAssembly.Module.imports(module), []);
const { memory, render, width, height, documentBytes, stateBytes } =
  new WebAssembly.Instance(module).exports;
const size = width() * height() * 4;
const used = size + documentBytes() + stateBytes();
const base = memory.grow(Math.ceil((used + 1) / 65536)) * 65536;
const pixels = new Uint8Array(memory.buffer, base, size);
const doc = new Uint8Array(memory.buffer, base + size, documentBytes());
const guard = new Uint8Array(memory.buffer, base + used);
guard.fill(0x5a);
const draw = (x = -1, y = -1, pointer = 0, key = 0) =>
  render(base, 16, 0, key, x, y, pointer, 3);
assert.equal(draw(), 3);
const start = doc.slice();
assert.equal(draw(0, 0, 3), 3);
draw(width() - 1, height() - 1, 1);
assert.equal(draw(), 259, 'one save when the stroke ends');
assert.equal(draw(), 3);
assert.deepEqual([...pixels.slice(0, 4)], [238, 129, 146, 255]);
assert.deepEqual([...pixels.slice(-4)], [238, 129, 146, 255]);
assert.equal(draw(-1, -1, 0, 32), 259);
assert.deepEqual(doc, start, 'undo the entire stroke');
for (const n of [-2147483648, -1, 2147483647]) draw(n, n, 3);
assert.deepEqual(doc, start, 'out-of-range pointer');
for (const address of [0, 65536, 0xffffffff]) assert.equal(render(address), 0);
assert(guard.every(b => b === 0x5a));
console.log('ok   PixelPost (' + bytes.length + ' bytes WASM, no imports)');

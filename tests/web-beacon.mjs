// Test the shipped module through its public interface. Read the route from
// the rendered map so the test needn't know the maze generator or camera layout.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

const read = name => readFileSync(process.argv[2] + "/" + name);
const wasm = read("Beacon.wasm");
const total = wasm.length + read("game.js").length + read("index.html").length;
const game = new WebAssembly.Module(wasm);
assert.deepEqual(WebAssembly.Module.imports(game), []);
assert(wasm.length < 2000, "Beacon should fit in 2 KB of uncompressed WASM");

const { render, memory } = new WebAssembly.Instance(game).exports;
const address = memory.grow(19) * 65536;
const pixels = new Uint32Array(memory.buffer, address, 640 * 480);
const tile = (x, y) => pixels[(19 + y * 6) * 640 + 19 + x * 6];
const directions = [[1, 0], [0, 1], [-1, 0], [0, -1]];

function solve(seed) {
    new Uint8Array(memory.buffer, address).fill(0);
    const frame = (ms, keys) => render(ms, keys, address, seed);
    assert.equal(frame(0, 0), 0);
    assert(pixels.every(pixel => pixel >>> 24 === 255));
    assert.equal(tile(1, 1), 0xffedff57);
    assert.equal(tile(11, 11), 0xff4cafff);

    const queue = [[1, 1, []]];
    const seen = new Set([14]);
    for (const [x, y, path] of queue) {
        for (const [dir, [dx, dy]] of directions.entries()) {
            const u = x + dx, v = y + dy, id = v * 13 + u;
            if (seen.has(id) || tile(u, v) === 0xff20110b) continue;
            assert(u > 0 && u < 12 && v > 0 && v < 12);
            queue.push([u, v, [...path, dir]]);
            seen.add(id);
        }
    }
    assert.equal(seen.size, 71); // 36 rooms and 35 connecting passages
    const route = queue.find(([x, y]) => x === 11 && y === 11)[2];

    // A second at full reverse should stop against the starting wall.
    const initial = pixels.slice();
    for (let i = 0; i < 20; i++) assert.equal(frame(50, 8), 0);
    assert.equal(tile(1, 1), 0xffedff57);
    assert(!pixels.every((pixel, i) => pixel === initial[i]));

    new Uint8Array(memory.buffer, address).fill(0);
    let heading = 0, won = 0;
    for (const dir of route) {
        if (dir !== heading) {
            const turn = (dir - heading + 4) % 4 === 1 ? 4 : 1;
            // Thirteen equal steps rotate the camera by a quarter turn.
            for (let i = 0; i < 13; i++) frame(400 * Math.tan(Math.PI / 26), turn);
            heading = dir;
        }
        // One cell at three cells per second.
        for (let i = 0; i < 7; i++) won = frame(1000 / 21, 2);
    }
    assert.equal(won, 1, "route must reach the gate");
}

for (const seed of [0, -1, 0x58a139cd]) solve(seed);
console.log(`ok   Beacon (${wasm.length} bytes WASM, ${total} bytes including HTML and JS)`);

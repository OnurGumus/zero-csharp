// Test both shipped modules through their public interface. Read the route from
// the rendered map so the test needn't know the maze generator or camera layout.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

function load(folder, ext, language, other) {
    const read = name => readFileSync(process.argv[2] + folder + "/" + name);
    const wasm = read("Beacon.wasm");
    const js = read("game.js").length;
    const html = read("index.html");
    assert(html.includes(`https://github.com/OnurGumus/zero-csharp/blob/master/web/Beacon/Beacon.${ext}>View ${language} source`));
    assert(html.includes(`href="${other}">Play in `));
    const total = wasm.length + js + html.length;
    const bytes = n => n.toLocaleString("en-US");
    assert(html.includes(`${bytes(wasm.length)} bytes of WASM`));
    assert(html.includes(`+ ${bytes(js)} JS + ${bytes(html.length)} HTML`));
    assert(html.includes(`${bytes(total)} bytes</b> uncompressed`));
    const game = new WebAssembly.Module(wasm);
    assert.deepEqual(WebAssembly.Module.imports(game), []);
    assert(wasm.length < 2000, `Beacon (${language}) should fit in 2 KB of uncompressed WASM`);

    const { render, memory } = new WebAssembly.Instance(game).exports;
    const address = memory.grow(19) * 65536;
    assert.equal(render(0, 0, 0, 0), 0);
    assert.equal(render(0, 0, 0xffffffff, 0), 0);
    return {
        frame: (ms, keys, seed) => render(ms, keys, address, seed),
        reset: () => new Uint8Array(memory.buffer, address).fill(0),
        image: Buffer.from(memory.buffer, address, 640 * 480 * 4),
        size: `${language}: ${wasm.length} bytes WASM, ${total} bytes including HTML and JS`
    };
}

const cs = load("", "cs", "C#", "fsharp/");
const fs = load("/fsharp", "fs", "F#", "../");

function reset() {
    cs.reset();
    fs.reset();
}

// Compare every frame, including turns, collisions and the winning step.
function render(ms, keys, seed) {
    const won = cs.frame(ms, keys, seed);
    assert.equal(fs.frame(ms, keys, seed), won);
    assert(fs.image.equals(cs.image), `different frames at seed ${seed}, keys ${keys}, ms ${ms}`);
    return won;
}

const pixels = new Uint32Array(cs.image.buffer, cs.image.byteOffset, 640 * 480);
const tile = (x, y) => pixels[(19 + y * 6) * 640 + 19 + x * 6];
const directions = [[1, 0], [0, 1], [-1, 0], [0, -1]];

function solve(seed) {
    reset();
    const frame = (ms, keys) => render(ms, keys, seed);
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

    // Walk into the starting wall. Another half second of reverse should
    // leave the camera still, and walking away should move it again.
    const initial = pixels.slice();
    for (let i = 0; i < 10; i++) assert.equal(frame(50, 8), 0);
    assert.equal(tile(1, 1), 0xffedff57);
    const stopped = pixels.slice();
    assert(pixels.some((pixel, i) => pixel !== initial[i]));
    for (let i = 0; i < 10; i++) frame(50, 8);
    assert(pixels.every((pixel, i) => pixel === stopped[i]));
    frame(50, 2);
    assert(pixels.some((pixel, i) => pixel !== stopped[i]));

    reset();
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

// These two approaches used to put the camera within 0.002 tiles of a
// wall. Its horizontal seam then filled all 480 pixels of the center ray.
function checkSeams(approach) {
    let dark = 0;
    for (let row = 0; row < 480; row++)
        if (pixels[row * 640 + 320] === 0xff261407) dark++;
    assert(dark > 0 && dark < 20, `${approach}: ${dark} seam pixels`);
}

const step = (ms, keys) => render(ms, keys, 0);
reset();
for (let i = 0; i < 69; i++) step(50, 2);
step(49.6, 2);
checkSeams("straight wall");

reset();
for (let i = 0; i < 7; i++) step(400 * Math.tan(Math.PI / 28), 4);
for (let i = 0; i < 4; i++) step(50, 2);
step(35.3, 2);
checkSeams("diagonal corner");
for (let i = 0; i < 10; i++) step(50, 2);
assert.equal(tile(3, 1), 0xffedff57, "slide along the wall");

console.log(`ok   Beacon (${cs.size}, ${fs.size})`);

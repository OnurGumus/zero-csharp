// Exercise the module and browser host copied to the built documentation.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runWasm } from '../output/content/run-wasm.js';

const page = readFileSync('output/guides/zeroscript/run-zeroscript.html', 'utf8');
assert.match(page, /data-exercise="ZeroScriptRunner"/);
const wasm = readFileSync('output/wasm/ZeroScriptRunner.wasm');
for (const [stdin, output, exitCode] of [
  ['var a=array(3); a[1]=21; return a.Where(x=>x>0).Select(x=>x*2).Sum();', '42', 0],
  ['let tier = "gold"; if (tier == "gold") { return 2000; } return 2500;', '2000', 0],
  ['return "blå 😀";', 'blå 😀', 0],
  ['let a = scope { let tmp = array(0); yield "blå 😀"; }; return a;', 'blå 😀', 0],
  ['return 1 / 0;', 'ArithmeticError', 1],
  ['return 2 + ;', 'SyntaxError', 1],
  ['while (true) {} return 0;', 'FuelExhausted', 1],
]) {
  const result = await runWasm(wasm, { stdin });
  assert.equal(result.exitCode, exitCode);
  assert.equal(result.output, output + '\n');
}
console.log('PASS ZeroScript playground');

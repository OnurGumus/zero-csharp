const { test } = require('node:test');
const assert = require('node:assert/strict');
const { invoke } = require('../cli');
const snippets = require('../snippets.json');

const options = { input: 20, text: 'gold', fuel: 1000 };

test('check never starts the program', async () => {
  for (const rule of ['return 1 / 0;', 'while (true) {} return 0;']) {
    assert.deepEqual(await invoke(rule), { status: 'Ready', diagnostics: [] });
    const run = await invoke(rule, options);
    assert.equal(run.status, rule.startsWith('return') ? 'ArithmeticError' : 'FuelExhausted');
  }
});

test('diagnostics use UTF-16 offsets, even after an emoji and CRLF', async () => {
  const source = 'let x = "😀";\r\nreturn 2 + ;';
  const [issue] = (await invoke(source)).diagnostics;
  assert.equal(issue.code, 'SyntaxError');
  assert.equal(issue.offset, source.lastIndexOf(';'));
  assert.equal(issue.line, 2);
  assert.equal(issue.column, 12);
  const oversized = await invoke(' '.repeat(50000));
  assert.equal(oversized.status, 'CompileLimitExceeded');
  assert.equal(oversized.diagnostics[0].offset, 4096);
});

test('snippet defaults are complete, executable rules', async () => {
  const expected = { zsprice: 16, zsfn: 40, zssum: 210, zsquery: 42 };
  for (const { prefix, body } of Object.values(snippets)) {
    const defaults = { 0: '' };
    const source = body.join('\n').replace(/\$\{(\d+):([^}]+)\}/g, (_, id, value) =>
      defaults[id] = value).replace(/\$(\d+)/g, (_, id) => defaults[id]);
    const result = await invoke(source, options);
    assert.equal(result.status, 'Completed', source);
    assert.equal(result.value, expected[prefix]);
  }
});

test('run preserves literal input and measures the work', async () => {
  assert.equal((await invoke('return "blå 😀";', options)).value, 'blå 😀');
  const text = '"cost" & $1';
  const result = await invoke('return text;', { ...options, text });
  assert.equal(result.value, text);
  assert.equal(result.heapWordsUsed, text.length + 1);
  assert.ok(result.fuelUsed > text.length);
});

test('a canceled check can be replaced', async () => {
  const controller = new AbortController();
  const pending = invoke('return 0;', null, controller.signal);
  controller.abort();
  await assert.rejects(pending);
  assert.equal((await invoke('return 42;')).status, 'Ready');
});

const { test } = require('node:test');
const assert = require('node:assert/strict');
const { preview, previews } = require('./preview');

function variable(value) {
  return {name: 'data', value, memoryReference: 'header'};
}

function memory(length, data) {
  const header = Buffer.alloc(8);
  header.writeUInt32LE(0x1000);
  header.writeInt32LE(length, 4);
  return async (command, args) => {
    if (command === 'evaluate') {
      assert.equal(args.expression, 'data._reference');
      assert.equal(args.frameId, 42);
      return {memoryReference: 'first'};
    }
    assert.equal(command, 'readMemory');
    const bytes = args.memoryReference === 'first' ? data : Buffer.concat([header, data]);
    return {data: bytes.subarray(args.offset, args.offset + args.count).toString('base64')};
  };
}

test('span respects its UTF-16 length, including embedded zeros and surrogate pairs', async () => {
  const text = 'tea\0🍵';
  for (const type of ['Span<char>', 'ReadOnlySpan<char>']) {
    const request = memory(text.length, Buffer.from(text + 'extra', 'utf16le'));
    const result = await preview(request, 42, variable(type));
    assert.equal(result.summary, JSON.stringify(text));
    assert.equal(result.items.length, text.length);
  }
});

test('empty spans never dereference a null pointer', async () => {
  const result = await preview(async command => {
    assert.equal(command, 'readMemory');
    return {data: Buffer.alloc(8).toString('base64')};
  }, 42, variable('Span<char>'));
  assert.equal(result.summary, '""');
});

test('arrays start after the header and preserve signed values and 64-bit precision', async () => {
  const data = Buffer.alloc(16);
  data.writeBigInt64LE(-7n);
  data.writeBigInt64LE(9007199254740993n, 8);
  const result = await preview(memory(2, data), 42, variable('long[]'));
  assert.equal(result.summary, '[-7, 9007199254740993]');
  assert.deepEqual(result.items, ['-7', '9007199254740993']);
});

test('only reads a bounded prefix and skips invalid lengths', async () => {
  const large = await preview(memory(1000000, Buffer.alloc(64)), 42, variable('byte[]'));
  assert.equal(large.items.length, 64);
  assert.match(large.summary, /…/);
  assert.equal(await preview(memory(-1, Buffer.alloc(0)), 42, variable('int[]')), undefined);
});

test('localized scope names and unavailable scopes do not hide WASM values', async () => {
  const read = memory(2, Buffer.from([1, 2]));
  const results = await previews((command, args) => {
    if (command === 'scopes') return {scopes: [
      {name:'Parameter', variablesReference: 1},
      {name:'Global', variablesReference: 2},
      {name:'Lokale Variablen', variablesReference: 3}
    ]};
    if (command === 'variables') {
      if (args.variablesReference === 2) throw Error('Scope unavailable');
      return {variables: [{...variable('byte[]'), name:'data' + args.variablesReference}]};
    }
    return read(command, args);
  }, 42);
  assert.deepEqual(results.map(row => row.name), ['data1', 'data3']);
});

test('unreadable, unsupported and partially available locals leave other previews intact', async () => {
  const read = memory(2, Buffer.from([1, 2]));
  const results = await previews((command, args) => {
    if (command === 'scopes') return {scopes: [{name:'Locals', variablesReference: 1}]};
    if (command === 'variables') return {variables: [
      variable('object[]'), variable('int[]'), variable('byte[]')
    ]};
    return read(command, args);
  }, 42);
  assert.deepEqual(results.map(row => row.summary), ['[1, 2]']);
});

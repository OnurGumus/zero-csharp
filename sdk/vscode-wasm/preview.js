// DAP readMemory is relative to a variable. A wasm32 array's data follows
// the type pointer and length. A span stores a reference and a length.
const primitive = new Map([
  ['bool', [1, (b, i) => !!b[i]]],
  ['char', [2, (b, i) => String.fromCharCode(b.readUInt16LE(i))]],
  ['byte', [1, (b, i) => b[i]]], ['sbyte', [1, (b, i) => b.readInt8(i)]],
  ['short', [2, (b, i) => b.readInt16LE(i)]], ['ushort', [2, (b, i) => b.readUInt16LE(i)]],
  ['int', [4, (b, i) => b.readInt32LE(i)]], ['uint', [4, (b, i) => b.readUInt32LE(i)]],
  ['long', [8, (b, i) => b.readBigInt64LE(i)]], ['ulong', [8, (b, i) => b.readBigUInt64LE(i)]],
  ['float', [4, (b, i) => b.readFloatLE(i)]], ['double', [8, (b, i) => b.readDoubleLE(i)]]
]);
primitive.set('nint', primitive.get('int'));
primitive.set('nuint', primitive.get('uint'));

async function read(request, memoryReference, offset, count) {
  const response = await request('readMemory', { memoryReference, offset, count });
  const bytes = Buffer.from(response.data, 'base64');
  if (bytes.length !== count) throw Error('Incomplete WASM value');
  return bytes;
}

async function preview(request, frameId, variable) {
  const { name, value, memoryReference } = variable;
  const match = /^(?:(?:ReadOnly)?Span<(\w+)>|(\w+)\[\])$/.exec(value);
  if (!match || !memoryReference) return;
  const element = match[1] || match[2];
  if (!primitive.has(element)) return;
  const [size, decode] = primitive.get(element);
  const header = await read(request, memoryReference, 0, 8);
  const length = header.readInt32LE(4);
  if (length < 0 || length > 0xffffffff / size) return;
  const count = Math.min(length, element === 'char' ? 256 : 64);
  let reference = memoryReference;
  let offset = 8;
  if (match[1] && count) {
    // Ask the DWARF expression evaluator for a reference to the first
    // element. Never interpret the span as a zero-terminated C string.
    if (!header.readUInt32LE() || !/^[a-zA-Z_]\w*$/.test(name)) return;
    const first = await request('evaluate', {
      frameId, context: 'watch', expression: name + '._reference'
    });
    if (!first.memoryReference) return;
    reference = first.memoryReference;
    offset = 0;
  }
  const bytes = count ? await read(request, reference, offset, count * size) : Buffer.alloc(0);
  const items = Array.from({length: count}, (_, i) => decode(bytes, i * size));
  let summary;
  if (element === 'char') {
    const text = items.join('');
    const shown = match[2] ? text.replace(/\0+$/, '') : text;
    const zeros = text.length - shown.length;
    summary = JSON.stringify(shown) + (zeros ? ' + ' + zeros + ' × \\0' : '');
    if (count < length) summary += '…';
  } else {
    summary = '[' + items.slice(0, 8).join(', ') + (length > 8 ? ', …' : '') + ']';
  }
  return { name, type: value, length, summary,
    items: items.map(item => element === 'char' ? JSON.stringify(item) : String(item)) };
}

async function previews(request, frameId) {
  const { scopes } = await request('scopes', { frameId });
  const results = [];
  for (const scope of scopes) {
    // Adapters localize scope names. Let preview select supported values.
    let variables;
    try {
      ({ variables } = await request('variables', { variablesReference: scope.variablesReference }));
    } catch {
      // One unavailable scope must not hide the remaining values.
      continue;
    }
    for (const variable of variables) {
      try {
        const row = await preview(request, frameId, variable);
        if (row) results.push(row);
      } catch {
        // An unavailable local or a failed read must not hide the others.
      }
    }
  }
  return results;
}

module.exports = { previews, preview };

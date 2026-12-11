// The Kanban module (Page.cs) as JavaScript functions: titles go in as
// UTF-16 in the module's memory, the board comes back as JSON. Every function
// changes the board in C# and returns what it looks like now:
//
//   { message: '', board: { doingLimit: 3, columns: [
//       { name: 'todo', cards: [{ id: 2, title: 'Ship it' }] }, … ] } }
//
// message says why the last change was refused ('' when it wasn't). No Lit
// here: kanban.js draws the board, and tests/web-kanban.mjs tests this file
// under Node.

import { load } from './zero-dom.js';

const utf8 = new TextDecoder();

export async function openBoard(url = 'Kanban.wasm', options) {
  const m = await load(url, options);

  // A title into the module's input; returns its length in UTF-16 units. One
  // longer than the input is cut there, and the module refuses it as too long.
  const write = title => {
    const size = m.kanban_input_size();
    const input = new Uint16Array(m.memory.buffer, m.kanban_input(), size);
    for (let i = 0; i < Math.min(title.length, size); i++) input[i] = title.charCodeAt(i);
    return title.length;
  };

  const snapshot = () => {
    const length = m.kanban_snapshot();
    const bytes = new Uint8Array(m.memory.buffer, m.kanban_snapshot_at(), length);
    return JSON.parse(utf8.decode(bytes));
  };

  return {
    memory: m.memory,
    snapshot,
    add: title => (m.kanban_add(write(title)), snapshot()),
    rename: (id, title) => (m.kanban_rename(id, write(title)), snapshot()),
    // column: 0 To do, 1 Doing, 2 Done; position: 0 is the top, past the end
    // is the bottom.
    move: (id, column, position) => (m.kanban_move(id, column, position), snapshot()),
    remove: id => (m.kanban_remove(id), snapshot()),
  };
}

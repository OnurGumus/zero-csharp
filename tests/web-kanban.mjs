// Test: the Kanban page's module (web/Kanban/Page.cs) through board.js, as
// the page calls it, under Node. Lit's half (kanban.js) isn't loaded: it
// comes from a CDN and needs a real DOM. ./test.sh --wasm runs it after
// ./build.sh --wasm Kanban: node tests/web-kanban.mjs bin/wasm/Kanban.
// Prints what it checks; exit code = number of failed checks.

import { readFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const folder = resolve(process.argv[2] ?? 'bin/wasm/Kanban');
const bytes = await readFile(`${folder}/Kanban.wasm`);
globalThis.fetch = async () => new Response(bytes, { headers: { 'content-type': 'application/wasm' } });
const { openBoard } = await import(pathToFileURL(`${folder}/board.js`).href);
const said = [];
const board = await openBoard('Kanban.wasm', { log: line => said.push(line) });

let failures = 0;
function check(name, ok) {
  console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}`);
  if (!ok) failures++;
}
const titles = (state, c) => state.board.columns[c].cards.map(card => card.title).join(' | ');
const idOf = (state, title) =>
  state.board.columns.flatMap(c => c.cards).find(card => card.title === title)?.id;

let s = board.snapshot();
check('Main ran and filled the board', said.includes('kanban ready')
  && titles(s, 0) === 'Ship it' && titles(s, 1) === 'Draw it with Lit'
  && titles(s, 2) === "Write the board's rules in C#");
check('three columns in order, with Doing\'s limit',
  s.board.columns.map(c => c.name).join() === 'todo,doing,done' && s.board.doingLimit === 3);

s = board.add('  Test it with Node  ');
check('add: trimmed, at the end of To do', titles(s, 0) === 'Ship it | Test it with Node' && s.message === '');
s = board.add('Ünïcödé ✓ and "quotes" \\ too');
check('a title with any characters comes back the same',
  idOf(s, 'Ünïcödé ✓ and "quotes" \\ too') !== undefined);
s = board.add('   ');
check('an empty title is refused, and says why', s.message === 'A card needs a title.');
s = board.add('x'.repeat(61));
check('61 characters are too many', s.message === 'Titles are at most 60 characters.');
s = board.add('x'.repeat(5000));
check('a title longer than the input is too long too', s.message === 'Titles are at most 60 characters.');
s = board.add('x'.repeat(60));
check('60 are fine, and the message clears', s.message === '' && titles(s, 0).endsWith('x'.repeat(60)));

const ship = idOf(s, 'Ship it'), test = idOf(s, 'Test it with Node');
s = board.move(ship, 1, 1e9);
s = board.move(test, 1, 0);
check('move: to the top and the bottom of Doing',
  titles(s, 1) === 'Test it with Node | Draw it with Lit | Ship it');
s = board.move(idOf(s, 'x'.repeat(60)), 1, 0);
check('a fourth card in Doing is refused',
  s.message === 'Doing is full: finish a card first.' && s.board.columns[1].cards.length === 3);
s = board.move(ship, 1, 0);
check('reordering within Doing is fine', titles(s, 1) === 'Ship it | Test it with Node | Draw it with Lit');
s = board.rename(ship, 'Ship it today');
check('rename', titles(s, 1).startsWith('Ship it today |'));
s = board.rename(ship, '');
check('a rename to nothing is refused and keeps the title',
  s.message === 'A card needs a title.' && titles(s, 1).startsWith('Ship it today |'));
s = board.remove(ship);
check('remove', !titles(s, 1).includes('Ship it today'));
s = board.remove(ship);
check('a card removed twice: gone', s.message === 'That card is gone.');
s = board.move(test, 7, 0);
check('no column 7', s.message === 'There is no such column.');

// Adding until the board is full: 64 cards.
let count = s.board.columns.reduce((n, c) => n + c.cards.length, 0);
while (count < 64) { s = board.add(`card ${count}`); count++; }
s = board.add('one too many');
check('the 65th card is refused', s.message === 'The board is full: remove a card first.');

// The module's memory doesn't grow however long the page stays open.
const before = s.board.columns.flatMap(c => c.cards).length;
board.snapshot();
const bytes0 = board.memory.buffer.byteLength;
const tooLong = 'x'.repeat(61);
for (let i = 0; i < 2000; i++) {
  board.move(test, i % 3, i);
  board.rename(test, `round ${i}`);
  board.rename(test, tooLong);
}
s = board.snapshot();
check('2000 moves and renames later: the same cards, the same memory',
  s.board.columns.flatMap(c => c.cards).length === before && idOf(s, 'round 1999') === test
  && board.memory.buffer.byteLength === bytes0);

console.log();
console.log(failures === 0 ? 'All checks passed.' : `${failures} checks failed.`);
process.exit(failures);

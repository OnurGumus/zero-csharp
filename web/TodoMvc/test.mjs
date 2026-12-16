// Run the same requests and browser interactions on both hosts. The page
// assets are shared, but each test gets its own working directory and DB.
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { mkdtemp, rm, symlink } from 'node:fs/promises';
import { createServer } from 'node:net';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { DatabaseSync } from 'node:sqlite';
import { chromium } from 'playwright';

async function start(cwd, host) {
  const socket = createServer().listen(0, '127.0.0.1');
  await once(socket, 'listening');
  const { port } = socket.address();
  await new Promise(done => socket.close(done));
  const child = spawn(host[0], [...host.slice(1), String(port)], {
    cwd, stdio: 'inherit',
    env: { ...process.env, Logging__LogLevel__Default: 'Warning' }
  });
  const url = 'http://127.0.0.1:' + port;
  const stop = async () => {
    if (child.exitCode !== null || child.signalCode) return;
    const ended = once(child, 'exit');
    child.kill();
    await ended;
  };
  for (let i = 0; i < 100; i++) {
    if (child.exitCode !== null || child.signalCode) break;
    try {
      const res = await fetch(url + '/api/todos');
      if (res.ok) return { url, stop, initial: await res.json() };
    } catch { /* listener not ready */ }
    await delay(50);
  }
  await stop();
  throw Error('Server did not start');
}

async function checkModule(browser, url) {
  // Exercise the actual page module through JSPI, including response
  // parsing and request lifetimes, without touching the test database.
  const page = await browser.newPage();
  await page.route(url + '/', r => r.fulfill({contentType:'text/html', body:'<main></main>'}));
  await page.goto(url);
  const stable = await page.evaluate(async () => {
    const { load } = await import('/zero-dom.js');
    const { http } = await import('/zero-http.js');
    const m = await load('/TodoMvc.wasm', { http });
    const rows = Array.from({length: 1000}, (_, i) => ({
      id: (9007199254740993n + BigInt(i)).toString(), title: 'Task ' + i + ' 🍵', done: !!(i % 2)
    }));
    let response = rows;
    let calls = 0;
    window.fetch = async (url, init) => {
      calls++;
      if (url !== '/api/todos' || init.method !== 'GET' || init.headers.get('X-Todo') !== '1')
        throw Error('Unexpected request');
      return Array.isArray(response) ? Response.json(response) : new Response(response);
    };
    const view = async tab => {
      const n = await m.todo_view(tab);
      const bytes = new Uint8Array(m.memory.buffer, await m.todo_view_at(), n);
      return JSON.parse(new TextDecoder().decode(bytes));
    };
    if (await m.todo_view(3) !== 0 || await m.todo_change(await m.todo_limit() + 1, -1) ||
        await m.todo_delete(0) || await m.todo_toggle(-1, 2) || calls)
      throw Error('Invalid input reached the server');
    // Grow both JSON buffers after the first (empty) render. Page.View
    // guards against heap allocations, including replaced backing arrays.
    const title = '用'.repeat(200);
    for (const count of [0, 4, 16, 64, 256, 1000, 0, 1000]) {
      response = rows.slice(0, count).map(row => ({...row, title}));
      if (!await m.todo_load()) throw Error('Resize load failed');
      const state = await view(0);
      if (state.visible.length !== count || state.visible.some(row => row.title !== title))
        throw Error('Corrupted view after resize');
    }
    response = rows;
    let size;
    for (let i = 0; i < 36; i++) {
      if (!await m.todo_load()) throw Error('Load failed');
      const tab = i % 3;
      const state = await view(tab);
      if (state.counts.join() !== '1000,500,500' || state.visible.length !== (tab ? 500 : 1000))
        throw Error('Invalid projection');
      state.visible.forEach((task, j) => {
        const index = tab ? 2 * j + tab - 1 : j;
        if (task.row !== index || task.id !== rows[index].id || task.title !== rows[index].title ||
            task.done !== rows[index].done) throw Error('Invalid row');
      });
      if (i === 8) size = m.memory.buffer.byteLength;
    }
    const stable = size === m.memory.buffer.byteLength;
    const beforeEdit = calls;
    await m.todo_begin(1);
    await m.todo_begin(-2);
    await m.todo_begin(rows.length);
    if ((await view(0)).edit !== 1 || await m.todo_change(0, 0) ||
        await m.todo_delete(-1) || await m.todo_delete(rows.length) ||
        await m.todo_toggle(-2, 1) || calls !== beforeEdit)
      throw Error('Invalid row changed the editor or reached the server');
    await m.todo_cancel();
    if ((await view(0)).edit !== -1 || await m.todo_change(0, 1) || calls !== beforeEdit)
      throw Error('Cancelled edit reached the server');

    // Even a failure late in the reply must preserve the entire snapshot.
    await m.todo_begin(rows.length - 1);
    const confirmed = await view(0);
    const first = {id:'2', title:'Unconfirmed', done:true};
    const badUtf8 = new TextEncoder().encode(JSON.stringify([first]));
    badUtf8[badUtf8.indexOf('U'.charCodeAt(0))] = 0xff;
    const invalidReplies = [
      '', '[', '[]x', '[{},]', '[' + JSON.stringify(first) + ',',
      '[{"id":"2","title":"bad\\q","done":false}]',
      '[{"id":"2","title":"\\uD800","done":false}]',
      '[{"id":"2","title":"\\uDC00","done":false}]',
      '[{"id":"2","title":"\\u00g0","done":false}]',
      badUtf8,
      '[{"id":"2","title":"a","title":"b","done":true}]',
      [{...first, unexpected:true}],
      [...rows, {id:'9999999999999999', title:'Overflow', done:false}],
      [{...first, id:'0'}],
      [first, {...first, id:'1'}],
      [first, {...first}],
      [first, {...first, id:'3', title:'x'.repeat(201)}],
      [first, {...first, id:'3', title:' \t \u2003 '}],
      [first, {...first, id:'3', title:'bad\0text'}],
      [first, {...first, id:'3', title:' padded '}],
      [first, {...first, id:'3', done:1}]
    ];
    const beforeInvalid = calls;
    for (const invalid of invalidReplies) {
      response = invalid;
      if (await m.todo_load()) throw Error('Accepted invalid snapshot');
      const after = await view(0);
      if (!after.error || JSON.stringify({...after, error:''}) !== JSON.stringify(confirmed))
        throw Error('Rejected snapshot changed confirmed tasks or selection');
    }
    // A literal replacement character is valid, unlike malformed UTF-8.
    response = ' [ { "done":true, "title":"\\uD83C\\uDF75\\t\\n\\"\\\\\\/�", "id":"2" } ] ';
    if (!await m.todo_load()) throw Error('Refresh after rejection failed');
    const fresh = await view(0);
    if (fresh.edit !== -1 || fresh.error || fresh.counts.join() !== '1,0,1' ||
        fresh.visible[0].title !== '🍵\t\n"\\/�')
      throw Error('Successful refresh did not reset editor and error');
    if (calls !== beforeInvalid + invalidReplies.length + 1)
      throw Error('Expected one request per load during rejection and recovery');
    return stable;
  });
  await page.close();
  assert.equal(stable, true, 'WASM memory grew after warmup');
}

async function checkApi(url) {
  const send = async (method, suffix, body, status = 200, headers = {'X-Todo':'1'}) => {
    const res = await fetch(url + '/api/todos' + suffix, { method, body, headers });
    assert.equal(res.status, status, method + ' ' + suffix);
    if (status === 200) return res.json();
  };
  assert.deepEqual(await send('PATCH', '', '1'), []);
  assert.deepEqual(await send('DELETE', ''), []);
  await send('POST', '', '  ', 400);
  await send('POST', '', 'a\0b', 400);
  await send('POST', '', 'x'.repeat(201), 400);
  await send('POST', '', 'cross-origin form', 400, {});
  await send('PATCH', '', 'maybe', 400);
  await send('DELETE', '/-1', undefined, 400);
  await send('PUT', '/123', 'absent', 404);
  const title = "O'Brien <script> 🍵 " + 'x'.repeat(180);
  assert.equal(title.length, 200);
  const [row] = await send('POST', '', '  ' + title + ' ');
  assert.deepEqual(row, {id:'1', title, done:false});
  for (const text of ['\uFEFF', '\uFEFFtitle']) {
    assert.deepEqual(await send('PUT', '/1', text), [{...row, title:text}]);
  }
  await send('PATCH', '/1', '\uFEFF1', 400);
  assert.deepEqual(await send('PUT', '/1', '   '), []);
  assert.equal((await fetch(url + '/todos.db')).status, 404);
}

// Fill the rest in one statement. Exercise the largest snapshot across
// SQLite, the HTTP server, the page's fixed buffer and the rendered list.
async function checkCapacity(browser, cwd, url) {
  const db = new DatabaseSync(join(cwd, 'todos.db'));
  try {
    db.exec(`WITH RECURSIVE n(x) AS (
        SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<999
      ) INSERT INTO todos(title,done) SELECT 'Task ' || x, x%2 FROM n`);
  } finally {
    db.close();
  }
  const page = await browser.newPage();
  page.setDefaultTimeout(8000);
  await page.goto(url + '/#/completed');
  await page.locator('.title').nth(499).waitFor();
  assert.equal(await page.locator('.title').last().innerText(), 'Task 999');
  assert.equal(await page.locator('footer span').innerText(), '500 items left');
  const input = page.locator('.new-todo');
  await input.fill('One too many');
  await input.press('Enter');
  await page.locator('[role=alert]').waitFor();
  assert.match(await page.locator('[role=alert]').innerText(), /List full/);
  assert.equal(await input.inputValue(), 'One too many');
  await page.locator('.clear').click();
  await page.locator('.empty').waitFor();
  await input.press('Enter');
  await page.locator('.title').nth(500).waitFor();
  assert.equal(await page.locator('.title').last().innerText(), 'One too many');
  await page.close();
}

// Check both the response and a fresh read of committed state. Start with
// the active rows left by the other host, including the last added task.
async function checkWrites(cwd, url, initial) {
  const api = url + '/api/todos';
  const read = async () => (await fetch(api)).json();
  const write = (method, path, body) =>
    fetch(api + path, {method, body, headers: {'X-Todo': '1'}});
  const check = async (method, path, body, expected, status = 200) => {
    const response = await write(method, path, body);
    assert.equal(response.status, status);
    if (status === 200) assert.deepEqual(await response.json(), expected);
    else await response.text();
    assert.deepEqual(await read(), expected);
  };
  // Make a redundant SQL update observable even when the snapshot matches.
  const setup = new DatabaseSync(join(cwd, 'todos.db'));
  try {
    setup.exec(`CREATE TRIGGER reject_noop BEFORE UPDATE ON todos
      WHEN OLD.title = NEW.title AND OLD.done = NEW.done
      BEGIN SELECT RAISE(ABORT, 'Redundant task update'); END`);
  } finally {
    setup.close();
  }
  const path = '/' + initial[1].id;
  const changed = initial.map((row, i) => i === 1 ? {...row, done:true} : row);
  await check('PATCH', path, '1', changed);
  await check('PATCH', path, '1', changed);
  await check('PATCH', path, '0', initial);
  await check('PATCH', path, '1', changed);
  const renamed = changed.map((row, i) => i === 1 ? {...row, title:'Renamed'} : row);
  await check('PUT', path, ' Renamed ', renamed);
  await check('PUT', path, 'Renamed', renamed);
  await check('PUT', path, 'x'.repeat(201), renamed, 400);
  await check('PUT', path, 'a\0b', renamed, 400);
  // This list has both active and completed rows. An invalid item ID
  // must never fall back to setting all rows or clearing completed ones.
  for (const id of ['0', 'bad', '9223372036854775808']) {
    await check('PATCH', '/' + id, '1', renamed, 400);
    await check('DELETE', '/' + id, undefined, renamed, 400);
  }
  await check('PATCH', path, '', renamed, 400);
  await check('PATCH', path, '2', renamed, 400);
  await check('PATCH', '', '01', renamed, 400);
  await check('DELETE', '/999999', undefined, renamed, 404);
  const survivors = initial.filter((_, i) => i !== 1);
  await check('DELETE', '', undefined, survivors);
  await check('DELETE', path, undefined, survivors, 404);
  const rest = survivors.slice(1);
  await check('DELETE', '/' + survivors[0].id, undefined, rest);
  await check('PATCH', '', '1', rest.map(row => ({...row, done:true})));
  await check('PATCH', '', '0', rest);

  // Two requests compete for the last slot. Either title can win.
  const db = new DatabaseSync(join(cwd, 'todos.db'));
  try {
    db.exec(`WITH RECURSIVE n(x) AS (
        SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<${999 - rest.length}
      ) INSERT INTO todos(title) SELECT 'Extra ' || x FROM n`);
  } finally {
    db.close();
  }
  const before = await read();
  assert.equal(before.length, 999);
  const names = ['First', 'Second'];
  const results = await Promise.all(names.map(title => write('POST', '', title)));
  assert.deepEqual(results.map(r => r.status).sort(), [200, 409]);
  const winner = results.findIndex(r => r.ok);
  const full = await results[winner].json();
  await results[1 - winner].text();
  assert.deepEqual(full.slice(0, -1), before);
  assert.equal(full.at(-1).title, names[winner]);
  assert.equal(full.at(-1).done, false);
  assert.deepEqual(await read(), full);
}

async function checkPage(browser, url) {
  const page = await browser.newPage({viewport: { width: 1100, height: 850 }});
  page.setDefaultTimeout(4500);
  const errors = [];
  page.on('pageerror', e => errors.push(e));
  const find = selector => page.locator(selector);
  const newTask = find('.new-todo');
  const edit = find('.edit');
  const all = find('.toggle-all');
  const wait = async selector => find(selector).first().waitFor();
  const tab = name => find('nav a').filter({hasText: name}).click();
  const add = async text => {
    await newTask.fill(text);
    await newTask.press('Enter');
    await page.waitForFunction(() => document.querySelector('.new-todo').value === '');
  };
  const titles = async (...expected) => {
    await page.waitForFunction(list => JSON.stringify(Array.from(
      document.querySelectorAll('.title'), el => el.textContent)) === JSON.stringify(list), expected);
  };
  await page.goto(url);
  await wait('.empty');
  await newTask.fill('    ');
  await newTask.press('Enter');
  await add('  Buy coffee beans  ');
  await add('Send the meeting notes');
  await add('Pick up dry cleaning');
  await add('Plan a weekend hike');
  await titles('Buy coffee beans', 'Send the meeting notes', 'Pick up dry cleaning', 'Plan a weekend hike');
  await find('.toggle').nth(1).click();
  await wait('.completed');
  await wait('footer :text("3 items left")');
  if (process.env.SCREENSHOTS)
    await page.screenshot({path: join(process.env.SCREENSHOTS, 'todos.png')});
  // Inspect the browser's actual animation groups when both snapshots
  // are ready. Waiting for this promise avoids sampling a specific frame.
  await page.evaluate(() => {
    const start = document.startViewTransition.bind(document);
    window.transitions = [];
    document.startViewTransition = update => {
      const t = start(update);
      window.transitions.push(t.ready.then(() => document.getAnimations()
        .map(a => [a.effect.pseudoElement, a.animationName])));
      return t;
    };
  });
  await tab('Completed');
  await titles('Send the meeting notes');
  const animations = await page.evaluate(() => window.transitions[0]);
  assert(animations.some(([group]) => group === '::view-transition-group(filter-underline)'));
  assert(animations.some(([group]) => group === '::view-transition-group(task-3)'));
  assert(animations.some(([group, name]) => group === '::view-transition-old(task-2)' && name === 'leave'));

  await find('.rename').click();
  await wait('.edit');
  const entering = await page.evaluate(() => window.transitions[1]);
  assert(entering.some(([group, name]) =>
    group === '::view-transition-new(editor)' && name === 'reveal-editor'));
  assert(await edit.evaluate(el => document.activeElement === el &&
    el.selectionStart === 0 && el.selectionEnd === el.value.length));
  await edit.press('Escape');
  await titles('Send the meeting notes');
  const leaving = await page.evaluate(() => window.transitions[2]);
  assert(leaving.some(([group, name]) =>
    group === '::view-transition-old(editor)' && name === 'reveal-editor'));

  await page.emulateMedia({reducedMotion: 'reduce'});
  await tab('All');
  await wait('.title:text("Buy coffee beans")');
  await find('.title').first().dblclick();
  await edit.press('Enter');
  await wait('.title:text("Buy coffee beans")');
  assert.equal(await page.evaluate(() => window.transitions.length), 3);
  await page.evaluate(() => { document.startViewTransition = undefined; });
  await page.emulateMedia({reducedMotion: 'no-preference'});
  await tab('Completed');
  await titles('Send the meeting notes');
  await page.reload();
  await titles('Send the meeting notes');
  await tab('Active');
  await titles('Buy coffee beans', 'Pick up dry cleaning', 'Plan a weekend hike');
  await find('.title').first().dblclick();
  await edit.fill('Cancel me');
  await edit.press('Escape');
  await wait('.title:text("Buy coffee beans")');
  await find('.title').first().dblclick();
  await edit.fill('  Get tea 🍵  ');
  await edit.press('Enter');
  await wait('.title:text("Get tea 🍵")');
  await find('.rename').last().click();
  await edit.fill('Hike');
  await newTask.focus();
  await wait('.title:text("Hike")');
  await find('.title').last().dblclick();
  await edit.fill('  ');
  await edit.press('Enter');
  await titles('Get tea 🍵', 'Pick up dry cleaning');
  await all.click();
  await wait('.empty');
  await wait('footer :text("0 items left")');
  await all.click();
  await titles('Get tea 🍵', 'Send the meeting notes', 'Pick up dry cleaning');
  await find('.toggle').nth(1).click();
  await titles('Get tea 🍵', 'Pick up dry cleaning');
  await find('.clear').click();
  await wait('.clear:disabled');
  await tab('All');
  await titles('Get tea 🍵', 'Pick up dry cleaning');
  await page.setViewportSize({width: 375, height: 740});
  assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
  if (process.env.SCREENSHOTS)
    await page.screenshot({path: join(process.env.SCREENSHOTS, 'mobile.png')});
  await find('.destroy').last().click();
  await titles('Get tea 🍵');
  // The hash can change while JSPI suspends the C# request. The first
  // confirmed view must honor that navigation without another HTTP call.
  const pending = Promise.withResolvers();
  await page.route('**/api/todos/*', route => pending.resolve(route), {times: 1});
  await find('.toggle').click();
  const request = await Promise.race([
    pending.promise, delay(4500, null, {ref:false})
  ]);
  assert(request, 'Missing toggle request');
  assert.equal(request.request().method(), 'PATCH');
  await tab('Completed');
  await page.waitForURL('**/#/completed');
  await request.continue();
  await wait('.completed');
  await wait('a[href="#/completed"][aria-current]');
  await find('.toggle').click();
  await wait('.empty');
  await tab('All');
  await titles('Get tea 🍵');

  // History changes do not focus a link. The edited row disappears
  // when filtered out and must get its draft back on return.
  await tab('Completed');
  await wait('.empty');
  await tab('All');
  await find('.rename').click();
  await edit.fill('Unsaved rename');
  await page.goBack();
  await wait('.empty');
  await page.goForward();
  assert.equal(await edit.inputValue(), 'Unsaved rename');
  await edit.press('Escape');
  await titles('Get tea 🍵');

  // Refresh must not resubmit a failed PUT or DELETE on blur.
  const requests = [];
  const record = req => {
    if (req.url().startsWith(url + '/api/todos')) requests.push(req.method());
  };
  page.on('request', record);
  for (const [draft, method, keyboard] of [
    ['New title', 'PUT', false], ['', 'DELETE', false], ['Keyboard', 'PUT', true]
  ]) {
    requests.length = 0;
    await page.route('**/api/todos/*', r => r.abort(), {times: 1});
    await find('.rename').click();
    assert.equal(await edit.inputValue(), 'Get tea 🍵');
    await edit.fill(draft);
    await edit.press('Enter');
    await wait('[role=alert]');
    assert.equal(await edit.inputValue(), draft);
    const refresh = find('[role=alert] button');
    if (keyboard) {
      await refresh.focus();
      await refresh.press('Enter');
    } else {
      await refresh.click();
    }
    await find('[role=alert]').waitFor({state:'hidden'});
    assert.deepEqual(requests, [method, 'GET']);
    await titles('Get tea 🍵');
  }
  page.off('request', record);

  await page.route('**/api/todos/*', r => r.fulfill({status:200, body:'['}), {times: 1});
  await find('.rename').click();
  await edit.fill('Keep this edit');
  await edit.press('Enter');
  await wait('[role=alert]');
  await page.goBack();
  await wait('.empty');
  await page.goForward();
  assert.equal(await edit.inputValue(), 'Keep this edit');
  await find('[role=alert] button').click();
  await find('[role=alert]').waitFor({state:'hidden'});
  await titles('Get tea 🍵');

  await page.route('**/api/todos/*', r => r.fulfill({status:404}), {times: 1});
  await find('.destroy').click();
  await wait('[role=alert]');
  assert.match(await find('[role=alert]').innerText(), /has been deleted/);
  await titles('Get tea 🍵');
  await find('[role=alert] button').click();
  await find('[role=alert]').waitFor({state:'hidden'});
  await page.route('**/api/todos/*', r => r.abort(), {times: 1});
  await find('.toggle').click();
  await wait('[role=alert]');
  assert.equal(await find('.toggle').isChecked(), false);
  await find('[role=alert] button').click();
  await find('[role=alert]').waitFor({state: 'hidden'});
  await page.route('**/api/todos', r => r.abort(), {times: 1});
  await newTask.fill('Keep this draft');
  await newTask.press('Enter');
  await wait('[role=alert]');
  assert.equal(await newTask.inputValue(), 'Keep this draft');
  await find('[role=alert] button').click();
  await find('[role=alert]').waitFor({state: 'hidden'});
  await titles('Get tea 🍵');

  // A pointer activation should finish the focused edit first, then
  // act on the original target even if an empty edit removed a row.
  await add('Earlier');
  await newTask.fill('Toggle me');
  await find('.rename').last().click();
  await edit.fill('Renamed');
  await find('.add').click();
  await titles('Get tea 🍵', 'Renamed', 'Toggle me');
  await find('.rename').nth(1).click();
  await edit.fill('');
  await find('.toggle').last().click();
  await titles('Get tea 🍵', 'Toggle me');
  await wait('.completed .title:text("Toggle me")');

  // A failed rename leaves the draft in place and cancels the deletion.
  await find('.rename').first().click();
  await edit.fill('Tea');
  await page.route('**/api/todos/*', route => route.abort(), {times: 1});
  await find('.destroy').click();
  await wait('[role=alert]');
  assert.equal(await edit.inputValue(), 'Tea');
  await titles('Toggle me');
  await find('.destroy').click();
  await titles('Tea');
  await find('.rename').click();
  await edit.fill('Get tea 🍵');
  await find('.toggle-all').click();
  await wait('.completed .title:text("Get tea 🍵")');
  await find('.toggle-all').click();
  await wait('footer :text("1 item left")');

  // Keep an active task's draft through writes on the Completed tab,
  // including deletion of a task that precedes it in the full list.
  await add('Earlier');
  await add('Another');
  await add('Original');
  await find('.toggle').nth(1).click();
  await wait('.completed');
  await find('.toggle').nth(2).click();
  await tab('Completed');
  await titles('Earlier', 'Another');
  await tab('All');
  await titles('Get tea 🍵', 'Earlier', 'Another', 'Original');
  await find('.rename').last().click();
  await edit.fill('Hidden draft');
  await page.goBack();
  await titles('Earlier', 'Another');
  await find('.toggle').last().click();
  await titles('Earlier');
  await find('.destroy').click();
  await wait('.empty');
  await add('Later');
  await titles('Get tea 🍵', 'Another', 'Later');
  assert.equal(await edit.inputValue(), 'Hidden draft');
  await edit.press('Enter');
  await titles('Get tea 🍵', 'Another', 'Hidden draft', 'Later');
  await find('.destroy').last().click();
  await titles('Get tea 🍵', 'Another', 'Hidden draft');
  await find('.destroy').last().click();
  await titles('Get tea 🍵', 'Another');
  await find('.destroy').last().click();
  await titles('Get tea 🍵');

  // The API accepts all three line endings. Opening the editor and
  // leaving it untouched must preserve the stored text byte for byte.
  const multiline = 'first\r\nsecond\rthird\nfourth';
  const created = await fetch(url + '/api/todos', {
    method: 'POST', headers: {'X-Todo':'1'}, body: multiline
  });
  assert.equal((await created.json()).at(-1).title, multiline);
  await page.reload();
  await titles('Get tea 🍵', multiline);
  requests.length = 0;
  page.on('request', record);
  await find('.rename').last().click();
  assert.equal(await edit.inputValue(), 'first\nsecond\nthird\nfourth');
  await newTask.focus();
  await titles('Get tea 🍵', multiline);
  assert.deepEqual(requests, []);
  page.off('request', record);
  await find('.rename').last().click();
  await edit.fill('Edited');
  await edit.press('End');
  await edit.press('Shift+Enter');
  await edit.pressSequentially('title');
  await edit.press('Enter');
  await titles('Get tea 🍵', 'Edited\ntitle');
  await find('.destroy').last().click();
  await titles('Get tea 🍵');
  assert.deepEqual(errors, []);
  await page.close();
}

const browser = await chromium.launch({executablePath: process.env.CHROMIUM});
const native = [resolve('bin/Release/zero03/Server')];
const reference = ['dotnet', resolve('Reference/bin/Release/net11.0/Reference.dll')];
try {
  for (const host of [native, reference]) {
    const cwd = await mkdtemp(join(tmpdir(), 'todo-'));
    let server;
    try {
      await symlink(resolve('Client'), join(cwd, 'Client'));
      server = await start(cwd, host);
      assert.deepEqual(server.initial, []);
      await checkModule(browser, server.url);
      await checkApi(server.url);
      await checkPage(browser, server.url);
      await server.stop();
      server = await start(cwd, host);
      assert.deepEqual(server.initial, [{id:'2', title:'Get tea 🍵', done:false}]);
      await checkCapacity(browser, cwd, server.url);
      await server.stop();
      server = await start(cwd, host === native ? reference : native);
      assert.equal(server.initial.length, 501);
      assert.equal(server.initial.at(-1).title, 'One too many');
      await checkWrites(cwd, server.url, server.initial);
      console.log('Passed API, browser, restart, capacity, host switch and writes for', host.at(-1));
    } finally {
      await server?.stop();
      await rm(cwd, {recursive:true, force:true});
    }
  }
} finally {
  await browser.close();
}

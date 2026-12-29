// Run after building PixelPost. Use the same Chromium install as TodoMvc.
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { readFileSync } from 'node:fs';
import { extname } from 'node:path';

const playwright = createRequire(import.meta.url)(
  process.env.PLAYWRIGHT_PATH || '../web/TodoMvc/node_modules/playwright');
const engine = process.argv[2] || 'chromium';
const browser = await playwright[engine].launch();
const home = 'http://localhost/';
const files = { '.html': 'text/html', '.wasm': 'application/wasm', '.js': 'text/javascript' };
const errors = [];

async function open(width, mode = 'normal') {
  const page = await browser.newPage({ viewport: { width, height: 900 }, hasTouch: true });
  page.on('pageerror', e => errors.push(e));
  const requests = [];
  await page.route(home + '**', route => {
    const file = route.request().url().slice(home.length) || 'index.html';
    requests.push(file);
    if (mode === 'plain' && file === 'index.html') {
      const html = readFileSync('bin/wasm/PixelPost/index.html', 'utf8');
      return route.fulfill({ body: html.replace('data-store="pixel-post-v1"', 'data-animate'),
        contentType: 'text/html' });
    }
    return route.fulfill({ path: 'bin/wasm/PixelPost/' + file, contentType: files[extname(file)] });
  });
  if (mode === 'blocked') await page.addInitScript(() => {
    for (const name of ['indexedDB', 'localStorage'])
      Object.defineProperty(window, name, { get() { throw new Error('Denied'); } });
  });
  await page.goto(home);
  if (mode === 'plain') {
    await page.waitForFunction(() => document.querySelector('canvas').getContext('2d')
      .getImageData(0, 0, 1, 1).data[3] === 255);
    assert(!requests.includes('zero-storage.js'));
  } else await status(page, mode === 'blocked' ? 'Session only' : 'Ready');
  assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
  if (process.env.SHOTS) await page.screenshot({ path: process.env.SHOTS + width + '.png' });
  return page;
}
function status(page, text) {
  return page.waitForFunction(t => document.querySelector('output').textContent === t, text,
    { timeout: 4000 });
}
function color(page, x, y) {
  return page.locator('canvas').evaluate((canvas, [x, y]) =>
    [...canvas.getContext('2d').getImageData(x, y, 1, 1).data], [x, y]);
}
try {
  const page = await open(1180);
  const canvas = page.locator('canvas');
  const box = await canvas.boundingBox();
  const original = await color(page, 4, 1);
  await page.getByLabel('Honey').click();
  await page.mouse.move(box.x + box.width * 4.5 / 64, box.y + box.height * 1.5 / 36);
  await page.mouse.down();
  await page.mouse.move(box.x + box.width * 22.5 / 64, box.y + box.height * 1.5 / 36);
  await page.mouse.up();
  await status(page, 'Saved');
  for (const x of [4, 11, 22]) assert.deepEqual(await color(page, x, 1), [255, 223, 138, 255]);
  await page.reload();
  await status(page, 'Restored');
  assert.equal(await page.getByLabel('Honey').getAttribute('aria-pressed'), 'true');
  assert.deepEqual(await color(page, 11, 1), [255, 223, 138, 255]);
  await page.getByText('Clear').click();
  await page.waitForFunction(() => document.querySelector('canvas').getContext('2d')
    .getImageData(4, 1, 1, 1).data[1] === 244);
  await page.getByText('Undo').click();
  await page.waitForFunction(() => document.querySelector('canvas').getContext('2d')
    .getImageData(4, 1, 1, 1).data[1] === 223);
  await canvas.focus();
  await page.keyboard.press('ArrowLeft');
  await page.keyboard.press('Space');
  await page.waitForFunction(() => document.querySelector('canvas').getContext('2d')
    .getImageData(31, 18, 1, 1).data[1] === 223);
  await status(page, 'Saved');
  await page.reload();
  await status(page, 'Restored');
  assert.deepEqual(await color(page, 31, 18), [255, 223, 138, 255]);

  // A request can succeed before the transaction aborts. A failed save
  // must leave the last committed drawing intact.
  await page.evaluate(() => {
    const put = IDBObjectStore.prototype.put;
    IDBObjectStore.prototype.put = function(...args) {
      const result = put.apply(this, args);
      result.onsuccess = () => this.transaction.abort();
      return result;
    };
  });
  await page.getByText('Clear').click();
  await status(page, 'Save failed');
  await page.reload();
  await status(page, 'Restored');
  assert.deepEqual(await color(page, 31, 18), [255, 223, 138, 255]);

  const phone = await open(375, 'blocked');
  const b = await phone.locator('canvas').boundingBox();
  await phone.touchscreen.tap(b.x + b.width * 4.5 / 64, b.y + b.height * 1.5 / 36);
  assert.deepEqual(await color(phone, 4, 1), [24, 35, 71, 255]);
  await phone.reload();
  await status(phone, 'Session only');
  assert.deepEqual(await color(phone, 4, 1), original);
  await open(320, 'plain');
  assert.deepEqual(errors, []);
  console.log('ok  ', engine, 'input, undo, restore, aborted save, blocked and omitted storage');
} finally {
  await browser.close();
}

// One canvas per page. The renderer never allocates or grows memory.
const canvas = document.querySelector('canvas[data-wasm]');
const { instance } = await WebAssembly.instantiateStreaming(fetch(canvas.dataset.wasm));
const app = instance.exports;
const width = canvas.width = app.width(), height = canvas.height = app.height();
const size = width * height * 4, bytes = app.documentBytes();
const pages = Math.ceil((size + bytes + app.stateBytes()) / 65536);
const base = app.memory.grow(pages) * 65536;
const pixels = new Uint8ClampedArray(app.memory.buffer, base, size);
const image = new ImageData(pixels, width);
const context = canvas.getContext('2d');

let store;
if (canvas.dataset.store) {
  const { openStore } = await import('./zero-storage.js');
  const output = document.querySelector('[data-status]');
  store = await openStore(canvas.dataset.store,
    new Uint8Array(app.memory.buffer, base + size, bytes),
    message => { if (output) output.textContent = message; });
}

const codes = (canvas.dataset.keys || '').split(/\s+/);
const choices = document.querySelectorAll('[data-choice]');
let keys = 0, pointer = null, x = -1, y = -1;
let preference = store?.preference ?? 0, last = 0;
function select(value) {
  if (value !== preference) store?.setPreference(value);
  preference = value;
  for (const button of choices)
    button.setAttribute('aria-pressed', Number(button.dataset.choice) === value);
}
select(preference);
for (const button of choices) button.onclick = () => {
  select(Number(button.dataset.choice));
  draw();
};
function bit(code) {
  const i = codes.indexOf(code);
  return i < 0 || i >= 32 ? 0 : 1 << i;
}
for (const button of document.querySelectorAll('[data-key]'))
  button.onclick = () => draw(bit(button.dataset.key));
canvas.onkeydown = event => {
  const mask = bit(event.code);
  if (!mask || event.altKey || event.metaKey || event.ctrlKey) return;
  event.preventDefault();
  keys |= mask;
  draw(mask);
};
canvas.onkeyup = event => {
  keys &= ~bit(event.code);
  draw();
};
function release() {
  keys = 0;
  pointer = null;
  draw();
}
canvas.onblur = release;
window.addEventListener('blur', release);

function position(event) {
  const box = canvas.getBoundingClientRect();
  x = Math.floor((event.clientX - box.left) * width / box.width);
  y = Math.floor((event.clientY - box.top) * height / box.height);
  if (x < 0 || y < 0 || x >= width || y >= height) x = y = -1;
}
canvas.onpointerdown = event => {
  if (pointer !== null || event.button !== 0) return;
  canvas.focus({ preventScroll: true });
  pointer = event.pointerId;
  canvas.setPointerCapture(pointer);
  position(event);
  draw(0, true);
};
canvas.onpointermove = event => {
  if (pointer !== event.pointerId) return;
  position(event);
  draw();
};
canvas.onpointerup = event => {
  if (pointer !== event.pointerId) return;
  position(event);
  draw();
  pointer = null;
  draw();
};
canvas.onlostpointercapture = canvas.onpointercancel = event => {
  if (pointer !== event.pointerId) return;
  pointer = null;
  draw();
};

function draw(pressed = 0, tap = false) {
  const now = performance.now();
  const elapsed = last ? Math.max(0, Math.min(now - last, 50)) : 0;
  last = now;
  const flags = app.render(base, elapsed, keys, pressed, x, y,
    (tap ? 2 : 0) | (pointer !== null), preference);
  if ((flags & 255) !== preference) select(flags & 255);
  if (flags & 256) store?.save();
  context.putImageData(image, 0, 0);
}
function frame() {
  draw();
  if (canvas.hasAttribute('data-animate')) requestAnimationFrame(frame);
}
frame();

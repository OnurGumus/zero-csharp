const {memory, render} =
  (await WebAssembly.instantiateStreaming(fetch("Beacon.wasm"))).instance.exports;
const base = memory.grow(19) * 65536, seed = Date.now();
const image = new ImageData(new Uint8ClampedArray(memory.buffer, base, 640*480*4), 640);
let keys = 0, last = 0;

onkeydown = onkeyup = e => {
  const i = ["ArrowLeft","ArrowUp","ArrowRight","ArrowDown"].indexOf(e.key);
  if (i < 0) return;
  e.preventDefault();
  if (e.type === "keydown") keys |= 1 << i;
  else keys &= ~(1 << i);
};

view.onpointerdown = e => {
  const x = e.offsetX / view.clientWidth - .5;
  const y = e.offsetY / view.clientHeight - .5;
  keys = Math.abs(x) > Math.abs(y) ? (x < 0 ? 1 : 4) : (y < 0 ? 2 : 8);
};
onpointerup = onpointercancel = onblur = () => keys = 0;

function frame(now) {
  const won = render(Math.min(now - last, 50), keys, base, seed);
  last = now;
  view.getContext("2d").putImageData(image, 0, 0);
  if (won) goal.textContent = "You won! Reload to replay.";
  else requestAnimationFrame(frame);
}
frame(0);

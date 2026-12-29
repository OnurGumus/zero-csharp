const { memory, render } =
    (await WebAssembly.instantiateStreaming(fetch("Beacon.wasm"))).instance.exports;
const ctx = view.getContext("2d");
const base = memory.grow(19) * 65536;
const pixels = new Uint8ClampedArray(memory.buffer, base, 640 * 480 * 4);
const image = new ImageData(pixels, 640);
const seed = Date.now();

let keys = 0;
onkeydown = onkeyup = e => {
    const i = ["ArrowLeft", "ArrowUp", "ArrowRight", "ArrowDown"].indexOf(e.key);
    if (i < 0) return;
    e.preventDefault();
    if (e.type === "keydown") keys |= 1 << i;
    else keys &= ~(1 << i);
};

view.onpointerdown = e => {
    const x = e.offsetX / view.clientWidth - 0.5;
    const y = e.offsetY / view.clientHeight - 0.5;
    keys = Math.abs(x) > Math.abs(y) ? (x < 0 ? 1 : 4) : (y < 0 ? 2 : 8);
};
onpointerup = onpointercancel = onblur = () => keys = 0;

let last = 0;
function frame(now) {
    const won = render(Math.min(now - last, 50), keys, base, seed);
    last = now;
    ctx.putImageData(image, 0, 0);
    if (won) goal.textContent = "Gate reached! Reload to play again.";
    else requestAnimationFrame(frame);
}
requestAnimationFrame(frame);

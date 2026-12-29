const { instance } = await WebAssembly.instantiateStreaming(fetch("Beacon.wasm"));
const { memory, render } = instance.exports;
const ctx = view.getContext("2d");
const address = memory.grow(19) * 65536;
const pixels = new Uint8ClampedArray(memory.buffer, address, 640 * 480 * 4);
const image = new ImageData(pixels, 640);
const seed = Date.now();

let keys = 0;
onkeydown = onkeyup = event => {
    const index = ["ArrowLeft", "ArrowUp", "ArrowRight", "ArrowDown"].indexOf(event.key);
    if (index < 0) return;
    event.preventDefault();
    if (event.type === "keydown") keys |= 1 << index;
    else keys &= ~(1 << index);
};

view.onpointerdown = event => {
    const x = event.offsetX / view.clientWidth - 0.5;
    const y = event.offsetY / view.clientHeight - 0.5;
    keys = Math.abs(x) > Math.abs(y) ? (x < 0 ? 1 : 4) : (y < 0 ? 2 : 8);
};
onpointerup = onpointercancel = onblur = () => keys = 0;

let previous = 0;
function frame(now) {
    const won = render(Math.min(now - previous, 50), keys, address, seed);
    previous = now;
    ctx.putImageData(image, 0, 0);
    if (won) goal.textContent = "Gate reached! Reload for a new maze.";
    else requestAnimationFrame(frame);
}
requestAnimationFrame(frame);

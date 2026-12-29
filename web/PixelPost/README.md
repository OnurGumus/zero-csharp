# Pixel Post

Paint a 64 × 36 postcard with a mouse, touch, or the arrow keys and space.
Choose an ink below the postcard. Undo reverses one stroke or a clear.
Reloading restores the last committed drawing on the same origin. A sketch
marked **Session only** will disappear on reload.

From the repository root, after the usual WebAssembly setup, run

    ./test.sh --wasm PixelPost
    python3 -m http.server 8147 --bind 127.0.0.1 --directory bin/wasm/PixelPost

Open [the local page](http://127.0.0.1:8147/). With the Playwright dependencies
from web/TodoMvc and Chromium installed, run
`node tests/web-canvas-browser.mjs` to test the built files in a fresh browser.
It serves them inside Playwright and uses no existing browser data.
Pass `webkit` or `firefox` as the last argument to select another installed engine.

## What ships

The four files in `bin/wasm/PixelPost/` are the entire page. The prototype
measured 13,468 bytes uncompressed. Run `wc -c bin/wasm/PixelPost/*` to
measure your build.

| File | Bytes | Contents |
| --- | ---: | --- |
| PixelPost.wasm | 3,614 | C# editor and frame adapter, no imports |
| zero-canvas.js | 3,563 | Browser host, input and display |
| zero-storage.js | 2,154 | Optional persistence |
| index.html | 4,137 | Page, controls and styling |

These are file sizes. The WASM build reserves a 1 MiB shadow stack in
linear memory. At startup the browser grows memory in 64 KiB pages to
fit the RGBA pixels, document and transient state.

## Making another canvas

This is an experiment in the repository build. Create a folder under
`web/` with a file named `canvas`, a static C# class named `Program` and
a page in `wwwroot/index.html`. Build with `./build.sh --wasm <folder>`.
The build supplies [Frame](../Canvas.cs) and [the browser host](../zero-canvas.js).
The [postcard](Program.cs) has no application JavaScript.

* Declare four public integer constants on Program. Width and Height are
  positive pixel dimensions. DocumentBytes and StateBytes reserve byte
  buffers and can be zero. The total allocation must fit a signed 32-bit
  byte count. Avoid static data, heap allocations and runtime services.
* Implement `public static void Draw(ref Frame frame)`. Call
  `frame.Pixel(x, y, 0xRRGGBB)` to set an opaque pixel. Writes outside the
  image are clipped. The image and both buffers survive between calls.
* Include a focusable canvas with `data-wasm="<folder>.wasm"` and
  `touch-action: none`, then load `zero-canvas.js` as a module.
  The host draws at startup and on input. Add `data-animate` to also
  draw on animation frames. Milliseconds is capped at 50 per call.
* Down and Pressed track one captured pointer. X and Y are image coordinates,
  or −1 outside. List up to 32 keyboard codes in `data-keys`. The first
  code is bit zero of Keys (held) and NewKeys (press or repeat).
  A button with `data-key` triggers the same press without holding a key.

## Optional storage

Leave the canvas file empty for a page without storage. To opt in, put
`storage` on a line in it and give the HTML canvas a unique, versioned
`data-store` name. Only then does the host load [zero-storage.js](../zero-storage.js).
The prototype supports one canvas, one preference byte and one binary
document per name. It does not expose arbitrary IndexedDB queries.

* Preference is backed by localStorage. A button with `data-choice` selects
  its value. The C# code can also change it. State holds temporary data
  such as the cursor and undo history and starts at zero on every load.
* Document is restored from IndexedDB before the first call. A missing or
  differently sized record leaves it zero-filled. Set `frame.Save = true`
  when an edit finishes. The host snapshots the bytes and reports **Saved**
  to an optional `data-status` element only when the transaction commits.
  Concurrent tabs use the last committed document. A failed save leaves
  the previous record in place.

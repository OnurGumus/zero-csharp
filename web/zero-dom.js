// Spike: real web components whose logic is a zero-mode C#/F# module.
//
//   import { load } from './zero-dom.js';
//   await load('ZeroCounter.wasm');   // then <zero-counter> works in the page
//
// The module (./build.sh --wasm ZeroCounter) imports "zero-dom": define,
// create, setText, setAttribute, getAttribute, listen, dispatch. It exports zero_start (Main),
// zero_connected(kind, host, root) -> instance, zero_disconnected(instance)
// and zero_event(callback). DOM nodes cross as handles: indexes into `nodes`.
// Strings cross as (pointer, length) of UTF-16 in the module's memory, read
// with one TextDecoder call, never JSON.
//
// The module has one shadow stack and doesn't support being entered again
// while it's running (wasm/runtime.c). Custom element reactions can run
// synchronously inside a DOM call the module makes (connectedCallback when it
// appends one of its own elements), so calls that arrive while the module is
// busy wait in a queue and run when it returns.

const utf16 = new TextDecoder('utf-16le');

export async function load(url, { log = console.log, http } = {}) {
  let memory, exports;
  const nodes = [null];      // handle -> node; 0 is "none"
  const owners = [null];     // handle -> the element instance that made it
  const handleOf = new Map(); // node -> handle
  const free = [];            // handles given back, used again first
  const text = (p, n) => utf16.decode(new Uint16Array(memory.buffer, p, n));

  // Each connected element has an owner: { live, handles }. Every handle
  // made for it (its host, its shadow root, the nodes it creates) is in
  // handles, so disconnecting gives them all back, attached or not, and
  // live turns false, which silences its listeners, even for events
  // already waiting in the queue.
  const handle = (node, owner) => {
    let h = handleOf.get(node);
    if (h === undefined) {
      if (free.length) nodes[h = free.pop()] = node;
      else h = nodes.push(node) - 1;
      handleOf.set(node, h);
      owners[h] = owner;
      owner.handles.push(h);
    }
    return h;
  };
  const release = owner => {
    owner.live = false;
    for (const h of owner.handles) {
      handleOf.delete(nodes[h]);
      nodes[h] = owners[h] = null;
      free.push(h);
    }
    owner.handles.length = 0;
  };

  // Calls into the module, one at a time: a call made while it runs waits
  // in the queue. The queue is drained in a loop, so a thousand elements
  // added during one call don't take a thousand stack frames. The first
  // error is thrown once the queue is empty.
  let busy = false;
  const waiting = [];
  // With the optional Fetch imports an export can pause in the middle
  // of a call. Serialize those calls until each Promise settles, including
  // reactions queued while the browser was waiting for a response.
  let turn = http && Promise.resolve();
  const after = (result, next) => http ? result.then(next) : next(result);
  function enter(call) {
    if (http) {
      const result = turn.then(call);
      turn = result.catch(error => console.error(error));
      return result;
    }
    waiting.push(call);
    if (busy) return;
    busy = true;
    let failure;
    try {
      while (waiting.length) {
        try { waiting.shift()(); }
        catch (e) { failure ??= e; }
      }
    } finally {
      busy = false;
    }
    if (failure !== undefined) throw failure;
  }

  // The module drops its instance and the element's handles go back.
  const finish = (instance, owner) => {
    owner.live = false;
    if (instance >= 0) return after(exports.zero_disconnected(instance), () => release(owner));
    release(owner);
  };

  const dom = {
    define(tagP, tagN, kind) {
      const tag = text(tagP, tagN);
      customElements.define(tag, class extends HTMLElement {
        // zeroInstance: undefined when not connected, null while the
        // connect waits in the queue or runs, then the module's instance
        // (< 0: it had no room). A queued connect runs only if the element
        // is still in the page by then; one connect is queued at most.
        connectedCallback() {
          const root = this.shadowRoot ?? this.attachShadow({ mode: 'open' });
          if (this.zeroInstance !== undefined) return;
          this.zeroInstance = null;
          enter(() => {
            if (!this.isConnected) { this.zeroInstance = undefined; return; }
            const owner = { live: true, handles: [] };
            const connected = exports.zero_connected(kind, handle(this, owner), handle(root, owner));
            return after(connected, instance => {
              if (!this.isConnected) {
                // Removed while zero_connected ran (by a listener of an event
                // it sent): disconnectedCallback saw null and left it to us.
                this.zeroInstance = undefined;
                root.replaceChildren();
                return finish(instance, owner);
              }
              this.zeroInstance = instance;
              this.zeroOwner = owner;
            });
          });
        }
        disconnectedCallback() {
          const instance = this.zeroInstance, owner = this.zeroOwner;
          if (instance === undefined || instance === null) return;
          this.zeroInstance = this.zeroOwner = undefined;
          owner.live = false;
          this.shadowRoot.replaceChildren();
          enter(() => finish(instance, owner));
        }
      });
    },
    create(parent, tagP, tagN) {
      const node = document.createElement(text(tagP, tagN));
      nodes[parent].append(node);
      return handle(node, owners[parent]);
    },
    setText(h, p, n) { nodes[h].textContent = text(p, n); },
    setAttribute(h, np, nn, vp, vn) { nodes[h].setAttribute(text(np, nn), text(vp, vn)); },
    getAttribute(h, np, nn, bufP, bufN) {
      const value = nodes[h].getAttribute(text(np, nn));
      if (value === null) return -1;
      const out = new Uint16Array(memory.buffer, bufP, bufN);
      for (let i = 0; i < Math.min(value.length, bufN); i++) out[i] = value.charCodeAt(i);
      return value.length;
    },
    listen(h, typeP, typeN, callback) {
      const owner = owners[h];
      nodes[h].addEventListener(text(typeP, typeN), () => {
        if (owner.live) enter(() => { if (owner.live) return exports.zero_event(callback); });
      });
    },
    dispatch(h, typeP, typeN, detail) {
      nodes[h].dispatchEvent(new CustomEvent(text(typeP, typeN), { detail, bubbles: true, composed: true }));
    },
  };

  // The little of WASI a console program's startup and Console need. Anything
  // else the module imports answers ENOSYS, so it still loads.
  const ENOSYS = 52, EBADF = 8;
  let pending = '';
  const out = new TextDecoder();
  const u8 = () => new Uint8Array(memory.buffer);
  const dv = () => new DataView(memory.buffer);
  const wasi = {
    args_sizes_get(c, s) { dv().setUint32(c, 0, true); dv().setUint32(s, 0, true); return 0; },
    args_get() { return 0; },
    environ_sizes_get(c, s) { dv().setUint32(c, 0, true); dv().setUint32(s, 0, true); return 0; },
    environ_get() { return 0; },
    clock_time_get(id, _precision, at) {
      const ms = id === 0 ? Date.now() : performance.now();
      dv().setBigUint64(at, BigInt(Math.round(ms * 1e6)), true);
      return 0;
    },
    random_get(p, n) { crypto.getRandomValues(u8().subarray(p, p + n)); return 0; },
    fd_write(fd, iovs, count, written) {
      if (fd !== 1 && fd !== 2) return EBADF;
      let total = 0;
      for (let i = 0; i < count; i++) {
        const p = dv().getUint32(iovs + 8 * i, true), n = dv().getUint32(iovs + 8 * i + 4, true);
        pending += out.decode(u8().subarray(p, p + n), { stream: true });
        total += n;
      }
      let nl;
      while ((nl = pending.indexOf('\n')) >= 0) { log(pending.slice(0, nl)); pending = pending.slice(nl + 1); }
      dv().setUint32(written, total, true);
      return 0;
    },
    fd_fdstat_get(fd, stat) {
      if (fd > 2) return EBADF;
      u8().fill(0, stat, stat + 24);
      dv().setUint8(stat, 2); // character device
      return 0;
    },
    fd_close() { return 0; },
    proc_exit(code) { throw new Error(`zero module exited with ${code}`); },
  };
  const stub = obj => new Proxy(obj, { get: (t, k) => t[k] ?? (() => ENOSYS) });

  const response = fetch(url);
  const { instance } = await WebAssembly.instantiateStreaming(response, {
    wasi_snapshot_preview1: stub(wasi),
    'zero-dom': dom,
    'zero-http': http?.(() => memory) ?? {},
  });
  exports = instance.exports;
  memory = exports.memory;
  exports._initialize?.();
  if (http) {
    exports = Object.fromEntries(Object.entries(exports).map(([name, value]) =>
      [name, typeof value === 'function' ? WebAssembly.promising(value) : value]));
    await enter(() => exports.zero_start());
    return Object.fromEntries(Object.entries(exports).map(([name, value]) =>
      [name, typeof value === 'function' ? (...args) => enter(() => value(...args)) : value]));
  } else {
    enter(() => exports.zero_start());
  }
  return exports;
}

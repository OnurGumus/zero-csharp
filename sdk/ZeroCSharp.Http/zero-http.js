// Optional imports for load(url, { http }) from zero-dom.js. The page's
// one managed stack stays suspended while the browser handles the request.
export function http(memory) {
  if (!WebAssembly.Suspending || !WebAssembly.promising)
    throw new Error('ZeroCSharp.Http requires WebAssembly JavaScript Promise Integration (JSPI).');
  const decoder = new TextDecoder('utf-16le');
  const text = (p, n) => decoder.decode(new Uint16Array(memory().buffer, p, n));
  let reply;
  return {
    send: new WebAssembly.Suspending(async (up, un, mp, mn, hp, hn, bp, bn, limit, timeout, follow) => {
      const controller = new AbortController();
      const timer = setTimeout(() => controller.abort(), timeout);
      try {
        const headers = new Headers();
        for (const field of text(hp, hn).split('\r\n')) {
          if (!field) continue;
          const colon = field.indexOf(':');
          headers.append(field.slice(0, colon), field.slice(colon + 1));
        }
        const body = bn < 0 ? undefined : new Uint8Array(memory().buffer, bp, bn).slice();
        const method = text(mp, mn);
        const response = await fetch(text(up, un), {
          method, headers, body, signal: controller.signal, redirect: follow ? 'follow' : 'manual',
        });
        if (!response.status) return -1;
        // Fetch removed chunk framing and may have decoded the content.
        // HEAD and 304 carry metadata for the representation, with no
        // body to reframe. Keep its reported length and encoding.
        const metadataOnly = method === 'HEAD' || response.status === 304;
        let head = 'HTTP/1.1 ' + response.status + ' ' + response.statusText + '\r\n';
        for (const [name, value] of response.headers) {
          if (name === 'transfer-encoding') continue;
          if (!metadataOnly && (name === 'content-length' || name === 'content-encoding')) continue;
          head += name + ': ' + value + '\r\n';
        }
        if (head.length > 65500 || head.split('\r\n').some(line => line.length > 8192)) {
          controller.abort();
          return -1;
        }
        const parts = [];
        let size = 0;
        if (response.body) {
          const reader = response.body.getReader();
          for (;;) {
            const { done, value } = await reader.read();
            if (done) break;
            size += value.length;
            if (size > limit) { controller.abort(); return -1; }
            parts.push(value);
          }
        }
        if (!metadataOnly) head += 'Content-Length: ' + size + '\r\n';
        head += '\r\n';
        if (head.length > 65536 || size + head.length > 0x7fffffff) return -1;
        reply = [Uint8Array.from(head, c => c.charCodeAt(0)), ...parts];
        return size + head.length;
      } catch {
        return -1;
      } finally {
        clearTimeout(timer);
      }
    }),
    copy(pointer) {
      const bytes = new Uint8Array(memory().buffer);
      for (const part of reply) {
        bytes.set(part, pointer);
        pointer += part.length;
      }
      reply = undefined;
    }
  };
}

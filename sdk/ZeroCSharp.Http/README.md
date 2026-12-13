# ZeroCSharp.Http

Make HTTP and HTTPS requests from a zero03 program. Reference the package
matching ZeroCSharp.Sdk and import `System.Net.Http`. On .NET use the built-in
HttpClient.

    using var client = new HttpClient();
    using var response = await client.GetAsync("https://example.org/");
    if (response.IsSuccessStatusCode)
        Console.WriteLine(await response.Content.ReadAsStringAsync());

Use `PostAsync` with `StringContent` or `ByteArrayContent`, or build an
`HttpRequestMessage` and call `SendAsync`. A 404 is a response. Use
`EnsureSuccessStatusCode` or `GetStringAsync` to fail on non-2xx status.
Use `TrySend(request, out var response, out string error)` to handle a
transport failure directly, especially on WebAssembly.

Native programs use HTTP/1.1 on TCP with SslStream for HTTPS. Each request
opens a connection. The package brings in `ZeroCSharp.Pipelines` to write
requests and parse replies, including chunked responses. The body limit
applies to the combined payload of all chunks. The client discards trailers.
The timeout applies to socket reads and writes. There
is no automatic redirection, cookie jar, decompression or connection pool.

For a WebAssembly page, set ZeroTarget to wasm and ZeroWasmModule to page.
The package copies zero-http.js beside the module. In the page script use

    import { load } from './zero-dom.js';
    import { http } from './zero-http.js';
    await load('./app.wasm', { http });

The browser needs WebAssembly JavaScript Promise Integration (JSPI).
Fetch suspends the module while the page stays responsive. Requests run
one at a time. Browser origin, CORS, credential and header rules apply.
The timeout covers Fetch, including reading the response. A plain WASI
command has no Fetch host.

Supply an escaped absolute HTTP(S) URL or, on a page, a root-relative path.
Responses are buffered, including streams. The body limit defaults to
16 MiB and is configurable through MaxResponseContentBufferSize. Text
responses are decoded as UTF-8.

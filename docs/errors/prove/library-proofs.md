---
title: What is proved about the SDK's libraries
index: 6
---

# What is proved about the SDK's libraries

The SDK's own code is checked with the same tool as yours. This page lists what was proved, so that you know
what you can rely on. You don't need it to write a program.

DotNetProve reads a method and searches all possible inputs for one that breaks a promise.
[State and prove contracts](prove-with-contracts.html) explains it from the start.

<a id="prove-the-optional-libraries-size-checks"></a>
<a id="what-the-librarys-proofs-cover"></a>

## Why sizes are proved

Most of the proofs are about sizes. Here is an example. The code that writes a ZIP file has to refuse a file that is
too large. It could add the number of new bytes to the current position, and compare the sum with the limit. Near the
largest possible `long`, that sum becomes a negative number, and a negative number is below every limit. The check
passes, and the file is damaged. An ordinary test would need a file of millions of terabytes to show it.

So the code compares the new bytes with the space that is left, and the proof shows that this works for every position.

The checks are also in the packages you install, and they work while your program runs. The contracts are only an
addition for the tool. They are in files named `*.Contracts.cs`, and a normal build leaves them out.

## The proofs

Each name is a [spec](prove-more.html#prove-a-property), a small method that the tool checks for every input. They are for the
[optional packages](../../guides/packages/optional-libraries.html), except the last one in the first table, which is for
`Path.Join`.

### ZIP files, settings, logs and the cache

| Spec | What is proved |
|---|---|
| `ZipPositionFits` | An accepted write ends at a position representable in ZIP32, below the reserved marker. |
| `ConfigurationChildOrder` | Comparing signed numeric section keys gives the correct order, including at the limits of a 32-bit integer. |
| `ConfigurationArgumentSlices` | Given a valid prefix and separator position, the key and value slices stay inside the argument. |
| `LogRecordFits` | Every accepted append leaves room for the closing brace and newline without overflowing the cursor. |
| `LogEscapeRoundTrip` | The encoder rejects invalid offsets or insufficient space for the escape and line ending. Each accepted escape decodes to the original UTF-16 code unit. |
| `CacheAdditionFits` | Admitting a nonnegative entry size cannot overflow the total or exceed the configured limit. |
| `PathJoinFits` | `Path.Join`'s length calculation, which allocates one string for up to three parts, counts the separators it inserts and rejects lengths that would overflow. Checked against a 64-bit sum for every nonnegative combination of three `int` lengths and both separator decisions, and it allocates nothing. |

### Databases

| Spec | What is proved |
|---|---|
| `DatabaseTerminatorFits` | A UTF-8 buffer has room for the final zero byte or its size is rejected. |
| `DatabaseColumnFits` | Every accepted ordinal fits the row and advancing it cannot overflow. |
| `DatabaseIsolation` | Every integer isolation value maps to the promised level or a rejection in each provider. |

### Reading HTTP requests

| Spec | What is proved |
|---|---|
| `RequestLengthFits` | Appending a decimal digit to a request's Content-Length gives the exact value or rejects it above the configured limit. |
| `HostPortFits` | Each port digit keeps the result in 0–65535 or rejects the input. A non-digit is always rejected. |
| `RequestDeadlineShrinks` | Later reads have no more time left than earlier ones. Once the timeout elapses the remaining time stays at zero. |
| `RequestBoundary` | Two reads, the first limited by destination space, leave every buffered byte beyond Content-Length for the next request. |
| `BufferedRequestFits` | The first body copy uses exactly the smaller of the available bytes and the declared length. Its end fits in the input buffer. |
| `SocketSend`, `SocketReceive` | Given a syscall failure or a count within the offered length, each send advances or stops, and received bytes stay in range. A nonempty send that returns zero fails. |
| `SocketErrorOrder` | Only success, a timeout or cancellation on an open socket allows the next operation to replace the stream error. |
| `SocketWrite` | Both write paths use one rule. A partial write blocks later writes. Success requires the full length. |
| `ChunkSplit` | A model of one chunk with a one-digit size and one or two payload bytes gives the same size, bytes and decision for every split. It uses the decoder’s scan, digit, budget and payload steps. It excludes pipe I/O, extensions and nonempty trailers. |
| `ChunkLengthFits` | Appending two hexadecimal digits to a nonnegative HTTP chunk length gives the exact value or rejects it if it exceeds the remaining budget. |
| `ChunkProgress` | Reading chunk data reduces the bytes remaining or requires a separator. Neither case completes the message. |
| `ChunkBudget` | Two chunks fit exactly when their combined length fits the body budget. Accepted lengths and remaining space sum to the original limit. |
| `ChunkReuse` | A payload read alone cannot enable reuse. A completed upload permits reuse only if the connection is persistent and the server is running. |
| `ChunkRoundTrip` | Decoding one emitted hexadecimal digit recovers the chunk size or rejects it above the remaining budget. Each nonzero size shrinks as digits are emitted. |

### Buffers between a reader and a writer

| Spec | What is proved |
|---|---|
| `PipePublicationFits` | A writer advance fits in its segment or is rejected before the addition can wrap. |
| `PipeRetainedBytes` | Advancing a reader retains all bytes published since the read and keeps the examined position within the remaining buffer. |
| `PipeSegmentRecycling` | A recyclable segment is fully consumed and has no reader. A reserved tail stays in the pipe. |
| `PipeOwnership` | Returning the read lease preserves the writer's reservation. Releasing both allows a fully consumed tail to be recycled. |

### Connections that are used again

| Spec | What is proved |
|---|---|
| `PoolExpiration` | Once a connection expires it stays expired at later timestamps. A zero timeout always expires and an infinite timeout never does. |
| `PoolEligibility` | Reuse requires persistence, valid framing and a known response boundary. |
| `PoolAccounting` | Returning a connection keeps the idle count within capacity. A full pool replaces one entry and a rejected return leaves the count unchanged. |

### Sign-in and cookies

| Spec | What is proved |
|---|---|
| `SessionActive` | A session expires exactly at its deadline. Earlier clock readings fail closed and the deadline comparison cannot overflow. |
| `SessionOrigin` | Cookie requests that change state or upgrade the connection require a matching origin. |
| `AuthorizationDecision` | Only an authenticated user who passes the policy can proceed. Missing credentials give 401 and insufficient permissions give 403. |
| `CookieValueSlice` | Splitting a cookie at the first equals sign leaves a nonempty name and a value within the field, or rejects the split. |
| `CookieSlotBounds` | The host, path, partition key and name-value pair fit together in one slot without integer overflow, or the jar rejects them. |
| `CookieRequirements` | The server and client enforce Secure for Partitioned and SameSite=None, and the required flags for each recognized prefix. |
| `CookieIsolation` | The send decision rejects an unmatched partition and insecure transport for secure cookies. Cross-site subrequests require SameSite=None. |

### Server-sent events and WebSockets

| Spec | What is proved |
|---|---|
| `EventTextFits` | Each UTF-16 slice advances and fits the UTF-8 buffer, including when a trailing high surrogate is held back. |
| `EventLineAdvance` | Skipping a CR, LF or CRLF always advances without stepping past the end of the data. |
| `AllowedOpcode` | Continuations require an open message. Control frames must be final and carry at most 125 bytes. |
| `WebSocketClientWrite` | Each masked write fits the staging buffer and advances through the payload. An empty message still sends its header and mask. |
| `WebSocketReadAhead` | Both masked and unmasked headers and every complete control frame fit in the read buffer. A partial prefix leaves room for more bytes. |
| `WebSocketReadFits` | Frame lengths use the shortest encoding. Each positive read fits the caller's buffer and reduces the remaining length. |
| `WebSocketDuplex` | Starting a read or write excludes a second in that direction while leaving the opposite direction available if idle. |
| `WebSocketCloseOrder` | Sending and receiving close frames in either order reaches closed. Closed and aborted states are terminal. |
| `WebSocketFragments` | A fragmented message keeps its original type until the last continuation. A control frame may intervene. |
| `WebSocketMaskSplit` | Splitting a payload across reads preserves the four-byte mask position. |

## What the proofs don't show

These proofs are about calculations, and about marks such as "this buffer is in use". They don't run a server. The
SDK's tests do that: they use real buffers, real connections and separate requests on one connection, and run
[transactions](../../guides/packages/databases.html) on real databases.

The number checks of the [HTTP server](../../guides/network/serve-http.html) are also marked `[Pure, NoAlloc, NoLock]`: they
change nothing else, make no objects and never wait. DotNetProve checks the first two, and the SDK
[checks the last two](../check-at-build-time.html) when the package is made.

## In the zero-csharp repository

This section is for people who work on zero-csharp itself, with a clone of the repository.

<a id="run-it"></a>
<a id="run-the-repositorys-proofs"></a>

### Run the proofs

```bash
scripts/prove/check.sh                       # every spec, every build
PROVE_VARIANTS=host scripts/prove/check.sh ChunkLengthFits
```

The first command takes long. The second checks one spec, and the contracts it depends on, for one kind of build. Any
name from the tables above works in its place.

You need the .NET 11 SDK. The script installs the version of DotNetProve that is written in
`scripts/prove/.config/dotnet-tools.json`, which is 0.1.3. Specs with `MustThrow` need a newer one; the variable
`DOTNET_PROVE` names it.

| Setting | What it does |
|---|---|
| `PROVE_VARIANTS` | the kinds of build to check: `host`, `llp64`, `wasm`, `dos`, `c64`, `arm`, `cx16`, and `fsharp` for the F# specs |
| `PROVE_TIMEOUT` | seconds for one question, 300 by default. A question that takes longer counts as a failure. |
| `DOTNET_PROVE_DLL` | the path of a `DotNetProve.dll` to use in place of the installed one |
| `DOTNET_PROVE` | a newer DotNetProve program, for the specs with `MustThrow` |
| `Z3` | the path of another solver |

zerocore, the SDK's basic library, is compiled once for each kind of build, because parts of it differ (`#if WASM`, `#if
C64` and others). `host` is checked for 32-bit and 64-bit computers. The script ends with code 1 if a spec fails or is
skipped and shouldn't be. CI runs the same script.

### Add a spec

Put C# specs in `scripts/prove/specs/` and F# specs in `scripts/prove/specs-fs/`. The script compiles them together with
zerocore, with `CONTRACTS_FULL` defined.

Add a `[ProveFails]` spec with a mistake made on purpose next to each important proof. If the tool stops finding the
mistake, the tool is broken. `ZipUncheckedEnd` keeps the old overflow of the ZIP code in this way, and
`RequestLengthUnchecked` a version of the request length that multiplies first and checks afterwards.

Some specs that are good examples:

| Command | What it checks |
|---|---|
| `scripts/prove/check.sh WriteInt32BigEndian` | the fast method writes the same four bytes as a simple one, and nothing outside the span |
| `scripts/prove/check.sh InitialExceptions` | a `Throws` list |
| `scripts/prove/check.sh ClearRejectsNull` | `Array.Clear(null, ...)` throws `ArgumentNullException` for every index and length |
| `scripts/prove/check.sh PathJoinFits` | the length of a joined path, over two calls that use the same calculation |

<a id="row-lifetime-examples"></a>

### Check the database row examples

These are the [`NoEscape`](prove-more.html#prove-that-nothing-outlives-its-scope) examples from
[`scripts/prove/rows`](https://github.com/OnurGumus/zero-csharp/blob/master/scripts/prove/rows/Rows.cs):

```bash
PROVE_VARIANTS=host scripts/prove/check.sh ArenaRowLengths
PROVE_VARIANTS=host scripts/prove/check.sh ArenaRowCopy
PROVE_VARIANTS=host scripts/prove/check.sh ArenaRowEscape
PROVE_VARIANTS=fsharp scripts/prove/check.sh keepCopy
```

`ArenaRowEscape` keeps the string of a row in a static field on purpose. The script succeeds only if the tool finds
that.

---
title: Make web components
index: 2
---

# Make web components

This page puts a counter on a web page: a number with a minus and a plus button. The counter is
written in C# or F#, compiled to [WebAssembly](../../reference/glossary.html#page-module), and
needs no JavaScript framework.

In the page it is an HTML element like any other:

```html
<zero-counter start="10"></zero-counter>
```

Browsers call this a **custom element**, or web component. You choose its name, and you can use
it as often as you like. When you have worked through the page, you know how a C# or F# program
creates HTML elements, reacts to clicks and tells the page what happened.

<a id="lit-for-the-view-c-for-the-state"></a>
<a id="show-the-board-before-the-module-loads"></a>
<a id="the-state-and-the-rules"></a>
<a id="across-the-boundary"></a>
<a id="the-view"></a>

If your page already uses a JavaScript framework to draw its screens, you may prefer to let it
go on drawing and to move only the data and the rules to C#. [Keep a page's state in
C#](keep-page-state-in-csharp.html) shows that way.

<a id="start-a-project"></a>

## Make the project

Make a folder `ZeroCounter` with these files:

```text
ZeroCounter/
  ZeroCounter.csproj  or  ZeroCounter.fsproj
  ZeroCounter.cs      or  ZeroCounter.fs         the counter
  wwwroot/
    index.html                                   the page
```

The project has two settings that a console program doesn't have. `ZeroTarget` compiles it to
WebAssembly. `ZeroWasmModule=page` says that it is made for a web page, so it stays loaded
after `Main` has ended and can answer clicks:

<div class="lang-text" data-lang="csharp">

```xml
<Project Sdk="ZeroCSharp.Sdk/0.29.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>wasm</ZeroTarget>
    <ZeroWasmModule>page</ZeroWasmModule>
  </PropertyGroup>
</Project>
```

These settings came with SDK 0.22.0.

</div>

<div class="lang-text" data-lang="fsharp">

```xml
<Project Sdk="ZeroCSharp.Sdk/0.29.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>wasm</ZeroTarget>
    <ZeroWasmModule>page</ZeroWasmModule>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="ZeroCounter.fs" />
  </ItemGroup>
</Project>
```

F# page modules need SDK 0.25.0 or later. Older versions can't make F# functions visible to the
page.

</div>

This is `wwwroot/index.html`. It loads the module, which makes the element work, and shows the
last value that any counter reported:

```html
<!DOCTYPE html>
<html lang="en">
<meta charset="utf-8">
<title>Counter</title>
<body>
<zero-counter start="10"></zero-counter>
<zero-counter></zero-counter>
<p>Last change: <output id="last">none</output></p>

<script type="module">
  import { load } from './zero-dom.js';

  document.addEventListener('change', e => {
    if (e.target.localName === 'zero-counter')
      document.getElementById('last').textContent = e.detail;
  });

  await load('ZeroCounter.wasm');
</script>
</body>
</html>
```

You don't have to write `zero-dom.js`. The SDK puts it next to the module. It is the small
piece of JavaScript between your program and the browser.

## How the parts work together

A WebAssembly module can't touch the page by itself. It can only call functions that JavaScript
gives it, and JavaScript can call functions that the module makes visible, its **exports**.
`zero-dom.js` connects the two:

```text
 the browser                zero-dom.js               your program

 page loads          ──▶    starts it          ──▶    Main
 <zero-counter>
   is put in the page ──▶   zero_connected     ──▶    builds two buttons
 a button is clicked ──▶    zero_event         ──▶    changes the number
   the page changes  ◀──    create, setText    ◀──    Dom.Create, Dom.SetText
 the element is
   taken out         ──▶    zero_disconnected  ──▶    forgets the counter
```

So your program has a `Main` and three functions with fixed names: `zero_connected`,
`zero_event` and `zero_disconnected`. To change the page it calls the methods of the
[`Dom`](../../reference/library/dom.html) class.

Every HTML element is a plain `int` in your program. The number stands for an element that
`zero-dom.js` keeps in a list. That is necessary because only numbers can go directly between
JavaScript and WebAssembly.

<a id="custom-elements-in-c-or-f"></a>

## Write the counter

Copy the complete program into your project first:
[`ZeroCounter.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/ZeroCounter.cs)
or
[`ZeroCounter.fs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/ZeroCounter.fs).
The next sections go through its parts and say what each one is for.

### Keep the numbers

A page can have several counters. The program keeps them in an array with 64 places, one struct
for each counter:

<!-- sample: samples/ZeroCounter.cs counter -->
```csharp
// One counter element. Plain struct in a table made once: a click allocates
// nothing, so no arena grows however long the page stays open.
struct Counter
{
    public int Host, Value, Label, Minus, Plus;
    public bool Live;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/ZeroCounter.fs counter -->
```fsharp no-check reason="the SDK tests build the F# module and run it with zero-dom.js"
// Slots live as long as the page. Updating a struct in the array needs no heap.
[<Struct>]
type Counter = { Host: int; Label: int; Value: int; Live: bool }

let counters = Array.zeroCreate<Counter> 64
```

`Host` is the number of the `<zero-counter>` element itself, and `Label` is the number of the
element that shows the value. `Live` says whether the place is in use.

<div class="lang-text" data-lang="csharp">

The array and two constants are fields of the `Program` class:

<!-- sample: samples/ZeroCounter.cs table -->
```csharp
const int KindCounter = 1;
const int MaxCounters = 64;

static readonly Counter[] s_counters = new Counter[MaxCounters];
```

The class also has a string `Style`, which holds the counter's CSS. `using Web;` at the top of
the file makes the `Dom` class available.

</div>

<div class="lang-text" data-lang="fsharp">

The file also has a string `style`, which holds the counter's CSS. `open Web` at the top makes
the `Dom` class available.

</div>

The array matters. No garbage collector runs in a zero-mode program, so an object that you
create on every click would stay in memory until the page is closed. Here the array is made
once, and a click only changes numbers in it.

### Tell the page which element you have

`Main` runs once, when the module has loaded. It gives the element its name:

<!-- sample: samples/ZeroCounter.cs main -->
```csharp
public static void Main()
{
    Dom.Define("zero-counter", KindCounter);
    Console.WriteLine("zero-counter defined");
}
```

<div class="fs-alt"></div>

<!-- sample: samples/ZeroCounter.fs main -->
```fsharp no-check reason="the SDK tests build the F# module and run it with zero-dom.js"
[<EntryPoint>]
let main _ =
    Dom.Define("zero-counter", 1)
    Console.WriteLine("zero-counter defined")
    0
```

The second argument, 1, is a number that you choose. The browser side passes it back when an
element is added. A module with two kinds of elements can use it to tell them apart.
`Console.WriteLine` writes to the browser's console.

### Build the buttons

When a `<zero-counter>` is put in the page, `zero-dom.js` calls `zero_connected`. The attribute
above the method makes it visible to JavaScript under exactly that name:

<!-- sample: samples/ZeroCounter.cs connected -->
```csharp
// An element of ours was put in the page. root: its shadow root.
[UnmanagedCallersOnly(EntryPoint = "zero_connected")]
static int Connected(int kind, int host, int root)
{
    int slot = 0;
    while (slot < MaxCounters && s_counters[slot].Live)
        slot++;
    if (slot == MaxCounters)
        return -1;

    ref Counter c = ref s_counters[slot];
    c.Live = true;
    c.Host = host;
    c.Value = Start(host);

    Dom.SetText(Dom.Create(root, "style"), Style);
    c.Minus = Dom.Create(root, "button");
    Dom.SetText(c.Minus, "−");
    Dom.SetAttribute(c.Minus, "aria-label", "decrement");
    c.Label = Dom.Create(root, "span");
    c.Plus = Dom.Create(root, "button");
    Dom.SetText(c.Plus, "+");
    Dom.SetAttribute(c.Plus, "aria-label", "increment");

    // Callback ids: the slot, and which button (sign in the low bit).
    Dom.Listen(c.Minus, "click", slot * 2);
    Dom.Listen(c.Plus, "click", slot * 2 + 1);
    Show(ref c);
    return slot;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/ZeroCounter.fs connected -->
```fsharp no-check reason="the SDK tests build the F# module and run it with zero-dom.js"
[<UnmanagedCallersOnly(EntryPoint = "zero_connected")>]
let connected (_kind: int) (host: int) (root: int) =
    let mutable slot = 0
    while slot < counters.Length && counters[slot].Live do
        slot <- slot + 1
    if slot = counters.Length then -1
    else
        Dom.SetText(Dom.Create(root, "style"), style.AsSpan())
        button root "−" "decrement" (slot * 2)
        let label = Dom.Create(root, "span")
        button root "+" "increment" (slot * 2 + 1)
        counters[slot] <-
            { Host = host; Label = label; Value = start host; Live = true }
        show counters[slot]
        slot
```

It does four things:

1. It finds a free place in the array. If all 64 are taken, it returns -1, and the element
   stays empty.
2. It creates the two buttons and, between them, the label. They go into `root`, the element's
   **shadow root**. That is a private part of the page, so the counter's CSS doesn't change the
   rest of the page, and the page's CSS doesn't change the counter.
3. It asks for clicks with `Dom.Listen`. The last argument is a number that comes back with
   each click. Here it holds two facts: which counter (the number divided by 2) and which
   button (even for minus, odd for plus).
4. It returns the place's number. `zero-dom.js` remembers it and gives it back when the element
   is removed.

<div class="lang-text" data-lang="csharp">

It uses two helpers. `Show` writes the value into the label, and `Start` reads the `start="10"`
attribute:

</div>

<div class="lang-text" data-lang="fsharp">

It uses three helpers. `show` writes the value into the label, and `button` creates one button.
The third, `start`, reads the `start="10"` attribute with `Dom.GetAttribute` and turns it into
a number, or into 0 if it isn't one:

</div>

<!-- sample: samples/ZeroCounter.cs show-start -->
```csharp
static void Show(ref Counter c)
{
    Span<char> text = stackalloc char[12];
    c.Value.TryFormat(text, out int length);
    Dom.SetText(c.Label, text[..length]);
}

// The start="…" attribute, as in <zero-counter start="5">. One longer
// than any int is not a number (only its start would fit the buffer),
// so it counts from 0 like any other bad value.
static int Start(int host)
{
    Span<char> buffer = stackalloc char[12];
    int length = Dom.GetAttribute(host, "start", buffer);
    return length > 0 && length <= buffer.Length
        && int.TryParse(buffer[..length], out int value) ? value : 0;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/ZeroCounter.fs show-button -->
```fsharp no-check reason="the SDK tests build the F# module and run it with zero-dom.js"
let show counter =
    let text = Span.stackalloc<char> 12
    let mutable length = 0
    if counter.Value.TryFormat(text, &length) then
        Dom.SetText(counter.Label, Span.asReadOnly (text.Slice(0, length)))

let button root (symbol: string) (label: string) callback =
    let node = Dom.Create(root, "button")
    Dom.SetText(node, symbol.AsSpan())
    Dom.SetAttribute(node, "aria-label", label.AsSpan())
    Dom.Listen(node, "click", callback)
```

`stackalloc` gives a small buffer that disappears when the method returns. The number is
written into it as text, so no string has to be created. An `int` has at most 11 characters, so
12 are enough.

### React to a click

Each click calls `zero_event` with the number that was given to `Dom.Listen`:

<!-- sample: samples/ZeroCounter.cs event -->
```csharp
[UnmanagedCallersOnly(EntryPoint = "zero_event")]
static void Event(int callback)
{
    ref Counter c = ref s_counters[callback >> 1];
    c.Value += (callback & 1) != 0 ? 1 : -1;
    Show(ref c);
    // A real DOM event the page can listen to, like any element's.
    Dom.Dispatch(c.Host, "change", c.Value);
}
```

<div class="fs-alt"></div>

<!-- sample: samples/ZeroCounter.fs event -->
```fsharp no-check reason="the SDK tests build the F# module and run it with zero-dom.js"
[<UnmanagedCallersOnly(EntryPoint = "zero_event")>]
let onClick (callback: int) =
    let slot = callback >>> 1
    let delta = if callback &&& 1 = 0 then -1 else 1
    let counter = counters[slot]
    let next = { counter with Value = counter.Value + delta }
    counters[slot] <- next
    show next
    Dom.Dispatch(next.Host, "change", next.Value)
```

`Dom.Dispatch` sends an ordinary browser event from the `<zero-counter>` element, with the new
value in `e.detail`. This is how the page learns about the change. The `addEventListener` call
in `index.html` receives it.

### Clean up

When the element is removed from the page, its place in the array becomes free:

<!-- sample: samples/ZeroCounter.cs disconnected -->
```csharp
[UnmanagedCallersOnly(EntryPoint = "zero_disconnected")]
static void Disconnected(int slot)
{
    if ((uint)slot < MaxCounters)
        s_counters[slot].Live = false;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/ZeroCounter.fs disconnected -->
```fsharp no-check reason="the SDK tests build the F# module and run it with zero-dom.js"
[<UnmanagedCallersOnly(EntryPoint = "zero_disconnected")>]
let disconnected (slot: int) =
    if uint slot < uint counters.Length then
        counters[slot] <- { counters[slot] with Live = false }
```

`zero-dom.js` does the rest. It empties the shadow root and forgets the numbers of the elements
in it.

## Build it and open the page

```bash
dotnet build
python3 -m http.server -d bin/Debug/zero03/wasm
```

Then open <http://localhost:8000>. You see two counters, one at 10 and one at 0. Click a plus
button, and the line below shows the new value.

The build puts the whole site in one folder: `ZeroCounter.wasm`, `zero-dom.js` and everything
from `wwwroot`. You can copy this folder to any web server. The second command starts a simple
one that comes with Python. You need a server even on your own computer, because browsers don't
load a module from a file that you open directly.

The first build downloads NativeAOT-LLVM and the WASI SDK, two compilers. On a Mac, Docker has
to be running ([Targets that download
tools](../build-for-another-target.html#targets-that-download-tools)).

<a id="what-to-watch-out-for"></a>

## What to watch out for

### Don't call the module while it is running

The module can do one thing at a time. If JavaScript calls into it while it is still busy with
another call, the second call overwrites the local variables of the first.

`zero-dom.js` takes care of its own calls. Clicks, and elements that are added or removed while
the module is running, wait in a queue until it is free. There is one case that it can't handle
for you. `Dom.Dispatch` runs the page's event listeners at once, so the module is still inside
`zero_event` when they run. If such a listener calls one of the module's functions, delay the
call:

```js
const module = await load('ZeroCounter.wasm');
document.addEventListener('change', e => {
  queueMicrotask(() => module.my_function(e.detail));   // after zero_event has ended
});
```

`my_function` stands for a function that your own program exports. `load` returns an object
with all of them. If the module uses `HttpClient`, the loader puts these calls in the queue as
well.

An element that is added and removed again before its turn comes is never connected.

### Don't let memory grow

A page can stay open for days, and nothing collects unused objects. Keep data that lives as
long as the page in arrays made once, as the counter does. For data that must be rebuilt after
a change, use an [arena](../../reference/glossary.html#arena), a block of memory that is emptied
all at once. [Keep a value that changes for the whole
run](../../memory/arenas/run-dotnet-code-in-an-arena.html#keep-a-value-that-changes-for-the-whole-run) shows how.

### Don't keep views of the module's memory

JavaScript can read the module's memory through a `Uint8Array` over `memory.buffer`. When that
memory grows, the old view stops working. Make a new view for each call.

### What a page module can't do

- **It can't wait for time to pass.** WebAssembly has no
  [fibers](../../reference/glossary.html#fiber), so timers and unfinished tasks don't work
  ([What works differently](build-for-webassembly.html#whats-different)). A handler runs to its
  end and returns. Use JavaScript's `setTimeout` and call the module from there.
- **It can't contain C code of its own.** `ZeroNativeSource` items stop the build.
- **It doesn't run with `dotnet run`.** The command stops with a message that tells you to
  serve the folder.

<a id="how-a-page-module-differs"></a>

## How it works

An ordinary WebAssembly program for the terminal runs `Main` and ends, and its memory goes with
it. `ZeroWasmModule=page` builds a module that stays:

```text
program for the terminal                 page module (ZeroWasmModule=page)

  _start: Main, then exit                  _initialize: the C library
                                           zero_start:  Main
                                           your exports: the page calls these,
                                             any number of times
```

Starting up and `Console` still need a few functions of
[WASI](../../reference/glossary.html#wasi), the system interface for WebAssembly programs.
`zero-dom.js` supplies them. What you print goes to the `log` function that you can give to
`load`, for example `load('ZeroCounter.wasm', { log: line => ... })`. Without one, it goes to
the browser's console.

The `Dom` methods are imports of the module. You can declare imports of your own in the same
way. `[WasmImportLinkage]` says that the page's JavaScript has the function, and without it a
`DllImport` means a C function that is linked in when the module is built:

<!-- sample: lib/Dom.cs import -->
```csharp
// A function of the page's JavaScript: WasmImportLinkage makes it an
// import of the module ("zero-dom" "create") instead of a C function.
[DllImport("zero-dom", EntryPoint = "create"), WasmImportLinkage]
private static unsafe extern int CreateImport(int parent, char* tag, int size);
```

Text goes across as an address and a length in the module's memory. The method around the
import keeps the string in place while JavaScript reads it:

<!-- sample: lib/Dom.cs import-wrapper -->
```csharp
public static int Create(int parent, string tag)
{
    unsafe
    {
        // SAFETY: tag is pinned and read only during the call.
        fixed (char* t = tag)
            return CreateImport(parent, t, tag.Length);
    }
}
```

<a id="in-this-repository"></a>

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

The repository builds the C# sample with `./build.sh` and the [WebAssembly
toolchain](build-for-webassembly.html#get-the-toolchain), without the SDK. `web/counter.html`
is its page:

```bash
./build.sh --wasm ZeroCounter  # bin/wasm/ZeroCounter.wasm
cp bin/wasm/ZeroCounter.wasm web/
python3 -m http.server -d web  # open http://localhost:8000/counter.html
```

To build and test the F# counter with the SDK in this checkout, run the following commands and
open `http://localhost:8000/counter.html`. The test also runs the F# WASI examples with
wasmtime.

```bash
sdk/test/run.sh fsharp_wasm
python3 -m http.server -d sdk/test/work/fswasmpage/bin/Debug/zero03/wasm
```

`./test.sh --wasm` tests the module under Node: `tests/web-counter.mjs` uses a small fake DOM
(attributes, clicks, events leaving the shadow root, elements removed and added again, and
elements added while the module is busy).

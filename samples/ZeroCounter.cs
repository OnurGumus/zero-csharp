// Spike: a real web component, <zero-counter>, whose state and logic are C#
// compiled to WebAssembly. web/zero-dom.js defines the custom element and
// hands its lifecycle and events to the module; the module changes the DOM
// through a handful of imports (lib/Dom.cs). No framework, no .NET runtime in
// the page.
// Build: ./build.sh --wasm ZeroCounter, then cp bin/wasm/ZeroCounter.wasm web/
// and serve web/ (python3 -m http.server -d web), opening counter.html.

using System;
using System.Runtime.InteropServices;
using Web;

namespace ZeroCounterSample;

// docs:counter
// One counter element. Plain struct in a table made once: a click allocates
// nothing, so no arena grows however long the page stays open.
struct Counter
{
    public int Host, Value, Label, Minus, Plus;
    public bool Live;
}
// docs:end

public static class Program
{
    // docs:table
    const int KindCounter = 1;
    const int MaxCounters = 64;

    static readonly Counter[] s_counters = new Counter[MaxCounters];
    // docs:end

    const string Style =
        ":host{display:inline-flex;gap:.5em;align-items:center;font:16px system-ui}" +
        "button{width:2em;height:2em;font-size:1em;cursor:pointer}" +
        "span{min-width:3ch;text-align:center;font-variant-numeric:tabular-nums}";

    // Runs once, from zero_start: tells the page which elements this module
    // implements. Main returning doesn't end the module; it stays loaded and
    // answers the page's calls.
    // docs:main
    public static void Main()
    {
        Dom.Define("zero-counter", KindCounter);
        Console.WriteLine("zero-counter defined");
    }
    // docs:end

    // docs:connected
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
    // docs:end

    // docs:disconnected
    [UnmanagedCallersOnly(EntryPoint = "zero_disconnected")]
    static void Disconnected(int slot)
    {
        if ((uint)slot < MaxCounters)
            s_counters[slot].Live = false;
    }
    // docs:end

    // docs:event
    [UnmanagedCallersOnly(EntryPoint = "zero_event")]
    static void Event(int callback)
    {
        ref Counter c = ref s_counters[callback >> 1];
        c.Value += (callback & 1) != 0 ? 1 : -1;
        Show(ref c);
        // A real DOM event the page can listen to, like any element's.
        Dom.Dispatch(c.Host, "change", c.Value);
    }
    // docs:end

    // docs:show-start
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
    // docs:end
}

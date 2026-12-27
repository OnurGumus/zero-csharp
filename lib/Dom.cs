// The DOM of the web page a WebAssembly module runs in, as web/zero-dom.js
// offers it to the module.
//
// A page module (docs/platforms/web/make-web-components.md) is C# compiled to a
// WebAssembly module that stays loaded in a page: the page calls its exports
// when one of its custom elements is added or removed and when the user
// clicks, and the module changes the page through these imports. Nodes are
// handles, small integers into a table in zero-dom.js; strings go as UTF-16
// straight out of the module's memory, read with one TextDecoder call, never
// as JSON.
//
// [WasmImportLinkage] makes each [DllImport("zero-dom")] an import of the
// module, which zero-dom.js supplies. Other targets ignore the attribute:
// there the calls would fail to link, so a program for them doesn't call
// these (one that uses none of them doesn't contain them).

using System;
using System.Runtime.InteropServices;

namespace Web;

/// <summary>
/// The DOM of the page a WebAssembly page module runs in, through
/// <c>web/zero-dom.js</c>. Nodes are handles: small integers that stand for
/// a node in the page.
/// </summary>
/// <remarks>
/// Only for a page module built for WebAssembly. A module answers the page
/// through exports of its own (<c>[UnmanagedCallersOnly(EntryPoint = ...)]</c>):
/// <c>zero_connected(kind, host, root)</c> when one of its elements is put in
/// the page, returning a number for the element; <c>zero_disconnected(number)</c>
/// when it's taken out; and <c>zero_event(callback)</c> for events
/// registered with <see cref="Listen"/>.
/// </remarks>
public static class Dom
{
    [DllImport("zero-dom", EntryPoint = "define"), WasmImportLinkage]
    private static unsafe extern void DefineImport(char* tag, int tagLength, int kind);

    // docs:import
    // A function of the page's JavaScript: WasmImportLinkage makes it an
    // import of the module ("zero-dom" "create") instead of a C function.
    [DllImport("zero-dom", EntryPoint = "create"), WasmImportLinkage]
    private static unsafe extern int CreateImport(int parent, char* tag, int size);
    // docs:end

    [DllImport("zero-dom", EntryPoint = "setText"), WasmImportLinkage]
    private static unsafe extern void SetTextImport(int node, char* text, int length);

    [DllImport("zero-dom", EntryPoint = "setAttribute"), WasmImportLinkage]
    private static unsafe extern void SetAttributeImport(int node, char* name, int nameLength, char* value, int valueLength);

    [DllImport("zero-dom", EntryPoint = "getAttribute"), WasmImportLinkage]
    private static unsafe extern int GetAttributeImport(int node, char* name, int nameLength, char* buffer, int bufferLength);

    [DllImport("zero-dom", EntryPoint = "listen"), WasmImportLinkage]
    private static unsafe extern void ListenImport(int node, char* type, int typeLength, int callback);

    [DllImport("zero-dom", EntryPoint = "dispatch"), WasmImportLinkage]
    private static unsafe extern void DispatchImport(int node, char* type, int typeLength, int detail);

    /// <summary>
    /// Makes <paramref name="tag"/> a custom element of the page that this
    /// module implements: each one put in the page gets a shadow root and a
    /// call to the module's <c>zero_connected</c>, with <paramref name="kind"/>
    /// to tell the module's elements apart. The tag needs a hyphen, as every
    /// custom element's does.
    /// </summary>
    public static void Define(string tag, int kind)
    {
        unsafe
        {
            // SAFETY: tag is pinned and read only during the call.
            fixed (char* t = tag)
                DefineImport(t, tag.Length, kind);
        }
    }

    /// <summary>A new element named <paramref name="tag"/>, the last child of
    /// <paramref name="parent"/>, which may be a shadow root.</summary>
    // docs:import-wrapper
    public static int Create(int parent, string tag)
    {
        unsafe
        {
            // SAFETY: tag is pinned and read only during the call.
            fixed (char* t = tag)
                return CreateImport(parent, t, tag.Length);
        }
    }
    // docs:end

    /// <summary>Replaces the node's contents with <paramref name="text"/>.</summary>
    public static void SetText(int node, ReadOnlySpan<char> text)
    {
        unsafe
        {
            // SAFETY: text is pinned and read only during the call.
            fixed (char* t = text)
                SetTextImport(node, t, text.Length);
        }
    }

    /// <summary>Sets an attribute of the element.</summary>
    public static void SetAttribute(int node, string name, ReadOnlySpan<char> value)
    {
        unsafe
        {
            // SAFETY: both are pinned and read only during the call.
            fixed (char* n = name)
            fixed (char* v = value)
                SetAttributeImport(node, n, name.Length, v, value.Length);
        }
    }

    /// <summary>
    /// The value of the element's attribute, as much of it as fits, into
    /// <paramref name="buffer"/>. Returns its whole length, which can be more
    /// than the buffer holds, or -1 when the element doesn't have it.
    /// </summary>
    public static int GetAttribute(int node, string name, Span<char> buffer)
    {
        unsafe
        {
            // SAFETY: both are pinned; the page writes at most buffer.Length
            // characters into buffer during the call.
            fixed (char* n = name)
            fixed (char* b = buffer)
                return GetAttributeImport(node, n, name.Length, b, buffer.Length);
        }
    }

    /// <summary>
    /// Calls the module's <c>zero_event</c> with <paramref name="callback"/>
    /// each time the node gets an event of <paramref name="type"/> ("click",
    /// "input" and so on), until its element is taken out of the page.
    /// </summary>
    public static void Listen(int node, string type, int callback)
    {
        unsafe
        {
            // SAFETY: type is pinned and read only during the call.
            fixed (char* t = type)
                ListenImport(node, t, type.Length, callback);
        }
    }

    /// <summary>
    /// Sends a DOM event from the node, which leaves the shadow root and
    /// bubbles: the page listens to it as to any element's. Its
    /// <c>detail</c> is <paramref name="detail"/>.
    /// </summary>
    public static void Dispatch(int node, string type, int detail)
    {
        unsafe
        {
            // SAFETY: type is pinned and read only during the call.
            fixed (char* t = type)
                DispatchImport(node, t, type.Length, detail);
        }
    }
}

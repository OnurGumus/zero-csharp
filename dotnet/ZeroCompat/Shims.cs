// What lib/ takes from zerocore (its internals: lib/ is the one assembly
// allowed to see them), for real .NET.
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if ZERO_DOTNET_BCL
using BclScope = Catch.BclScope;
#endif

static class ZeroCoreExtensions
{
    extension(string)
    {
        // zerocore: a string of `length` zero characters, for the caller to
        // fill in through FirstChar. Fine on .NET too for a string nobody else
        // has seen yet (never "", which is shared, but then nothing is written).
        internal static string Allocate(int length) => length == 0 ? "" : new string('\0', length);
        internal static string FromChars(ReadOnlySpan<char> value) => new string(value);
    }

    extension(string text)
    {
        internal ref char FirstChar
        {
            get { unsafe { return ref Unsafe.AsRef(in text.GetPinnableReference()); } } // SAFETY: only for strings from Allocate, not yet seen
        }
    }

    // lib/Out.cs keeps its buffer and hands zerocore pointers to it, which
    // zerocore writes out when the program ends. Here a ProcessExit handler
    // does that.
    extension(Environment)
    {
        internal static unsafe byte* s_outBuffer
        {
            get { unsafe { return (byte*)ZeroExit.OutBuffer; } }
            set { unsafe { ZeroExit.OutBuffer = (nint)value; } }
        }
        internal static unsafe int* s_outLength
        {
            get { unsafe { return (int*)ZeroExit.OutLength; } }
            set { unsafe { ZeroExit.OutLength = (nint)value; } ZeroExit.Hook(); }
        }

        // zerocore calls the checks lib/ adds here when Main returns, or when
        // Exit ends the program (timers nothing ran, faulted tasks nothing
        // looked at). Here both run from .NET's ProcessExit, which can't
        // tell the two apart.
        internal static unsafe delegate*<void> AddAtMainReturn(delegate*<void> check)
        {
            ZeroExit.Hook();
            return (delegate*<void>)System.Threading.Interlocked.Exchange(ref ZeroExit.AtMainReturn, (nint)check);
        }

        internal static unsafe delegate*<void> AddAtExit(delegate*<void> report)
        {
            ZeroExit.Hook();
            return (delegate*<void>)System.Threading.Interlocked.Exchange(ref ZeroExit.AtExit, (nint)report);
        }
    }
}

// An object's "address" for lib/ to keep in native memory, where zero mode
// keeps the address itself. Real .NET's GC doesn't see a reference there and
// moves objects, so it's a GC handle: the object stays alive until Free.
static class Kept
{
    internal static nint Address(object? value) => value == null ? 0 : GCHandle.ToIntPtr(GCHandle.Alloc(value));

    internal static object? Object(nint address)
    {
        if (address == 0)
            return null;
        unsafe { return GCHandle.FromIntPtr(address).Target; } // SAFETY: from Address
    }

    internal static void Free(nint address)
    {
        if (address != 0)
            unsafe { GCHandle.FromIntPtr(address).Free(); } // SAFETY: from Address, freed once
    }
}

#if ZERO_DOTNET_BCL
// lib/Console.cs writes what Out holds before its own text, so the two come
// out in order. The BCL's Console knows nothing of Out: writers in front of
// its Out and Error do the same. Put there before Main
// (dotnet/Sample/ZeroStartup.cs), so that a program that keeps Console.Error
// in a variable early has the writer in front; at the latest, when Out first
// holds text (ZeroExit.Hook).
public static class ZeroConsole
{
    static int s_done;

    public static void PutOutFirst()
    {
        if (System.Threading.Interlocked.Exchange(ref s_done, 1) != 0)
            return;
        Console.SetOut(new ZeroExit.OutFirstWriter(Console.Out));
        Console.SetError(new ZeroExit.OutFirstWriter(Console.Error));
    }
}
#endif

static class ZeroExit
{
    internal static nint OutBuffer; // byte*
    internal static nint OutLength; // int*
    internal static nint AtMainReturn, AtExit; // delegate*<void>
    static int s_hooked;

    internal static void Hook()
    {
        if (System.Threading.Interlocked.Exchange(ref s_hooked, 1) != 0)
            return;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            WritePendingOutput();
            unsafe
            {
                // SAFETY: static methods of lib/, or null.
                var check = (delegate*<void>)AtMainReturn;
                if (check != null)
                    check();
            }
            WritePendingOutput();
        };
#if ZERO_DOTNET_BCL
        ZeroConsole.PutOutFirst();
#endif
    }

#if ZERO_DOTNET_BCL
    internal sealed class OutFirstWriter(System.IO.TextWriter inner) : System.IO.TextWriter
    {
        public override System.Text.Encoding Encoding => inner.Encoding;
        public override void Write(char value) { global::Out.Flush(); inner.Write(value); }
        public override void Write(char[] buffer, int index, int count) { global::Out.Flush(); inner.Write(buffer, index, count); }
        public override void Write(ReadOnlySpan<char> buffer) { global::Out.Flush(); inner.Write(buffer); }
        public override void Write(string? value) { global::Out.Flush(); inner.Write(value); }
        public override void WriteLine() { global::Out.Flush(); inner.WriteLine(); }
        public override void WriteLine(string? value) { global::Out.Flush(); inner.WriteLine(value); }
        public override void Flush() { global::Out.Flush(); inner.Flush(); }
    }
#endif

    internal static void WritePendingOutput()
    {
        if (System.Runtime.OutThreads.Any)
        {
            System.Runtime.OutThreads.Flush();
            System.Runtime.OutThreads.FlushStarter();
        }
        unsafe
        {
            // SAFETY: lib/Out.cs's buffer and length are statics of a struct
            // with a fixed array, which don't move.
            int* length = (int*)OutLength;
            if (length == null || *length <= 0)
                return;
            int count = *length;
            *length = 0;
            System.Runtime.Platform.write(1, (byte*)OutBuffer, (nuint)count);
        }
    }
}

namespace System.Runtime
{
    using System.Threading;

    // A synchronous step sees the caller's values and suppression setting.
    // Capture returns null during suppression. Lift it only to take the
    // snapshot, then put it back on both sides of the Run boundary.
    internal static class StepContext
    {
        internal static void Run(ContextCallback callback, object? state)
        {
            var caller = ExecutionContext.Capture();
            if (caller != null)
            {
                ExecutionContext.Run(caller, callback, state);
                return;
            }
            ExecutionContext.RestoreFlow();
            try { caller = ExecutionContext.Capture(); }
            finally { ExecutionContext.SuppressFlow(); }
            ExecutionContext.Run(caller!, arg =>
            {
                ExecutionContext.SuppressFlow();
                callback(arg);
            }, state);
        }
    }

    // zerocore: where `new` puts objects (Arena.AllocateObjectsHere). Real
    // .NET's GC owns every object, so the setting is kept but has no effect:
    // objects made in an object scope are ordinary ones, and the scope checks
    // find nothing.
    public static class ObjectAllocator
    {
        [ThreadStatic] static nint t_allocate;
        [ThreadStatic] static nint t_context;

        public static unsafe void Set(delegate*<void*, nuint, void*> allocate, void* context)
        {
            t_allocate = (nint)allocate;
            t_context = (nint)context;
        }

        public static unsafe void Get(out delegate*<void*, nuint, void*> allocate, out void* context)
        {
            allocate = (delegate*<void*, nuint, void*>)t_allocate;
            context = (void*)t_context;
        }

        public static unsafe bool StaticsReferInto(void* start, void* end) => false;

        // As zerocore's: memory from the heap, for an allocator's overflow.
        public static unsafe void* AllocateFromHeap(nuint size) => System.Runtime.InteropServices.NativeMemory.AllocZeroed(size);

        // As zerocore's: puts the setting aside until Dispose, so a value
        // kept in a static isn't made in an object scope. The GC owns every
        // object here, so only the setting is kept and put back.
        public static LastingScope Lasting()
        {
            var scope = new LastingScope { Allocate = t_allocate, Context = t_context };
            t_allocate = 0;
            t_context = 0;
            return scope;
        }

        public ref struct LastingScope : System.IDisposable
        {
            internal nint Allocate;
            internal nint Context;

            public void Dispose()
            {
                if (Allocate != 0)
                {
                    t_allocate = Allocate;
                    t_context = Context;
                }
            }
        }
    }

    // zerocore/Runtime/Catch.cs: the mark a `throw` comes back to, under
    // lib/Catch.cs's Catch.Run. Zero mode jumps back to it as C's longjmp
    // does; real .NET has exceptions, so here the mark is a try/catch, and
    // everything lib/Catch.cs does around it (closing the files left open,
    // freeing Arena.Scratch memory, Catch.Keep) is the same code. Differences:
    // - catch and finally blocks and using disposals between the throw and
    //   Run do run here (zero mode skips them): a FileStream in a using is
    //   flushed and closed by its Dispose, where zero mode loses its buffer;
    // - what the runtime throws for a bug (an index out of range, a failed
    //   cast, a null dereference) is caught too, where zero mode ends the
    //   program: .NET can't tell `throw null` from a null dereference.
    // OutOfMemoryException is caught as zero mode catches it (an arena's
    // budget, an array too long, the heap full), and as .NET's own
    // catch (Exception) does; stack overflows aren't.
    internal struct CatchFrame
    {
        public unsafe void* Saved;
        public unsafe CatchFrame* Outer;
        public Exception? Exception;
        public unsafe void* Handles;
        public bool Inner;
        public bool AsyncStep;      // MoveNext reports failures through its builder
#if ZERO_DOTNET_BCL
        public BclScope.Context? Context;
#endif
        public unsafe void* Locks;   // never filled here: a throw unwinds through lock's finally
        public int Claims;           // lib/Arena.cs's DebugChecks claims held when the mark was made
    }

    // Runtime/HeldMemory.cs: .NET runs the finally blocks that free it.
    internal static class HeldMemory
    {
        internal static unsafe void* Alloc(int count, int size)
        {
            unsafe { return InteropServices.NativeMemory.Alloc((nuint)count, (nuint)size); } // SAFETY: Free frees it
        }

        internal static unsafe void Free(void* memory)
        {
            unsafe { InteropServices.NativeMemory.Free(memory); } // SAFETY: from Alloc, or null
        }
    }

    internal static class CatchFrames
    {
        [ThreadStatic] static unsafe CatchFrame* t_innermost;

        // Zero mode's `throw` and fiber switch go through these once a
        // Catch.Run has run. Here nothing does: an exception finds its catch
        // by itself, and each fiber is a thread with its own marks.
        internal static unsafe delegate*<object, void> s_throw;
        internal static unsafe delegate*<void*, void*> s_swap;
        internal static unsafe delegate*<int> s_claimCount;
        internal static unsafe delegate*<int, void> s_releaseClaims;

        internal static unsafe void Run(CatchFrame* frame, delegate*<void*, void> body, void* argument)
        {
            unsafe
            {
                // SAFETY: frame is in the caller's stack frame, as zerocore's Run needs.
                frame->Exception = null;
                frame->AsyncStep = false;
                delegate*<int> claimCount = s_claimCount;
                frame->Claims = claimCount != null ? claimCount() : 0;
                frame->Outer = t_innermost;
#if ZERO_DOTNET_BCL
                // A continuation running inline can share this stack, but
                // it restores the execution context from its own await.
                var previous = BclScope.Current.Value;
                frame->Context = previous == null ? null : new BclScope.Context(previous.Scope);
#endif
                t_innermost = frame;
                try
                {
#if ZERO_DOTNET_BCL
                    if (previous != null)
                        BclScope.Current.Value = frame->Context;
#endif
                    body(argument);
                }
                catch (Exception e) when (e is not (StackOverflowException or InsufficientExecutionStackException) && ReleaseClaims(frame))
                {
                    frame->Exception = e;
                }
                finally
                {
                    t_innermost = frame->Outer;
#if ZERO_DOTNET_BCL
                    if (previous != null)
                        BclScope.Current.Value = previous;
#endif
                }
            }
        }

        // In the filter, before .NET unwinds: the frames the throw leaves are
        // still there (an arena in a stackalloc'd buffer keeps its busy word
        // in them), as zero mode's Throw does before its jump.
        static unsafe bool ReleaseClaims(CatchFrame* frame)
        {
            unsafe
            {
                // SAFETY: frame is the running Run's.
                delegate*<int, void> releaseClaims = s_releaseClaims;
                if (releaseClaims != null)
                    releaseClaims(frame->Claims);
            }
            return true;
        }

        internal static unsafe void RunInner(CatchFrame* frame, delegate*<void*, void> body, void* argument)
        {
            unsafe { Run(frame, body, argument); } // SAFETY: as Run
        }

        internal static unsafe CatchFrame* Innermost { get { unsafe { return t_innermost; } } }
    }

    // zerocore/Runtime/RuntimeExports.cs's, for an arena made with
    // throwOnOutOfMemory (lib/Arena.cs): an OutOfMemoryException into a
    // waiting Catch.Run, or return and the arena stops the program, as zero
    // mode does.
    internal static class RuntimeExports
    {
        internal static void ThrowOutOfMemoryIfCaught()
        {
            unsafe
            {
                if (CatchFrames.Innermost != null)
                    throw new OutOfMemoryException();
            }
        }
    }

    // zerocore's Platform, the part lib/ uses: pthread keys (Arena.Scratch's
    // per-thread state). The keys made are remembered, for the fibers
    // (./Fibers.cs), which pass their values from thread to thread.
    internal static class Platform
    {
        internal const int MaxKeys = 16;
        static int s_keyCount;

        // Not the system's own keys, whose destructors are C# here: a thread's
        // end runs them after .NET is done with the thread, and .NET 11 on
        // Linux stops the program then ("Attempt to reattach detached
        // thread"). Windows runs none at all for the threads .NET makes. So
        // the values are in an object of the thread's: once the thread has
        // ended, the collector finds it unused, and its finalizer calls the
        // destructors. (Not when the program ends, as no system does.)
        sealed class KeyValues
        {
            internal readonly nint[] Values = new nint[MaxKeys];

            // The native memory behind the values (Holds), or the collector
            // would see a few hundred bytes and let ended threads pile up.
            internal long NativeBytes;

            ~KeyValues() => Release();

            internal void Release()
            {
                if (NativeBytes != 0)
                    GC.RemoveMemoryPressure(NativeBytes);
                NativeBytes = 0;
                for (int i = 0; i < Values.Length; i++)
                {
                    nint value = Values[i];
                    Values[i] = 0;
                    unsafe
                    {
                        // SAFETY: the key's own destructor, given its value
                        // once; the thread it belonged to has ended, or is
                        // about to and uses it no more (EndThread).
                        if (value != 0 && s_destructors[i] != 0)
                            ((delegate* unmanaged<void*, void>)s_destructors[i])((void*)value);
                    }
                }
            }
        }

        // Makes this thread's object now. Arena.GuardHeapAllocations and
        // AssertNoGrowth call it before they look at what the thread has
        // allocated: made later, by the first Scratch inside one, the object
        // would count as the program's.
        internal static void PrepareThread() => t_keyValues ??= new KeyValues();

        // The value this thread just set holds this much native memory.
        internal static void Holds(nuint bytes)
        {
            if (t_keyValues is not { } values || bytes == 0)
                return;
            GC.AddMemoryPressure((long)bytes);
            values.NativeBytes += (long)bytes;
        }

        // A thread lib/ made is about to end: its values go now, not when the
        // collector next runs.
        internal static void EndThread()
        {
            if (t_keyValues is not { } values)
                return;
            t_keyValues = null;
            GC.SuppressFinalize(values);
            values.Release();
        }

        static readonly nint[] s_destructors = new nint[MaxKeys];
        // Each thread's own: Fibers.cs moves the values, not this object
        // (sdk/ZeroCSharp.ThreadStatics leaves it out).
        [ThreadStatic] static KeyValues? t_keyValues;

        internal static int KeyCount => System.Threading.Volatile.Read(ref s_keyCount);
        internal static nuint Key(int index) => (nuint)index;

        internal static unsafe int pthread_key_create(nuint* key, void* destructor)
        {
            lock (s_destructors)
            {
                if (s_keyCount == MaxKeys)
                    Environment.FailFast("ZeroCompat: more pthread keys than Platform.MaxKeys");
                s_destructors[s_keyCount] = (nint)destructor;
                unsafe { *key = (nuint)s_keyCount; } // SAFETY: the caller's, for the result
                System.Threading.Volatile.Write(ref s_keyCount, s_keyCount + 1);
            }
            return 0;
        }

        [DllImport("libc")] internal static unsafe extern nint write(int fd, void* buffer, nuint count);
        [DllImport("libc")] internal static unsafe extern int* __errno_location();

        internal static unsafe void* pthread_getspecific(nuint key)
            => t_keyValues is { } values ? (void*)values.Values[(int)key] : null;

        internal static unsafe int pthread_setspecific(nuint key, void* value)
        {
            if (value != null || t_keyValues != null)
                (t_keyValues ??= new KeyValues()).Values[(int)key] = (nint)value;
            return 0;
        }
    }
}

namespace System.Runtime.Intrinsics.Mos
{
    // zerocore: true only on the Commodore 64.
    public static class Mos6502
    {
        public static bool IsSupported => false;
        public static bool IsProcessor => false;
    }
}

// lib/'s DllImport("*") names functions bflat links in (zerocore/native's
// assembly, the target's runtime file), and ("libc") and ("libm.so.6") are
// glibc's names.
// - Linux has glibc itself: all three go to it (what bflat would link is
//   managed code here, behind ZERO_DOTNET in lib/).
// - macOS has other names and layouts for some of glibc's functions: there
//   they go to libzerocompat (dotnet/native: mac/runtime.c, as a zero-mode
//   macOS program links), which passes the rest on to the system's library.
// - Windows has few of them: they go to libzerocompat.dll (dotnet/native:
//   win/runtime.c, as a zero-mode Windows program links), which passes the
//   C library's own functions on to Windows'.
public static class NativeResolver
{
    [DllImport("kernel32.dll", ExactSpelling = true)] static safe extern int SetConsoleOutputCP(uint codePage);

    /// <summary>
    /// For programs' startup (ZeroStartup), before .NET's Console asks for
    /// the code page: Out writes UTF-8, which a Windows console shows in the
    /// OEM code page unless told, as win/start.c tells it before Main.
    /// </summary>
    public static void UseUtf8Console()
    {
        if (OperatingSystem.IsWindows())
            SetConsoleOutputCP(65001);
    }

    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Register() => Register(typeof(NativeResolver).Assembly);

    /// <summary>
    /// Finds the libraries of a program's own DllImports, other than
    /// "libc", "libm.so.6" and "*". Set it where a .NET program would call
    /// NativeLibrary.SetDllImportResolver: .NET takes one resolver for an
    /// assembly, and the program's has this one. Return 0 for a name to be
    /// looked for as usual.
    /// </summary>
    public static DllImportResolver? Other { get; set; }

    /// <summary>The same for a program's own DllImports (dotnet/Sample/ZeroStartup.cs).</summary>
    public static void Register(System.Reflection.Assembly assembly)
    {
        // Once for an assembly: a program that has all of this in its own
        // assembly (the SDK's) asks twice. A resolver someone else set first
        // still makes .NET throw, as it should. Nothing of lib/ may run
        // before the resolver is in place, so no lock (lib/'s Monitor in such
        // a program) and no lib/ collection: a libc import called first binds
        // "libc" to the system's library, and NativeAOT keeps that for every
        // libc import after. A list pushed with Interlocked instead.
        while (true)
        {
            Registered? head = System.Threading.Volatile.Read(ref s_registered);
            for (Registered? r = head; r != null; r = r.Next)
                if (r.Assembly == assembly)
                    return;
            if (System.Threading.Interlocked.CompareExchange(ref s_registered, new Registered(assembly, head), head) == head)
                break;
        }
        SetResolver(assembly);
    }

    sealed class Registered(System.Reflection.Assembly assembly, Registered? next)
    {
        public readonly System.Reflection.Assembly Assembly = assembly;
        public readonly Registered? Next = next;
    }

    static Registered? s_registered;

    static void SetResolver(System.Reflection.Assembly assembly)
    {
        NativeLibrary.SetDllImportResolver(assembly, static (name, assembly, path) =>
        {
            if (name is not ("*" or "libc" or "libm.so.6"))
                return Other is { } other ? other(name, assembly, path) : 0;
            if (OperatingSystem.IsMacOS())
            {
                // Next to the program (the SDK copies it there), or where
                // NuGet puts a package's native asset for a .NET project that
                // installed an F# zero library (runtimes/osx/native, found
                // through the program's deps.json). Nothing of lib/ in here:
                // its File calls libc, so asking it from the resolver would
                // resolve libc again, and NativeAOT keeps the library that
                // inner lookup found (the system's) for every libc import.
                return NativeLibrary.TryLoad(AppContext.BaseDirectory + "libzerocompat.dylib", out nint local)
                    ? local : NativeLibrary.Load("libzerocompat", assembly, null);
            }
            if (OperatingSystem.IsLinux())
                return NativeLibrary.Load(name == "libm.so.6" ? "libm.so.6" : "libc.so.6");
            if (OperatingSystem.IsWindows())
                return LoadForWindows(assembly);
            throw new PlatformNotSupportedException("Zero C# programs run on .NET on macOS, Linux and Windows.");
        });
    }

    // "lib" in front: Windows ignores case in file names, and ZeroCompat.dll is
    // lib/'s own assembly in a --bcl-types build, in the same folder.
    // Next to the program when it was built for one architecture, in
    // runtimes/ (NuGet's layout) when it runs on either, or a package's
    // native asset, as on macOS.
    static nint LoadForWindows(System.Reflection.Assembly assembly)
    {
        string? architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "win-x64",
            Architecture.Arm64 => "win-arm64",
            _ => null,
        };
        if (architecture == null)
            throw new PlatformNotSupportedException("Zero C# programs run on .NET on Windows as x64 or arm64 processes only.");
        if (NativeLibrary.TryLoad(AppContext.BaseDirectory + "libzerocompat.dll", out nint local)
            || NativeLibrary.TryLoad(AppContext.BaseDirectory + "runtimes\\" + architecture + "\\native\\libzerocompat.dll", out local))
            return local;
        return NativeLibrary.Load("libzerocompat", assembly, null);
    }
}

namespace System
{
    // zerocore's mark for a struct whose Equals(object) keeps nothing
    // (System/Object.cs, Boxes), which lib's structs carry. Nothing reads it
    // on .NET.
    internal interface IKeepsNoArgument { }
}

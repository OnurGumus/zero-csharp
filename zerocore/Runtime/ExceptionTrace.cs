#nullable enable annotations
using Internal.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.X86;
using System.Threading;

namespace System.Runtime
{
    // The buffer follows the exception's complete object layout, including a
    // subclass's fields. It is allocated with the object, not on the throw's
    // scratch arena. No fields or extra allocation remain with the switch off.
    internal static unsafe class ExceptionTrace
    {
        private const int Max = 32;

#if WASM
        internal static bool Supported => false;
#else
        [System.Diagnostics.CodeAnalysis.FeatureSwitchDefinition("Zero.Diagnostics.CrashTrace")]
        internal static bool Supported => true;
#endif

        internal static nuint AllocationSize(MethodTable* type)
        {
            nuint size = type->BaseSize;
            // Every `new` comes here with tracing on: an object smaller than
            // an Exception can't be one, so most skip the walk.
            MethodTable* exception = MethodTable.Of<Exception>();
            if (size < exception->BaseSize)
                return size;
            for (MethodTable* parent = type; parent != null; parent = parent->BaseType)
                if (parent == exception)
                    return size + (nuint)((Max + 1) * sizeof(nuint));
            return size;
        }

        private static nuint* Buffer(Exception exception)
            => (nuint*)((byte*)Unsafe.As<Exception, nint>(ref exception)
                + exception.m_pEEType->BaseSize);

        // Touching the native buffer also prevents ILC from preinitializing
        // an exception without the extra space its runtime allocation needs.
        internal static void Initialize(Exception exception) => *Buffer(exception) = 0;

        // The buffer's first word: 0 before any throw, -1 while a throw
        // writes it, else a generation (bumped by each capture) times 256
        // plus the count of offsets + 1. A reader copies the offsets and
        // checks the word didn't change meanwhile, so it never shows half of
        // one throw's trace and half of another's.
        private const nint Writing = -1;

        // Called once at startup: glibc's backtrace (x64's ZeroBacktrace)
        // loads libgcc_s and allocates on its first call, which a first throw
        // on a fiber's small stack, or with memory gone, mustn't have to do.
        // arm64's walks frame records and needs nothing.
        internal static void Prepare()
        {
#if !WASM
            if (OperatingSystem.IsLinux() && X86Base.IsSupported)
            {
                void* frame;
                Platform.ZeroBacktrace(&frame, 1);
            }
#endif
        }

        // firstOnly: keep a trace already there (the shared out-of-memory
        // exception, which threads can throw at once).
        internal static void Capture(Exception exception, bool firstOnly)
        {
#if !WASM
            nint* state = (nint*)Buffer(exception);
            nint old = Volatile.Read(ref *state);
            if (old == Writing || (firstOnly && old != 0)
                || Interlocked.CompareExchange(ref *state, Writing, old) != old)
                return; // another thread is recording a throw of it
            nuint* buffer = (nuint*)state;
            void** frames = stackalloc void*[Max];
            int count = Platform.ZeroBacktrace(frames, Max);
            byte* start = Platform.ZeroImageStart();
            byte* end = Platform.ZeroImageEnd();
            int found = 0;
            for (int i = 0; i < count; i++)
            {
                byte* address = (byte*)frames[i];
                if (address >= start && address < end)
                    buffer[++found] = (nuint)(address - start);
            }
            Volatile.Write(ref *state, (((old >> 8) + 1) << 8) | (nint)(found + 1));
#endif
        }

        private static int CopyOffsets(Exception exception, nuint* offsets)
        {
            nint* state = (nint*)Buffer(exception);
            nuint* buffer = (nuint*)state;
            int count;
            while (true)
            {
                nint seen = Volatile.Read(ref *state);
                if (seen == Writing)
                    continue; // a throw on another thread, a few frames long
                count = (int)(seen & 255) - 1;
                if (count <= 0)
                    return 0;
                for (int i = 0; i < count; i++)
                    offsets[i] = buffer[i + 1];
                Interlocked.MemoryBarrier();
                if (Volatile.Read(ref *state) == seen)
                    return count;
            }
        }

#if !WASM
        // Use the same output as FailFast, including ZERO_TRACE_FILE.
        // The frames that threw are gone after a finally or a rethrow.
        internal static bool Write(Exception exception)
        {
            nuint* offsets = stackalloc nuint[Max];
            int count = CopyOffsets(exception, offsets);
            if (count == 0) return false;
            byte* start = Platform.ZeroImageStart();
            for (int i = 0; i < count; i++)
                offsets[i] += (nuint)start;
            Environment.WriteFrames((void**)offsets, count, true);
            return true;
        }
#endif

        internal static string? Format(Exception exception)
        {
            nuint* offsets = stackalloc nuint[Max];
            int count = CopyOffsets(exception, offsets);
            if (count == 0) return null;
            char* line = stackalloc char[2 + Max * 20];
            int length = 0;
            line[length++] = 'a';
            line[length++] = 't';
            for (int i = 0; i < count; i++)
            {
                ulong offset = offsets[i];
                line[length++] = ' ';
                line[length++] = '+';
                line[length++] = '0';
                line[length++] = 'x';
                int digits = 1;
                while (digits < 16 && (offset >> (digits * 4)) != 0)
                    digits++;
                for (int d = digits - 1; d >= 0; d--)
                {
                    int nibble = (int)(offset >> (d * 4)) & 15;
                    line[length++] = (char)(nibble < 10 ? '0' + nibble : 'a' + nibble - 10);
                }
            }
            return new string(new ReadOnlySpan<char>(line, length));
        }
    }
}

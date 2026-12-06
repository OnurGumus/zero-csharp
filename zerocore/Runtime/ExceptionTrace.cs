using Internal.Runtime;
using System.Runtime.CompilerServices;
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
            for (MethodTable* parent = type; parent != null; parent = parent->BaseType)
                if (parent == MethodTable.Of<Exception>())
                    return size + (nuint)((Max + 1) * sizeof(nuint));
            return size;
        }

        private static nuint* Buffer(Exception exception)
            => (nuint*)((byte*)Unsafe.As<Exception, nint>(ref exception)
                + exception.m_pEEType->BaseSize);

        // Touching the native buffer also prevents ILC from preinitializing
        // an exception without the extra space its runtime allocation needs.
        internal static void Initialize(Exception exception) => *Buffer(exception) = 0;

        internal static void Capture(Exception exception)
        {
#if !WASM
            nuint* buffer = Buffer(exception);
            // 0: never thrown, -1: being captured, count + 1: complete.
            // The preallocated out-of-memory exception can be shared by threads.
            if (Interlocked.CompareExchange(ref *(nint*)buffer, -1, 0) != 0)
                return;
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
            Volatile.Write(ref *(nint*)buffer, found + 1);
#endif
        }

        internal static string Format(Exception exception)
        {
            nuint* buffer = Buffer(exception);
            nint state = Volatile.Read(ref *(nint*)buffer);
            if (state <= 1)
                return null;
            char* line = stackalloc char[2 + Max * 20];
            int length = 0;
            line[length++] = 'a';
            line[length++] = 't';
            for (int i = 1; i < state; i++)
            {
                ulong offset = buffer[i];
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

#nullable enable annotations
using Internal.Runtime.CompilerHelpers;
using System.Runtime;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

#if ZERO_SDK
[assembly: InternalsVisibleTo("FSharp.Core")]
#endif
[assembly: InternalsVisibleTo("BflatLib")]
// Optional packages use CollectionHome for retained data and for
// allocator changes reported by Arena.CopyOut.
[assembly: InternalsVisibleTo("ZeroCSharp.Configuration")]
[assembly: InternalsVisibleTo("ZeroCSharp.Compression")]
[assembly: InternalsVisibleTo("ZeroCSharp.DependencyInjection")]
[assembly: InternalsVisibleTo("ZeroCSharp.Extensions.Logging")]
[assembly: InternalsVisibleTo("ZeroCSharp.Extensions.Options")]
[assembly: InternalsVisibleTo("ZeroCSharp.Http")]
[assembly: InternalsVisibleTo("ZeroCSharp.HttpServer")]
[assembly: InternalsVisibleTo("ZeroCSharp.Pipelines")]
[assembly: InternalsVisibleTo("ZeroCSharp.Data")]

namespace System
{
    public static unsafe class Environment
    {
        public static bool Is64BitProcess => sizeof(nint) == 8;

        /// <summary>A fresh copy including the program name when the host supplies one.</summary>
        public static string[] GetCommandLineArgs() => StartupCodeHelpers.Arguments(0);

        public static string CommandLine
        {
            get
            {
                var line = new Text.StringBuilder();
                foreach (string argument in GetCommandLineArgs())
                {
                    if (line.Length != 0)
                        line.Append(' ');
                    AppendQuoted(line, argument);
                }
                return line.ToString();
            }
        }

        internal static void AppendQuoted(Text.StringBuilder line, string argument)
        {
            bool plain = argument.Length > 0;
            foreach (char c in argument)
                if (c == ' ' || c == '\t' || c == '\n' || c == '\v' || c == '"')
                    plain = false;
            if (plain)
            {
                line.Append(argument);
                return;
            }
            line.Append('"');
            int i = 0;
            while (i < argument.Length)
            {
                int backslashes = 0;
                while (i < argument.Length && argument[i] == '\\')
                {
                    i++;
                    backslashes++;
                }
                if (i == argument.Length)
                    line.Append('\\', backslashes * 2);
                else if (argument[i] == '"')
                {
                    line.Append('\\', backslashes * 2 + 1);
                    line.Append('"');
                    i++;
                }
                else
                {
                    line.Append('\\', backslashes);
                    line.Append(argument[i]);
                    i++;
                }
            }
            line.Append('"');
        }

        public static string MachineName
        {
            get
            {
#if !WASM
                byte* name = stackalloc byte[256];
                if (Platform.gethostname(name, 256) == 0)
                {
                    name[255] = 0;
                    string host = FromCString(name);
                    int dot = host.IndexOf('.');
                    return dot < 0 ? host : host.Substring(0, dot);
                }
#endif
                throw new PlatformNotSupportedException();
            }
        }

        public static string CurrentDirectory
        {
            get
            {
#if !WASM
                if (Platform.ZeroSystem() != OperatingSystem.Uefi)
                {
                    // A fiber stack can be smaller than a complete path.
                    // A Unix path reached by relative steps can exceed PATH_MAX.
                    for (int room = 512; ; room *= 2)
                    {
                        void* block = Platform.calloc((nuint)(sizeof(CatchFrames.Held) + room), 1);
                        if (block == null)
                            throw new OutOfMemoryException();
                        byte* path = (byte*)block + sizeof(CatchFrames.Held);
                        if (Platform.getcwd(path, (nuint)room) != null)
                        {
                            // A throw during decoding skips finally blocks. The
                            // catch frame owns the allocation until the string exists.
                            CatchFrame* owner = CatchFrames.Own((CatchFrames.Held*)block);
                            string directory = FromCString(path);
                            CatchFrames.Disown(owner, block);
                            Platform.free(block);
                            return directory;
                        }
                        int error = *Platform.__errno_location();
                        Platform.free(block);
                        if (error != 34 || room > int.MaxValue / 2) // ERANGE
                            throw DirectoryError(error);
                    }
                }
#endif
                throw new PlatformNotSupportedException();
            }
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (value.Length == 0 || value.IndexOf('\0') >= 0)
                    throw new ArgumentException("Invalid directory name.", nameof(value));
#if !WASM
                if (Platform.ZeroSystem() != OperatingSystem.Uefi)
                {
                    fixed (byte* path = Text.Encoding.UTF8.GetBytes(value + "\0"))
                        if (Platform.chdir(path) != 0)
                            throw DirectoryError(*Platform.__errno_location());
                    return;
                }
#endif
                throw new PlatformNotSupportedException();
            }
        }

#if !WASM
        private static Exception DirectoryError(int error)
        {
            if (error == 2 || error == 20) return new IO.DirectoryNotFoundException();
            if (error == 1 || error == 13) return new UnauthorizedAccessException();
            int tooLong = OperatingSystem.IsWindows() ? 38 : OperatingSystem.IsMacOS() ? 63 : 36;
            if (error == tooLong) return new IO.PathTooLongException();
            return new IO.IOException("Cannot access the current directory.");
        }
#endif

        public static void SetEnvironmentVariable(string variable, string? value)
        {
            ArgumentNullException.ThrowIfNull(variable);
            if (variable.Length == 0)
                throw new ArgumentException("The value cannot be an empty string.", nameof(variable));
            if (variable[0] == '\0')
                throw new ArgumentException("The first char in the string is the null character.", nameof(variable));
            if (variable.IndexOf('=') >= 0)
                throw new ArgumentException("Environment variable name cannot contain equal character.", nameof(variable));
#if WASM
            throw new PlatformNotSupportedException();
#else
            int status;
#if LLP64
            if (Platform.ZeroSystem() == OperatingSystem.Uefi)
                throw new PlatformNotSupportedException();
            fixed (char* name = variable + "\0")
            fixed (char* text = value == null ? null : value + "\0")
                status = Platform.ZeroSetEnvironment(name, text);
#else
            fixed (byte* name = Text.Encoding.UTF8.GetBytes(variable + "\0"))
            fixed (byte* text = value == null ? null : Text.Encoding.UTF8.GetBytes(value + "\0"))
                status = text == null ? Platform.unsetenv(name) : Platform.setenv(name, text, 1);
#endif
            if (status != 0)
                throw new InvalidOperationException("Could not change the environment variable.");
#endif
        }

        /// <summary>
        /// "\n", on every target: the line ending lib/'s Out.Line writes. (.NET's is "\r\n"
        /// on Windows; here a program's output is the same bytes everywhere.)
        /// </summary>
        public static string NewLine => "\n";

        /// <summary>The number of processors: at least 1. 1 on DOS and UEFI.</summary>
        public static int ProcessorCount
        {
            get
            {
                int count = Platform.get_nprocs();
                return count < 1 ? 1 : count;
            }
        }

        /// <summary>Milliseconds since an arbitrary start, from a clock that never goes back.</summary>
        public static long TickCount64
        {
            get
            {
                long* timespec = stackalloc long[2];
                if (Platform.clock_gettime(1, timespec) != 0)
                    return 0;
                return timespec[0] * 1000 + timespec[1] / 1_000_000;
            }
        }

        // Set by lib/'s Out to its buffer and to its count of bytes not written
        // yet, so Exit, returning from Main (StartupCodeHelpers.Shutdown) and
        // FailFast write them first. Data rather than a function to call: a
        // managed call through a pointer makes FailFast take the shadow stack
        // compiled C# passes as a hidden argument, and then every call to it
        // and to the throw helpers passes one too (1.3 KB on a Commodore 64).
        internal static byte* s_outBuffer;
        internal static int* s_outLength;

        // Writes what Out holds, once.
        internal static void WritePendingOutput()
        {
#if !WASM
            if (OutThreads.Any)
                OutThreads.Flush();
#endif
            int* length = s_outLength;
            if (length == null || *length <= 0)
                return;
            int count = *length;
            *length = 0;
            Platform.write(1, s_outBuffer, (nuint)count);
        }

        // Set by lib/ to check, once Main has returned, for work a program
        // started and never let run (lib/Timers.cs: a timer started without
        // Fiber.Run) or failures nobody looked at (lib/Tasks.cs: a faulted
        // task nothing awaited). Called after WritePendingOutput, so output
        // comes first, and not by Exit, which ends the program on purpose.
        internal static delegate*<void> s_atMainReturn;

        // Makes check the one called when Main returns and gives back the one
        // it replaces, which check must call: so each check is added once and
        // all of them run.
        internal static delegate*<void> AddAtMainReturn(delegate*<void> check)
        {
            fixed (delegate*<void>* slot = &s_atMainReturn)
                return (delegate*<void>)System.Threading.Interlocked.Exchange(ref *(nint*)slot, (nint)check);
        }

        // Set by lib/ to report, when Exit ends the program, what it would
        // otherwise lose without a word (lib/Tasks.cs: a faulted task nothing
        // awaited). Not for work left undone: Exit means to leave it.
        internal static delegate*<void> s_atExit;

        // As AddAtMainReturn, for Exit.
        internal static delegate*<void> AddAtExit(delegate*<void> report)
        {
            fixed (delegate*<void>* slot = &s_atExit)
                return (delegate*<void>)System.Threading.Interlocked.Exchange(ref *(nint*)slot, (nint)report);
        }

        /// <summary>
        /// Ends the program with <paramref name="exitCode"/>, as returning it from Main
        /// would. Text Out holds is written first; so are files the C library buffers.
        /// </summary>
        [DoesNotReturn]
        public static void Exit(int exitCode)
        {
            WritePendingOutput();
            delegate*<void> atExit = s_atExit;
            if (atExit != null)
                atExit();
            if (AllocationReport.Enabled)
                AllocationReport.Write();
            Platform.exit(exitCode);
            while (true) { }
        }

        /// <summary>
        /// The value of the environment variable <paramref name="variable"/>, or null if it
        /// isn't set. The string is allocated like the result of a + b: in the current
        /// thread's arena, if lib/'s Arena.AllocateObjectsHere chose one. The value is
        /// decoded from UTF-8; an invalid byte becomes U+FFFD.
        /// </summary>
        public static string? GetEnvironmentVariable(string variable)
        {
            if (variable == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Environment.GetEnvironmentVariable: variable is null");

            // The name, as null-terminated UTF-8.
            const int MaxName = 256;
            byte* name = stackalloc byte[MaxName];
            int length = 0;
            for (int i = 0; i < variable.Length; i++)
            {
                int c = variable[i];
                if (c >= 0xD800 && c <= 0xDBFF && i + 1 < variable.Length
                    && variable[i + 1] >= 0xDC00 && variable[i + 1] <= 0xDFFF)
                    c = 0x10000 + ((c - 0xD800) << 10) + (variable[++i] - 0xDC00);
                else if (c >= 0xD800 && c <= 0xDFFF)
                    c = 0xFFFD;
                if (c == 0)
                    return null;
                if (length + 4 >= MaxName)
                {
#if WASM
                    return null;
#else
                    // Host names may exceed the small stack buffer, especially
                    // after conversion to UTF-8. Keep the common path allocation-free.
                    if (variable.IndexOf('\0') >= 0) return null;
                    fixed (byte* fullName = Text.Encoding.UTF8.GetBytes(variable + "\0"))
                    {
                        byte* found = Platform.getenv(fullName);
                        return found == null ? null : FromCString(found);
                    }
#endif
                }
                if (c < 0x80)
                {
                    name[length++] = (byte)c;
                }
                else if (c < 0x800)
                {
                    name[length++] = (byte)(0xC0 | (c >> 6));
                    name[length++] = (byte)(0x80 | (c & 0x3F));
                }
                else if (c < 0x10000)
                {
                    name[length++] = (byte)(0xE0 | (c >> 12));
                    name[length++] = (byte)(0x80 | ((c >> 6) & 0x3F));
                    name[length++] = (byte)(0x80 | (c & 0x3F));
                }
                else
                {
                    name[length++] = (byte)(0xF0 | (c >> 18));
                    name[length++] = (byte)(0x80 | ((c >> 12) & 0x3F));
                    name[length++] = (byte)(0x80 | ((c >> 6) & 0x3F));
                    name[length++] = (byte)(0x80 | (c & 0x3F));
                }
            }
            name[length] = 0;

            byte* value = Platform.getenv(name);
            if (value == null)
                return null;
            return FromCString(value);
        }

        /// <summary>
        /// The full path of this program's executable, or null if the system won't
        /// say. Linux and Android read /proc/self/exe; macOS's and Windows'
        /// runtime.c answer readlink for that name with the system's own call.
        /// </summary>
        public static string? ProcessPath
        {
            get
            {
                const int Room = 4096;
                byte* link = stackalloc byte[] { (byte)'/', (byte)'p', (byte)'r', (byte)'o', (byte)'c', (byte)'/', (byte)'s', (byte)'e', (byte)'l', (byte)'f', (byte)'/', (byte)'e', (byte)'x', (byte)'e', 0 };
                byte* buffer = (byte*)Platform.calloc(Room, 1);
                if (buffer == null)
                    return null;
                nint length = Platform.readlink(link, buffer, Room - 1);
                // Room - 1 bytes may be a path cut short: no answer then.
                string? result = length > 0 && length < Room - 1 ? FromCString(buffer) : null;
                Platform.free(buffer);
                return result;
            }
        }

        // A string of a null-terminated UTF-8 string.
        static string FromCString(byte* value)
        {
            // Two passes over the value: count the chars, then store them.
            int count = 0;
            for (byte* p = value; *p != 0;)
                count += Decode(ref p) >= 0x10000 ? 2 : 1;
            string result = string.Allocate(count);
            char* to = (char*)Unsafe.AsPointer(ref result.FirstChar);
            for (byte* p = value; *p != 0;)
            {
                int c = Decode(ref p);
                if (c >= 0x10000)
                {
                    c -= 0x10000;
                    *to++ = (char)(0xD800 + (c >> 10));
                    *to++ = (char)(0xDC00 + (c & 0x3FF));
                }
                else
                {
                    *to++ = (char)c;
                }
            }
            return result;
        }

        // One code point from null-terminated UTF-8, moving p past it. A byte that
        // can't start or continue a character is U+FFFD and is skipped by itself.
        static int Decode(ref byte* p)
        {
            int lead = *p++;
            if (lead < 0x80)
                return lead;
            int need, min, c;
            if (lead >= 0xC2 && lead <= 0xDF) { need = 1; min = 0x80; c = lead & 0x1F; }
            else if (lead >= 0xE0 && lead <= 0xEF) { need = 2; min = 0x800; c = lead & 0x0F; }
            else if (lead >= 0xF0 && lead <= 0xF4) { need = 3; min = 0x10000; c = lead & 0x07; }
            else return 0xFFFD;
            for (; need > 0; need--)
            {
                if ((*p & 0xC0) != 0x80) // also stops at the terminating 0
                    return 0xFFFD;
                c = (c << 6) | (*p++ & 0x3F);
            }
            if (c < min || c > 0x10FFFF || (c >= 0xD800 && c <= 0xDFFF))
                return 0xFFFD;
            return c;
        }

#if !WASM
        // Where the program was when it stopped, one line on stderr:
        // "at +0x13cc +0x1445c ...", the return addresses of the calls it was
        // in, innermost first (FailFast's own and the helpers that called it
        // come first), as offsets from the start of the program, so they mean
        // the same whatever address it was loaded at. Programs are built
        // without their symbols, so the names come from outside, the link
        // map: run.sh and test.sh turn the line into method names with the
        // ones build.sh keeps (zero-bitcode name-trace), the SDK's dotnet run
        // and ZeroNameTrace with the one beside the program (zero-bitcode
        // name-trace). Frames outside the program (the C library's,
        // the loader's) are left out. With ZERO_TRACE_FILE set, the line also
        // goes to that file, for the SDK's dotnet run to name (fopen there
        // may allocate). This code allocates nothing else, as the
        // program may be out of memory; but on Linux glibc's backtrace loads
        // its unwinder (libgcc_s) the first time, which allocates. If that
        // fails it finds no frames and no line is printed; from a signal
        // handler (ArenaGuard's) that load is not async-signal-safe, a risk
        // taken only when the program is already ending.
        //
        // The switch: false leaves the trace out, about 1.4 KB of a Linux
        // program, 600 bytes of a macOS one. The SDK passes false except in
        // Debug builds or with StackTraceSupport=true, .NET's property, so a
        // Release program doesn't pay for it unasked; build.sh leaves it on
        // for the samples (Tiny aside). (Not .NET's own switch name,
        // System.Diagnostics.StackTrace.IsSupported: bflat sets that one false
        // for every zero-mode program, as it is about the method names .NET
        // keeps for its traces.)
        [System.Diagnostics.CodeAnalysis.FeatureSwitchDefinition("Zero.Diagnostics.CrashTrace")]
        private static bool StackTraceSupported => true;

        // afterLine: FailFast wrote a message line first. Without one (a null
        // message) the trace starts a line of its own, so it isn't glued to
        // what the program printed last and scripts still find it.
        private static void WriteTrace(bool afterLine)
        {
            const int Max = 32;
            void** frames = stackalloc void*[Max];
            int count = Platform.ZeroBacktrace(frames, Max);
            WriteFrames(frames, count, afterLine);
        }

        // The trace line for these return addresses (those in the program;
        // none, no line), on stderr and in ZERO_TRACE_FILE: WriteTrace's,
        // and LeakReport's for where leaked memory was made. At most 32.
        internal static void WriteFrames(void** frames, int count, bool afterLine)
        {
            const int Max = 32;
            if (count > Max)
                count = Max;
            byte* start = Platform.ZeroImageStart();
            byte* end = Platform.ZeroImageEnd();
            byte* line = stackalloc byte[5 + Max * 20];
            int length = 0;
            if (!afterLine)
                line[length++] = (byte)'\n';
            line[length++] = (byte)'a';
            line[length++] = (byte)'t';
            int found = 0;
            for (int i = 0; i < count; i++)
            {
                byte* address = (byte*)frames[i];
                if (address < start || address >= end)
                    continue;
                ulong offset = (ulong)(address - start);
                line[length++] = (byte)' ';
                line[length++] = (byte)'+';
                line[length++] = (byte)'0';
                line[length++] = (byte)'x';
                int digits = 1;
                while (digits < 16 && (offset >> (digits * 4)) != 0)
                    digits++;
                for (int d = digits - 1; d >= 0; d--)
                {
                    int nibble = (int)(offset >> (d * 4)) & 15;
                    line[length++] = (byte)(nibble < 10 ? '0' + nibble : 'a' + nibble - 10);
                }
                found++;
            }
            line[length++] = (byte)'\n';
            if (found == 0)
                return;
            Platform.write(2, line, (nuint)length);
            CopyTrace(line, length, afterLine);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void CopyTrace(byte* line, int length, bool afterLine = true)
        {
            // ZERO_TRACE_FILE: the SDK's dotnet run (zero-bitcode run-named)
            // runs the program with its console untouched and names the
            // trace from this copy after it ends. Appended: each failing
            // thread's line is kept. Each starts with the process's number,
            // as the programs this one starts inherit the variable, and
            // run-named names only the lines of the one it started. A native
            // library's trace isn't copied: the map is the program's.
            if (StartupCodeHelpers.s_library)
                return;
            byte* path;
            fixed (byte* name = "ZERO_TRACE_FILE"u8)
                path = Platform.getenv(name);
            if (path == null || *path == 0)
                return;
            void* file;
            fixed (byte* mode = "ab"u8)
                file = Platform.fopen(path, mode);
            if (file == null)
                return;
            byte* pid = stackalloc byte[12];
            int digitsAt = 12;
            pid[--digitsAt] = (byte)' ';
            uint number = (uint)Platform.getpid();
            do
            {
                pid[--digitsAt] = (byte)('0' + number % 10);
                number /= 10;
            }
            while (number != 0);
            Platform.fwrite(pid + digitsAt, 1, (nuint)(12 - digitsAt), file);
            int skip = afterLine ? 0 : 1;
            Platform.fwrite(line + skip, 1, (nuint)(length - skip), file);
            Platform.fclose(file);
        }

#endif

        // Print a fatal error before stopping the process. What the program
        // printed before it (Out.Write without a newline holds it back)
        // comes first: that is often where it got to. The message is encoded
        // before that call, so no object reference is live across it, which
        // would also make FailFast take the shadow stack (see s_outBuffer).
#if WASM
        // Bitcode targets have no saved trace. Keep the whole failure
        // path in one method so callers need only one call.
        [DoesNotReturn]
        public static void FailFast(string? message)
#else
        private static void WriteFailureMessage(string? message)
#endif
        {
            byte* buffer = stackalloc byte[256];
            int length = 0;
            if (message != null)
            {
                for (int i = 0; i < message.Length && length < 255; i++)
                {
                    char c = message[i];
                    buffer[length++] = c < 0x80 ? (byte)c : (byte)'?';
                }
                buffer[length++] = (byte)'\n';
            }
            WritePendingOutput();
            if (length > 0)
                Platform.write(2, buffer, (nuint)length);
#if !WASM
        }

        // Only programs that resume a throw need to print a saved trace.
        [DoesNotReturn]
        internal static void FailFastResumed(string message, Exception error)
        {
            WriteFailureMessage(message);
            if (!ExceptionTrace.Write(error))
                WriteTrace(true);
            Platform.abort();
            while (true) { }
        }

        [DoesNotReturn]
        public static void FailFast(string? message)
        {
            WriteFailureMessage(message);
            if (StackTraceSupported)
                WriteTrace(message != null);
#endif
            Platform.abort();
            while (true) { }
        }
    }
}

namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class InternalsVisibleToAttribute : Attribute
    {
        public InternalsVisibleToAttribute(string assemblyName) { }
    }
}

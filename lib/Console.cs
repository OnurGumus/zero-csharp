// System.Console for zero mode: Write and WriteLine through Out (UTF-8;
// Write shows its text at once, as in .NET), ReadLine, Read and ReadKey
// through In. Static methods only, with
// no TextWriter behind them, so each overload a program doesn't call is
// trimmed away, which matters on a Commodore 64.
//
//   Console.WriteLine($"{name}: {score,5} points, {ratio:P1}");
//   ConsoleKeyInfo key = Console.ReadKey(intercept: true);
//   if (key.Key == ConsoleKey.UpArrow) ...
//
// Console.WriteLine($"...") formats every hole straight into Out's buffer, as
// Out.Line($"...") does: no string is built. The overloads that take an
// object or a format string ("{0,8:F2}") build one, which is never freed, as
// do ReadLine's strings. In a loop, read with In.ReadLine into a span.
//
// Console.Error writes to standard error, after what Out holds, so the two
// keep their order on a shared terminal:
//
//   Console.Error.Write("cannot open ");
//   Console.Error.WriteLine(path);
//
// (.NET's TextWriter has no interpolated string handler: $"..." given to
// Console.Error builds a string, never freed.) Console.Out is a TextWriter
// over Out, for code that takes a writer. The writers and their classes are
// in a program only when it uses them.
//
// Not here: SetOut (Write and WriteLine would go through a writer then),
// SetIn, colors, the cursor and the window, Beep, and the encodings (input
// and output are UTF-8).

#nullable enable annotations
using System.Runtime.CompilerServices;

namespace System
{
    public static class Console
    {
        // Write shows its text at once, as .NET's Console does: a program that
        // prints "Working... " and then works shouldn't sit silent. That is a
        // write() per call; Out.Write is the buffered one, for output in bulk.
        // WriteLine writes its line in one go, as Out.Line does.
        public static void Write(string value) { global::Out.Write(value); global::Out.Flush(); }
        public static void Write(ReadOnlySpan<char> value) { global::Out.Write(value); global::Out.Flush(); }
        public static void Write(char value) { global::Out.Write(value); global::Out.Flush(); }
        public static void Write(bool value) { global::Out.Write(value); global::Out.Flush(); }
        public static void Write(int value) { global::Out.Write(value); global::Out.Flush(); }
        public static void Write(uint value) { global::Out.Write((long)value); global::Out.Flush(); }
        public static void Write(long value) { global::Out.Write(value); global::Out.Flush(); }
        public static void Write(ulong value) { Formatted(value); global::Out.Flush(); }
        public static void Write(float value) { Formatted(value); global::Out.Flush(); }
        public static void Write(double value) { global::Out.Write(value); global::Out.Flush(); }
        public static void Write(decimal value) { Formatted(value); global::Out.Flush(); }
        public static void Write(object value)
        {
            if (value != null)
                global::Out.Write(value.ToString());
            global::Out.Flush();
        }

        public static void Write(string format, params object[] args)
        {
            global::Out.Write(string.Format(format, args));
            global::Out.Flush();
        }

        // The handler has written the text into Out's buffer by now.
        public static void Write(ref global::Out.InterpolatedHandler handler) => global::Out.Flush();

        public static void WriteLine() => global::Out.Line();
        public static void WriteLine(string? value) => global::Out.Line(value);
        public static void WriteLine(ReadOnlySpan<char> value) => global::Out.Line(value);

        public static void WriteLine(char value)
        {
            global::Out.Write(value);
            global::Out.Line();
        }

        public static void WriteLine(bool value)
        {
            global::Out.Write(value);
            global::Out.Line();
        }

        public static void WriteLine(int value)
        {
            global::Out.Write(value);
            global::Out.Line();
        }

        public static void WriteLine(uint value)
        {
            global::Out.Write((long)value);
            global::Out.Line();
        }

        public static void WriteLine(long value)
        {
            global::Out.Write(value);
            global::Out.Line();
        }

        public static void WriteLine(ulong value)
        {
            Formatted(value);
            global::Out.Line();
        }

        public static void WriteLine(float value)
        {
            Formatted(value);
            global::Out.Line();
        }

        public static void WriteLine(double value)
        {
            global::Out.Write(value);
            global::Out.Line();
        }

        public static void WriteLine(decimal value)
        {
            Formatted(value);
            global::Out.Line();
        }

        public static void WriteLine(object? value)
        {
            if (value != null)
                global::Out.Write(value.ToString());
            global::Out.Line();
        }

        public static void WriteLine(string format, params object[] args) => global::Out.Line(string.Format(format, args));

        public static void WriteLine(ref global::Out.InterpolatedHandler handler) => global::Out.Line();

        /// <summary>The next line, without its line ending, as a new string (never freed); null at the end of input.</summary>
        public static string? ReadLine() => global::In.ReadLineString();

        /// <summary>The next UTF-16 char of the input, or -1 at the end.</summary>
        public static int Read() => global::In.ReadChar();

        /// <summary>
        /// The next key, without waiting for Enter, shown on the screen. When the
        /// input isn't a terminal (a pipe, a file), the next character of it. At
        /// the end of input, ends the program with InvalidOperationException.
        /// </summary>
        public static ConsoleKeyInfo ReadKey() => global::In.ReadKey(false);

        /// <summary>The next key; with intercept, not shown on the screen.</summary>
        public static ConsoleKeyInfo ReadKey(bool intercept) => global::In.ReadKey(intercept);

        /// <summary>Whether a key waits for ReadKey, without waiting for one.</summary>
        public static bool KeyAvailable => global::In.KeyAvailable();

        /// <summary>Whether input comes from a file or a pipe, not a terminal.</summary>
        public static bool IsInputRedirected => global::In.IsRedirected(0);

        /// <summary>Whether output goes to a file or a pipe: leave out colors and progress bars then.</summary>
        public static bool IsOutputRedirected => global::In.IsRedirected(1);

        /// <summary>The same for standard error.</summary>
        public static bool IsErrorRedirected => global::In.IsRedirected(2);

        /// <summary>
        /// Standard error, as a writer. Each Write and WriteLine goes out at once,
        /// after what Console.Write and Out hold, so the two stay in order when
        /// they share a terminal. SetError puts another writer in its place.
        /// </summary>
        public static IO.TextWriter Error => s_error ?? ErrorHolder.Value;

        /// <summary>
        /// Standard output, as a writer: the same output Console.Write and
        /// WriteLine write, and each of its writes goes out at once, as theirs.
        /// </summary>
        public static IO.TextWriter Out => OutHolder.Value;

        /// <summary>Makes Console.Error the given writer.</summary>
        public static void SetError(IO.TextWriter newError)
            => s_error = newError ?? throw new ArgumentNullException(nameof(newError));

        /// <summary>Standard error, as a stream of bytes: written as they are, at once, after what Out holds.</summary>
        public static IO.Stream OpenStandardError() => new StandardStream(2);

        /// <summary>Standard output, as a stream of bytes: written as they are, at once, after what Out holds.</summary>
        public static IO.Stream OpenStandardOutput() => new StandardStream(1);

        /// <summary>The program's own writer, which may keep what it is given. null if Error is StandardError, also when it was put back.</summary>
        internal static IO.TextWriter? OwnError => s_error == ErrorHolder.Value ? null : s_error;
        internal static IO.TextWriter StandardError => ErrorHolder.Value;

        [ScopeSafe("the program's own writer, passed in: the program decides where it lives, as with any value it stores", nameof(SetError))]
        static IO.TextWriter? s_error; // set by SetError

        // Built at compile time (ILC preinitialization: TextWriter's
        // constructor does nothing), so they live outside any object scope
        // (lib/Arena.cs) and cost no allocator; only in a program that uses them.
        static class ErrorHolder { internal static readonly IO.TextWriter Value = new ErrorWriter(); }
        static class OutHolder { internal static readonly IO.TextWriter Value = new OutWriter(); }

        // Text to standard error (fd 2), or bytes when utf8 is set: after what
        // Out holds, through Out's buffer and encoder, so a program that
        // prints to both carries one UTF-8 encoder, not two. Every target
        // takes fd 2: where there is no standard error of its own (DOS, the
        // Commodore 64), it is the screen, as standard output.
        static void ToError(ReadOnlySpan<char> text, ReadOnlySpan<char> end, ReadOnlySpan<byte> utf8)
        {
            global::Out.Flush();
            bool was = global::Out.ToError; // true in a signal handler that stopped this
            global::Out.ToError = true;
            global::Out.Write(text);
            global::Out.Write(end);
            global::Out.WriteUtf8(utf8);
            global::Out.Flush();
            global::Out.ToError = was;
        }

        // Console.Error and Console.Out write whole numbers as Console.WriteLine
        // does (Fmt, lib/Str.cs): with a plain '-', whatever the culture, and
        // without the culture's formatting code, which is big on a C64.
        abstract class ConsoleWriter : IO.TextWriter
        {
            /// <summary>UTF-8, without a byte order mark.</summary>
            public override Text.Encoding Encoding => Text.Encoding.Default;

            public override void Write(int value) => Whole(value, false);
            public override void Write(uint value) => Whole(value, false);
            public override void Write(long value) => Whole(value, false);
            public override void Write(ulong value) => Whole(value, false);
            public override void WriteLine(int value) => Whole(value, true);
            public override void WriteLine(uint value) => Whole(value, true);
            public override void WriteLine(long value) => Whole(value, true);
            public override void WriteLine(ulong value) => Whole(value, true);

            void Whole(long value, bool line)
            {
                Span<char> buffer = stackalloc char[Fmt.MaxChars];
                WriteText(buffer.Slice(0, Fmt.Int(value, buffer)), line);
            }

            void Whole(ulong value, bool line)
            {
                Span<char> buffer = stackalloc char[Fmt.MaxChars];
                WriteText(buffer.Slice(0, Fmt.UInt(value, buffer)), line);
            }
        }

        // Console.Error. A line and its NewLine go out in one write() when
        // they fit Out's buffer, so lines from two programs sharing a
        // terminal don't mix inside a line.
        sealed class ErrorWriter : ConsoleWriter
        {
            char _highSurrogate; // the first half of a pair, waiting for its second

            public override void Write(char value)
            {
                Span<char> one = stackalloc char[1];
                one[0] = value;
                Send(one, false);
            }

            public override void Write(ReadOnlySpan<char> buffer) => Send(buffer, false);
            public override void Write(string? value) => Send(value, false);
            public override void Write(char[] buffer, int index, int count) => Send(new ReadOnlySpan<char>(buffer, index, count), false);
            public override void WriteLine() => Send(default, true);
            [NoAlloc, NoLock] // a signal handler may print an error
            public override void WriteLine(string? value) => Send(value, true);
            public override void WriteLine(ReadOnlySpan<char> buffer) => Send(buffer, true);

            void Send(ReadOnlySpan<char> text, bool line)
            {
                // A pair split over two writes is still one character.
                Span<char> pair = stackalloc char[2];
                int paired = 0;
                if (_highSurrogate != 0 && (text.Length > 0 || line))
                {
                    pair[paired++] = _highSurrogate;
                    _highSurrogate = '\0';
                    if (text.Length > 0 && char.IsLowSurrogate(text[0]))
                    {
                        pair[paired++] = text[0];
                        text = text.Slice(1);
                    }
                }
                if (!line && text.Length > 0 && char.IsHighSurrogate(text[text.Length - 1]))
                {
                    _highSurrogate = text[text.Length - 1];
                    text = text.Slice(0, text.Length - 1);
                }
                if (paired > 0)
                    ToError(pair.Slice(0, paired), default, default); // alone: U+FFFD
                if (text.Length > 0 || line)
                    ToError(text, line ? base.NewLine : default, default); // base: no dispatch, so the check sees it
            }
        }

        // Console.Out: through Out's buffer, flushed after each write.
        sealed class OutWriter : ConsoleWriter
        {
            public override void Write(char value) { global::Out.Write(value); global::Out.Flush(); }
            public override void Write(ReadOnlySpan<char> buffer) { global::Out.Write(buffer); global::Out.Flush(); }
            public override void Write(string? value) => Write((ReadOnlySpan<char>)value);
            public override void Write(char[] buffer, int index, int count) => Write(new ReadOnlySpan<char>(buffer, index, count));
            public override void WriteLine() => WriteLine(default(ReadOnlySpan<char>));
            public override void WriteLine(string? value) => WriteLine((ReadOnlySpan<char>)value);

            public override void WriteLine(ReadOnlySpan<char> buffer)
            {
                global::Out.Write(buffer);
                global::Out.Write(NewLine);
                global::Out.Flush();
            }

            public override void Flush() => global::Out.Flush();
        }

        // OpenStandardError and OpenStandardOutput: bytes as they are, unbuffered.
        sealed class StandardStream(int fd) : IO.Stream
        {
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException("Stream does not support seeking.");
            public override long Position
            {
                get => throw new NotSupportedException("Stream does not support seeking.");
                set => throw new NotSupportedException("Stream does not support seeking.");
            }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Stream does not support reading.");
            public override long Seek(long offset, IO.SeekOrigin origin) => throw new NotSupportedException("Stream does not support seeking.");
            public override void SetLength(long value) => throw new NotSupportedException("Stream does not support seeking.");
            public override void Write(byte[] buffer, int offset, int count) => Write(new ReadOnlySpan<byte>(buffer, offset, count));

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                if (fd == 2)
                {
                    ToError(default, default, buffer);
                    return;
                }
                global::Out.WriteUtf8(buffer);
                global::Out.Flush();
            }
        }

        static void Formatted<T>(T value) where T : ISpanFormattable
        {
            Span<char> buffer = stackalloc char[64];
            if (value.TryFormat(buffer, out int written, default, null))
                global::Out.Write(buffer.Slice(0, written));
            else
                global::Out.Write(value.ToString(null, null));
        }
    }

    /// <summary>A key ReadKey returns: its character ('\0' for keys without one), the key, and Shift, Alt and Control.</summary>
    public readonly struct ConsoleKeyInfo : IEquatable<ConsoleKeyInfo>, IKeepsNoArgument
    {
        private readonly char _keyChar;
        private readonly ConsoleKey _key;
        private readonly ConsoleModifiers _modifiers;

        public ConsoleKeyInfo(char keyChar, ConsoleKey key, bool shift, bool alt, bool control)
        {
            _keyChar = keyChar;
            _key = key;
            _modifiers = (shift ? ConsoleModifiers.Shift : 0) | (alt ? ConsoleModifiers.Alt : 0) | (control ? ConsoleModifiers.Control : 0);
        }

        public char KeyChar => _keyChar;
        public ConsoleKey Key => _key;
        public ConsoleModifiers Modifiers => _modifiers;

        public bool Equals(ConsoleKeyInfo obj) => obj._keyChar == _keyChar && obj._key == _key && obj._modifiers == _modifiers;
        public override bool Equals(object? value) => value is ConsoleKeyInfo info && Equals(info);
        public override int GetHashCode() => _keyChar | ((int)_key << 16) | ((int)_modifiers << 24);
        public static bool operator ==(ConsoleKeyInfo a, ConsoleKeyInfo b) => a.Equals(b);
        public static bool operator !=(ConsoleKeyInfo a, ConsoleKeyInfo b) => !a.Equals(b);
    }

    [Flags]
    public enum ConsoleModifiers
    {
        None = 0,
        Alt = 1,
        Shift = 2,
        Control = 4,
    }

    /// <summary>The keys, with .NET's values. Keys a terminal can't tell apart (the numeric keypad, media keys) aren't here.</summary>
    public enum ConsoleKey
    {
        None = 0,
        Backspace = 8,
        Tab = 9,
        Enter = 13,
        Escape = 27,
        Spacebar = 32,
        PageUp = 33,
        PageDown = 34,
        End = 35,
        Home = 36,
        LeftArrow = 37,
        UpArrow = 38,
        RightArrow = 39,
        DownArrow = 40,
        Insert = 45,
        Delete = 46,
        D0 = 48, D1 = 49, D2 = 50, D3 = 51, D4 = 52, D5 = 53, D6 = 54, D7 = 55, D8 = 56, D9 = 57,
        A = 65, B = 66, C = 67, D = 68, E = 69, F = 70, G = 71, H = 72, I = 73, J = 74, K = 75, L = 76, M = 77,
        N = 78, O = 79, P = 80, Q = 81, R = 82, S = 83, T = 84, U = 85, V = 86, W = 87, X = 88, Y = 89, Z = 90,
        F1 = 112, F2 = 113, F3 = 114, F4 = 115, F5 = 116, F6 = 117, F7 = 118, F8 = 119, F9 = 120, F10 = 121,
        F11 = 122, F12 = 123,
        Oem1 = 186,
        OemPlus = 187,
        OemComma = 188,
        OemMinus = 189,
        OemPeriod = 190,
        Oem2 = 191,
        Oem3 = 192,
        Oem4 = 219,
        Oem5 = 220,
        Oem6 = 221,
        Oem7 = 222,
    }
}

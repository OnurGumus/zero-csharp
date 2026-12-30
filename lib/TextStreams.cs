// Text over a Stream: StreamReader and StreamWriter, with their bases
// TextReader and TextWriter, as .NET has them. Process's standard streams
// are these (lib/Process.cs), and they work over any Stream: a FileStream, a
// MemoryStream, a NetworkStream.
//
//   using var reader = new StreamReader(stream);
//   string? line;
//   while ((line = reader.ReadLine()) != null) ...
//
//   using var writer = new StreamWriter(stream) { AutoFlush = true };
//   writer.WriteLine("hello");
//
// What differs from .NET:
// - UTF-8 only. A reader skips a UTF-8 byte order mark at the start, as
//   .NET's does by default; a writer writes none, as .NET's.
// - The async methods do the work at once, as the streams under them do
//   (lib/Streams.cs): in a fiber, a read that waits lets the others run.

using System.Threading;
using System.Threading.Tasks;

namespace System.IO;

/// <summary>Reads characters: the base of <see cref="StreamReader"/>.</summary>
public abstract class TextReader : IDisposable
{
    /// <summary>The next character without taking it, or -1 at the end.</summary>
    public virtual int Peek() => -1;

    /// <summary>The next character, or -1 at the end.</summary>
    public virtual int Read() => -1;

    /// <summary>Reads up to buffer's length of characters: how many, 0 at the end.</summary>
    public virtual int Read(Span<char> buffer)
    {
        int n = 0;
        while (n < buffer.Length)
        {
            int c = Read();
            if (c < 0)
                break;
            buffer[n++] = (char)c;
        }
        return n;
    }

    /// <summary>Reads up to count characters into buffer at index.</summary>
    public virtual int Read(char[] buffer, int index, int count) => Read(new Span<char>(buffer, index, count));

    /// <summary>
    /// The next line, without its end ("\n", "\r\n" or "\r"), or null at the end.
    /// </summary>
    public virtual string? ReadLine()
    {
        var line = new Text.StringBuilder();
        int c = Read();
        if (c < 0)
            return null;
        while (c >= 0 && c != '\n' && c != '\r')
        {
            line.Append((char)c);
            c = Read();
        }
        if (c == '\r' && Peek() == '\n')
            Read();
        return line.ToString();
    }

    /// <summary>Everything that's left.</summary>
    public virtual string ReadToEnd()
    {
        var text = new Text.StringBuilder();
        int c;
        while ((c = Read()) >= 0)
            text.Append((char)c);
        return text.ToString();
    }

    /// <summary>ReadLine, as a task.</summary>
    public virtual Task<string?> ReadLineAsync() => Task.FromResult(ReadLine());

    /// <summary>ReadLine, as a task, canceled if the token is before it starts.</summary>
    public virtual ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
        => cancellationToken.IsCancellationRequested ? ValueTask.FromCanceled<string?>(cancellationToken) : new ValueTask<string?>(ReadLine());

    /// <summary>ReadToEnd, as a task.</summary>
    public virtual Task<string> ReadToEndAsync() => Task.FromResult(ReadToEnd());

    /// <summary>ReadToEnd, as a task, canceled if the token is before it starts.</summary>
    public virtual Task<string> ReadToEndAsync(CancellationToken cancellationToken)
        => cancellationToken.IsCancellationRequested ? Task.FromCanceled<string>(cancellationToken) : Task.FromResult(ReadToEnd());

    /// <summary>Closes the reader and what it reads from.</summary>
    public virtual void Close() => Dispose(true);

    /// <summary>Closes the reader and what it reads from.</summary>
    public void Dispose() => Dispose(true);

    /// <summary>Closes what the reader reads from.</summary>
    protected virtual void Dispose(bool disposing) { }
}

/// <summary>Reads UTF-8 text from a <see cref="Stream"/>.</summary>
public class StreamReader : TextReader
{
    readonly Stream _stream;
    readonly bool _leaveOpen;
    readonly byte[] _bytes;
    int _byteCount;             // bytes in _bytes not yet decoded (an incomplete character's)
    readonly char[] _chars;
    int _charPosition, _charCount;
    bool _atStart = true;       // for the byte order mark
    bool _ended;
    bool _disposed;

    /// <summary>Reads a file and closes it on disposal.</summary>
    public StreamReader(string path)
        : this(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) { }

    /// <summary>A reader of the stream, which it closes when it's disposed.</summary>
    public StreamReader(Stream stream) : this(stream, leaveOpen: false) { }

    /// <summary>A reader of the stream; leaveOpen keeps the stream open when the reader is disposed.</summary>
    public StreamReader(Stream stream, bool leaveOpen) : this(stream, null, true, 4096, leaveOpen) { }

    /// <summary>
    /// A reader of the stream. Only UTF-8 is read (encoding null or UTF-8); the
    /// byte order mark is skipped either way.
    /// </summary>
    public StreamReader(Stream stream, Text.Encoding? encoding = null, bool detectEncodingFromByteOrderMarks = true, int bufferSize = -1, bool leaveOpen = false)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        if (bufferSize <= 0)
            bufferSize = 4096;
        _leaveOpen = leaveOpen;
        _bytes = new byte[bufferSize];
        _chars = new char[bufferSize];
    }

    /// <summary>The stream it reads from.</summary>
    public virtual Stream BaseStream => _stream;

    /// <summary>Whether everything has been read.</summary>
    public bool EndOfStream => _charPosition == _charCount && !Fill();

    /// <inheritdoc/>
    public override int Peek() => _charPosition < _charCount || Fill() ? _chars[_charPosition] : -1;

    /// <inheritdoc/>
    public override int Read() => _charPosition < _charCount || Fill() ? _chars[_charPosition++] : -1;

    /// <inheritdoc/>
    public override int Read(Span<char> buffer)
    {
        int n = 0;
        while (n < buffer.Length && (_charPosition < _charCount || (n == 0 && Fill())))
        {
            int take = Math.Min(buffer.Length - n, _charCount - _charPosition);
            new ReadOnlySpan<char>(_chars, _charPosition, take).CopyTo(buffer.Slice(n));
            _charPosition += take;
            n += take;
        }
        return n;
    }

    /// <inheritdoc/>
    public override string? ReadLine()
    {
        if (_charPosition == _charCount && !Fill())
            return null;
        Text.StringBuilder? line = null;
        for (;;)
        {
            int start = _charPosition;
            while (_charPosition < _charCount)
            {
                char c = _chars[_charPosition];
                if (c == '\n' || c == '\r')
                {
                    string text = line == null
                        ? new string(_chars, start, _charPosition - start)
                        : line.Append(new ReadOnlySpan<char>(_chars, start, _charPosition - start)).ToString();
                    _charPosition++;
                    if (c == '\r' && (_charPosition < _charCount || Fill()) && _chars[_charPosition] == '\n')
                        _charPosition++;
                    return text;
                }
                _charPosition++;
            }
            line ??= new Text.StringBuilder();
            line.Append(new ReadOnlySpan<char>(_chars, start, _charPosition - start));
            if (!Fill())
                return line.ToString();
        }
    }

    /// <inheritdoc/>
    public override string ReadToEnd()
    {
        var text = new Text.StringBuilder();
        while (_charPosition < _charCount || Fill())
        {
            text.Append(new ReadOnlySpan<char>(_chars, _charPosition, _charCount - _charPosition));
            _charPosition = _charCount;
        }
        return text.ToString();
    }

    // Reads and decodes more: false at the end of the stream.
    bool Fill()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(StreamReader));
        _charPosition = 0;
        _charCount = 0;
        while (_charCount == 0)
        {
            if (_ended)
                return false;
            int n = _stream.Read(_bytes, _byteCount, _bytes.Length - _byteCount);
            if (n <= 0)
            {
                _ended = true;
                if (_byteCount == 0)
                    return false;
                // An incomplete character at the end: U+FFFD, as .NET.
                _charCount = Utf8.Decode(new ReadOnlySpan<byte>(_bytes, 0, _byteCount), _chars);
                _byteCount = 0;
                return true;
            }
            int total = _byteCount + n;
            int start = 0;
            if (_atStart)
            {
                if (total < 3 && total > 0 && _bytes[0] == 0xEF && (total < 2 || _bytes[1] == 0xBB))
                {
                    _byteCount = total; // could still be a byte order mark
                    continue;
                }
                _atStart = false;
                if (total >= 3 && _bytes[0] == 0xEF && _bytes[1] == 0xBB && _bytes[2] == 0xBF)
                    start = 3;
            }
            int complete = CompleteLength(new ReadOnlySpan<byte>(_bytes, start, total - start));
            _charCount = Utf8.Decode(new ReadOnlySpan<byte>(_bytes, start, complete), _chars);
            int left = total - start - complete;
            new ReadOnlySpan<byte>(_bytes, start + complete, left).CopyTo(_bytes);
            _byteCount = left;
        }
        return true;
    }

    // How much of bytes ends on a whole character: an incomplete UTF-8
    // sequence at the end (up to 3 bytes) waits for the next read.
    static int CompleteLength(ReadOnlySpan<byte> bytes)
    {
        int n = bytes.Length;
        for (int back = 1; back <= 3 && back <= n; back++)
        {
            byte b = bytes[n - back];
            if ((b & 0xC0) == 0x80)
                continue; // a continuation byte: look further back for its lead
            int size = b >= 0xF0 ? 4 : b >= 0xE0 ? 3 : b >= 0xC0 ? 2 : 1;
            return size > back ? n - back : n;
        }
        return n;
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (_disposed)
            return;
        _disposed = true;
        if (!_leaveOpen)
            _stream.Dispose();
    }
}

/// <summary>Writes characters: the base of <see cref="StreamWriter"/>.</summary>
public abstract class TextWriter : IDisposable
{
    /// <summary>The encoding it writes in.</summary>
    public abstract Text.Encoding Encoding { get; }

    // Null until set: the default is looked up when read, so that the
    // constructor does nothing and a writer kept in a static (Console.Error)
    // can be built at compile time.
    string? _newLine;

    // The provider given to the constructor; null for the current culture.
    // TextWriter's own Write methods format with null (the current culture),
    // so that a program that never uses a provider doesn't carry the code for
    // one; StringWriter, the writer that takes a provider, overrides them to
    // format with FormatProvider, as .NET does.
    readonly IFormatProvider? _formatProvider;

    /// <summary>A writer that formats in the current culture.</summary>
    protected TextWriter() { }

    /// <summary>A writer that formats with <paramref name="formatProvider"/> (null: the current culture).</summary>
    protected TextWriter(IFormatProvider? formatProvider) => _formatProvider = formatProvider;

    /// <summary>
    /// The constructor's provider, or the current culture. StringWriter formats numbers, composite formats
    /// and IFormattable values with it; TextWriter's own Write methods use the current culture (a writer of
    /// your own that wants another provider overrides the Write methods it uses).
    /// </summary>
    public virtual IFormatProvider FormatProvider => _formatProvider ?? Globalization.CultureInfo.CurrentCulture;

    /// <summary>What WriteLine ends a line with: "\n", or "\r\n" on Windows, as .NET. Null sets it back to that.</summary>
    public virtual string NewLine
    {
        get => _newLine ?? (FileSystem.System == SystemKind.Windows ? "\r\n" : "\n");
        set => _newLine = value;
    }

    /// <summary>Writes a character.</summary>
    public abstract void Write(char value);

    /// <summary>Writes the characters.</summary>
    public virtual void Write(ReadOnlySpan<char> buffer)
    {
        foreach (char c in buffer)
            Write(c);
    }

    /// <summary>Writes the text; nothing for null.</summary>
    public virtual void Write(string? value)
    {
        if (value != null)
            Write(value.AsSpan());
    }

    /// <summary>Writes count characters of buffer from index.</summary>
    public virtual void Write(char[] buffer, int index, int count) => Write(new ReadOnlySpan<char>(buffer, index, count));

    /// <summary>Writes the characters; nothing for null.</summary>
    public virtual void Write(char[]? buffer)
    {
        if (buffer != null)
            Write(new ReadOnlySpan<char>(buffer));
    }

    /// <summary>Writes "True" or "False".</summary>
    public virtual void Write(bool value) => Write(value ? "True" : "False");

    // The numbers are formatted on the stack, in the current culture, as
    // .NET's ToString() does: nothing is allocated.

    /// <summary>Writes a number, as ToString() gives it.</summary>
    public virtual void Write(int value) => Formatted(value, false);

    /// <summary>Writes a number, as ToString() gives it.</summary>
    public virtual void Write(uint value) => Formatted(value, false);

    /// <summary>Writes a number, as ToString() gives it.</summary>
    public virtual void Write(long value) => Formatted(value, false);

    /// <summary>Writes a number, as ToString() gives it.</summary>
    public virtual void Write(ulong value) => Formatted(value, false);

    /// <summary>Writes a number, as ToString() gives it.</summary>
    public virtual void Write(float value) => Formatted(value, false);

    /// <summary>Writes a number, as ToString() gives it.</summary>
    public virtual void Write(double value) => Formatted(value, false);

    /// <summary>Writes a number, as ToString() gives it.</summary>
    public virtual void Write(decimal value) => Formatted(value, false);

    /// <summary>Writes value.ToString(); nothing for null.</summary>
    public virtual void Write(object? value)
    {
        if (value != null)
            Write(value.ToString());
    }

    /// <summary>Writes string.Format(format, arg0).</summary>
    public virtual void Write(string format, object? arg0) => Write(string.Format(format, arg0));

    /// <summary>Writes string.Format(format, arg0, arg1).</summary>
    public virtual void Write(string format, object? arg0, object? arg1) => Write(string.Format(format, arg0, arg1));

    /// <summary>Writes string.Format(format, arg0, arg1, arg2).</summary>
    public virtual void Write(string format, object? arg0, object? arg1, object? arg2) => Write(string.Format(format, arg0, arg1, arg2));

    /// <summary>Writes string.Format(format, arg).</summary>
    public virtual void Write(string format, params object?[] arg) => Write(string.Format(format, arg));

    /// <summary>Writes NewLine.</summary>
    public virtual void WriteLine() => Write(NewLine);

    /// <summary>Writes the text, then NewLine.</summary>
    public virtual void WriteLine(string? value)
    {
        Write(value);
        Write(NewLine);
    }

    /// <summary>Writes the characters, then NewLine.</summary>
    public virtual void WriteLine(ReadOnlySpan<char> buffer)
    {
        Write(buffer);
        Write(NewLine);
    }

    /// <summary>Writes the character, then NewLine.</summary>
    public virtual void WriteLine(char value)
    {
        Span<char> one = stackalloc char[1];
        one[0] = value;
        WriteLine(one);
    }

    /// <summary>Writes the characters, then NewLine.</summary>
    public virtual void WriteLine(char[]? buffer) => WriteLine(new ReadOnlySpan<char>(buffer));

    /// <summary>Writes count characters of buffer from index, then NewLine.</summary>
    public virtual void WriteLine(char[] buffer, int index, int count) => WriteLine(new ReadOnlySpan<char>(buffer, index, count));

    /// <summary>Writes "True" or "False", then NewLine.</summary>
    public virtual void WriteLine(bool value) => WriteLine(value ? "True" : "False");

    /// <summary>Writes a number, then NewLine.</summary>
    public virtual void WriteLine(int value) => Formatted(value, true);

    /// <summary>Writes a number, then NewLine.</summary>
    public virtual void WriteLine(uint value) => Formatted(value, true);

    /// <summary>Writes a number, then NewLine.</summary>
    public virtual void WriteLine(long value) => Formatted(value, true);

    /// <summary>Writes a number, then NewLine.</summary>
    public virtual void WriteLine(ulong value) => Formatted(value, true);

    /// <summary>Writes a number, then NewLine.</summary>
    public virtual void WriteLine(float value) => Formatted(value, true);

    /// <summary>Writes a number, then NewLine.</summary>
    public virtual void WriteLine(double value) => Formatted(value, true);

    /// <summary>Writes a number, then NewLine.</summary>
    public virtual void WriteLine(decimal value) => Formatted(value, true);

    /// <summary>Writes value.ToString(), then NewLine.</summary>
    public virtual void WriteLine(object? value)
        => WriteLine(value?.ToString());

    /// <summary>Writes string.Format(format, arg0), then NewLine.</summary>
    public virtual void WriteLine(string format, object? arg0) => WriteLine(string.Format(format, arg0));

    /// <summary>Writes string.Format(format, arg0, arg1), then NewLine.</summary>
    public virtual void WriteLine(string format, object? arg0, object? arg1) => WriteLine(string.Format(format, arg0, arg1));

    /// <summary>Writes string.Format(format, arg0, arg1, arg2), then NewLine.</summary>
    public virtual void WriteLine(string format, object? arg0, object? arg1, object? arg2) => WriteLine(string.Format(format, arg0, arg1, arg2));

    /// <summary>Writes string.Format(format, arg), then NewLine.</summary>
    public virtual void WriteLine(string format, params object?[] arg) => WriteLine(string.Format(format, arg));

    private protected void WriteText(ReadOnlySpan<char> text, bool line)
    {
        if (line)
            WriteLine(text);
        else
            Write(text);
    }

    void Formatted<T>(T value, bool line) where T : ISpanFormattable
    {
        Span<char> buffer = stackalloc char[64];
        ReadOnlySpan<char> text = value.TryFormat(buffer, out int written, default, null)
            ? buffer.Slice(0, written)
            : value.ToString(null, null); // longer than the buffer: a string
        WriteText(text, line);
    }

    /// <summary>Sends what's buffered on.</summary>
    public virtual void Flush() { }

    /// <summary>Write, as a task.</summary>
    public virtual Task WriteAsync(string? value)
    {
        Write(value);
        return Task.CompletedTask;
    }

    /// <summary>WriteLine, as a task.</summary>
    public virtual Task WriteLineAsync(string? value)
    {
        WriteLine(value);
        return Task.CompletedTask;
    }

    /// <summary>Flush, as a task.</summary>
    public virtual Task FlushAsync()
    {
        Flush();
        return Task.CompletedTask;
    }

    /// <summary>Flushes and closes the writer and what it writes to.</summary>
    public virtual void Close() => Dispose(true);

    /// <summary>Flushes and closes the writer and what it writes to.</summary>
    public void Dispose() => Dispose(true);

    /// <summary>Closes what the writer writes to.</summary>
    protected virtual void Dispose(bool disposing) { }
}

/// <summary>Writes text to a <see cref="Stream"/>, in UTF-8 unless told otherwise.</summary>
public class StreamWriter : TextWriter
{
    readonly Stream _stream;
    readonly Text.Encoding _encoding;
    readonly bool _leaveOpen;
    readonly byte[] _buffer;
    int _count;
    char _highSurrogate;        // the first half of a pair, waiting for its second
    bool _disposed;

    /// <summary>Creates or truncates a file and closes it on disposal.</summary>
    public StreamWriter(string path)
        : this(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read)) { }

    /// <summary>A writer to the stream, which it flushes and closes when it's disposed.</summary>
    public StreamWriter(Stream stream) : this(stream, null, -1, false) { }

    /// <summary>
    /// A writer to the stream, in the encoding given (UTF-8 without a byte order
    /// mark if null). As on .NET, the encoding's byte order mark (its preamble)
    /// comes first, unless the stream is already past its start. leaveOpen keeps
    /// the stream open when the writer is disposed.
    /// </summary>
    public StreamWriter(Stream stream, Text.Encoding? encoding = null, int bufferSize = -1, bool leaveOpen = false)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _encoding = encoding ?? Text.Encoding.Default;
        _leaveOpen = leaveOpen;
        _buffer = new byte[bufferSize <= 0 ? 4096 : Math.Max(bufferSize, 16)];
        // .NET writes the preamble at the first flush; it waits in the buffer
        ReadOnlySpan<byte> preamble = _encoding.Preamble;
        if (preamble.Length > 0 && !(stream.CanSeek && stream.Position > 0))
        {
            preamble.CopyTo(_buffer);
            _count = preamble.Length;
        }
    }

    /// <summary>The stream it writes to.</summary>
    public virtual Stream BaseStream => _stream;

    /// <summary>The encoding it writes in.</summary>
    public override Text.Encoding Encoding => _encoding;

    /// <summary>Whether every Write is flushed at once, as Process's StandardInput is.</summary>
    public virtual bool AutoFlush { get; set; }

    /// <inheritdoc/>
    public override void Write(char value)
    {
        Span<char> one = stackalloc char[1];
        one[0] = value;
        Write(one);
    }

    /// <inheritdoc/>
    public override void Write(string? value)
    {
        if (value != null)
            Write(value.AsSpan());
    }

    /// <inheritdoc/>
    public override void Write(ReadOnlySpan<char> buffer)
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(StreamWriter));
        if (_highSurrogate != 0 && buffer.Length > 0)
        {
            Span<char> pair = stackalloc char[2];
            pair[0] = _highSurrogate;
            pair[1] = buffer[0];
            _highSurrogate = '\0';
            bool joined = char.IsLowSurrogate(buffer[0]);
            Encode(pair.Slice(0, joined ? 2 : 1));
            if (joined)
                buffer = buffer.Slice(1);
        }
        if (buffer.Length > 0 && char.IsHighSurrogate(buffer[buffer.Length - 1]))
        {
            _highSurrogate = buffer[buffer.Length - 1];
            buffer = buffer.Slice(0, buffer.Length - 1);
        }
        Encode(buffer);
        if (AutoFlush)
            Flush(flushStream: true);
    }

    void Encode(ReadOnlySpan<char> text)
    {
        if (_encoding.CodePage != 65001)
        {
            EncodeOther(text);
            return;
        }
        int next = 0;
        while (next < text.Length)
        {
            _count += Utf8.Encode(text, ref next, new Span<byte>(_buffer, _count, _buffer.Length - _count));
            if (next < text.Length)
                Flush(flushStream: false);
        }
    }

    // An encoding other than UTF-8: in pieces that leave surrogate pairs
    // whole, made smaller until they fit the buffer (a small bufferSize), so
    // that nothing is allocated for them.
    void EncodeOther(ReadOnlySpan<char> text)
    {
        int size = 256;
        // For one character or pair wider than the whole buffer: every
        // encoding takes at most 4 bytes a character.
        Span<byte> wide = stackalloc byte[8];
        while (text.Length > 0)
        {
            int n = Math.Min(text.Length, size);
            if (n < text.Length && n > 1 && char.IsHighSurrogate(text[n - 1]))
                n--;
            ReadOnlySpan<char> piece = text.Slice(0, n);
            int need = _encoding.GetByteCount(piece);
            if (need > _buffer.Length - _count)
                Flush(flushStream: false);
            if (need > _buffer.Length - _count)
            {
                if (n > 2)
                {
                    size = Math.Max(2, n / 2);
                    continue;
                }
                int length = _encoding.GetBytes(piece, wide);
                _stream.Write(wide.Slice(0, length));
            }
            else
            {
                _count += _encoding.GetBytes(piece, new Span<byte>(_buffer, _count, _buffer.Length - _count));
            }
            text = text.Slice(n);
        }
    }

    /// <inheritdoc/>
    public override void Flush()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(StreamWriter));
        Flush(flushStream: true);
    }

    void Flush(bool flushStream)
    {
        if (_count > 0)
        {
            _stream.Write(_buffer, 0, _count);
            _count = 0;
        }
        if (flushStream)
            _stream.Flush();
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (_disposed)
            return;
        if (_highSurrogate != 0)
        {
            Span<char> lone = stackalloc char[1];
            lone[0] = _highSurrogate;
            _highSurrogate = '\0';
            Encode(lone); // U+FFFD
        }
        Flush(flushStream: true);
        _disposed = true;
        if (!_leaveOpen)
            _stream.Dispose();
    }
}

/// <summary>Reads characters from a string.</summary>
public class StringReader : TextReader
{
    private string? _s;
    private int _pos;

    /// <summary>A reader of <paramref name="s"/>.</summary>
    public StringReader(string s)
    {
        if (s == null)
            throw new ArgumentNullException(nameof(s));
        _s = s;
    }

    public override int Peek()
    {
        string s = _s ?? throw new ObjectDisposedException(null, "Cannot read from a closed TextReader.");
        return _pos == s.Length ? -1 : s[_pos];
    }

    public override int Read()
    {
        string s = _s ?? throw new ObjectDisposedException(null, "Cannot read from a closed TextReader.");
        return _pos == s.Length ? -1 : s[_pos++];
    }

    public override int Read(Span<char> buffer)
    {
        string s = _s ?? throw new ObjectDisposedException(null, "Cannot read from a closed TextReader.");
        int n = Math.Min(buffer.Length, s.Length - _pos);
        s.AsSpan(_pos, n).CopyTo(buffer);
        _pos += n;
        return n;
    }

    public override int Read(char[] buffer, int index, int count)
    {
        if (buffer == null)
            throw new ArgumentNullException(nameof(buffer), "Buffer cannot be null.");
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index), "Non-negative number required.");
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Non-negative number required.");
        if (buffer.Length - index < count)
            throw new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
        return Read(new Span<char>(buffer, index, count));
    }

    public override string? ReadLine()
    {
        string s = _s ?? throw new ObjectDisposedException(null, "Cannot read from a closed TextReader.");
        if (_pos == s.Length)
            return null;
        int start = _pos;
        while (_pos < s.Length && s[_pos] != '\r' && s[_pos] != '\n')
            _pos++;
        string line = s.Substring(start, _pos - start);
        if (_pos < s.Length)
        {
            if (s[_pos] == '\r' && _pos + 1 < s.Length && s[_pos + 1] == '\n')
                _pos++;
            _pos++;
        }
        return line;
    }

    public override string ReadToEnd()
    {
        string s = _s ?? throw new ObjectDisposedException(null, "Cannot read from a closed TextReader.");
        string rest = _pos == 0 ? s : s.Substring(_pos);
        _pos = s.Length;
        return rest;
    }

    protected override void Dispose(bool disposing)
    {
        _s = null;
        _pos = 0;
    }
}

/// <summary>Writes characters to a StringBuilder.</summary>
public class StringWriter : TextWriter
{
    private readonly Text.StringBuilder _sb;
    private bool _closed;

    /// <summary>A writer to a new StringBuilder.</summary>
    public StringWriter() : this(new Text.StringBuilder()) { }

    /// <summary>A writer to a new StringBuilder, formatting with <paramref name="formatProvider"/>.</summary>
    public StringWriter(IFormatProvider? formatProvider) : this(new Text.StringBuilder(), formatProvider) { }

    /// <summary>A writer to <paramref name="sb"/>.</summary>
    public StringWriter(Text.StringBuilder sb) : this(sb, null) { }

    /// <summary>A writer to <paramref name="sb"/>, formatting with <paramref name="formatProvider"/>.</summary>
    public StringWriter(Text.StringBuilder sb, IFormatProvider? formatProvider) : base(formatProvider)
    {
        _sb = sb ?? throw new ArgumentNullException(nameof(sb));
    }

    /// <summary>UTF-16, as .NET's: a string's encoding.</summary>
    public override Text.Encoding Encoding => Text.Encoding.Unicode;

    /// <summary>The StringBuilder written to.</summary>
    public virtual Text.StringBuilder GetStringBuilder() => _sb;

    public override void Write(char value)
    {
        Open();
        _sb.Append(value);
    }

    public override void Write(ReadOnlySpan<char> buffer)
    {
        Open();
        _sb.Append(buffer);
    }

    public override void Write(string? value)
    {
        Open();
        if (value != null)
            _sb.Append(value);
    }

    // Numbers, composite formats and IFormattable values with FormatProvider,
    // as .NET's TextWriter formats them. Here rather than in TextWriter: only
    // programs that make a StringWriter carry the provider's formatting.
    public override void Write(int value) => Formatted(value, false);
    public override void Write(uint value) => Formatted(value, false);
    public override void Write(long value) => Formatted(value, false);
    public override void Write(ulong value) => Formatted(value, false);
    public override void Write(float value) => Formatted(value, false);
    public override void Write(double value) => Formatted(value, false);
    public override void Write(decimal value) => Formatted(value, false);
    public override void Write(object? value)
    {
        if (value != null)
            Write(value is IFormattable formattable ? formattable.ToString(null, FormatProvider) : value.ToString());
    }
    public override void Write(string format, object? arg0) => Write(string.Format(FormatProvider, format, arg0));
    public override void Write(string format, object? arg0, object? arg1) => Write(string.Format(FormatProvider, format, arg0, arg1));
    public override void Write(string format, object? arg0, object? arg1, object? arg2) => Write(string.Format(FormatProvider, format, arg0, arg1, arg2));
    public override void Write(string format, params object?[] arg) => Write(string.Format(FormatProvider, format, arg));
    public override void WriteLine(int value) => Formatted(value, true);
    public override void WriteLine(uint value) => Formatted(value, true);
    public override void WriteLine(long value) => Formatted(value, true);
    public override void WriteLine(ulong value) => Formatted(value, true);
    public override void WriteLine(float value) => Formatted(value, true);
    public override void WriteLine(double value) => Formatted(value, true);
    public override void WriteLine(decimal value) => Formatted(value, true);
    public override void WriteLine(object? value)
        => WriteLine(value is IFormattable formattable ? formattable.ToString(null, FormatProvider) : value?.ToString());
    public override void WriteLine(string format, object? arg0) => WriteLine(string.Format(FormatProvider, format, arg0));
    public override void WriteLine(string format, object? arg0, object? arg1) => WriteLine(string.Format(FormatProvider, format, arg0, arg1));
    public override void WriteLine(string format, object? arg0, object? arg1, object? arg2) => WriteLine(string.Format(FormatProvider, format, arg0, arg1, arg2));
    public override void WriteLine(string format, params object?[] arg) => WriteLine(string.Format(FormatProvider, format, arg));

    void Formatted<T>(T value, bool line) where T : ISpanFormattable
    {
        Span<char> buffer = stackalloc char[64];
        ReadOnlySpan<char> text = value.TryFormat(buffer, out int written, default, FormatProvider)
            ? buffer.Slice(0, written)
            : value.ToString(null, FormatProvider);
        if (line)
            WriteLine(text);
        else
            Write(text);
    }

    // Closed, it refuses writes, as .NET's; ToString and GetStringBuilder still work.
    void Open()
    {
        if (_closed)
            throw new ObjectDisposedException(null, "Cannot write to a closed TextWriter.");
    }

    protected override void Dispose(bool disposing) => _closed = true;

    public override string ToString() => _sb.ToString();
}

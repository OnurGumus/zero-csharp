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
    /// <summary>What WriteLine ends a line with: "\n", or "\r\n" on Windows, as .NET.</summary>
    public virtual string NewLine { get; set; } = FileSystem.System == SystemKind.Windows ? "\r\n" : "\n";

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

    /// <summary>Writes a number, as ToString() gives it.</summary>
    public virtual void Write(int value) => Write(value.ToString());

    /// <summary>Writes a number, as ToString() gives it.</summary>
    public virtual void Write(long value) => Write(value.ToString());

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

    /// <summary>Writes a number, then NewLine.</summary>
    public virtual void WriteLine(int value) => WriteLine(value.ToString());

    /// <summary>Writes a number, then NewLine.</summary>
    public virtual void WriteLine(long value) => WriteLine(value.ToString());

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

/// <summary>Writes UTF-8 text to a <see cref="Stream"/>.</summary>
public class StreamWriter : TextWriter
{
    readonly Stream _stream;
    readonly bool _leaveOpen;
    readonly byte[] _buffer;
    int _count;
    char _highSurrogate;        // the first half of a pair, waiting for its second
    bool _disposed;

    /// <summary>A writer to the stream, which it flushes and closes when it's disposed.</summary>
    public StreamWriter(Stream stream) : this(stream, null, -1, false) { }

    /// <summary>
    /// A writer to the stream. Only UTF-8 is written (encoding null or UTF-8, no
    /// byte order mark); leaveOpen keeps the stream open when the writer is disposed.
    /// </summary>
    public StreamWriter(Stream stream, Text.Encoding? encoding = null, int bufferSize = -1, bool leaveOpen = false)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _leaveOpen = leaveOpen;
        _buffer = new byte[bufferSize <= 0 ? 4096 : Math.Max(bufferSize, 16)];
    }

    /// <summary>The stream it writes to.</summary>
    public virtual Stream BaseStream => _stream;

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
        int next = 0;
        while (next < text.Length)
        {
            _count += Utf8.Encode(text, ref next, new Span<byte>(_buffer, _count, _buffer.Length - _count));
            if (next < text.Length)
                Flush(flushStream: false);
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

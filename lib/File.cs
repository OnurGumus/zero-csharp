// Files: read or write a whole file in one call, or open one and read, write
// and seek in it.
//
//   File.WriteAllText("notes.txt", "first line\n");
//   string text = File.ReadAllText("notes.txt");
//   if (File.TryReadAllText(arena, "notes.txt", out string inArena)) ...
//
//   File log = File.OpenAppend("log.txt", out FileError error);
//   if (log.IsOpen)
//   {
//       log.Write("started\n");
//       unsafe { log.Close(); } // SAFETY: log isn't used after this.
//   }
//
// Text is UTF-8 on disk and UTF-16 in a string, as with Out and In. Paths are
// passed to the system as UTF-8. String paths select the throwing .NET
// operations. Pass a span or an out FileError for the low-level handle.
//
// Copy, Move, Remove, GetInfo, CreateNew and the FileError forms of the open
// functions work on Linux, macOS, Windows, WebAssembly and the Commander X16;
// they use the calls lib/FileSystem.cs describes. The rest works everywhere.
//
// Underneath are the C library's stdio functions (fopen, fread, fwrite,
// fseeko, ftello, fclose, remove): the system's own on Linux, macOS, Windows
// and WebAssembly; dos/runtime.c and efi/machine.c supply them on DOS and
// UEFI, and cx16/runtime.c on the Commander X16 (see also lib/Disk.cs there).
// On Windows, win/runtime.c's fopen and remove take the UTF-8 path in
// place of the Universal CRT's, which would read it in the ANSI code page.
// On DOS, names are 8.3. Under wasmtime, a program sees only the directories
// it is given with --dir.

#nullable enable annotations
using System;
using System.Diagnostics.Contracts;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.Mos;

/// <summary>
/// An open file, or a file that couldn't be opened (IsOpen is false). A handle: copies
/// share the file. Also the functions that read or write a whole file at once.
/// </summary>
public partial struct File
{
    [DllImport("libc")] static unsafe extern nint fopen(byte* path, byte* mode);
    [DllImport("libc")] static unsafe extern nuint fread(void* buffer, nuint size, nuint count, nint stream);
    [DllImport("libc")] static unsafe extern nuint fwrite(void* buffer, nuint size, nuint count, nint stream);
    [DllImport("libc")] static unsafe extern int fseeko(nint stream, long offset, int origin);
    [DllImport("libc")] static unsafe extern long ftello(nint stream);
    [DllImport("libc")] static unsafe extern int fclose(nint stream);
    [DllImport("libc")] static unsafe extern int remove(byte* path);
    [DllImport("libc")] static unsafe extern int setvbuf(nint stream, byte* buffer, int how, nuint size);
    [DllImport("libc")] static unsafe extern int fflush(nint stream);

    // The longest path, in UTF-8 bytes, that can be opened.
    const int MaxPath = 1024;

    nint _stream;
    Catch.Ticket _ticket; // opened inside a Catch.Run: its record there (Catch.cs)

    // The C library's FILE*, or 0 once the file is closed: by Close, or by
    // a Catch.Run after a throw in the code that opened it, which each copy
    // of the handle learns here, at its next use.
    nint Stream
    {
        get
        {
            if (_stream != 0 && Catch.ClosedByThrow(_ticket))
                _stream = 0;
            return _stream;
        }
    }

    // The C library's FILE*, for lib/FileAsync.cs's threads.
    internal nint Handle => _stream;

    /// <summary>Opens a read-only stream over an existing file.</summary>
    public static FileStream OpenRead(string path)
        => new FileStream(CheckPath(path), FileMode.Open, FileAccess.Read, FileShare.Read);

    /// <summary>Creates or truncates a file and opens it for reading and writing.</summary>
    public static FileStream Create(string path) => Create(path, 4096);

    /// <summary>Creates a read/write stream with the given buffer size.</summary>
    public static FileStream Create(string path, int bufferSize)
        => new FileStream(CheckPath(path), FileMode.Create, FileAccess.ReadWrite, FileShare.None, bufferSize);

    /// <summary>Opens a write-only stream at the end, creating the file if necessary.</summary>
    public static FileStream OpenAppend(string path)
        => new FileStream(CheckPath(path), FileMode.Append, FileAccess.Write, FileShare.Read);

    /// <summary>Opens an existing file for reading. IsOpen is false if it can't be opened.</summary>
    public static File OpenRead(ReadOnlySpan<char> path) => Open(path, 'r');

    /// <summary>Creates a file for writing, emptying it if it exists. IsOpen is false if it can't be.</summary>
    public static File Create(ReadOnlySpan<char> path) => Open(path, 'w');

    /// <summary>Opens a file for writing at its end, creating it if needed. IsOpen is false if it can't be.</summary>
    public static File OpenAppend(ReadOnlySpan<char> path) => Open(path, 'a');

    /// <summary>OpenRead, saying why it failed: NotFound, AccessDenied, IsADirectory...</summary>
    public static File OpenRead(ReadOnlySpan<char> path, out FileError error) => Open(path, 'r', false, out error);

    /// <summary>Create, saying why it failed.</summary>
    public static File Create(ReadOnlySpan<char> path, out FileError error) => Open(path, 'w', false, out error);

    /// <summary>
    /// Creates a new file for writing, failing with AlreadyExists if anything
    /// has the name already: no other program can create it in between.
    /// </summary>
    public static File CreateNew(ReadOnlySpan<char> path, out FileError error) => Open(path, 'w', true, out error);

    /// <summary>OpenAppend, saying why it failed.</summary>
    public static File OpenAppend(ReadOnlySpan<char> path, out FileError error) => Open(path, 'a', false, out error);

    static File Open(ReadOnlySpan<char> path, char how)
    {
        Span<byte> name = stackalloc byte[FileSystem.PathRoom(path, MaxPath)];
        if (!ToCPath(path, name) || !Catch.Reserve(out Catch.Reservation record))
            return default;
        return Opened(OpenC(name, how, false), record);
    }

    // What OpenC opened, or nothing, with the record made for it before.
    static File Opened(nint stream, Catch.Reservation record)
    {
        if (stream == 0)
        {
            Catch.Release(record);
            return default;
        }
        unsafe { return new File { _stream = stream, _ticket = Catch.Opened(stream, &CloseHandle, null, record) }; } // SAFETY: CloseHandle closes what fopen gave
    }

    static nint OpenC(Span<byte> name, char how, bool exclusive, bool plus = false)
    {
        // C's mode: r, w or a; + to read and write both; b for no newline
        // translation on Windows; x to fail if the file exists.
        Span<byte> mode = stackalloc byte[5];
        int at = 0;
        mode[at++] = (byte)how;
        if (plus)
            mode[at++] = (byte)'+';
        mode[at++] = (byte)'b';
        if (exclusive)
            mode[at++] = (byte)'x';
        mode[at] = 0;
        unsafe
        {
            // SAFETY: both are null-terminated; fopen only reads them.
            fixed (byte* n = name)
            fixed (byte* m = mode)
                return fopen(n, m);
        }
    }

    // Opening with an error: the system's error number says why fopen failed,
    // and a directory, which fopen opens for reading on Linux and macOS, is
    // refused.
    internal static File Open(ReadOnlySpan<char> path, char how, bool exclusive, out FileError error, bool plus = false)
    {
        Span<byte> name = stackalloc byte[FileSystem.PathRoom(path)];
        if (FileSystem.ToC(path, name) < 0)
        {
            error = FileError.InvalidPath;
            return default;
        }
        // fopen's "x" makes creating a new file atomic, but semihosting (on
        // microcontrollers) ignores it and empties the file: look first too.
        if (exclusive && Exists(path))
        {
            error = FileError.AlreadyExists;
            return default;
        }
        // Before fopen, which may make the file, or empty it.
        if (!Catch.Reserve(out Catch.Reservation record))
        {
            error = FileError.OutOfMemory;
            return default;
        }
        FileSystem.ClearError();
        File file = Opened(OpenC(name, how, exclusive, plus), record);
        error = file.IsOpen ? FileError.None : FileSystem.LastError();
        // A directory: Linux and macOS open one for reading, Windows says
        // access denied. Either way, say what it is.
        if (error == FileError.AlreadyExists)
            return file;
        unsafe
        {
            // SAFETY: name is null-terminated; the file is closed only here.
            fixed (byte* n = name)
                if (FileSystem.Stat(n, true, out FileSystem.Status status) == FileError.None
                    && (status.Mode & FileSystem.TypeMask) == FileSystem.TypeDirectory)
                {
                    if (file.IsOpen)
                        file.Close();
                    error = FileError.IsADirectory;
                    return default;
                }
        }
        return file;
    }

    /// <summary>Whether the file was opened.</summary>
    public bool IsOpen => Stream != 0;

    // How a Catch.Run closes the file after a throw (Catch.cs). fclose
    // writes out what the C library has buffered, as Close does.
    internal static void CloseHandle(nint stream)
    {
        unsafe { fclose(stream); } // SAFETY: an open FILE*, closed once (Catch.CloseAll)
    }

    // For Catch.Keep.
    internal Catch.Ticket Ticket => _ticket;

    // For FileStream's async calls (FileAsync.cs), around each operation on
    // the I/O thread: the FILE* to hand it, counted as in use until EndIo,
    // so that a Catch.Run closing the file after a throw meanwhile leaves the
    // closing to EndIo instead of pulling it from under the I/O thread.
    internal nint BeginIo(string owner)
    {
        nint stream = Stream;
        if (stream == 0 || !Catch.Using(_ticket))
            throw new ObjectDisposedException(owner);
        return stream;
    }

    internal void EndIo() => Catch.DoneUsing(_ticket);

    // Turns the C library's buffering off for this file: FileStream buffers
    // in C# instead, so no C code keeps a pointer into memory that may be an
    // arena's. Call it before the first read or write. _IONBF is 4 in the
    // Universal CRT, 2 elsewhere.
    internal void Unbuffer()
    {
        int how = FileSystem.System == SystemKind.Windows ? 4 : 2;
        unsafe
        {
            // SAFETY: the stream is open; with _IONBF the C library takes no buffer.
            if (Stream != 0)
                setvbuf(_stream, null, how, 0);
        }
    }

    // Writes out what the C library has buffered. Between a write and a
    // read on the same file, C requires this or a seek.
    internal bool Flush()
    {
        unsafe { return Stream != 0 && fflush(_stream) == 0; } // SAFETY: the stream is open
    }

    /// <summary>
    /// Reads up to buffer.Length bytes and returns how many it read: fewer at the end of
    /// the file, and 0 once there is nothing left or the file isn't open.
    /// </summary>
    public int Read(Span<byte> buffer)
    {
        if (Stream == 0 || buffer.Length == 0)
            return 0;
        unsafe
        {
            // SAFETY: fread writes at most buffer.Length bytes into buffer.
            fixed (byte* p = buffer)
                return (int)fread(p, 1, (nuint)buffer.Length, _stream);
        }
    }

    // Whether reads come from something that hands over bytes as they arrive:
    // a pipe or a terminal, which have no position. fread would wait there
    // until the whole buffer is full. (Not on Windows: its C library's
    // numbers for files aren't the ones read takes, win/runtime.c.)
    internal bool Arrives => (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsAndroid())
        && Stream != 0 && Position < 0;

    // For such a file: waits until there is something, and reads what there
    // is, up to length bytes; 0 at the end. Only after Unbuffer, and with no
    // fread on the file: the C library then holds none of its bytes.
    internal static unsafe int ReadArrived(nint stream, void* buffer, nuint length)
    {
        // At build time, as in Arrives: the other systems' C libraries may not
        // have fileno.
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() && !OperatingSystem.IsAndroid())
            return 0;
        unsafe
        {
            // SAFETY: the stream is open, and read writes at most length bytes.
            nint n;
            do
                n = UnixRead.read(UnixRead.fileno(stream), buffer, length);
            while (n < 0 && *FileSystem.__errno_location() == 4); // EINTR
            return n < 0 ? 0 : (int)n; // a failed read ends the file, as with fread
        }
    }

    internal int ReadArrived(Span<byte> buffer)
    {
        if (Stream == 0 || buffer.Length == 0)
            return 0;
        unsafe
        {
            // SAFETY: the stream is open and buffer has the room.
            fixed (byte* p = buffer)
                return ReadArrived(_stream, p, (nuint)buffer.Length);
        }
    }

    // In a class of its own, so only programs for these systems link them.
    static class UnixRead
    {
        [DllImport("libc")] internal static unsafe extern int fileno(nint stream);
        [DllImport("libc")] internal static unsafe extern nint read(int fd, void* buffer, nuint count);
    }

    /// <summary>Writes bytes as they are and returns how many were written.</summary>
    public int Write(ReadOnlySpan<byte> bytes)
    {
        if (Stream == 0 || bytes.Length == 0)
            return 0;
        unsafe
        {
            // SAFETY: fwrite reads bytes.Length bytes from bytes.
            fixed (byte* p = bytes)
                return (int)fwrite(p, 1, (nuint)bytes.Length, _stream);
        }
    }

    /// <summary>Writes text as UTF-8. Returns false if not all of it was written.</summary>
    public bool Write(ReadOnlySpan<char> text)
    {
        if (Stream == 0)
            return false;
        Span<byte> chunk = stackalloc byte[512];
        int next = 0;
        while (next < text.Length)
        {
            int length = Utf8.Encode(text, ref next, chunk);
            if (Write(chunk.Slice(0, length)) != length)
                return false;
        }
        return true;
    }

    /// <summary>Writes a string as UTF-8. Returns false if not all of it was written.</summary>
    public bool Write(string text) => Write(text.AsSpan());

    /// <summary>Where the next read or write happens, in bytes from the start; -1 if the file isn't open.</summary>
    public long Position
    {
        get
        {
            if (Stream == 0)
                return -1;
            unsafe { return ftello(_stream); } // SAFETY: the stream is open.
        }
    }

    /// <summary>Moves to <paramref name="position"/> bytes from the start. Returns false if it can't.</summary>
    public bool Seek(long position)
    {
        if (Stream == 0 || position < 0)
            return false;
        unsafe { return fseeko(_stream, position, 0) == 0; } // SAFETY: the stream is open.
    }

    /// <summary>The file's size in bytes, or -1 if it isn't open. The position stays where it was.</summary>
    public long Length
    {
        get
        {
            if (Stream == 0)
                return -1;
            unsafe
            {
                // SAFETY: the stream is open. 2 is SEEK_END.
                long here = ftello(_stream);
                if (here < 0 || fseeko(_stream, 0, 2) != 0)
                    return -1;
                long end = ftello(_stream);
                fseeko(_stream, here, 0);
                return end;
            }
        }
    }

    /// <summary>
    /// Writes out what is buffered and closes the file. Does nothing if it isn't open.
    /// </summary>
    /// <safety>
    /// Copies of this handle still point at the closed file. Don't use any of them
    /// after this, and don't close the file twice. (Copies of a file opened
    /// inside a Catch.Run do find out, as they do when Catch.Run closes it.)
    /// </safety>
    public unsafe void Close()
    {
        if (Stream == 0)
            return;
        nint stream = _stream;
        _stream = 0;
        // Not if a Catch.Run on another thread has just taken it to close.
        bool mine = Catch.Closing(_ticket);
        _ticket = default;
        if (mine)
            unsafe { fclose(stream); } // SAFETY: the caller's contract.
    }

    // ---- whole files ----------------------------------------------------------

    /// <summary>
    /// Whether the path names a file or dangling link. A link to a directory
    /// counts as a directory. On DOS, UEFI and microcontrollers, whether it can be opened for
    /// reading.
    /// </summary>
    public static bool Exists(ReadOnlySpan<char> path)
    {
        if (FileSystem.HasCalls)
            return !path.IsEmpty && !Path.IsSeparator(path[^1])
                && FileSystem.EntryStatus(path, out FileSystem.Status status) == FileError.None
                && !status.IsDirectory;
        Span<byte> name = stackalloc byte[FileSystem.PathRoom(path, MaxPath)];
        nint stream = ToCPath(path, name) ? OpenC(name, 'r', false) : 0;
        if (stream != 0)
            CloseHandle(stream);
        return stream != 0;
    }

    /// <summary>
    /// The null device (/dev/null, Windows' NUL), open for reading and writing: a
    /// program's standard stream that should read nothing or write nowhere
    /// (ProcessStartInfo's StandardOutputHandle...). Linux, macOS, Android and Windows.
    /// </summary>
    public static Microsoft.Win32.SafeHandles.SafeFileHandle OpenNullHandle()
    {
#if ZERO_DOTNET_BCL
        return System.IO.File.OpenNullHandle(); // .NET's own SafeFileHandle there
#else
        if (!ProcessNative.Supported)
            throw new PlatformNotSupportedException("OpenNullHandle needs Linux, macOS, Android or Windows.");
        int error = ProcessNative.OpenNull(out int fd);
        if (error != 0)
            throw new System.IO.IOException("OpenNullHandle: the system wouldn't open the null device (errno " + error.ToString() + ")");
        return new Microsoft.Win32.SafeHandles.SafeFileHandle(fd, true);
#endif
    }

    /// <summary>
    /// What the system knows about the file or directory: its length, kind and
    /// when it was last written (following symbolic links).
    /// </summary>
    public static FileError GetInfo(ReadOnlySpan<char> path, out FileStatus info)
    {
        FileError error = FileSystem.Stat(path, true, out FileSystem.Status status);
        info = error != FileError.None ? default : new FileStatus
        {
            Length = status.Size,
            IsDirectory = (status.Mode & FileSystem.TypeMask) == FileSystem.TypeDirectory,
            LastWriteUnixMilliseconds = Clock.FloorDivide(status.UnixTicks, TimeSpan.TicksPerMillisecond),
        };
        return error;
    }

    /// <summary>Moves a file without replacing an existing file.</summary>
    public static void Move(string sourceFileName, string destFileName)
        => Move(sourceFileName, destFileName, false);

    /// <summary>Moves a file, optionally replacing the destination.</summary>
    public static void Move(string sourceFileName, string destFileName, bool overwrite)
        => Transfer(sourceFileName, destFileName, overwrite, true);

    /// <summary>Copies a file without replacing an existing file.</summary>
    public static void Copy(string sourceFileName, string destFileName)
        => Copy(sourceFileName, destFileName, false);

    /// <summary>Copies a file, optionally replacing the destination.</summary>
    public static void Copy(string sourceFileName, string destFileName, bool overwrite)
        => Transfer(sourceFileName, destFileName, overwrite, false);

    static void Transfer(string sourceFileName, string destFileName, bool overwrite, bool move)
    {
        Contract.Requires(!string.IsNullOrEmpty(sourceFileName));
        Contract.Requires(!string.IsNullOrEmpty(destFileName));
        ArgumentException.ThrowIfNullOrEmpty(sourceFileName);
        ArgumentException.ThrowIfNullOrEmpty(destFileName);
        Span<char> fromRoom = stackalloc char[FullRoom], toRoom = stackalloc char[FullRoom];
        HeldRoom fromMemory = default, toMemory = default;
        try
        {
            ReadOnlySpan<char> from = CheckPath(sourceFileName, fromRoom, ref fromMemory);
            ReadOnlySpan<char> to = CheckPath(destFileName, toRoom, ref toMemory);
            if (move && !Exists(from))
                throw Missing(new string(from));
            if (move && from.SequenceEqual(to))
                return;
            FileError error = move ? Move(from, to, overwrite) : Copy(from, to, overwrite);
            if (error == FileError.None)
                return;
            // Before the path becomes a string: the exception has no use for it.
            if (error == FileError.OutOfMemory)
                throw Catch.NoMemory();
            if (!move && error == FileError.AlreadyExists && overwrite)
                throw new IOException(string.Concat("The process cannot access the file '", new string(to), "' because it is being used by another process."));
            if (!move && Directory.Exists(to) && Exists(from))
                throw new IOException(string.Concat("The target file '", new string(to), "' is a directory, not a file."));
            bool destination = error == FileError.AlreadyExists || Exists(from);
            throw Failure(new string(destination ? to : from), error, destination);
        }
        finally
        {
            FreePath(ref toMemory);
            FreePath(ref fromMemory);
        }
    }

    /// <summary>
    /// Moves (or renames) the file. With <paramref name="overwrite"/> a file
    /// already at <paramref name="to"/> is replaced; without it that's
    /// AlreadyExists. Between file systems, the file is copied and then deleted.
    /// </summary>
    public static FileError Move(ReadOnlySpan<char> from, ReadOnlySpan<char> to, bool overwrite = false)
    {
        FileError error = FileSystem.Stat(from, false, out FileSystem.Status status);
        if (error != FileError.None)
            return error;
        if ((status.Mode & FileSystem.TypeMask) == FileSystem.TypeDirectory)
            return FileError.IsADirectory;
        if (FileSystem.Stat(to, false, out FileSystem.Status existing) == FileError.None)
        {
            // Unix rename permits two names for the same inode, including
            // a case-only rename. Compare the links themselves, unlike Copy.
            if (!overwrite && (OperatingSystem.IsWindows() ? !FileSystem.CaseRename(from, to)
                : Mos6502.IsProcessor || !FileSystem.SameFile(from, to, follow: false)))
                return FileError.AlreadyExists;
            if ((existing.Mode & FileSystem.TypeMask) == FileSystem.TypeDirectory)
                return FileError.IsADirectory;
        }
        error = Rename(from, to, out bool crossDevice);
        if (!crossDevice)
            return error;
        error = Copy(from, to, overwrite);
        return error != FileError.None ? error : Remove(from);
    }

    /// <summary>
    /// Copies the file's bytes to <paramref name="to"/>. With
    /// <paramref name="overwrite"/> a file already there is replaced; without
    /// it that's AlreadyExists.
    /// </summary>
    public static FileError Copy(ReadOnlySpan<char> from, ReadOnlySpan<char> to, bool overwrite = false)
    {
        File source = OpenRead(from, out FileError error);
        if (!source.IsOpen)
            return error;
        File target;
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsAndroid())
            target = UnixCopy.OpenTarget(source._stream, to, overwrite, out error);
        else if (overwrite && (from.SequenceEqual(to) || (!Mos6502.IsProcessor && FileSystem.SameFile(from, to, follow: true))))
        {
            error = FileError.AlreadyExists;
            target = default;
        }
        else
            target = Open(to, 'w', !overwrite, out error);
        if (!target.IsOpen)
        {
            unsafe { source.Close(); } // SAFETY: local, not used again.
            return error;
        }
        Span<byte> chunk = stackalloc byte[FileSystem.ChunkBytes];
        int n;
        while ((n = ReadChecked(source, chunk)) > 0)
        {
            if (target.Write(chunk.Slice(0, n)) != n)
            {
                error = FileSystem.LastError();
                break;
            }
        }
        if (n < 0)
            error = FileSystem.LastError();
        unsafe
        {
            // SAFETY: both are local and not used again. fclose writes out
            // what's buffered, and can fail doing it.
            source.Close();
            FileSystem.ClearError();
            if (Catch.Closing(target._ticket) && fclose(target._stream) != 0 && error == FileError.None)
                error = FileSystem.LastError();
        }
        return error;
    }

    static class UnixCopy
    {
        [DllImport("libc")] static unsafe extern int fileno(nint stream);
        [DllImport("libc")] static unsafe extern int __fxstat64(int version, int fd, byte* stat);
        [DllImport("libc")] static unsafe extern int open64(byte* path, int flags, uint mode);
        [DllImport("libc")] static unsafe extern nint fdopen(int fd, byte* mode);
        [DllImport("libc")] static unsafe extern int ftruncate(int fd, long size);
        [DllImport("libc")] static unsafe extern int fchmod(int fd, uint mode);
        [DllImport("libc")] static unsafe extern int close(int fd);

        // fopen("w") truncates before we can compare identities and creates
        // private files with the process's default permissions. Use the opened
        // source's mode from the start, even when Move falls back to Copy.
        internal static File OpenTarget(nint source, ReadOnlySpan<char> to, bool overwrite, out FileError error)
        {
            Span<byte> name = stackalloc byte[FileSystem.PathRoom(to)];
            if (FileSystem.ToC(to, name) < 0)
            {
                error = FileError.InvalidPath;
                return default;
            }
            bool mac = OperatingSystem.IsMacOS();
            int flags = 1 | (mac ? 0x1000200 : 0x80040); // O_WRONLY | O_CREAT | O_CLOEXEC
            if (!overwrite) flags |= mac ? 0x800 : 0x80; // O_EXCL
            int version = FileSystem.System == SystemKind.LinuxX64 ? 1 : 0;
            int modeAt = version == 1 ? 24 : 16;
            unsafe
            {
                // SAFETY: both buffers hold any stat layout (FileSystem.Stat).
                // The names are terminated. Only fdopen takes ownership of fd.
                if (!Catch.Reserve(out Catch.Reservation record))
                {
                    error = FileError.OutOfMemory;
                    return default;
                }
                byte* src = stackalloc byte[256];
                byte* dst = stackalloc byte[256];
                if (__fxstat64(version, fileno(source), src) != 0)
                {
                    error = FileSystem.LastError();
                    Catch.Release(record);
                    return default;
                }
                uint permissions = *(uint*)(src + modeAt) & 0x1ff; // rwx for user, group and other
                int fd;
                fixed (byte* n = name)
                    fd = open64(n, flags, permissions);
                if (fd < 0)
                {
                    error = FileSystem.LastError();
                    Catch.Release(record);
                    return default;
                }
                if (__fxstat64(version, fd, dst) != 0)
                    error = FileSystem.LastError();
                else if (*(ulong*)src == *(ulong*)dst && *(ulong*)(src + 8) == *(ulong*)(dst + 8))
                    error = FileError.AlreadyExists;
                else if ((*(uint*)(dst + modeAt) & FileSystem.TypeMask) == FileSystem.TypeFile
                    && ((overwrite && ftruncate(fd, 0) != 0) || fchmod(fd, permissions) != 0))
                    error = FileSystem.LastError();
                else
                {
                    fixed (byte* mode = "w\0"u8)
                    {
                        nint stream = fdopen(fd, mode);
                        if (stream != 0)
                        {
                            error = FileError.None;
                            return Opened(stream, record);
                        }
                    }
                    error = FileSystem.LastError();
                }
                close(fd);
                Catch.Release(record);
                return default;
            }
        }
    }

    /// <summary>Deletes a file, saying why it couldn't: NotFound, AccessDenied, IsADirectory...</summary>
    public static FileError Remove(ReadOnlySpan<char> path)
    {
        Span<byte> name = stackalloc byte[FileSystem.PathRoom(path)];
        if (FileSystem.ToC(path, name) < 0)
            return FileError.InvalidPath;
        unsafe
        {
            // SAFETY: name is null-terminated; the calls only read it.
            fixed (byte* n = name)
            {
                if (FileSystem.Stat(n, false, out FileSystem.Status status) == FileError.None
                    && (status.Mode & FileSystem.TypeMask) == FileSystem.TypeDirectory)
                    return FileError.IsADirectory;
                FileSystem.ClearError();
                return remove(n) == 0 ? FileError.None : FileSystem.LastError();
            }
        }
    }

    // rename(2), for files and directories. crossDevice: it failed only
    // because the two are on different file systems.
    internal static FileError Rename(ReadOnlySpan<char> from, ReadOnlySpan<char> to, out bool crossDevice)
    {
        crossDevice = false;
        Span<byte> source = stackalloc byte[FileSystem.PathRoom(from)];
        Span<byte> target = stackalloc byte[FileSystem.PathRoom(to)];
        if (FileSystem.ToC(from, source) < 0 || FileSystem.ToC(to, target) < 0)
            return FileError.InvalidPath;
        unsafe
        {
            // SAFETY: both are null-terminated; rename only reads them.
            fixed (byte* s = source)
            fixed (byte* t = target)
            {
                FileSystem.ClearError();
                if (FileSystem.rename(s, t) == 0)
                    return FileError.None;
            }
        }
        crossDevice = FileSystem.LastErrorIsCrossDevice();
        return FileSystem.LastError();
    }

    /// <summary>Deletes a file. A missing file in an existing directory is fine.</summary>
    public static void Delete(string path)
    {
        Span<char> room = stackalloc char[FullRoom];
        HeldRoom memory = default;
        try
        {
            ReadOnlySpan<char> full = CheckPath(path, room, ref memory);
            FileError error = DeleteFull(full);
            if (error != FileError.None)
                throw Failure(FullPaths ? new string(full) : path, error, true);
        }
        finally
        {
            FreePath(ref memory);
        }
    }

    static FileError DeleteFull(ReadOnlySpan<char> full)
    {
        if (!FileSystem.HasCalls)
            return Delete(full) || !Exists(full) ? FileError.None : FileError.Other;
        FileError error = Remove(full);
        if (error == FileError.NotFound)
        {
            ReadOnlySpan<char> parent = Path.GetDirectoryName(full);
            if (parent.IsEmpty || Directory.Exists(parent))
                return FileError.None;
        }
        return error;
    }

    /// <summary>Deletes a file. Returns false if it couldn't, for example because it doesn't exist.</summary>
    public static bool Delete(ReadOnlySpan<char> path)
    {
        Span<byte> name = stackalloc byte[FileSystem.PathRoom(path, MaxPath)];
        if (!ToCPath(path, name))
            return false;
        unsafe
        {
            // SAFETY: name is null-terminated; remove only reads it.
            fixed (byte* n = name)
                return remove(n) == 0;
        }
    }

    /// <summary>
    /// Reads a whole file into <paramref name="arena"/>. Returns false, and an empty
    /// span, if the file can't be opened or read, or the arena is out of memory.
    /// </summary>
    /// <safety>The span points into the arena. Don't use it after the memory is freed.</safety>
    public static unsafe bool TryReadAllBytes(Arena arena, ReadOnlySpan<char> path, out Span<byte> bytes)
    {
        bytes = default;
        File file = OpenRead(path);
        if (!file.IsOpen)
            return false;
        bool ok = false;
        long length = file.Length;
        if (length >= 0 && length <= int.MaxValue)
        {
            byte* data = arena.AllocArray<byte>((int)length, 1, zero: false);
            if (data != null || length == 0)
            {
                unsafe { bytes = new Span<byte>(data, (int)length); } // SAFETY: data has room for length bytes.
                int read = file.Read(bytes);
                bytes = bytes.Slice(0, read);
                ok = read == length;
            }
        }
        unsafe { file.Close(); } // SAFETY: file is local and not used again.
        return ok;
    }

    /// <summary>
    /// Reads a whole file into a string in <paramref name="arena"/>: UTF-8, or UTF-16 or
    /// UTF-32 when it starts with that byte order mark. Bytes that aren't valid become U+FFFD. Returns false, and null, if the file can't be opened or
    /// read, or the arena is out of memory.
    /// </summary>
    public static bool TryReadAllText(Arena arena, ReadOnlySpan<char> path, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? text)
    {
        text = null;
        File file = OpenRead(path);
        if (!file.IsOpen)
            return false;
        long length = file.Length;
        // A UTF-8 file never decodes to more UTF-16 chars than it has bytes, so a
        // string of `length` chars has room. The file is read into the back half of
        // that room and decoded forwards into the front: char i is written after
        // byte i and everything before it has been read, so no unread byte is
        // overwritten.
        byte* obj = length >= 0 && length <= int.MaxValue / 2
            ? Str.AllocStringObject(arena, (int)length)
            : null;
        if (obj != null)
        {
            int count = (int)length;
            Span<char> chars;
            Span<byte> bytes;
            unsafe
            {
                // SAFETY: AllocStringObject made room for count chars, which is
                // 2 * count bytes; the bytes are the second half of them.
                byte* start = obj + RuntimeHelpers.OffsetToStringData;
                chars = new Span<char>(start, count);
                bytes = new Span<byte>(start + count, count);
            }
            int read = file.Read(bytes);
            if (read == count)
            {
                int used = Utf8.DecodeText(bytes, chars);
                unsafe { text = Str.HandOut(arena, Str.MakeString(obj, used)); } // SAFETY: obj has room for count >= used chars.
            }
        }
        unsafe { file.Close(); } // SAFETY: file is local and not used again.
        return text != null;
    }

    /// <summary>Writes bytes to a file, replacing it if it exists. Returns false if that failed.</summary>
    public static bool TryWriteAllBytes(ReadOnlySpan<char> path, ReadOnlySpan<byte> bytes)
        => WriteWhole(path, 'w', bytes, default, false) == FileError.None;

    /// <summary>Writes text to a file as UTF-8, replacing it if it exists. Returns false if that failed.</summary>
    public static bool TryWriteAllText(ReadOnlySpan<char> path, ReadOnlySpan<char> text)
        => WriteWhole(path, 'w', default, text, true) == FileError.None;

    /// <summary>Adds text to the end of a file as UTF-8, creating the file if needed. Returns false if that failed.</summary>
    public static bool TryAppendAllText(ReadOnlySpan<char> path, ReadOnlySpan<char> text)
        => WriteWhole(path, 'a', default, text, true) == FileError.None;

    // ---- whole files, as .NET's -----------------------------------------------
    //
    // The same names and answers as System.IO.File's: what's read is made
    // with new (so an object scope, Arena.AllocateObjectsHere, applies), and
    // a failure throws what .NET throws: FileNotFoundException,
    // DirectoryNotFoundException, UnauthorizedAccessException (a directory,
    // or no permission), IOException. In zero mode a throw ends the program
    // unless a Catch.Run is waiting for it: the Try forms above return false
    // instead. Text is UTF-8 unless the file starts with a byte order mark
    // of UTF-16 or UTF-32, as .NET's StreamReader decides; a UTF-8 one is
    // left out.

    /// <summary>The file's bytes, in a new array.</summary>
    public static byte[] ReadAllBytes(string path)
    {
        File file = OpenToRead(path);
        long length = file.Length;
        if (length > int.MaxValue)
            TooLong(file);
        byte[] result;
        if (length > 0)
        {
            // As .NET: the file ending before its length is an error, not a
            // shorter answer.
            result = new byte[(int)length];
            for (int total = 0; total < result.Length; )
            {
                int n = ReadChecked(file, result.AsSpan(total));
                if (n < 0)
                    ReadFailed(file, path);
                if (n == 0)
                {
                    unsafe { file.Close(); } // SAFETY: file is local and not used again.
                    throw new System.IO.EndOfStreamException();
                }
                total += n;
            }
        }
        else
        {
            // Some files say 0 and have more (Linux's /proc): read until the end.
            HeldRoom memory = default;
            try
            {
                result = ReadRest(file, path, ref memory).ToArray();
            }
            finally
            {
                memory.Free();
            }
        }
        unsafe { file.Close(); } // SAFETY: file is local and not used again.
        return result;
    }

    /// <summary>The file's text, in a new string. Bytes that aren't valid become U+FFFD.</summary>
    public static string ReadAllText(string path)
    {
        HeldRoom memory = default;
        try
        {
            ReadOnlySpan<byte> bytes = ReadWhole(path, ref memory);
            int length = Utf8.DecodeText(bytes, default);
            string text = length == 0 ? "" : string.Allocate(length);
            if (length != 0)
                unsafe { Utf8.DecodeText(bytes, MemoryMarshal.CreateSpan(ref text.FirstChar, length)); } // SAFETY: the string is new, nothing else has it yet, and the span covers its length chars.
            return text;
        }
        finally
        {
            memory.Free();
        }
    }

    /// <summary>
    /// The file's lines, each in a new string, without their ends ("\n",
    /// "\r" or "\r\n"). A last line with nothing after its end isn't a line.
    /// </summary>
    public static string[] ReadAllLines(string path)
    {
        HeldRoom data = default, text = default;
        try
        {
            ReadOnlySpan<byte> bytes = ReadWhole(path, ref data);
            Span<char> chars = text.Chars(Utf8.DecodeText(bytes, default));
            Utf8.DecodeText(bytes, chars);
            data.Free(); // before the lines are made: bytes isn't used any more
            int lines = 0;
            for (int at = 0; at < chars.Length; lines++)
                at = LineEnd(chars, at, out _);
            string[] result = new string[lines];
            for (int i = 0, at = 0; i < lines; i++)
            {
                int next = LineEnd(chars, at, out int end);
                result[i] = string.FromChars(chars.Slice(at, end - at));
                at = next;
            }
            return result;
        }
        finally
        {
            text.Free();
            data.Free();
        }
    }

    // Where the line starting at `at` ends (end), and where the next starts.
    static int LineEnd(ReadOnlySpan<char> chars, int at, out int end)
    {
        while (at < chars.Length && chars[at] != '\n' && chars[at] != '\r')
            at++;
        end = at;
        if (at == chars.Length)
            return at;
        if (chars[at] == '\r' && at + 1 < chars.Length && chars[at + 1] == '\n')
            return at + 2;
        return at + 1;
    }

    /// <summary>Writes bytes to a file, replacing it if it exists.</summary>
    public static void WriteAllBytes(string path, byte[] bytes)
    {
        Contract.Requires(!string.IsNullOrEmpty(path));
        Contract.Requires(bytes != null);
        if (bytes == null)
        {
            CheckPath(path); // the path's checks come first
            throw new ArgumentNullException(nameof(bytes));
        }
        WriteAllBytes(path, new ReadOnlySpan<byte>(bytes));
    }

    /// <summary>Writes bytes to a file, replacing it if it exists.</summary>
    public static void WriteAllBytes(string path, ReadOnlySpan<byte> bytes)
        => WriteOrThrow(path, 'w', bytes, default, false);

    /// <summary>Writes text to a file as UTF-8, replacing it if it exists. Null writes an empty file.</summary>
    public static void WriteAllText(string path, string? contents) => WriteAllText(path, contents.AsSpan());

    /// <summary>Writes text to a file as UTF-8, replacing it if it exists.</summary>
    public static void WriteAllText(string path, ReadOnlySpan<char> contents)
        => WriteOrThrow(path, 'w', default, contents, true);

    /// <summary>Adds text to the end of a file as UTF-8, creating the file if needed.</summary>
    public static void AppendAllText(string path, string? contents) => AppendAllText(path, contents.AsSpan());

    /// <summary>Adds text to the end of a file as UTF-8, creating the file if needed.</summary>
    public static void AppendAllText(string path, ReadOnlySpan<char> contents)
        => WriteOrThrow(path, 'a', default, contents, true);

    // Opens, writes the bytes or the text, closes, and says what failed.
    static FileError WriteWhole(ReadOnlySpan<char> path, char how, ReadOnlySpan<byte> bytes, ReadOnlySpan<char> text, bool isText)
    {
        File file = Open(path, how, false, out FileError error);
        if (!file.IsOpen)
            return error;
        FileSystem.ClearError();
        bool ok = isText ? file.Write(text) : file.Write(bytes) == bytes.Length;
        if (!ok)
            error = FileSystem.LastError();
        unsafe
        {
            // SAFETY: file is local and not used again. fclose writes out
            // what's buffered, and can fail doing it.
            FileSystem.ClearError();
            if (Catch.Closing(file._ticket) && fclose(file._stream) != 0 && error == FileError.None)
                error = FileSystem.LastError();
        }
        // A failure the system gave no reason for is still one.
        if (!ok && error == FileError.None)
            error = FileError.Other;
        return error;
    }

    static void WriteOrThrow(string path, char how, ReadOnlySpan<byte> bytes, ReadOnlySpan<char> text, bool isText)
    {
        Span<char> room = stackalloc char[FullRoom];
        HeldRoom memory = default;
        FileError error;
        try
        {
            error = WriteWhole(CheckPath(path, room, ref memory), how, bytes, text, isText);
        }
        finally
        {
            FreePath(ref memory);
        }
        if (error != FileError.None)
            throw Failure(path, error, true);
    }

    // .NET's checks of a path, before anything else, and the full path it
    // opens: "missing/../out.tmp" is out.tmp, whether missing is there or not.
    // Where there's no current directory (DOS, UEFI, microcontrollers), the
    // path as it is.
    internal static string CheckPath(string path)
    {
        Contract.Requires(!string.IsNullOrEmpty(path));
        Contract.Requires(path.AsSpan().IndexOf('\0') < 0);
        CheckName(path);
        return FullPaths ? Path.GetFullPath(path.AsSpan()) : path;
    }

    // CheckPath without making a string, which would stay for good, for what
    // needs the path only until it returns: in room (FullRoom chars), or if it
    // doesn't fit there, in memory, which the caller frees in a finally
    // block. It may also be path itself.
    internal static ReadOnlySpan<char> CheckPath(string path, Span<char> room, scoped ref HeldRoom memory)
    {
        Contract.Requires(!string.IsNullOrEmpty(path));
        Contract.Requires(path.AsSpan().IndexOf('\0') < 0);
        CheckName(path);
        return FullPaths ? Path.FullPath(path, room, ref memory) : path;
    }

    // For CheckPath's memory. (Not in a 6502's program: paths aren't made
    // full there.)
    internal static void FreePath(ref HeldRoom memory)
    {
        if (FullPaths)
            memory.Free();
    }

    internal static int FullRoom => FullPaths ? Path.FullPathRoom : 0;

    static void CheckName(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (path.AsSpan().IndexOf('\0') >= 0)
            throw new ArgumentException("Null character in path.", nameof(path));
    }

    // Whether paths are made full, as .NET does. Not on the Commander X16:
    // CBM DOS's "#9:name" (a device) and "//folder/:name" (from the root)
    // would lose their meaning. Mos6502.IsProcessor is a constant, so on the
    // 6502 Path.GetFullPath (9 KB there) isn't in the program at all.
    internal static bool FullPaths => !Mos6502.IsProcessor && FileSystem.HasCalls;

    // The file, open for reading, or the exception .NET throws.
    static File OpenToRead(string path)
    {
        Span<char> room = stackalloc char[FullRoom];
        HeldRoom memory = default;
        File file;
        FileError error;
        try
        {
            file = Open(CheckPath(path, room, ref memory), 'r', false, out error);
        }
        finally
        {
            FreePath(ref memory);
        }
        if (!file.IsOpen)
            throw Failure(path, error, false);
        return file;
    }

    // The whole file, in memory, which the caller frees (in a finally block)
    // after its last use of the bytes.
    static ReadOnlySpan<byte> ReadWhole(string path, scoped ref HeldRoom memory)
    {
        File file = OpenToRead(path);
        ReadOnlySpan<byte> data = ReadRest(file, path, ref memory);
        unsafe { file.Close(); } // SAFETY: file is local and not used again.
        return data;
    }

    // What's left of the file, in memory, for the caller to free. A file of
    // the length it says takes exactly that much: the buffer grows only when
    // a byte past it is there.
    static ReadOnlySpan<byte> ReadRest(File file, string path, scoped ref HeldRoom memory)
    {
        long length = file.Length;
        if (length > int.MaxValue)
            TooLong(file);
        Span<byte> data = memory.Bytes(length > 0 ? (int)length : 4096);
        int count = 0;
        Span<byte> one = stackalloc byte[1];
        while (true)
        {
            int n;
            if (count == data.Length)
            {
                n = ReadChecked(file, one);
                if (n > 0)
                {
                    if (count == int.MaxValue)
                        TooLong(file);
                    data = memory.Grow(data, count > int.MaxValue / 2 ? int.MaxValue : count * 2);
                    data[count] = one[0];
                }
            }
            else
            {
                n = ReadChecked(file, data[count..]);
            }
            if (n < 0)
                ReadFailed(file, path);
            if (n == 0)
                return data[..count];
            count += n;
        }
    }

    // File.Read, or -1 if the system says the read failed: fread gives 0
    // both at the end of the file and for an error.
    static int ReadChecked(File file, Span<byte> into)
    {
        FileSystem.ClearError();
        int n = file.Read(into);
        return n == 0 && FileSystem.ErrorSet ? -1 : n;
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    static void ReadFailed(File file, string path)
    {
        unsafe { file.Close(); } // SAFETY: the caller's local file, not used again.
        throw Failure(path, FileError.Other, false);
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    static void TooLong(File file)
    {
        unsafe { file.Close(); } // SAFETY: the caller's local file, not used again.
        throw new System.IO.IOException("The file is too long. This operation is currently limited to supporting files less than 2 gigabytes in size.");
    }

    internal static FileNotFoundException Missing(string full)
        => new FileNotFoundException(string.Concat("Could not find file '", full, "'."), full);

    // The exception .NET throws for a file that couldn't be opened or
    // written, with the full path in its message. Where the system gives no
    // reason (DOS, UEFI, microcontrollers), a file that isn't there is taken
    // to be the reason when reading.
    internal static Exception Failure(string path, FileError error, bool creating)
    {
        if (error == FileError.OutOfMemory)
            return Catch.NoMemory();
        bool hasCalls = FileSystem.HasCalls;
        string full = FullPaths ? Path.GetFullPath(path) : path;
        if (error == FileError.Other && !hasCalls && !creating && !Exists(path))
            error = FileError.NotFound;
        switch (error)
        {
            case FileError.NotFound:
                // As .NET: the file is to blame only if its directory is there.
                if (!creating && (!hasCalls || DirectoryExists(full)))
                    return Missing(full);
                return new System.IO.DirectoryNotFoundException(string.Concat("Could not find a part of the path '", full, "'."));
            case FileError.NotADirectory:
                return new System.IO.DirectoryNotFoundException(string.Concat("Could not find a part of the path '", full, "'."));
            case FileError.AccessDenied:
            case FileError.IsADirectory:
                return new UnauthorizedAccessException(string.Concat("Access to the path '", full, "' is denied."));
            case FileError.InvalidPath:
                // The system says the same for a name too long and a name it
                // refuses (Windows: "a?b"); .NET says IOException for that.
                if (TooLongPath(full))
                    return new System.IO.PathTooLongException(string.Concat("The path '", full, "' is too long, or a component of the specified path is too long."));
                if (FileSystem.System == SystemKind.Windows)
                    return new System.IO.IOException(string.Concat("The filename, directory name, or volume label syntax is incorrect. : '", full, "'"));
                return new System.IO.IOException(string.Concat("The path '", full, "' isn't valid."));
            case FileError.NotEmpty:
                return new IOException(string.Concat("Directory not empty : '", full, "'"));
            case FileError.AlreadyExists:
                return new System.IO.IOException(string.Concat("The file '", full, "' already exists."));
            case FileError.NoSpace:
                return new System.IO.IOException(string.Concat("No space left on device : '", full, "'"));
            default:
                return new System.IO.IOException(string.Concat("The file '", full, "' couldn't be read or written."));
        }
    }

    // Whether the directory the path is in exists. (A method of its own, so
    // that Failure fits in a bank of the Commander X16's memory.)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool DirectoryExists(string path)
    {
        ReadOnlySpan<char> directory = Path.GetDirectoryName(path.AsSpan());
        return directory.IsEmpty || Directory.Exists(directory);
    }

    // Whether the path is past what the system takes: a name of more than 255
    // characters, or the whole path at Windows' 260 or Unix's 4096.
    static bool TooLongPath(string path)
    {
        if (path.Length >= (FileSystem.System == SystemKind.Windows ? 260 : 4096))
            return true;
        int start = 0;
        for (int i = 0; i <= path.Length; i++)
            if (i == path.Length || path[i] == '/' || path[i] == '\\')
            {
                if (i - start > 255)
                    return true;
                start = i + 1;
            }
        return false;
    }

    // A path as the C library takes it: UTF-8, null-terminated. False if it is
    // too long or holds a null character.
    static bool ToCPath(ReadOnlySpan<char> path, Span<byte> dest)
    {
        if (path.Length == 0 || path.IndexOf('\0') >= 0)
            return false;
        int next = 0;
        int length = Utf8.Encode(path, ref next, dest.Slice(0, dest.Length - 1));
        if (next < path.Length)
            return false;
        dest[length] = 0;
        return true;
    }
}

/// <summary>What File.GetInfo says about a file or directory.</summary>
public struct FileStatus
{
    /// <summary>The file's length in bytes.</summary>
    public long Length;

    /// <summary>Whether it's a directory.</summary>
    public bool IsDirectory;

    /// <summary>When it was last written, in milliseconds since 1970-01-01 UTC, as Clock.UnixMilliseconds.</summary>
    public long LastWriteUnixMilliseconds;
}

// UTF-8 to and from UTF-16, for File. Unpaired surrogates and bytes that aren't
// UTF-8 become U+FFFD, as in Out and In.
static class Utf8
{
    // Encodes text from `next` on into dest, as far as whole characters fit.
    // Advances `next` past them and returns the number of bytes written.
    public static int Encode(ReadOnlySpan<char> text, ref int next, Span<byte> dest)
    {
        int length = 0;
        while (next < text.Length)
        {
            int codePoint = text[next];
            int width = 1;
            if (codePoint >= 0xD800 && codePoint <= 0xDBFF && next + 1 < text.Length
                && text[next + 1] >= 0xDC00 && text[next + 1] <= 0xDFFF)
            {
                codePoint = 0x10000 + ((codePoint - 0xD800) << 10) + (text[next + 1] - 0xDC00);
                width = 2;
            }
            else if (codePoint >= 0xD800 && codePoint <= 0xDFFF)
            {
                codePoint = 0xFFFD;
            }

            int size = codePoint < 0x80 ? 1 : codePoint < 0x800 ? 2 : codePoint < 0x10000 ? 3 : 4;
            if (length + size > dest.Length)
                break;
            switch (size)
            {
                case 1:
                    dest[length] = (byte)codePoint;
                    break;
                case 2:
                    dest[length] = (byte)(0xC0 | (codePoint >> 6));
                    dest[length + 1] = (byte)(0x80 | (codePoint & 0x3F));
                    break;
                case 3:
                    dest[length] = (byte)(0xE0 | (codePoint >> 12));
                    dest[length + 1] = (byte)(0x80 | ((codePoint >> 6) & 0x3F));
                    dest[length + 2] = (byte)(0x80 | (codePoint & 0x3F));
                    break;
                default:
                    dest[length] = (byte)(0xF0 | (codePoint >> 18));
                    dest[length + 1] = (byte)(0x80 | ((codePoint >> 12) & 0x3F));
                    dest[length + 2] = (byte)(0x80 | ((codePoint >> 6) & 0x3F));
                    dest[length + 3] = (byte)(0x80 | (codePoint & 0x3F));
                    break;
            }
            length += size;
            next += width;
        }
        return length;
    }

    // Decodes bytes into chars, front to back, and returns the number of chars.
    // chars must have room for bytes.Length chars, which is always enough. Each
    // char is written only after the bytes it comes from have been read, so
    // bytes may lie in the back half of chars' memory (File.TryReadAllText).
    public static int Decode(ReadOnlySpan<byte> bytes, Span<char> chars) => Decode(bytes, chars, true);

    // Decode; with write false, only counts the chars.
    static int Decode(ReadOnlySpan<byte> bytes, Span<char> chars, bool write)
    {
        int count = 0;
        int i = 0;
        while (i < bytes.Length)
        {
            int lead = bytes[i++];
            int codePoint;
            if (lead < 0x80)
            {
                codePoint = lead;
            }
            else
            {
                // The second byte's range depends on the lead, so that an
                // overlong form, a surrogate or a code point past U+10FFFF
                // fails at its second byte: as .NET (and Unicode's "maximal
                // subpart"), E0 80 80 is three U+FFFD, not one.
                int need, low = 0x80, high = 0xBF;
                if (lead >= 0xC2 && lead <= 0xDF) { need = 1; codePoint = lead & 0x1F; }
                else if (lead >= 0xE0 && lead <= 0xEF)
                {
                    need = 2;
                    codePoint = lead & 0x0F;
                    if (lead == 0xE0) low = 0xA0;
                    else if (lead == 0xED) high = 0x9F;
                }
                else if (lead >= 0xF0 && lead <= 0xF4)
                {
                    need = 3;
                    codePoint = lead & 0x07;
                    if (lead == 0xF0) low = 0x90;
                    else if (lead == 0xF4) high = 0x8F;
                }
                else { need = 0; codePoint = 0xFFFD; }

                for (; need > 0; need--)
                {
                    // A byte that can't continue the sequence is left for the next character.
                    if (i == bytes.Length || bytes[i] < low || bytes[i] > high)
                    {
                        codePoint = 0xFFFD;
                        break;
                    }
                    codePoint = (codePoint << 6) | (bytes[i++] & 0x3F);
                    low = 0x80;
                    high = 0xBF;
                }
            }

            count = Put(chars, count, codePoint, write);
        }
        return count;
    }

    // Writes the code point at chars[count] (two chars from U+10000 on) and
    // returns the count after it; with write false, only counts.
    static int Put(Span<char> chars, int count, int codePoint, bool write)
    {
        if (codePoint >= 0x10000)
        {
            if (write)
            {
                codePoint -= 0x10000;
                chars[count] = (char)(0xD800 + (codePoint >> 10));
                chars[count + 1] = (char)(0xDC00 + (codePoint & 0x3FF));
            }
            return count + 2;
        }
        if (write)
            chars[count] = (char)codePoint;
        return count + 1;
    }

    // A file's text, as .NET's StreamReader reads it: UTF-8, or UTF-16 or
    // UTF-32 if a byte order mark says so; the mark isn't part of the text.
    // Invalid units become U+FFFD, as does a piece of one at the end. With
    // an empty chars, counts the chars only. As with Decode, chars may hold
    // the bytes in its back half: no char comes before its bytes are read.
    public static int DecodeText(ReadOnlySpan<byte> bytes, Span<char> chars)
    {
        bool write = !chars.IsEmpty;
        int n = bytes.Length;
        if (n >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return DecodeUtf16(bytes.Slice(2), chars, write, true);
        if (n >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return n >= 4 && bytes[2] == 0 && bytes[3] == 0
                ? DecodeUtf32(bytes.Slice(4), chars, write, false)
                : DecodeUtf16(bytes.Slice(2), chars, write, false);
        if (n >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Decode(bytes.Slice(3), chars, write);
        if (n >= 4 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 0xFE && bytes[3] == 0xFF)
            return DecodeUtf32(bytes.Slice(4), chars, write, true);
        return Decode(bytes, chars, write);
    }

    static int DecodeUtf16(ReadOnlySpan<byte> bytes, Span<char> chars, bool write, bool bigEndian)
    {
        int count = 0;
        int units = bytes.Length / 2;
        for (int i = 0; i < units; i++)
        {
            int unit = Unit16(bytes, i, bigEndian);
            int codePoint = unit;
            if (unit >= 0xD800 && unit <= 0xDBFF && i + 1 < units)
            {
                int low = Unit16(bytes, i + 1, bigEndian);
                if (low >= 0xDC00 && low <= 0xDFFF)
                {
                    codePoint = 0x10000 + ((unit - 0xD800) << 10) + (low - 0xDC00);
                    i++;
                }
            }
            if (codePoint >= 0xD800 && codePoint <= 0xDFFF)
                codePoint = 0xFFFD;
            count = Put(chars, count, codePoint, write);
        }
        if ((bytes.Length & 1) != 0)
            count = Put(chars, count, 0xFFFD, write);
        return count;
    }

    static int Unit16(ReadOnlySpan<byte> bytes, int i, bool bigEndian)
        => bigEndian ? bytes[2 * i] << 8 | bytes[2 * i + 1] : bytes[2 * i] | bytes[2 * i + 1] << 8;

    static int DecodeUtf32(ReadOnlySpan<byte> bytes, Span<char> chars, bool write, bool bigEndian)
    {
        int count = 0;
        int units = bytes.Length / 4;
        for (int i = 0; i < units; i++)
        {
            int at = 4 * i;
            uint value = bigEndian
                ? (uint)(bytes[at] << 24 | bytes[at + 1] << 16 | bytes[at + 2] << 8 | bytes[at + 3])
                : (uint)(bytes[at] | bytes[at + 1] << 8 | bytes[at + 2] << 16 | bytes[at + 3] << 24);
            int codePoint = value > 0x10FFFF || (value >= 0xD800 && value <= 0xDFFF) ? 0xFFFD : (int)value;
            count = Put(chars, count, codePoint, write);
        }
        if ((bytes.Length & 3) != 0)
            count = Put(chars, count, 0xFFFD, write);
        return count;
    }
}

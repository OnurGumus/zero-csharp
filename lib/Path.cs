// Paths: the parts of a path, joining paths, and tidying one up. GetFullPath
// and GetRelativePath can ask for the current directory, and GetTempPath
// reads the environment. The other operations work on text alone.
//
//   Path.GetFileName("logs/today.txt")          "today.txt"
//   Path.GetExtension("logs/today.txt")         ".txt"
//   Path.GetDirectoryName("logs/today.txt")     "logs"
//   Path.Combine("logs", "today.txt")           "logs/today.txt" ("logs\today.txt" on Windows)
//   Path.Normalize("logs/./old/../today.txt")   "logs/today.txt"
//
// '/' separates names everywhere; on Windows, DOS and UEFI so does '\', which
// is also what Combine and Normalize write there. Pass a span to pick out
// parts without allocating, or a string for string results.

#nullable enable annotations
using System;
using System.Diagnostics.Contracts;
using System.Runtime.InteropServices;

/// <summary>Functions on paths, as text: their parts, joining them, and tidying them up.</summary>
public static class Path
{
    /// <summary>The separator Combine and Normalize write: '\' on Windows, DOS and UEFI, '/' elsewhere.</summary>
    public static char Separator => FileSystem.Backslashes ? '\\' : '/';

    /// <summary>.NET's name for <see cref="Separator"/>.</summary>
    public static char DirectorySeparatorChar => Separator;

    /// <summary>The other separator accepted: '/' on Windows, DOS and UEFI, and '/' elsewhere too, as in .NET.</summary>
    public static char AltDirectorySeparatorChar => '/';

    /// <summary>Whether <paramref name="c"/> separates names: '/', and on Windows, DOS and UEFI also '\'.</summary>
    public static bool IsSeparator(char c) => c == '/' || (c == '\\' && FileSystem.Backslashes);

    /// <summary>Whether the path has a root.</summary>
    public static bool IsPathRooted(string? path) => IsPathRooted(path.AsSpan());

    /// <summary>The root, or null for a null or empty path.</summary>
    public static string? GetPathRoot(string? path)
        => IsEmpty(path) ? null : Separators(GetPathRoot(path.AsSpan()));

    /// <summary>The last name in the path, or null for a null path.</summary>
    public static string? GetFileName(string? path)
        => path == null ? null : new string(GetFileName(path.AsSpan()));

    /// <summary>The last name without its extension.</summary>
    public static string? GetFileNameWithoutExtension(string? path)
        => path == null ? null : new string(GetFileNameWithoutExtension(path.AsSpan()));

    /// <summary>The extension including the dot, or an empty string if there is none.</summary>
    public static string? GetExtension(string? path)
        => path == null ? null : new string(GetExtension(path.AsSpan()));

    /// <summary>Whether the last name has an extension.</summary>
    public static bool HasExtension(string? path) => HasExtension(path.AsSpan());

    /// <summary>The directory part, or null for a root, null or empty path.</summary>
    public static string? GetDirectoryName(string? path)
        => IsEmpty(path) || path.Length == RootLength(path) ? null : Separators(GetDirectoryName(path.AsSpan()));

    static bool IsEmpty([System.Diagnostics.CodeAnalysis.NotNullWhen(false)] string? path)
        => string.IsNullOrEmpty(path) || (FileSystem.Backslashes && OnlySpaces(path));

    static bool OnlySpaces(ReadOnlySpan<char> path)
    {
        foreach (char c in path)
            if (c != ' ') return false;
        return true;
    }

    // String results normalize separators without resolving "." or "..".
    static string Separators(ReadOnlySpan<char> path)
    {
        int length = 0;
        for (int i = 0; i < path.Length; i++)
            if (!SkipSeparator(path, i))
                length++;
        string result = string.Allocate(length);
        Span<char> chars;
        unsafe { chars = MemoryMarshal.CreateSpan(ref result.FirstChar, length); } // SAFETY: the new string has exactly length chars.
        int at = 0;
        for (int i = 0; i < path.Length; i++)
            if (!SkipSeparator(path, i))
                chars[at++] = IsSeparator(path[i]) ? Separator : path[i];
        return result;
    }

    static bool SkipSeparator(ReadOnlySpan<char> path, int i)
        => i > 0 && IsSeparator(path[i]) && IsSeparator(path[i - 1])
            && !(i == 1 && FileSystem.Backslashes);

    /// <summary>
    /// Whether the path starts from a root rather than the current directory:
    /// "/x", and on Windows, DOS and UEFI also "\x", "C:x", "C:\x" and "\\server\share".
    /// </summary>
    public static bool IsPathRooted(ReadOnlySpan<char> path) => RootLength(path) > 0;

    /// <summary>
    /// The root the path starts with ("/", "C:\", "\\server\share"), or an
    /// empty span for a relative path.
    /// </summary>
    public static ReadOnlySpan<char> GetPathRoot(ReadOnlySpan<char> path) => path.Slice(0, RootLength(path));

    /// <summary>The last name in the path: "c.txt" in "a/b/c.txt". Empty if the path ends with a separator.</summary>
    public static ReadOnlySpan<char> GetFileName(ReadOnlySpan<char> path)
    {
        int start = RootLength(path);
        for (int i = path.Length - 1; i >= start; i--)
            if (IsSeparator(path[i]))
                return path.Slice(i + 1);
        return path.Slice(start);
    }

    /// <summary>
    /// The file name without its extension: "c" in "a/b/c.txt", "archive.tar"
    /// in "archive.tar.gz", and "" in ".profile".
    /// </summary>
    public static ReadOnlySpan<char> GetFileNameWithoutExtension(ReadOnlySpan<char> path)
    {
        ReadOnlySpan<char> name = GetFileName(path);
        int dot = name.LastIndexOf('.');
        return dot < 0 ? name : name.Slice(0, dot);
    }

    /// <summary>
    /// The extension, with its dot: ".txt" in "a/b/c.txt", ".gz" in
    /// "archive.tar.gz". Empty when the file name has no dot, or ends with one.
    /// </summary>
    public static ReadOnlySpan<char> GetExtension(ReadOnlySpan<char> path)
    {
        ReadOnlySpan<char> name = GetFileName(path);
        int dot = name.LastIndexOf('.');
        return dot < 0 || dot == name.Length - 1 ? ReadOnlySpan<char>.Empty : name.Slice(dot);
    }

    /// <summary>Whether the file name has an extension, as GetExtension finds it.</summary>
    public static bool HasExtension(ReadOnlySpan<char> path) => !GetExtension(path).IsEmpty;

    /// <summary>
    /// The path without its last name: "a/b" for "a/b/c.txt", "/" for "/a".
    /// Empty for a name on its own ("c.txt") and for a root ("/", "C:\").
    /// </summary>
    public static ReadOnlySpan<char> GetDirectoryName(ReadOnlySpan<char> path)
    {
        int root = RootLength(path);
        int i = path.Length - 1;
        while (i >= root && !IsSeparator(path[i]))
            i--;
        if (i < root)
            return path.Length > root ? path.Slice(0, root) : ReadOnlySpan<char>.Empty;
        // Drop the separators before the last name, but not the root's.
        while (i > root && IsSeparator(path[i - 1]))
            i--;
        return path.Slice(0, i);
    }

    /// <summary>Combines paths, starting over at a rooted second path.</summary>
    public static string Combine(string path1, string path2)
    {
        Contract.Requires(path1 != null);
        Contract.Requires(path2 != null);
        ArgumentNullException.ThrowIfNull(path1);
        ArgumentNullException.ThrowIfNull(path2);
        return Combine(path1.AsSpan(), path2.AsSpan());
    }

    /// <summary>Combines three paths.</summary>
    public static string Combine(string path1, string path2, string path3)
    {
        Contract.Requires(path1 != null);
        Contract.Requires(path2 != null);
        Contract.Requires(path3 != null);
        ArgumentNullException.ThrowIfNull(path1);
        ArgumentNullException.ThrowIfNull(path2);
        ArgumentNullException.ThrowIfNull(path3);
        return Combine(path1.AsSpan(), path2.AsSpan(), path3.AsSpan());
    }

    /// <summary>Joins paths without discarding an earlier path when a later one is rooted.</summary>
    public static string Join(string? path1, string? path2) => Join(path1.AsSpan(), path2.AsSpan());

    /// <summary>Joins three paths, ignoring empty parts.</summary>
    public static string Join(string? path1, string? path2, string? path3)
        => Join(path1.AsSpan(), path2.AsSpan(), path3.AsSpan());

    /// <summary>Joins two paths, inserting a separator only if neither supplies one.</summary>
    public static string Join(ReadOnlySpan<char> path1, ReadOnlySpan<char> path2)
        => Join(path1, path2, default);

    /// <summary>Joins three paths, ignoring empty parts.</summary>
    public static string Join(ReadOnlySpan<char> path1, ReadOnlySpan<char> path2, ReadOnlySpan<char> path3)
    {
        int pair = JoinedLength(path1.Length, path2.Length, Between(path1, path2));
        int length = JoinedLength(pair, path3.Length, Between(path2.IsEmpty ? path1 : path2, path3));
        string result = string.Allocate(length);
        Span<char> chars;
        unsafe { chars = MemoryMarshal.CreateSpan(ref result.FirstChar, length); } // SAFETY: length includes each separator written below.
        int at = 0;
        Append(chars, ref at, path1);
        Append(chars, ref at, path2);
        Append(chars, ref at, path3);
        return result;
    }

    static int JoinedLength(int left, int right, bool separator)
    {
        int length = PathBounds.JoinedLength(left, right, separator);
        return length < 0 ? throw new OutOfMemoryException() : length;
    }

    static bool Between(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
        => !left.IsEmpty && !right.IsEmpty && !IsSeparator(left[^1]) && !IsSeparator(right[0]);

    static void Append(Span<char> chars, ref int at, ReadOnlySpan<char> part)
    {
        if (Between(chars[..at], part))
            chars[at++] = Separator;
        part.CopyTo(chars[at..]);
        at += part.Length;
    }

    /// <summary>
    /// <paramref name="second"/> after <paramref name="first"/>, with a
    /// separator between them if <paramref name="first"/> doesn't end with one.
    /// If <paramref name="second"/> is rooted it's the answer on its own, and an
    /// empty path adds nothing.
    /// </summary>
    public static string Combine(ReadOnlySpan<char> first, ReadOnlySpan<char> second)
    {
        int length = CombinedLength(first, second);
        string result = string.Allocate(length);
        Span<char> chars;
        unsafe { chars = MemoryMarshal.CreateSpan(ref result.FirstChar, length); } // SAFETY: the string is new, nothing else has it yet, and the span covers its length chars.
        TryCombine(first, second, chars, out _);
        return result;
    }

    /// <summary>The three paths combined, as Combine(Combine(first, second), third).</summary>
    public static string Combine(ReadOnlySpan<char> first, ReadOnlySpan<char> second, ReadOnlySpan<char> third)
    {
        int length = CombinedLength(first, second);
        Span<char> buffer = stackalloc char[512];
        scoped Span<char> both;
        if (length <= buffer.Length)
            both = buffer.Slice(0, length);
        else
            unsafe { both = MemoryMarshal.CreateSpan(ref string.Allocate(length).FirstChar, length); } // SAFETY: a new string, used only as a buffer here.
        TryCombine(first, second, both, out _);
        return Combine(both, third);
    }

    /// <summary>
    /// Combine, into <paramref name="destination"/>. False, with nothing
    /// written, if it doesn't fit.
    /// </summary>
    public static bool TryCombine(ReadOnlySpan<char> first, ReadOnlySpan<char> second, Span<char> destination, out int written)
    {
        written = 0;
        int length = CombinedLength(first, second);
        if (length > destination.Length)
            return false;
        if (second.IsEmpty || IsPathRooted(second))
        {
            (second.IsEmpty ? first : second).CopyTo(destination);
        }
        else if (first.IsEmpty)
        {
            second.CopyTo(destination);
        }
        else
        {
            first.CopyTo(destination);
            int at = first.Length;
            if (!IsSeparator(first[^1]))
                destination[at++] = Separator;
            second.CopyTo(destination.Slice(at));
        }
        written = length;
        return true;
    }

    /// <summary>Replaces the extension. Null removes it, an empty string leaves a final dot.</summary>
    public static string? ChangeExtension(string? path, string? extension)
        => string.IsNullOrEmpty(path) ? path : ChangeExtension(path.AsSpan(), extension == "" ? "." : extension);

    /// <summary>
    /// The path with its extension replaced: ChangeExtension("a/b.txt", ".md")
    /// is "a/b.md". The dot is added if <paramref name="extension"/> has none,
    /// and an empty <paramref name="extension"/> removes the extension.
    /// </summary>
    public static string ChangeExtension(ReadOnlySpan<char> path, ReadOnlySpan<char> extension)
    {
        ReadOnlySpan<char> name = GetFileName(path);
        int dot = name.LastIndexOf('.');
        int keep = dot < 0 ? path.Length : path.Length - name.Length + dot;
        bool addDot = !extension.IsEmpty && extension[0] != '.';
        int length = keep + (addDot ? 1 : 0) + extension.Length;
        string result = string.Allocate(length);
        Span<char> chars;
        unsafe { chars = MemoryMarshal.CreateSpan(ref result.FirstChar, length); } // SAFETY: the string is new, nothing else has it yet, and the span covers its length chars.
        path.Slice(0, keep).CopyTo(chars);
        if (addDot)
            chars[keep] = '.';
        extension.CopyTo(chars.Slice(keep + (addDot ? 1 : 0)));
        return result;
    }

    /// <summary>
    /// The path tidied up, from the text alone: separators become Separator,
    /// repeated ones become one, "." names go, and each ".." takes away the name
    /// before it. A relative path keeps the ".." it starts with; a rooted one
    /// can't go above its root. A trailing separator goes, and a path that ends
    /// up empty is ".". Symbolic links aren't looked at, so "link/.." may not be
    /// where the system would go.
    /// </summary>
    public static string Normalize(ReadOnlySpan<char> path)
    {
        // Never longer than the path, except that "" becomes ".".
        int capacity = path.Length + 1;
        Span<char> buffer = stackalloc char[512];
        scoped Span<char> chars;
        if (capacity <= buffer.Length)
            chars = buffer.Slice(0, capacity);
        else
            unsafe { chars = MemoryMarshal.CreateSpan(ref string.Allocate(capacity).FirstChar, capacity); } // SAFETY: a new string, used only as a buffer here.
        TryNormalize(path, chars, out int written);
        return string.FromChars(chars.Slice(0, written));
    }

    /// <summary>
    /// Normalize, into <paramref name="destination"/>. False, with nothing
    /// written, if it doesn't fit (path.Length + 1 chars always do).
    /// </summary>
    public static bool TryNormalize(ReadOnlySpan<char> path, Span<char> destination, out int written)
    {
        written = 0;
        int root = RootLength(path);
        if (destination.Length < Math.Max(path.Length, 1))
            return false;
        char separator = Separator;
        int at = 0;
        for (int i = 0; i < root; i++)
            destination[at++] = IsSeparator(path[i]) ? separator : path[i];
        int start = at; // what ".." can't remove
        int i0 = root;
        while (i0 < path.Length)
        {
            int end = i0;
            while (end < path.Length && !IsSeparator(path[end]))
                end++;
            ReadOnlySpan<char> name = path.Slice(i0, end - i0);
            i0 = end + 1;
            if (name.IsEmpty || (name.Length == 1 && name[0] == '.'))
                continue;
            if (name.Length == 2 && name[0] == '.' && name[1] == '.')
            {
                // Remove the last name written, unless there is none or it's "..".
                int last = at;
                while (last > start && destination[last - 1] != separator)
                    last--;
                bool lastIsDotDot = at - last == 2 && destination[last] == '.' && destination[last + 1] == '.';
                if (at > start && !lastIsDotDot)
                {
                    at = last > start ? last - 1 : start;
                    continue;
                }
                if (root > 0)
                    continue; // above the root is the root
            }
            if (at > start || (at == start && start > 2 && destination[start - 1] != separator))
                destination[at++] = separator;
            name.CopyTo(destination.Slice(at));
            at += name.Length;
        }
        if (at == 0)
            destination[at++] = '.';
        written = at;
        return true;
    }

    /// <summary>The path made absolute and normalized against the current directory.</summary>
    public static string GetFullPath(string path)
    {
        Contract.Requires(!string.IsNullOrEmpty(path));
        Contract.Requires(path.AsSpan().IndexOf('\0') < 0);
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (path.AsSpan().IndexOf('\0') >= 0)
            throw new ArgumentException("Null character in path.", nameof(path));
        return GetFullPath(path.AsSpan());
    }

    /// <summary>The path made absolute, preserving a trailing separator.</summary>
    public static string GetFullPath(ReadOnlySpan<char> path)
    {
        Span<char> room = stackalloc char[FullPathRoom];
        HeldMemory memory = default;
        try
        {
            return new string(FullPath(path, room, ref memory));
        }
        finally
        {
            memory.Free();
        }
    }

    // How many chars most full paths fit in, for FullPath's room.
    internal const int FullPathRoom = 260;

    // GetFullPath without a string: the text is in room, or if it doesn't fit,
    // in memory, which the caller frees (in a finally block) after its last
    // use of the text. It may also be path itself.
    internal static ReadOnlySpan<char> FullPath(ReadOnlySpan<char> path, Span<char> room, scoped ref HeldMemory memory)
    {
        if (OperatingSystem.IsWindows())
            return WindowsFullPath(path, room, ref memory);
        Span<byte> directory = stackalloc byte[RootLength(path) == 0 ? FileSystem.PathBytes : 0];
        directory = Directory.Current(directory);
        // The directory in UTF-16 takes no more chars than its bytes. Then a
        // separator and the path; at least 1, as TryNormalize asks for.
        int length = JoinedLength(directory.Length, path.Length, true);
        Span<char> full = length > room.Length ? memory.Chars(length) : room;
        int at = Utf8.Decode(directory, full);
        if (at > 0 && !path.IsEmpty && !IsSeparator(full[at - 1]))
            full[at++] = Separator;
        path.CopyTo(full[at..]);
        at += path.Length;
        // In place: what TryNormalize writes is never past what it has read.
        TryNormalize(full[..at], full, out int written);
        if (!path.IsEmpty && IsSeparator(path[^1]) && !IsSeparator(full[written - 1]))
            full[written++] = Separator;
        return full[..written];
    }

#if ZERO_DOTNET
    [DllImport("kernel32.dll", ExactSpelling = true)]
#else
    [DllImport("*")]
#endif
    static unsafe extern uint GetFullPathNameW(char* path, uint size, char* buffer, nint filePart);

    // Windows keeps a separate current directory for each drive. Let the
    // system resolve drive-relative names and normalize ordinary paths.
    static ReadOnlySpan<char> WindowsFullPath(ReadOnlySpan<char> path, Span<char> room, scoped ref HeldMemory memory)
    {
        Contract.Requires(!OnlySpaces(path));
        if (OnlySpaces(path))
            throw new ArgumentException("The path is empty.", nameof(path));
        if (path.StartsWith(@"\\?\".AsSpan()) || path.StartsWith(@"\??\".AsSpan()))
            return path;
        if (path.Length >= 32767)
            throw new System.IO.PathTooLongException("The path is too long.");
        Span<char> shortName = stackalloc char[260];
        HeldMemory longName = default;
        try
        {
            Span<char> name = path.Length < shortName.Length ? shortName : longName.Chars(path.Length + 1);
            path.CopyTo(name);
            name[path.Length] = '\0';
            Span<char> buffer = room;
            while (true)
            {
                uint length;
                unsafe
                {
                    // SAFETY: name is terminated, and size counts UTF-16 units
                    // in the pinned output buffer, including its terminator.
                    fixed (char* n = name)
                    fixed (char* b = buffer)
                        length = GetFullPathNameW(n, (uint)buffer.Length, b, 0);
                }
                if (length == 0)
                    throw new System.IO.IOException("Could not resolve the full path.");
                if (length < buffer.Length)
                    return buffer[..(int)length];
                if (length > 32767)
                    throw new System.IO.PathTooLongException("The path is too long.");
                buffer = memory.Chars((int)length);
            }
        }
        finally
        {
            longName.Free();
        }
    }

    /// <summary>The temporary directory, with a trailing separator.</summary>
    public static string GetTempPath()
    {
        string? temp;
        if (FileSystem.Backslashes)
        {
            temp = Environment.GetEnvironmentVariable("TMP");
            if (string.IsNullOrEmpty(temp)) temp = Environment.GetEnvironmentVariable("TEMP");
            if (string.IsNullOrEmpty(temp)) temp = Environment.GetEnvironmentVariable("USERPROFILE");
            if (string.IsNullOrEmpty(temp)) temp = Environment.GetEnvironmentVariable("SystemRoot");
            if (string.IsNullOrEmpty(temp)) return ".\\";
            temp = GetFullPath(temp);
        }
        else
        {
            temp = Environment.GetEnvironmentVariable("TMPDIR");
            if (string.IsNullOrEmpty(temp)) return "/tmp/";
        }
        return IsSeparator(temp[^1]) ? temp : temp + Separator.ToString();
    }

    /// <summary>How to reach path from the directory relativeTo, or the full path on another drive.</summary>
    public static string GetRelativePath(string relativeTo, string path)
    {
        Contract.Requires(!string.IsNullOrEmpty(relativeTo));
        Contract.Requires(!string.IsNullOrEmpty(path));
        ArgumentException.ThrowIfNullOrEmpty(relativeTo);
        ArgumentException.ThrowIfNullOrEmpty(path);
        string from = GetFullPath(relativeTo);
        string to = GetFullPath(path);
        StringComparison comparison = FileSystem.Backslashes || FileSystem.System == SystemKind.MacOS
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        int root = RootLength(from);
        if (!string.Equals(GetPathRoot(from), GetPathRoot(to), comparison))
            return to;
        int start = root;
        if (start < from.Length && IsSeparator(from[start])) start++;
        int dest = root;
        if (dest < to.Length && IsSeparator(to[dest])) dest++;
        while (start < from.Length && dest < to.Length)
        {
            int a = EndOfName(from, start), b = EndOfName(to, dest);
            if (!from.AsSpan(start, a - start).Equals(to.AsSpan(dest, b - dest), comparison))
                break;
            start = a + 1;
            dest = b + 1;
        }
        if (start >= from.Length)
            return dest >= to.Length ? "." : to.Substring(dest);
        var result = new System.Text.StringBuilder();
        while (start < from.Length)
        {
            if (result.Length != 0) result.Append(Separator);
            result.Append("..");
            start = EndOfName(from, start) + 1;
        }
        if (dest < to.Length)
            result.Append(Separator).Append(to.AsSpan(dest));
        return result.ToString();
    }

    static int EndOfName(string path, int index)
    {
        while (index < path.Length && !IsSeparator(path[index]))
            index++;
        return index;
    }

    // ---- helpers --------------------------------------------------------------

    static int CombinedLength(ReadOnlySpan<char> first, ReadOnlySpan<char> second)
    {
        if (second.IsEmpty)
            return first.Length;
        if (first.IsEmpty || IsPathRooted(second))
            return second.Length;
        return JoinedLength(first.Length, second.Length, !IsSeparator(first[^1]));
    }

    // How many chars at the start of the path make its root: "/" on Unix;
    // "C:", "C:\", "\" or "\\server\share" on Windows, DOS and UEFI.
    static int RootLength(ReadOnlySpan<char> path)
    {
        if (path.IsEmpty)
            return 0;
        if (!FileSystem.Backslashes)
            return path[0] == '/' ? 1 : 0;
        if (path.Length >= 2 && path[1] == ':' && IsLetter(path[0]))
            return path.Length >= 3 && IsSeparator(path[2]) ? 3 : 2;
        if (!IsSeparator(path[0]))
            return 0;
        // Device roots include the separator after the volume. Extended
        // UNC paths instead include both the server and share in the root.
        int i = 2;
        if (path.Length >= 4 && IsSeparator(path[3])
            && ((IsSeparator(path[1]) && (path[2] == '?' || path[2] == '.'))
                || (path[1] == '?' && path[2] == '?')))
        {
            if (path.Length >= 8 && path.Slice(4, 3).SequenceEqual("UNC".AsSpan()) && IsSeparator(path[7]))
                i = 8;
            else
            {
                i = 4;
                while (i < path.Length && !IsSeparator(path[i])) i++;
                return i > 4 && i < path.Length ? i + 1 : i;
            }
        }
        else if (path.Length < 2 || !IsSeparator(path[1]))
            return 1;
        // \\server\share\: through the share's name.
        for (int names = 0; names < 2 && i < path.Length; names++)
        {
            while (i < path.Length && !IsSeparator(path[i]))
                i++;
            if (names == 0 && i < path.Length)
                i++;
        }
        return i;
    }

    static bool IsLetter(char c) => (uint)((c | 0x20) - 'a') <= 'z' - 'a';
}

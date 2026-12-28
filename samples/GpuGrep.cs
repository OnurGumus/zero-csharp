// ./build.sh --gpu GpuGrep && python3 scripts/gpu-grep.py
// GpuGrep [-c] ids.txt access.log [--repeat | --auto]
// GpuGrep [-c] --serve ids.txt
// Send one UTF-8 log path per line on stdin. EOF closes the worker.
// -c replies with one count per path, including zero. Otherwise each
// reply ends with a blank line. An invalid request returns a line of -1.
// --auto skips GPU startup on files up to 24 MiB. --repeat always uses GPU.
// Like rg -F -f for 1..256 fixed 32-byte IDs in a single text file.
// Keep the log stable during the scan. Metal maps the file directly.
// Search every byte offset. No assumptions about record layout or alignment.
using System;
using System.Diagnostics.Contracts;
using System.Numerics;
using System.Text;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace GpuGrepSample;

public static class Program
{
    const int Width = 32, MaxIds = 256, Buckets = 65536;
    const int MaxBytes = 1 << 30;
    // Fresh processes on an M2 Max: CPU won at 24 MiB, Metal at 32 MiB.
    const int CpuLimit = 24 << 20;

    // Use four bytes to reject most positions. Each bucket is a chain
    // of one-based IDs, so collisions never discard a possible match.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Bucket(byte a, byte b, byte c, byte d)
    {
        uint key = a | (uint)b << 8 | (uint)c << 16 | (uint)d << 24;
        return unchecked(key * 2654435761u) >> 16;
    }

    static int Words(int length)
    {
        Contract.Requires(length >= 0 && length <= MaxBytes);
        Contract.Ensures(Contract.Result<int>() >= 1 &&
            Contract.Result<int>() <= MaxBytes / 64);
        Contract.Ensures(Contract.Result<int>() * 64 >= length);
        Contract.Ensures(Contract.Result<int>() == 1 ||
            (Contract.Result<int>() - 1) * 64 < length);
        return Math.Max(1, (length + 63) / 64);
    }

    static int Key(ReadOnlySpan<byte> ids, int i) =>
        (int)Bucket(ids[i], ids[i + 1], ids[i + 2], ids[i + 3]);

    // Minimize pairs of IDs in the same bucket. A shared prefix or suffix
    // needn't force every candidate through one long chain. Reuse the
    // bucket table as scratch and stop at the first collision-free window.
    static int ChooseOffset(ReadOnlySpan<byte> ids, Span<uint> counts)
    {
        int best = 0;
        uint fewest = uint.MaxValue;
        for (int offset = 0; offset <= Width - 4 && fewest != 0; offset++)
        {
            counts.Clear();
            uint pairs = 0;
            for (int i = offset; i < ids.Length; i += Width)
                pairs += counts[Key(ids, i)]++;
            if (pairs < fewest)
            {
                fewest = pairs;
                best = offset;
            }
        }
        return best;
    }

    [RuntimeExport("FindIds")]
    public static unsafe void FindIds(byte* data, int length, byte* ids,
        uint* heads, uint* next, byte* masks, int offset)
    {
        int lane = (int)Gpu.ThreadId();
        // SAFETY: each lane owns one byte of the rounded-up bitmap.
        unsafe
        {
            masks[lane] = MatchEight(data, length, ids, heads, next,
                lane, offset);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static unsafe byte MatchEight(byte* data, int length, byte* ids,
        uint* heads, uint* next, int lane, int offset)
    {
        uint mask = 0;
        // SAFETY: full windows only, offset in 0..28, and every link is
        // zero or in 1..MaxIds. Compare the full ID even on a bucket hit.
        unsafe
        {
            for (int bit = 0; bit < 8; bit++)
            {
                int pos = lane * 8 + bit;
                if (pos > length - Width) break;
                int key = pos + offset;
                uint h = Bucket(data[key], data[key + 1],
                    data[key + 2], data[key + 3]);
                for (uint id = heads[h]; id != 0; id = next[id - 1])
                {
                    int start = ((int)id - 1) * Width;
                    int j = 0;
                    while (j < Width && data[pos + j] == ids[start + j]) j++;
                    if (j == Width)
                    {
                        mask |= 1u << bit;
                        break;
                    }
                }
            }
        }
        return (byte)mask;
    }

    // Exclude CR only as part of CRLF. A bare CR at EOF is data.
    static int LineLength(int bytes, bool newline, bool trailingCr)
    {
        Contract.Requires(bytes >= 0);
        Contract.Ensures(Contract.Result<int>() >= 0 &&
            Contract.Result<int>() <= bytes);
        Contract.Ensures(Contract.Result<int>() ==
            (newline && trailingCr ? Math.Max(0, bytes - 1) : bytes));
        return bytes > 0 && newline && trailingCr ? bytes - 1 : bytes;
    }

    static int Index(ReadOnlySpan<byte> lines, Span<byte> ids,
        Span<uint> heads, Span<uint> next)
    {
        int count = 0;
        while (!lines.IsEmpty)
        {
            int end = lines.IndexOf((byte)'\n');
            if (end < 0) end = lines.Length;
            var id = lines.Slice(0, LineLength(end, end < lines.Length,
                end > 0 && lines[end - 1] == '\r'));
            if (count == MaxIds || id.Length != Width) return -1;
            id.CopyTo(ids.Slice(count * Width));
            count++;
            if (end == lines.Length) break;
            lines = lines.Slice(end + 1);
        }
        if (count == 0) return -1;
        int offset = ChooseOffset(ids.Slice(0, count * Width), heads);
        heads.Clear();
        for (int i = 0; i < count; i++)
        {
            int h = Key(ids, i * Width + offset);
            next[i] = heads[h];
            heads[h] = (uint)i + 1;
        }
        return offset;
    }

    // One bit per starting byte. Visit set bits in file order, skipping
    // further matches in a line we have already counted or printed.
    static int Collect(ReadOnlySpan<byte> data, ReadOnlySpan<ulong> masks,
        bool print)
    {
        int count = 0, stop = 0;
        for (int i = 0; i < masks.Length; i++)
        {
            // On sparse logs skip 512 candidate starts at a time.
            if ((i & 7) == 0 && i <= masks.Length - 8 &&
                (masks[i] | masks[i + 1] | masks[i + 2] |
                 masks[i + 3] | masks[i + 4] | masks[i + 5] |
                 masks[i + 6] | masks[i + 7]) == 0)
            {
                i += 7;
                continue;
            }
            ulong bits = masks[i];
            while (bits != 0)
            {
                int pos = i * 64 + BitOperations.TrailingZeroCount(bits);
                bits &= bits - 1;
                if (pos < stop) continue;
                count++;
                stop = pos + Width;
                while (stop < data.Length && data[stop] != '\n') stop++;
                if (print)
                {
                    int start = pos;
                    while (start > 0 && data[start - 1] != '\n') start--;
                    Out.WriteUtf8(data.Slice(start, stop - start));
                    Out.Write('\n');
                }
                if (stop < data.Length) stop++;
            }
        }
        return count;
    }

#if MACOS
    [DllImport("libc")]
    static unsafe extern nint gpu_map_file(int fd, int length,
        byte** contents);
#endif

    [DllImport("libc")]
    static safe extern void gpu_buffer_free(nint handle);

    // Only the logical file length is visible, even when Metal rounds the
    // mapping to a page. The caller releases the handle after Collect.
    static nint OpenInput(int fd, int length, out ReadOnlySpan<byte> input)
    {
        input = default;
#if MACOS
        if (fd >= 0 && length != 0)
        {
            // SAFETY: length came from this descriptor. Metal retains
            // the mapping until the caller releases the buffer.
            unsafe
            {
                byte* bytes;
                nint handle = gpu_map_file(fd, length, &bytes);
                if (handle != 0) input = new ReadOnlySpan<byte>(bytes, length);
                return handle;
            }
        }
#endif
        var buffer = GpuBuffer<byte>.Allocate(Math.Max(1, length));
        var data = buffer.Span.Slice(0, length);
        if (fd < 0) Sample.CopyTo(data);
        else if (!GpuInput.Read(fd, data))
        {
            buffer.Free();
            return 0;
        }
        input = data;
        return buffer.Handle;
    }

    // Shared prefix, two hits on one line, an unaligned hit across a
    // bitmap boundary, and an unterminated last line.
    static ReadOnlySpan<byte> Sample =>
        "aaaabbbbccccddddeeeeffff00001111 "u8 +
        "aaaabbbbccccddddeeeeffff00001111\nx"u8 +
        "aaaabbbbccccddddeeeeffff00002222"u8;

    // For small one-off searches, run the same matcher on one CPU core
    // using ordinary arrays. No Metal device or pipeline is needed.
    static int SearchSmall(string path, ReadOnlySpan<byte> patterns, bool count)
    {
        var ids = new byte[Width * MaxIds];
        var heads = new uint[Buckets];
        var next = new uint[MaxIds];
        int offset = Index(patterns, ids, heads, next);
        if (offset < 0)
        {
            Console.Error.WriteLine("Expected 1 to 256 IDs of 32 bytes each");
            return 2;
        }
        var input = GpuInput.ReadAll(path, CpuLimit);
        if (input == null)
        {
            Console.Error.WriteLine("Cannot read log");
            return 2;
        }
        var masks = new ulong[Words(input.Length)];
        // SAFETY: all arrays stay fixed and each lane owns one mask byte.
        unsafe
        {
            fixed (byte* data = input, keys = ids)
            fixed (uint* buckets = heads, links = next)
            fixed (ulong* bits = masks)
                for (int lane = 0; lane < masks.Length * 8; lane++)
                    ((byte*)bits)[lane] = MatchEight(data, input.Length, keys,
                        buckets, links, lane, offset);
        }
        int hits = Collect(input, masks, !count);
        if (count && hits > 0) Console.WriteLine(hits);
        Out.Flush();
        return hits == 0 ? 1 : 0;
    }

    // The bitmap can outlive a request. Only dispatch and collect the
    // words for this file, since a previous search may have been larger.
    static int Scan(ReadOnlySpan<char> path, bool print,
        GpuBuffer<byte> ids, GpuBuffer<uint> heads, GpuBuffer<uint> next,
        ref GpuBuffer<ulong> masks, int offset, bool timing = false)
    {
        long start = Clock.Monotonic;
        int length = Sample.Length;
        int fd = -1;
        if (!path.IsEmpty)
        {
            fd = GpuInput.Open(path, MaxBytes, out length);
            if (fd < 0) return -1;
        }
        nint handle = OpenInput(fd, length, out var input);
        if (fd >= 0) GpuInput.Close(fd);
        if (handle == 0) return -1;
        int words = Words(length);
        if (masks.Length < words)
        {
            if (masks.Handle != 0) masks.Free();
            masks = GpuBuffer<ulong>.Allocate(words);
        }
        long loaded = Clock.Monotonic;
        double gpu = Gpu.Run(nameof(FindIds), (uint)words * 8,
            GpuArg.Buffer(handle), length, ids, heads, next, masks, offset);
        long scanned = Clock.Monotonic;
        int hits = Collect(input, masks.Span.Slice(0, words), print);
        gpu_buffer_free(handle);
        if (timing)
        {
            if (!print && hits > 0) Console.WriteLine(hits);
            Out.Flush();
            long done = Clock.Monotonic;
            Console.Error.WriteLine($"{loaded - start} " +
                $"{scanned - loaded} {done - scanned} {gpu:F4}");
        }
        return hits;
    }

    // Read one request. Return -1 for EOF and 0 for a rejected path.
    // Retain bytes after the newline for the next request.
    static int ReadPath(Span<byte> chunk, ref int at, ref int end,
        Span<char> path)
    {
        Span<byte> line = stackalloc byte[4096];
        int used = 0;
        while (true)
        {
            if (at == end)
            {
                at = 0;
                end = In.Read(chunk);
                if (end == 0)
                {
                    if (used == 0) return -1;
                    break;
                }
            }
            byte b = chunk[at++];
            if (b == '\n') break;
            // Saturate one past the end and drain through newline.
            if (used < line.Length) line[used] = b;
            if (used <= line.Length) used++;
        }
        if (used == 0 || used > line.Length) return 0;
        int size = LineLength(used, end != 0, line[used - 1] == '\r');
        var bytes = line.Slice(0, size);

        // In.ReadLine replaces malformed UTF-8. Require an exact round trip
        // so a valid file name containing U+FFFD remains distinguishable.
        var utf8 = Encoding.UTF8;
        if (!utf8.TryGetChars(bytes, path, out int n)) return 0;
        Span<byte> check = stackalloc byte[size];
        return utf8.TryGetBytes(path.Slice(0, n), check, out int written) &&
            bytes.SequenceEqual(check.Slice(0, written)) ? n : 0;
    }

    static void Serve(bool countOnly, GpuBuffer<byte> ids,
        GpuBuffer<uint> heads, GpuBuffer<uint> next,
        ref GpuBuffer<ulong> masks, int offset)
    {
        Span<byte> chunk = stackalloc byte[4096];
        Span<char> path = stackalloc char[4096];
        int at = 0, end = 0, chars;
        while ((chars = ReadPath(chunk, ref at, ref end, path)) >= 0)
        {
            int hits = chars == 0 ? -1 : Scan(path.Slice(0, chars),
                !countOnly, ids, heads, next, ref masks, offset);
            if (countOnly || hits < 0) Console.WriteLine(hits);
            // A matched line always contains at least one 32-byte ID.
            if (!countOnly) Out.Write('\n');
            Out.Flush();
        }
    }

    static int Search(string? path, bool countOnly, bool repeat,
        GpuBuffer<byte> ids, GpuBuffer<uint> heads, GpuBuffer<uint> next,
        ref GpuBuffer<ulong> masks, int offset)
    {
        int hits = 0;
        for (int run = 0; run < (repeat ? 8 : 1); run++)
        {
            hits = Scan(path.AsSpan(), path != null && !countOnly,
                ids, heads, next, ref masks, offset, repeat);
            if (hits < 0)
            {
                Console.Error.WriteLine("Cannot open log");
                return 2;
            }
            if (countOnly && !repeat && hits > 0) Console.WriteLine(hits);
            if (path == null)
            {
                if (offset == 0 || hits != 2 ||
                    masks.Span[0] != (1UL | 1UL << 33) ||
                    masks.Span[1] != 8) return 2;
                Console.WriteLine("OK: GPU matches CPU");
            }
            Out.Flush();
        }
        return hits == 0 ? 1 : 0;
    }

    public static int Main(string[] args)
    {
        bool countOnly = args.Length > 0 && args[0] == "-c";
        int arg = countOnly ? 1 : 0;
        bool repeat = args.Length == arg + 3 && args[^1] == "--repeat";
        bool auto = args.Length == arg + 3 && args[^1] == "--auto";
        bool serve = args.Length == arg + 2 && args[arg] == "--serve";
        string? path = null;
        ReadOnlySpan<byte> patterns = "aaaabbbbccccddddeeeeffff00001111\n"u8 +
            "aaaabbbbccccddddeeeeffff00002222"u8;
        if (args.Length != 0)
        {
            int idArg = serve ? arg + 1 : arg;
            if ((!repeat && !auto && args.Length != arg + 2) ||
                (!serve && args[arg + 1].Length == 0))
            {
                Console.Error.WriteLine(
                    "GpuGrep [-c] ids.txt log [--repeat | --auto]\n" +
                    "GpuGrep [-c] --serve ids.txt");
                return 2;
            }
            var list = GpuInput.ReadAll(args[idArg], MaxIds * (Width + 2));
            if (list == null)
            {
                Console.Error.WriteLine("Cannot read ID list");
                return 2;
            }
            patterns = list;
            if (!serve)
            {
                path = args[arg + 1];
                if (auto &&
                    File.GetInfo(path, out var info) == FileError.None &&
                    info.Length <= CpuLimit)
                    return SearchSmall(path, patterns, countOnly);
            }
        }

        if (!Gpu.Open()) return 2;
        var ids = GpuBuffer<byte>.Allocate(Width * MaxIds);
        var heads = GpuBuffer<uint>.Allocate(Buckets);
        var next = GpuBuffer<uint>.Allocate(MaxIds);
        int status = 2;
        int offset = Index(patterns, ids.Span, heads.Span, next.Span);
        if (offset < 0)
            Console.Error.WriteLine("Expected 1 to 256 IDs of 32 bytes each");
        else
        {
            GpuBuffer<ulong> masks = default;
            if (serve)
            {
                Serve(countOnly, ids, heads, next, ref masks, offset);
                status = 0;
            }
            else
                status = Search(path, countOnly, repeat, ids, heads,
                    next, ref masks, offset);
            if (masks.Handle != 0) masks.Free();
        }
        next.Free(); heads.Free(); ids.Free();
        return status;
    }
}

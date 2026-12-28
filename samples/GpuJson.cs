// JSON Huang, part 1 (https://chunkofcoal.com/posts/gpu-json/).
// Find the state BEFORE every byte. This stage doesn't validate JSON or
// build a token tape. Both implementations write one byte per input byte.
// ./build.sh --gpu GpuJson && ./run.sh --gpu GpuJson [file.json]
using System;
using System.Runtime;
using System.Runtime.CompilerServices;

namespace GpuJsonSample;

public static class Program
{
    // A function of the incoming state (outside=0, inside=1, escaped=2)
    // packed into three two-bit fields, least significant field first.
    const uint Identity = 0x24; // 0,1,2
    const int Chunk = 16, Group = 256;
    const int Limit = Chunk * Group * Group * Group;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Transition(byte b) =>
        b == '"' ? 0x11u : b == '\\' ? 0x18u : 0x14u;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Apply(uint f, uint state) => (f >> (int)(2 * state)) & 3;

    // Read left, then right. Composition is associative, but order matters.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Then(uint left, uint right) =>
        Apply(right, left & 3) |
        Apply(right, (left >> 2) & 3) << 2 |
        Apply(right, (left >> 4) & 3) << 4;

    [RuntimeExport("Summarize")]
    public static unsafe void Summarize(byte* data, uint* chunks,
        uint* groups, uint count)
    {
        uint i = Gpu.ThreadId();
        uint f = Identity;
        // SAFETY: the last chunk is padded. Extra lanes contribute identity.
        unsafe
        {
            if (i < count)
                for (uint j = 0; j < Chunk; j++)
                    f = Then(f, Transition(data[i * Chunk + j]));
            uint* tile = (uint*)Gpu.Shared();
            ScanGroup(tile, f, chunks, groups, count);
        }
    }

    [RuntimeExport("Scan")]
    public static unsafe void Scan(uint* values, uint* totals, uint count)
    {
        uint i = Gpu.ThreadId();
        // SAFETY: each lane reads and overwrites only its own entry.
        unsafe
        {
            uint f = i < count ? values[i] : Identity;
            uint* tile = (uint*)Gpu.Shared();
            ScanGroup(tile, f, values, totals, count);
        }
    }

    // Brent-Kung inclusive scan inside each group. Save the group total
    // for the next level and shift by one to get exclusive local prefixes.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static unsafe void ScanGroup(uint* tile, uint f, uint* values,
        uint* totals, uint count)
    {
        uint i = Gpu.ThreadId(), lane = Gpu.LocalId();
        // SAFETY: full groups, Group shared slots and one total per group.
        // Inactive lanes supply the identity and still reach every barrier.
        unsafe
        {
            tile[lane] = f;
            Gpu.Barrier();
            for (uint step = 1; step < Group; step *= 2)
            {
                uint end = (lane + 1) * 2 * step - 1;
                if (end < Group)
                    tile[end] = Then(tile[end - step], tile[end]);
                Gpu.Barrier();
            }
            for (uint step = Group / 4; step > 0; step /= 2)
            {
                uint end = (lane * 2 + 3) * step - 1;
                if (end < Group)
                    tile[end] = Then(tile[end - step], tile[end]);
                Gpu.Barrier();
            }
            if (lane == 0) totals[Gpu.GroupId()] = tile[Group - 1];
            if (i < count) values[i] = lane == 0 ? Identity : tile[lane - 1];
        }
    }

    [RuntimeExport("EmitStates")]
    public static unsafe void EmitStates(byte* data, uint* chunks,
        uint* groups, uint* blocks, byte* output)
    {
        uint i = Gpu.ThreadId();
        // SAFETY: one thread per padded chunk, one prefix at each level.
        unsafe
        {
            uint state = blocks[i / (Group * Group)] & 3;
            state = Apply(groups[i / Group], state);
            state = Apply(chunks[i], state);
            for (uint j = 0; j < Chunk; j++)
            {
                uint pos = i * Chunk + j;
                output[pos] = (byte)state;
                state = Apply(Transition(data[pos]), state);
            }
        }
    }

    static int Groups(int n) => (n + Group - 1) / Group;

    static GpuLaunch Grid(int groups) =>
        new((uint)groups * Group, Group, Group * sizeof(uint));

    static double Prefix(GpuBuffer<uint> values, GpuBuffer<uint> totals)
    {
        // A single group's exclusive prefix is always empty.
        if (values.Length == 1)
        {
            values.Span[0] = Identity;
            return 0;
        }
        return Gpu.Run(nameof(Scan), Grid(totals.Length), values, totals,
            values.Length);
    }

    static double RunGpu(GpuBuffer<byte> data, GpuBuffer<byte> output,
        GpuBuffer<uint> chunks, GpuBuffer<uint> groups,
        GpuBuffer<uint> blocks, GpuBuffer<uint> total)
    {
        double ms = Gpu.Run(nameof(Summarize), Grid(groups.Length), data,
            chunks, groups, chunks.Length);
        ms += Prefix(groups, blocks);
        ms += Prefix(blocks, total);
        return ms + Gpu.Run(nameof(EmitStates), (uint)chunks.Length, data,
            chunks, groups, blocks, output);
    }

    // Independent scalar state machine on one CPU core.
    static void Cpu(ReadOnlySpan<byte> data, Span<byte> output)
    {
        byte state = 0;
        for (int i = 0; i < data.Length; i++)
        {
            output[i] = state;
            if (state == 2) state = 1;
            else if (data[i] == '"') state ^= 1;
            else if (state == 1 && data[i] == '\\') state = 2;
        }
    }

    // Repeat complete records inside one array. The odd stride shifts
    // escapes, strings and punctuation across chunk and group boundaries.
    static void Generate(Span<byte> data)
    {
        ReadOnlySpan<byte> row =
            """{"id":12,"text":"a,\"b\" [c] \\ d","ok":true,"v":[1,null]}"""u8;
        data[0] = (byte)'[';
        int pos = 1;
        while (pos + row.Length + 1 < data.Length)
        {
            if (pos > 1) data[pos++] = (byte)',';
            row.CopyTo(data.Slice(pos));
            pos += row.Length;
        }
        data.Slice(pos).Fill((byte)' ');
        data[^1] = (byte)']';
    }

    static double Median(Span<double> times)
    {
        times.Sort();
        return times[times.Length / 2];
    }

    static bool Bench(int size, ReadOnlySpan<byte> file = default)
    {
        int count = (size + Chunk - 1) / Chunk;
        var data = GpuBuffer<byte>.Allocate(count * Chunk);
        var gpu = GpuBuffer<byte>.Allocate(data.Length);
        var cpu = GpuBuffer<byte>.Allocate(size);
        var chunks = GpuBuffer<uint>.Allocate(count);
        var groups = GpuBuffer<uint>.Allocate(Groups(count));
        var blocks = GpuBuffer<uint>.Allocate(Groups(groups.Length));
        var total = GpuBuffer<uint>.Allocate(1);
        Span<byte> input = data.Span.Slice(0, size);
        if (file.IsEmpty) Generate(input);
        else file.CopyTo(input);
        data.Span.Slice(size).Clear();

        const int Runs = 7;
        Span<double> device = stackalloc double[Runs];
        Span<double> wall = stackalloc double[Runs];
        Span<double> core = stackalloc double[Runs];
        Cpu(input, cpu.Span);
        RunGpu(data, gpu, chunks, groups, blocks, total);
        for (int i = 0; i < Runs; i++)
        {
            long start = Clock.Monotonic;
            device[i] = RunGpu(data, gpu, chunks, groups, blocks, total);
            wall[i] = (Clock.Monotonic - start) / 1e6;
            start = Clock.Monotonic;
            Cpu(input, cpu.Span);
            core[i] = (Clock.Monotonic - start) / 1e6;
        }

        bool ok = gpu.Span.Slice(0, size).SequenceEqual(cpu.Span);
        if (!ok)
        {
            int i = 0;
            while (gpu.Span[i] == cpu.Span[i]) i++;
            Console.WriteLine($"Mismatch at {i}: GPU {gpu.Span[i]}, " +
                $"CPU {cpu.Span[i]}");
        }
        else
        {
            double ms = Median(wall), scalar = Median(core);
            Console.WriteLine($"{size} bytes: CPU {scalar:F3} ms, " +
                $"Device {Median(device):F3} ms, GPU wall {ms:F3} ms, " +
                $"{size / (ms * 1e6):F3} GB/s, {scalar / ms:F3}x");
        }
        data.Free(); gpu.Free(); cpu.Free();
        chunks.Free(); groups.Free(); blocks.Free(); total.Free();
        return ok;
    }

    public static int Main(string[] args)
    {
        long start = Clock.Monotonic;
        if (!Gpu.Open()) return 1;
        double open = (Clock.Monotonic - start) / 1e6;
        Span<char> name = stackalloc char[64];
        Console.WriteLine($"{Gpu.DeviceName(name)}, Gpu.Open {open:F2} ms");
        Console.WriteLine("JSON string states, median of 7 warm runs, " +
            "speedup over one scalar CPU core using GPU wall time");
        if (args.Length == 0)
        {
            // 65537 exercises a partial chunk and a partial threadgroup.
            int[] sizes =
                [4096, 65537, 256 << 10, 1 << 20, 4 << 20, 16 << 20, Limit];
            foreach (int size in sizes)
                if (!Bench(size)) return 1;
        }
        else
        {
            byte[]? file = args.Length == 1
                ? GpuInput.ReadAll(args[0], Limit) : null;
            if (file == null || file.Length == 0)
            {
                Console.Error.WriteLine(
                    "Expected a readable JSON file (1-268435456 B)");
                return 1;
            }
            if (!Bench(file.Length, file)) return 1;
        }
        Console.WriteLine("OK: GPU matches CPU");
        return 0;
    }
}

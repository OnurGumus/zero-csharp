---
title: Let GPU threads work together
index: 7
---

# Let GPU threads work together

In [Run code on the GPU](run-code-on-the-gpu.html), every thread calculates one element and needs nothing from the others. Many problems aren't like
that. To add up an array, for example, the threads have to combine their numbers into one.

This page shows the three things that make this possible: groups of threads with fast memory of their own, barriers, and atomic operations. Then it uses them for a matrix
multiplication and for counting. You should know what a kernel, a buffer and a launch are, which the other page explains.

<a id="threadgroups-shared-memory-and-barriers"></a>

## Add up an array

What goes wrong if every thread simply does `total += x[i]`? `+=` is really three steps: read the total, add, write it back. Two threads can read the same old total, and then both
write their own sum. One of the two numbers is lost.

The solution is to work in groups:

```text
 one group of 8 threads (the real ones have 256)

 each thread copies its number     3   1   4   1   5   9   2   6
 to the group's memory
                                   |   |   |   |   |   |   |   |
 threads 0-3 add the number        8  10   6   7   .   .   .   .
 4 places further
 threads 0-1 add the number       14  17   .   .   .   .   .   .
 2 places further
 thread 0 adds the number         31   .   .   .   .   .   .   .
 1 place further
 thread 0 adds 31 to the total in the buffer
```

In each step half as many threads work, and after a few steps the group's sum is in the first place. This is the kernel:

<!-- sample: sdk/ZeroCSharp.Templates/content/zerogpu/Program.cs sum -->
```csharp
// Each threadgroup adds up its part of x in threadgroup memory, halving
// the threads that work at each step, then adds its total to *total.
[RuntimeExport("Sum")]
static unsafe void Sum(int* x, int* total)
{
    int* tile;
    // SAFETY (all four blocks): the launch gives one thread per element
    // and one int of threadgroup memory per thread; total is one int.
    unsafe { tile = (int*)Gpu.Shared(); }
    uint local = Gpu.LocalId();
    unsafe { tile[local] = x[Gpu.ThreadId()]; }
    Gpu.Barrier();
    for (uint half = Gpu.GroupSize() / 2; half > 0; half /= 2)
    {
        if (local < half)
            unsafe { tile[local] += tile[local + half]; }
        Gpu.Barrier();
    }
    if (local == 0)
        unsafe { Gpu.AtomicAdd(total, tile[0]); }
}
```

It uses four new things:

- **A threadgroup** is a set of threads that run together. `Gpu.LocalId()` is the number of a thread inside its group, and `Gpu.GroupSize()` is how many threads the group has.
- **Threadgroup memory** is a small block of fast memory that only one group can see. `Gpu.Shared()` gives a pointer to it. It has no type, so you convert it, here to `int*`.
- **A barrier** is a place where each thread waits until all threads of its group have arrived. `Gpu.Barrier()` also makes sure that they all see what the others wrote to the threadgroup
  memory. Without it, a thread could read a number before another thread has written it.
- **An atomic operation** does its three steps so that no other thread can come in between. At the end, many groups add their sum to the same total, so the kernel uses `Gpu.AtomicAdd` and not `+=`.

### Start it with groups

`Gpu.Run` with a thread count alone lets the GPU choose the group size. This kernel depends on it, so describe the launch with a `GpuLaunch`: the number of threads, the size of a group, and how many bytes
of threadgroup memory each group gets:

<!-- sample: sdk/ZeroCSharp.Templates/content/zerogpu/Program.cs launch -->
```csharp
// Threadgroups of 256 threads, each with 256 ints of shared memory.
const uint group = 256;
var values = GpuBuffer<int>.Allocate(N);
var total = GpuBuffer<int>.Allocate(1);
int want = 0;
for (int i = 0; i < N; i++) { values.Span[i] = i % 10; want += i % 10; }
total.Span[0] = 0;
var launch = new GpuLaunch(N, group, (int)group * sizeof(int));
ms = Gpu.Run("Sum", launch, values, total);
int got = total.Span[0];
```

**Free the buffers when you have the result.** Neither the end of the method nor a garbage collector does it for you. A function that makes buffers and doesn't free them loses their whole size on every call:

```csharp no-sample
values.Free();
total.Free();
```

If you launch the kernel again and again with the same amount of data, make the buffers once and fill them again.

The kernel needs a group size that is a power of two, because it halves the number of threads in each step. It needs one `int` of memory for each thread. The library can't check such rules, so write them next to the
kernel, as the comment above does.

If you leave out the last two arguments, as in `new GpuLaunch(threads)`, the groups are as large as the kernel allows, and have no threadgroup memory. On Apple's GPUs a group can have up to 32 KB of it.

<a id="2d-grids-a-tiled-matrix-multiply"></a>

## Multiply two matrices

A matrix is a table, so it is natural to start one thread for each cell of the result. You can start threads as a grid, and `Gpu.ThreadX()` and `Gpu.ThreadY()` then give the column and the row of the cell.

Each cell of the result is a row of `a` multiplied with a column of `b`, number by number, and added up. Done directly, this reads every number of `a` and `b` again and again, and reading from a buffer is slow. So
the threads of a group help each other. They cut the matrices into squares of 16 x 16, called tiles. Together they copy one tile of `a` and one of `b` to their fast memory, one number per thread, and then all of them calculate from there. Each number is then read from the buffer 16 times less often:

<!-- sample: samples/Gpu.cs matmul -->
```csharp
// Tiled: a Tile x Tile threadgroup loads one tile of a and one of b into
// threadgroup memory together (one element per thread), waits, and works on
// them from there, so each element of a and b is read from device memory
// n / Tile times instead of n. Needs n a multiple of Tile, threadgroups of
// Tile x Tile, and 2 * Tile * Tile floats of shared memory.
[RuntimeExport("MatMul")]
public static unsafe void MatMul(float* a, float* b, float* c, int n)
{
    float* tileA, tileB;
    // SAFETY (every block): the launch gives 2 tiles of shared memory;
    // x, y < Tile; row, col, t + x, t + y < n.
    unsafe { tileA = (float*)Gpu.Shared(); tileB = tileA + Tile * Tile; }
    int x = (int)Gpu.LocalX(), y = (int)Gpu.LocalY();
    int col = (int)Gpu.ThreadX(), row = (int)Gpu.ThreadY();
    float sum = 0;
    for (int t = 0; t < n; t += Tile)
    {
        unsafe
        {
            tileA[y * Tile + x] = a[row * n + t + x];
            tileB[y * Tile + x] = b[(t + y) * n + col];
        }
        Gpu.Barrier();
        for (int k = 0; k < Tile; k++)
            unsafe { sum += tileA[y * Tile + k] * tileB[k * Tile + x]; }
        Gpu.Barrier();
    }
    unsafe { c[row * n + col] = sum; }
}
```

The first barrier waits until both tiles are copied. The second waits until every thread has finished with them, before the next tiles are written over them.

The launch is a grid of `n` x `n` threads, in groups of 16 x 16, with memory for two tiles:

<!-- sample: samples/Gpu.cs matmul-launch -->
```csharp
// An n x n grid of threads in Tile x Tile threadgroups; the tiled
// kernel also gets two tiles of floats of threadgroup memory.
var naiveLaunch = GpuLaunch.Grid(n, n, tile, tile);
int tileBytes = (int)(tile * tile) * sizeof(float);
var tiledLaunch = GpuLaunch.Grid(n, n, tile, tile, 2 * tileBytes);
Gpu.Run(nameof(Kernels.MatMul), tiledLaunch, a, b, tiled, n);
```

`naiveLaunch` is for a simpler kernel that reads directly from the buffers. For matrices of 1024 x 1024 on an M2 Max, that one needs 5.5 to 6 milliseconds on the GPU, and the tiled one about 1.2.

<a id="matrices-as-tensors"></a>

### Fill and check the matrices with tensors

On the CPU's side you often want to fill a matrix or look at a row of it. `buffer.AsTensorSpan(rows, columns)` shows a buffer as a [tensor](use-tensors.html), the library's type for tables of numbers. Nothing is copied: writing to
the tensor writes to the memory that the GPU reads.

This function fills two matrices, multiplies them on the GPU, and checks each cell on the CPU:

<!-- sample: samples/Gpu.cs tensors -->
```csharp
// Matrices as tensors over GPU buffers: the CPU fills a and b with the
// Tensor methods, writing straight into the memory the GPU reads (no
// copies), the tiled kernel multiplies them, and Tensor.Dot checks c.
static int CheckTensors()
{
    const int n = 256;
    var a = GpuBuffer<float>.Allocate(n * n);
    var b = GpuBuffer<float>.Allocate(n * n);
    var c = GpuBuffer<float>.Allocate(n * n);
    TensorSpan<float> ta = a.AsTensorSpan(n, n), tb = b.AsTensorSpan(n, n);

    // A column [n, 1] and a row [1, n], broadcast into the n x n buffers:
    // a[i, j] = column[i] + row[j], b[i, j] = column[i] * row[j].
    Tensor<float> column = Tensor.CreateFromShape<float>([n, 1]);
    Tensor<float> row = Tensor.CreateFromShape<float>([1, n]);
    for (int i = 0; i < n; i++)
    {
        column[i, 0] = i % 5 - 2;
        row[0, i] = i % 3 - 1;
    }
    Tensor.Add(column, row, ta);
    Tensor.Multiply(column, row, tb);

    const uint tile = Kernels.Tile;
    int sharedBytes = 2 * (int)(tile * tile) * sizeof(float);
    var launch = GpuLaunch.Grid(n, n, tile, tile, sharedBytes);
    Gpu.Run(nameof(Kernels.MatMul), launch, a, b, c, n);

    // c[i, j] is row i of a times column j of b; a column is a view of b
    // with stride n.
    ReadOnlyTensorSpan<float> tc = c.AsReadOnlyTensorSpan(n, n);
    int failures = 0;
    for (nint i = 0; i < n; i++)
    {
        var rowSlice = ta.Slice([new NRange(i, i + 1), NRange.All]);
        ReadOnlyTensorSpan<float> ai = Tensor.Reshape(rowSlice, [n]);
        for (nint j = 0; j < n; j++)
        {
            var columnSlice = tb.Slice([NRange.All, new NRange(j, j + 1)]);
            ReadOnlyTensorSpan<float> bj = Tensor.Reshape(columnSlice, [n]);
            if (Tensor.Dot(ai, bj) != tc[i, j] && failures++ < 5)
                Console.WriteLine($"Tensors: c[{i}, {j}] differs");
        }
    }
    Console.WriteLine(
        $"Tensors: {n} x {n} on the GPU, checked with Tensor.Dot");
    a.Free(); b.Free(); c.Free();
    return failures;
}
```

The kernel itself still gets plain pointers. Tensors are for the code on the CPU.

### Free the row and column before launching the kernel

`Free` releases the GPU buffers. The two tensors `column` and `row` above
occupy another 2.4 KB on the CPU heap each time the function runs. If their
values stay the same, you can create them once and reuse them.

If you need fresh inputs each time, open a [temporary scope](use-tensors.html#free-the-temporaries)
just for filling the buffers. With a native SDK build newer than 0.27.0,
replace the lines from `Tensor<float> column` through `Tensor.Multiply` in
`CheckTensors` with `FillInputs(ta, tb, n);`. Keep the launch and the checks
where they are.

<!-- sample: sdk/test/fixtures/temporarytensors/Program.cs fill -->
```csharp
static void FillInputs(TensorSpan<float> a, TensorSpan<float> b, int n)
{
    using var scope = Temporary.Open();
    float[] x = new float[n], y = new float[n];
    for (int i = 0; i < n; i++)
    {
        x[i] = i % 5 - 2;
        y[i] = i % 3 - 1;
    }
    nint[] down = { n, 1 }, across = { 1, n };
    ReadOnlyTensorSpan<float> column = Tensor.Create(x, down);
    ReadOnlyTensorSpan<float> row = Tensor.Create(y, across);
    Tensor.Add(column, row, a);
    Tensor.Multiply(column, row, b);
}
```

`Tensor.Add` and `Tensor.Multiply` write numbers into the two GPU buffers.
The scope reclaims the arrays and tensors as soon as `FillInputs` returns.
The numbers stay in the buffers, ready for the kernel. Keep all three buffers
alive until the CPU has checked the result, then call `Free` on each one.

<a id="atomics"></a>

## Count with atomics

A histogram counts how often each value occurs. With 16 million bytes there are only 256 different values, so thousands of threads want to add to the same counter at the same time. An atomic operation makes that correct, but many threads that wait for one counter make it slow.

So count in two stages. Each group of 256 threads first counts its own 256 bytes in its threadgroup memory. Then it adds the counts that aren't zero to the buffer. A value that occurs ten times in a group is now added to the buffer once, as 10, where it would have been added ten times:

<!-- sample: samples/Gpu.cs histogram -->
```csharp
// Threadgroup atomics first: each threadgroup of 256 counts into its own
// 256 bins in threadgroup memory, then adds them to the device bins, so
// device memory sees 256 atomics per threadgroup instead of one per byte.
// Needs threadgroups of 256 and 256 uints of shared memory.
[RuntimeExport("HistogramShared")]
public static unsafe void HistogramShared(byte* data, uint* bins)
{
    uint* local;
    // SAFETY (every block): the launch gives 256 uints of shared memory,
    // l < 256, and one thread per byte.
    unsafe { local = (uint*)Gpu.Shared(); }
    uint l = Gpu.LocalId();
    unsafe { local[l] = 0; }
    Gpu.Barrier();
    unsafe { Gpu.AtomicAdd(local + data[Gpu.ThreadId()], 1u); }
    Gpu.Barrier();
    uint count;
    unsafe { count = local[l]; }
    if (count != 0)
        unsafe { Gpu.AtomicAdd(bins + l, count); }
}
```

### Make an atomic operation that is missing

Metal has no atomic maximum for `float`. You can build one with `Gpu.CompareExchange(location, value, comparand)`. It writes `value` only if the memory still contains `comparand`, and returns what was there before.
It works like .NET's `Interlocked.CompareExchange`.

So a thread reads the current maximum and tries to replace it with its own, larger value. If another thread was quicker, the exchange doesn't happen, and it tries again with the new maximum:

<!-- sample: samples/Gpu.cs float-max -->
```csharp
// Compare-exchange: the largest element. Metal has no atomic max on
// floats, so each thread retries until its value isn't larger, or it
// wrote it with no other thread changing the maximum in between.
[RuntimeExport("FloatMax")]
public static unsafe void FloatMax(float* x, float* max)
{
    float value;
    int old;
    // SAFETY (both blocks): one thread per element; max is one float.
    unsafe { value = x[Gpu.ThreadId()]; old = *(int*)max; }
    int bits = BitConverter.SingleToInt32Bits(value);
    while (BitConverter.Int32BitsToSingle(old) < value)
    {
        int seen;
        unsafe { seen = Gpu.CompareExchange((int*)max, bits, old); }
        if (seen == old) break;
        old = seen;
    }
}
```

`CompareExchange` works on integers, so the kernel converts the bits of the `float` to an `int` and back.

## All calls for working together

| Call | What it gives |
|---|---|
| `LocalId()`, `LocalX()`, `LocalY()` | The place of the thread in its group |
| `GroupId()`, `GroupX()`, `GroupY()` | The place of the group in the grid |
| `GroupSize()`, `GroupWidth()`, `GroupHeight()` | The size of the group |
| `Shared()` | The group's memory |
| `Barrier()` | Wait for the group, and see what it wrote to its memory |

The atomic operations work on buffers and on threadgroup memory. Each returns the value from before:

| Call | Works on |
|---|---|
| `AtomicAdd` | `int*`, `uint*`, `float*` |
| `AtomicSub`, `AtomicMin`, `AtomicMax` | `int*`, `uint*` |
| `AtomicAnd`, `AtomicOr`, `AtomicXor` | `int*`, `uint*` |
| `Exchange` | `int*`, `uint*`, `float*` |
| `CompareExchange` | `int*`, `uint*` |

## Test such a kernel

You can't run these kernels on the CPU one thread at a time, because each thread waits for others. (When you call a kernel on the CPU, each thread is a group of its own.) Calculate the result with an ordinary loop and compare, as the template does for the sum.

## In the zero-csharp repository

This section is for people working on zero-csharp itself. `Sum` is in the `zerogpu` template, in `sdk/ZeroCSharp.Templates/`. The other kernels are in `samples/Gpu.cs`.

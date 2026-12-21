---
title: Work with tensors and matrices
index: 2
---

# Work with tensors and matrices

Two shops each receive a delivery of 10 apples, 20 pears and 30 plums.
Here are their stock counts before and after the delivery.

```text
              apples   pears   plums                apples   pears   plums
Shop A           1       2       3       ->           11      22      33
Shop B           4       5       6       ->           14      25      36
```

A **tensor** stores numbers with a shape. Here the shape `[2, 3]` means
two rows of three numbers. Each row is a shop. A single row `[10, 20, 30]`
describes the delivery. Adding that row to both shops is called
**broadcasting**. You write one addition and the library lines up the
columns for each row.

The examples use `System.Numerics.Tensors`. Zero mode includes `Tensor<T>`
for shaped data and `TensorPrimitives` for operations on spans. The math
uses `float`. See [differences from .NET](#what-differs-from.net).

First build the stock table. Indices start at zero, so `a[1, 2]` is
shop B's starting count of plums. What number do you expect?

<!-- sample: samples/TensorTypes.cs create -->
```csharp
Tensor<float> a = Tensor.Create(new float[] { 1, 2, 3, 4, 5, 6 }, [2, 3]);
Console.WriteLine(a.ToString([2, 3]));
Console.WriteLine("a[1, 2] = " + a[1, 2].ToString());
```

The answer is `6`. Now add the delivery. The last two lines also halve
the original stock counts to show what happens with a single multiplier.

<!-- sample: samples/TensorTypes.cs broadcast -->
```csharp
Tensor<float> row = Tensor.Create(new float[] { 10, 20, 30 }, [3]);
Tensor<float> sum = a + row; // [3] broadcasts over both rows of [2, 3]
Console.WriteLine(sum.ToString([2, 3]));
Tensor<float> scaled = Tensor.Multiply(a, 0.5f);
Console.WriteLine(scaled.ToString([2, 3]));
```

```text
System.Numerics.Tensors.Tensor<Single>[2, 3] {
  [1, 2, 3],
  [4, 5, 6]
}
a[1, 2] = 6
System.Numerics.Tensors.Tensor<Single>[2, 3] {
  [11, 22, 33],
  [14, 25, 36]
}
System.Numerics.Tensors.Tensor<Single>[2, 3] {
  [0.5, 1, 1.5],
  [2, 2.5, 3]
}
```

The examples on this page run on every target but the C64 and the Uno R4: Linux, macOS,
Windows, Android, iOS, WebAssembly, DOS, UEFI and the Pico 2.

## Make a tensor

`Tensor.Create` wraps an array in the lengths you give it, without copying it. The last
index moves fastest (row-major), and the indexer takes one index per dimension: `a[1, 2]` is
row 1, column 2. A matrix is a tensor of rank 2.

```text
 the array:  1 2 3 4 5 6
             \___/ \___/
 a, [2, 3]:  row 0 row 1      a[1, 2] = 6
```

`ToString` takes the most elements to print per dimension.
`Tensor.CreateFromShape<float>([2, 3])` makes a tensor of zeros instead.

## Broadcast

Element-wise operations line up the two shapes from the last dimension. A dimension of
length 1, or a missing one, repeats to match the other. That is how the row of 3 above was
added to both rows of the 2×3 matrix:

```text
 a      [2, 3]     1  2  3        row [3]  10 20 30
                   4  5  6                 10 20 30   (repeated)
 a + row           11 22 33
                   14 25 36
```

The operators `+`, `-`, `*` and `/` (and `+=` and the others) work on `Tensor<float>` and
`TensorSpan<float>`, with a tensor or a `float` on either side.

## Take views

A view is a tensor that uses another tensor's memory, with other lengths and strides (how
far to step in memory for each index). Writing through it changes the original.

`Slice` takes an `NRange` per dimension (`1..2`, or `NRange.All`) and returns a view.
`Transpose` and `PermuteDimensions` are views too, and so is `Reshape` of a dense tensor:

<!-- sample: samples/TensorTypes.cs views -->
```csharp
// A column is a view with stride 3: no copy, and writes go to a.
TensorSpan<float> column = a.AsTensorSpan().Slice([NRange.All, 1..2]);
Console.WriteLine("column sum = " + Tensor.Sum<float>(column).ToString());
column.Fill(0);
Console.WriteLine(a.ToString([2, 3]));
// Transpose is a view too, with the strides swapped: [3, 2].
Tensor<float> t = Tensor.Transpose(a);
Console.WriteLine(t.ToString([3, 2]));
Tensor<float> flat = Tensor.Reshape(a, [6]); // a view of the same 6 floats
Console.WriteLine(flat.ToString([6]));
```

```text
column sum = 7
System.Numerics.Tensors.Tensor<Single>[2, 3] {
  [1, 0, 3],
  [4, 0, 6]
}
System.Numerics.Tensors.Tensor<Single>[3, 2] {
  [1, 4],
  [0, 0],
  [3, 6]
}
System.Numerics.Tensors.Tensor<Single>[6] {
  [1, 0, 3, 4, 0, 6]
}
```

Filling the column with zeros changed `a`, and the transpose and the reshape show the zeros
too, since all of them are the same six floats.

- A view whose elements aren't one block of memory has `IsDense` false. Every operation
  takes such tensors: it works on each contiguous run (a row, say) at once and steps through
  the strides between them.
- `Reshape` refuses a slice whose rows aren't next to each other.

## Multiply matrices

.NET's tensor API has no matrix product. But `Tensor.Dot` of a row and a column is one
element of it, and rows and columns are views:

<!-- sample: samples/TensorTypes.cs matmul -->
```csharp
// A matrix product from rows and columns:
// c[i, j] = Dot(row i of x, column j of y).
Tensor<float> x = Tensor.Create(new float[] { 1, 2, 3, 4, 5, 6 }, [2, 3]);
Tensor<float> y = Tensor.Create(new float[] { 1, 0, 0, 1, 2, 2 }, [3, 2]);
Tensor<float> c = MatMul(x, y);
Console.WriteLine(c.ToString([2, 2]));
```

```text
System.Numerics.Tensors.Tensor<Single>[2, 2] {
  [7, 8],
  [16, 17]
}
```

<!-- sample: samples/TensorTypes.cs matmul-function -->
```csharp
static Tensor<float> MatMul(Tensor<float> x, Tensor<float> y)
{
    nint n = x.Lengths[0], k = x.Lengths[1], m = y.Lengths[1];
    if (y.Lengths[0] != k)
        throw new ArgumentException("MatMul: inner lengths differ");
    Tensor<float> c = Tensor.CreateFromShape<float>([n, m]);
    ReadOnlyTensorSpan<float> xs = x, ys = y;
    for (nint i = 0; i < n; i++)
    {
        // Row i and column j as tensors of rank 1: views, not copies.
        var xi = xs.Slice([new NRange(i, i + 1), NRange.All]);
        ReadOnlyTensorSpan<float> row = Tensor.Reshape(xi, [k]);
        for (nint j = 0; j < m; j++)
        {
            var yj = ys.Slice([NRange.All, new NRange(j, j + 1)]);
            ReadOnlyTensorSpan<float> column = Tensor.Reshape(yj, [k]);
            c[i, j] = Tensor.Dot(row, column);
        }
    }
    return c;
}
```

For large matrices, multiply on the GPU instead. `GpuBuffer<T>.AsTensorSpan` makes a GPU
buffer a tensor, so the same code fills and checks the matrices the GPU multiplies
([Run code on the GPU](run-code-on-the-gpu.html#matrices-as-tensors)).

## Combine and reduce

<!-- sample: samples/TensorTypes.cs stack -->
```csharp
Tensor<float> stacked = Tensor.Stack<float>([row, row]);
Console.WriteLine(stacked.ToString([2, 3]));
Tensor<float> joined = Tensor.Concatenate<float>([a, stacked]);
Console.WriteLine(joined.ToString([4, 3]));
float max = Tensor.Max<float>(joined);
nint at = Tensor.IndexOfMax<float>(joined);
float mean = Tensor.Average<float>(joined);
Console.WriteLine("max " + max.ToString() + " at " + at.ToString()
    + ", mean " + mean.ToString());
```

```text
System.Numerics.Tensors.Tensor<Single>[2, 3] {
  [10, 20, 30],
  [10, 20, 30]
}
System.Numerics.Tensors.Tensor<Single>[4, 3] {
  [1, 0, 3],
  [4, 0, 6],
  [10, 20, 30],
  [10, 20, 30]
}
max 30 at 8, mean 11.166667
```

The reductions (`Sum`, `Average`, `Max`, `IndexOfMax`, `Norm`, `StdDev`, `Dot`, ...) take the
whole tensor. To reduce along one dimension, loop over `GetDimensionSpan`, as the SoftMax
example below does.

## Where a tensor's memory lives

A `Tensor<T>` is an object holding an array. Zero mode has no garbage collector: an object
made with `new` stays until the program ends
([Memory without a GC](../../concepts/memory.html)). That is fine for tensors made once, such
as a model's weights. For tensors made over and over, such as each step's intermediate
results, there are two ways to keep memory from growing:

| Way | Allocates |
|---|---|
| Write into a destination you already have | nothing |
| Make tensors inside an [object scope](../../concepts/glossary.html#object-scope) | in an arena, freed at the end of each block |

<a id="work-in-place"></a>

### Write into a destination

Each operation has a form that returns a new tensor and one that writes to a destination
`TensorSpan<T>`. The destination may be the input, and that form allocates nothing. Here
each row of scores becomes probabilities, written over the row:

<!-- sample: samples/TensorTypes.cs softmax -->
```csharp
// SoftMax of each row, written over the row (a destination: no allocation).
Tensor<float> logits = Tensor.Create(new float[] { 1, 2, 3, 0, 0, 0 }, [2, 3]);
TensorDimensionSpan<float> rows = logits.AsTensorSpan().GetDimensionSpan(0);
for (int i = 0; i < rows.Length; i++)
{
    TensorSpan<float> r = rows[i];
    Tensor.SoftMax(r, r);
}
```

Printed with four digits, the rows are:

```text
row 0: 0.0900 0.2447 0.6652
row 1: 0.3333 0.3333 0.3333
```

`FilteredUpdate` writes a value wherever a mask (a `Tensor<bool>` from `LessThan`,
`GreaterThan` and the like) is true:

<!-- sample: samples/TensorTypes.cs relu -->
```csharp
// ReLU in place: everything below 0 becomes 0.
float[] values = { -2, -0.5f, 0, 0.5f, 2, -1 };
Tensor<float> h = Tensor.Create(values, [2, 3]);
Tensor.FilteredUpdate<float>(h, Tensor.LessThan<float>(h, 0f), 0f);
Console.WriteLine(h.ToString([2, 3]));
```

```text
System.Numerics.Tensors.Tensor<Single>[2, 3] {
  [0, 0, 0],
  [0.5, 2, 0]
}
```

A `TensorSpan<T>` can also cover memory you already have, such as a span from `stackalloc`
or from an arena: `new TensorSpan<float>(span, [rows, columns])`.

<a id="free-the-temporaries"></a>

### Make them in an object scope

The input tensor `a` and the broadcast `row` survive all 1,000 steps.
Each step needs two new tensors only until it adds their sum to `total`.
The temporary checker can't verify these tensor operators. An explicit
object scope gives both results the lifetime of one step. Keep the inputs
and the running total outside it.

<!-- sample: samples/TensorTypes.cs arena -->
```csharp
// Tensors made over and over go in an arena's object scope, which frees
// them when the block ends; nothing is left on the ordinary heap.
Arena frame = Arena.Create(64 * 1024);
long before = GC.GetTotalAllocatedBytes();
float total = 0;
for (int step = 0; step < 1000; step++)
{
    Arena.ObjectScope objects;
    // SAFETY: nothing created inside is used after the block.
    unsafe { objects = frame.OpenObjectScope(); }
    using (objects)
    {
        Tensor<float> next = Tensor.Multiply(a + row, 0.5f);
        total += Tensor.Sum<float>(next);
    }
}
long leaked = GC.GetTotalAllocatedBytes() - before;
Console.WriteLine("1000 steps: total " + total.ToString()
    + ", heap bytes " + leaked.ToString());
```

```text
1000 steps: total 67000, heap bytes 0
```

`GC.GetTotalAllocatedBytes()` counts what was allocated on the ordinary heap, so 0 means
every tensor went into the arena. A tensor made in the scope must not be used after the
block: [Run .NET code in an arena](../memory/run-dotnet-code-in-an-arena.html) says how to
keep a result.

## Math on plain spans: TensorPrimitives

When the data is already in an array or a span and has no shape, `TensorPrimitives` does the
same math without a tensor. It works on whole spans of `float`, and the destination can be
an input:

<!-- sample: samples/Tensors.cs inplace -->
```csharp
// The destination may be an input: this scales x in place.
float[] v = { 1, 2, 3, 4, 5 };
TensorPrimitives.Multiply(v, 10, v);
Check("in place", v[0] == 10 && v[4] == 50);
```

`Check` is the sample's own test helper; afterwards `v` is `{ 10, 20, 30, 40, 50 }`. The
destination can't overlap an input partly. `TensorPrimitives` allocates nothing.

It has element-wise arithmetic, the math functions, reductions, `SoftMax`,
`CosineSimilarity` and conversions to and from `Half`. Element-wise arithmetic, the sums,
`Exp`, `Sigmoid`, `Tanh` and `SoftMax` use SIMD (several values at once) where the target
has it. [TensorPrimitives](../../concepts/limits.html#tensorprimitives) lists the targets,
the speed against .NET, and how to turn on AVX on x64.

To check an inner loop at build time, create the tensors in the caller and pass spans
of `float` to the loop. A method marked
[`[NoAlloc]`](../memory/check-a-method-never-allocates.html#other-library-calls)
can call `TensorPrimitives.Multiply`, `Sum`, `Dot` and `SoftMax` on those spans without a
warning. Creating a temporary tensor still counts as an allocation inside an object scope.

## What differs from .NET

| | Here | .NET's package |
|---|---|---|
| Element types for `Tensor<T>`, `TensorSpan<T>` and the shape operations | any `T` | any `T` |
| Element types for the math | `float` only | `float`, `double`, the integers and more |
| `Tensor.Sum(t)` without `<float>` | compiles | needs the type argument |
| Integer operations (`BitwiseAnd`, `ShiftLeft`, `PopCount`, ...) | not there | there |
| Conversions (`ConvertChecked` and the others) | not there | there |
| `FillGaussianNormalDistribution`, `FillUniformDistribution` | not there | there |
| `Round` with digits or a `MidpointRounding` | not there | there |
| Constructors from multi-dimensional arrays | not there | there |
| `GetPinnedHandle` | not there; nothing moves, so every tensor is effectively pinned | there |
| `Sin`, `Log`, `CosPi` and the other functions | what `MathF` and `float.SinPi` give | vectorized code, up to a few ulps off |
| `ExpM1`, `Exp2M1`, `Exp10M1` | computed in `double` | `Exp(x) - 1`, which loses digits near 0 |
| `ToString`'s element type name | for the primitive types only (`Tensor<Single>`); other types show `T` | every type |
| An error | .NET's exception and message, which ends the program | .NET's exception and message |

Details:

- **The shape operations take any `T`**: `Slice`, `Reshape`, `Transpose`,
  `PermuteDimensions`, `Broadcast`, `Concatenate`, `Stack`, `Split`, `Squeeze`, `Unsqueeze`,
  `Reverse`, `Resize`, `SetSlice`, `FilteredUpdate`, `SequenceEqual`.
- **The math is written for `float`**, as the library's `TensorPrimitives` is: `Add`, `Exp`,
  `Sum`, the comparisons, the operators. Each has a generic form with .NET's signature, so
  `Tensor.Sum<float>(t)` compiles. Any other `T` is refused when the program is built (error
  CS0315: no conversion from `double` to `IFloatTensorElement`, an interface only `float`
  has), as are the operators on a `Tensor<double>`.
- **`Tensor.Sum(t)` works without `<float>`** because the library's float methods take the
  conversion from `Tensor<T>` to `ReadOnlyTensorSpan<T>` directly. In .NET, C# can't infer
  `T` through that conversion.
- **The random fills aren't there yet.** Fill the tensor's array yourself, with `Random`'s
  `NextSingle`.
- **`Exp`, `Sigmoid`, `Tanh` and `SoftMax` are vectorized**, as in
  [TensorPrimitives](../../concepts/limits.html#tensorprimitives). The other functions give
  `float`'s own results.
- **`ToString` names only primitive types** because the library's `Type` has no names.
- **An error throws .NET's exception, with its message.** That ends the program unless a
  [`Catch.Run`](../../concepts/glossary.html#catch.run) catches it, as with every `throw` in
  zero mode ([Recover from errors](../errors/recover-from-errors.html)).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

The examples come from `samples/TensorTypes.cs`, and the `TensorPrimitives` one from
`samples/Tensors.cs`. The types are in zerocore. `scripts/tensor-type-fuzz` runs zerocore's
tensors and .NET's package side by side on random tensors (dense, sliced, permuted,
broadcast) and compares every result and every error.

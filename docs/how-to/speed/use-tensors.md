---
title: Work with tensors and matrices
index: 1
---

# Work with tensors and matrices

You have a table of numbers, and want to add a row to each of its rows, multiply it with another table, or take one
column out of it. You could write the loops yourself. .NET has a type for this, `Tensor<T>`, in
`System.Numerics.Tensors`, and it is part of the library here, with the same names.

This page starts with a small table, and then goes through rows and columns, matrix products, sums, and how to avoid
that memory grows. The math works with `float`. The `TensorTypes` sample runs on every target except
the C64 and the Uno R4. The examples with `Temporary.Open()` use a native SDK build newer than 0.27.0.

## A table of numbers

Two shops sell apples, pears and plums. This is what each has in stock:

```text
              apples   pears   plums
 shop A          1       2       3
 shop B          4       5       6
```

A **tensor** is a block of numbers together with a shape. This one has two rows with three numbers each, so its shape is `[2, 3]`.
A list of numbers is a tensor with a shape such as `[3]`. A table, or matrix, has two dimensions. A tensor can have more, for example a list
of tables.

`Tensor.Create` takes the numbers in an array, row after row, and the shape:

<!-- sample: samples/TensorTypes.cs create -->
```csharp
Tensor<float> a = Tensor.Create(new float[] { 1, 2, 3, 4, 5, 6 }, [2, 3]);
Console.WriteLine(a.ToString([2, 3]));
Console.WriteLine($"a[1, 2] = {a[1, 2]}");
```

```text
System.Numerics.Tensors.Tensor<Single>[2, 3] {
  [1, 2, 3],
  [4, 5, 6]
}
a[1, 2] = 6
```

**Printing a new table in a loop?** In a native Zero program the tensor and the
text stay in memory. To reclaim both, put one
[temporary scope](../memory/temporary-scopes.html) inside the function you call
each time. You can keep the six numbers in the same array and change them
between calls. Each call frees the tensor, the shape and the printed text.

<!-- sample: sdk/test/fixtures/temporarytensors/Program.cs show -->
```csharp
static void ShowTable(float[] values)
{
    using var scope = Temporary.Open();
    nint[] shape = { 2, 3 };
    var table = Tensor.Create(values, shape);
    Console.WriteLine(table.ToString(shape));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarytensors/Program.fs show -->
```fsharp no-check reason="the temporary_tensors SDK test builds and runs it"
let showTable (values: single[]) =
    use scope = Temporary.Open()
    let shape = [| 2n; 3n |]
    let table = Tensor.Create(values, shape)
    Console.WriteLine(table.ToString(shape))
```

Import `System.Numerics.Tensors` and `System` in both languages. F# calls a
32-bit floating-point number a `single`. The view examples also use `System.Buffers`.

Keep the shape in a named array as above. Inside a checked scope the SDK
doesn't handle every short form such as `[2, 3]`. Putting a constant array
directly in a call can also make the C# compiler save it in a static field.
The SDK refuses that store because the field would outlive the array.

You read one number with one index per dimension, and indexes start at 0. So `a[1, 2]` is the second row and the third column: shop B's plums.

The array isn't copied. The tensor only knows how to find a row and a column in it:

```text
 the array:   1  2  3  4  5  6
              \_____/  \_____/
               row 0    row 1       a[1, 2] is at place 1 * 3 + 2 = 5
```

The argument of `ToString` says how many numbers to print in each dimension. To start with zeros, use
`Tensor.CreateFromShape<float>([2, 3])`.

<a id="broadcast"></a>

## Add a row to every row

Each shop gets the same delivery: 10 apples, 20 pears and 30 plums. The delivery is one row, with the shape `[3]`. You can add it to the whole table:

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
  [11, 22, 33],
  [14, 25, 36]
}
System.Numerics.Tensors.Tensor<Single>[2, 3] {
  [0.5, 1, 1.5],
  [2, 2.5, 3]
}
```

Each addition and multiplication makes a tensor. Keep `a` and `row` across
rounds and [open one temporary scope per calculation](#free-the-temporaries).
You can also [write into storage you already have](#work-in-place).

The shapes are different, and it still works. The library repeats the smaller one until it fits. This is called **broadcasting**:

```text
 a  [2, 3]        row  [3]                sum  [2, 3]
 1  2  3     +    10 20 30           =    11 22 33
 4  5  6          10 20 30 (again)        14 25 36
```

The rule compares the shapes from the right. Two lengths fit when they are equal, or when one of them is 1 or missing. So `[2, 3]` and `[3]` fit, and so do
`[2, 3]` and `[2, 1]`, which adds a different number to each row. If the shapes don't fit, the program stops with `Lengths are not compatible with each other`.

`+`, `-`, `*` and `/` work between two tensors, or a tensor and a `float`. They go number by number. `*` is not the matrix product, which comes
[below](#multiply-matrices). Each operator has a method too, as `Tensor.Multiply` here.

<a id="make-a-tensor"></a>
<a id="take-views"></a>

## Take out a column or turn the table around

Taking a column out of a table doesn't have to copy it. The library can give you a **view**: a tensor that looks at the same numbers in another way. A column of our table is every third number
of the array:

```text
 the array:   1  2  3  4  5  6
                 ^        ^
                 column 1: start at place 1, then go 3 places further
```

The distance between two neighbours, here 3, is called the **stride**. Because a view has no numbers of its own, writing to it changes the original:

<!-- sample: samples/TensorTypes.cs views -->
```csharp
// A column is a view with stride 3: no copy, and writes go to a.
TensorSpan<float> column = a.AsTensorSpan().Slice([NRange.All, 1..2]);
Console.WriteLine($"column sum = {Tensor.Sum<float>(column)}");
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

- **`Slice`** takes one range per dimension. `NRange.All` means all rows, and `1..2` means column 1 only. The pears are 2 + 5 = 7.
  `NRange` is in the namespace `System.Buffers`.
- **`Fill(0)`** writes zeros to the column. You see them in `a`, because it is the same memory.
- **`Transpose`** swaps rows and columns, and **`Reshape`** gives the same numbers another shape. Both are views, so they show the zeros too.

From here on, `a` has these zeros, and the later examples on this page use it like that.

For repeated calls, keep the stock table and make the views inside the scope.
Call this function in place of the example above. Starting with the original
table, it returns the old pear count (7) and leaves the pears at zero. The column shares the caller's array. Closing the
scope frees the temporary views and the text and leaves the edits in place.

<!-- sample: sdk/test/fixtures/temporarytensors/Program.cs views -->
```csharp
static float ClearPears(Tensor<float> a)
{
    using var scope = Temporary.Open();
    NRange[] ranges = { NRange.All, new NRange(1, 2) };
    var column = a.AsTensorSpan(ranges);
    float count = Tensor.Sum<float>(column);
    column.Fill(0);
    var t = Tensor.Transpose(a);
    nint[] swapped = { 3, 2 }, line = { 6 };
    Console.WriteLine(t.ToString(swapped));
    var flat = Tensor.Reshape(a, line);
    Console.WriteLine(flat.ToString(line));
    return count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarytensors/Program.fs views -->
```fsharp no-check reason="the temporary_tensors SDK test builds and runs it"
let clearPears (a: Tensor<single>) =
    use scope = Temporary.Open()
    let ranges = [| NRange.All; NRange(NIndex(1n), NIndex(2n)) |]
    let column = a.AsTensorSpan(ReadOnlySpan<NRange>(ranges))
    let read = a.AsReadOnlyTensorSpan(ReadOnlySpan<NRange>(ranges))
    let count = Tensor.Sum<single>(&read)
    column.Fill(0.0f)
    let t = Tensor.Transpose(a)
    let swapped = [| 3n; 2n |]
    let line = [| 6n |]
    Console.WriteLine(t.ToString(swapped))
    let flat = Tensor.Reshape(a, line)
    Console.WriteLine(flat.ToString(line))
    count
```

Not every view can be reshaped. If you slice the first two columns out of the table, there is a gap after each pair of numbers, and `Reshape` stops with
`Reshape only works with contigous and dense memory`. The property `IsDense` is `false` for such a view. The other operations work with gaps.

## Multiply matrices

In a matrix product, each number of the result comes from a row of the first matrix and a column of the second. You multiply them number by number and add up the results, which is called a **dot product**:

```text
 x [2, 3]        y [3, 2]         result [2, 2]
 1  2  3         1  0
 4  5  6         0  1             row 0, column 0:
                 2  2             1*1 + 2*0 + 3*2 = 7
```

.NET's tensors have no matrix product, and neither do these. But they have `Tensor.Dot`, and rows and columns are views, so you can write it in a few lines:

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

`Slice` gives row `i` as a table with one row, and `Reshape` turns it into a plain list, which `Dot` needs. Use it like this:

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

If you need only a total, keep the product inside the scope. For the
2 by 3 and 3 by 2 inputs above, this version prints the same product and
returns 48. Pass `x` and `y` in from outside. Each dot product takes two
vectors of length 3 and gives one number.

<!-- sample: sdk/test/fixtures/temporarytensors/Program.cs product -->
```csharp
static float ProductSum(Tensor<float> x, Tensor<float> y)
{
    using var scope = Temporary.Open();
    float[] values = new float[4];
    nint[] vector = { 3 };
    for (int i = 0; i < 2; i++)
    {
        NRange[] rows = { new NRange(i, i + 1), NRange.All };
        var r = x.AsReadOnlyTensorSpan(rows);
        var row = Tensor.Reshape(r, vector);
        for (int j = 0; j < 2; j++)
        {
            NRange[] cols = { NRange.All, new NRange(j, j + 1) };
            var c = y.AsReadOnlyTensorSpan(cols);
            var col = Tensor.Reshape(c, vector);
            values[2 * i + j] = Tensor.Dot(row, col);
        }
    }
    nint[] shape = { 2, 2 };
    var product = Tensor.Create(values, shape);
    Console.WriteLine(product.ToString(shape));
    return Tensor.Sum<float>(product);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarytensors/Program.fs product -->
```fsharp no-check reason="the temporary_tensors SDK test builds and runs it"
let productSum (x: Tensor<single>) (y: Tensor<single>) =
    use scope = Temporary.Open()
    let values = Array.zeroCreate<single> 4
    let vector = [| 3n |]
    for i in 0 .. 1 do
        let range = NRange(NIndex(nativeint i), NIndex(nativeint (i+1)))
        let rows = ReadOnlySpan<NRange>([| range; NRange.All |])
        let r = x.AsReadOnlyTensorSpan(rows)
        let row = Tensor.Reshape<single>(&r, vector)
        for j in 0 .. 1 do
            let range = NRange(NIndex(nativeint j), NIndex(nativeint (j+1)))
            let cols = ReadOnlySpan<NRange>([| NRange.All; range |])
            let c = y.AsReadOnlyTensorSpan(cols)
            let col = Tensor.Reshape<single>(&c, vector)
            values[2 * i + j] <- Tensor.Dot(&row, &col)
    let shape = [| 2n; 2n |]
    let product = Tensor.Create(values, shape)
    Console.WriteLine(product.ToString(shape))
    let result = product.AsReadOnlyTensorSpan()
    Tensor.Sum<single>(&result)
```

The range arrays here are temporary too. For a larger product, reuse the
arrays in the inner loop to keep the peak memory use down.

This is fine for small matrices. For large ones, on an Apple Silicon Mac, [use the GPU](gpu-threads-together.html#2d-grids-a-tiled-matrix-multiply). A tensor can look directly at the GPU's memory.

<a id="combine-and-reduce"></a>

## Join tensors and calculate totals

`Tensor.Stack` puts tensors on top of each other as new rows, and `Tensor.Concatenate` appends one table to another. `Max`, `IndexOfMax`, `Average`, `Sum` and others turn a whole tensor into one number:

<!-- sample: samples/TensorTypes.cs stack -->
```csharp
Tensor<float> stacked = Tensor.Stack<float>([row, row]);
Console.WriteLine(stacked.ToString([2, 3]));
Tensor<float> joined = Tensor.Concatenate<float>([a, stacked]);
Console.WriteLine(joined.ToString([4, 3]));
float max = Tensor.Max<float>(joined);
nint at = Tensor.IndexOfMax<float>(joined);
float mean = Tensor.Average<float>(joined);
Console.WriteLine($"max {max} at {at}, mean {mean}");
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

For repeated calculations, return the number you need. Both joined tables
and the arrays that hold the input tensors are freed when the function
returns. With the pears at zero, the 12 numbers add up to 134 and the mean
is about 11.17.

<!-- sample: sdk/test/fixtures/temporarytensors/Program.cs join -->
```csharp
static float JoinedMean(Tensor<float> a, Tensor<float> row)
{
    using var scope = Temporary.Open();
    var stacked = Tensor.Stack<float>(new[] { row, row });
    var joined = Tensor.Concatenate<float>(new[] { a, stacked });
    return Tensor.Average<float>(joined);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarytensors/Program.fs join -->
```fsharp no-check reason="the temporary_tensors SDK test builds and runs it"
let joinedMean (a: Tensor<single>) (row: Tensor<single>) =
    use scope = Temporary.Open()
    let rows = ReadOnlySpan<Tensor<single>>([| row; row |])
    let stacked = Tensor.Stack<single>(rows)
    let tables = ReadOnlySpan<Tensor<single>>([| a; stacked |])
    let joined = Tensor.Concatenate<single>(tables)
    let data = joined.AsReadOnlyTensorSpan()
    Tensor.Average<single>(&data)
```

`IndexOfMax` counts through the whole table, row after row. Place 8 is the third number of the third row.

These functions have no argument for "per row". To get a result for each row, go through the rows with `GetDimensionSpan`. The next example does that.

<a id="where-a-tensors-memory-lives"></a>

## Keep memory from growing

Each `Tensor.Create` and each `a + b` makes a new tensor. A [zero program](../../concepts/glossary.html#zero-mode) has no garbage collector, so a tensor stays in memory until the program ends. For
tensors that you make once, that is what you want. In a loop that runs for long, it isn't. There are two ways to avoid it.

<a id="work-in-place"></a>

### Write into a tensor you already have

Every operation has a second form that writes its result to a tensor you give it. It makes nothing new. The destination may even be the input.

This example turns each row of scores into probabilities with `SoftMax`, which makes them positive with a sum of 1:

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

With four digits, the rows are now:

```text
row 0: 0.0900 0.2447 0.6652
row 1: 0.3333 0.3333 0.3333
```

`rows[i]` is a view of row `i`. `Tensor.SoftMax(r, r)` reads the row and writes the result over it.

`TensorSpan<float>` is a tensor that owns no memory. You can put one over memory you have, such as an array or a span: `new TensorSpan<float>(span, [rows, columns])`.

To change only some numbers, use `FilteredUpdate`. It takes a table of `true` and `false`, and writes a value where it is `true`. Here everything below 0 becomes 0:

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

For repeated calls, keep `h` and open a temporary scope for the mask.
`Tensor.LessThan` makes the mask, a tensor of booleans. Its read-only view
selects the numbers to overwrite. When the function returns, the caller sees the new values in
the original array and the mask is gone.

<!-- sample: sdk/test/fixtures/temporarytensors/Program.cs mask -->
```csharp
static void ClearNegatives(Tensor<float> a)
{
    using var scope = Temporary.Open();
    ReadOnlyTensorSpan<bool> mask = Tensor.LessThan<float>(a, 0f);
    Tensor.FilteredUpdate<float>(a, mask, 0f);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarytensors/Program.fs mask -->
```fsharp no-check reason="the temporary_tensors SDK test builds and runs it"
let clearNegatives (a: Tensor<single>) =
    use scope = Temporary.Open()
    let data = a.AsReadOnlyTensorSpan()
    let mask = Tensor.LessThan<single>(&data, 0.0f).AsReadOnlyTensorSpan()
    let dest = a.AsTensorSpan()
    let _ = Tensor.FilteredUpdate<single>(&dest, &mask, 0.0f)
    ()
```

<a id="free-the-temporaries"></a>

### Free the tensors of each round

Suppose you want half the total stock after a delivery. You need one number,
so both the sum of the tables and the scaled table can go away as soon as
you have it. Open the scope **inside** the function that does one calculation.

<!-- sample: sdk/test/fixtures/temporarytensors/Program.cs half -->
```csharp
static float HalfSum(Tensor<float> a, Tensor<float> row)
{
    using var scope = Temporary.Open();
    var next = Tensor.Multiply(a + row, 0.5f);
    return Tensor.Sum<float>(next);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarytensors/Program.fs half -->
```fsharp no-check reason="the temporary_tensors SDK test builds and runs it"
let halfSum (a: Tensor<single>) (row: Tensor<single>) =
    use scope = Temporary.Open()
    let x = a.AsReadOnlyTensorSpan()
    let y = row.AsReadOnlyTensorSpan()
    let sum = Tensor.Add(&x, &y).AsReadOnlyTensorSpan()
    let next = Tensor.Multiply(&sum, 0.5f).AsReadOnlyTensorSpan()
    Tensor.Sum<single>(&next)
```

F# uses `Tensor.Add` for the addition. The `&` passes a view by reference
to a function that reads it. In both languages, only the final number leaves
the scope. The build checks that you haven't saved a temporary tensor or
returned a view of its storage.

Create `a` and `row` once. Call the function in the loop.

<!-- sample: sdk/test/fixtures/temporarytensors/Program.cs repeat -->
```csharp
static float Repeat(Tensor<float> a, Tensor<float> row)
{
    float total = 0;
    for (int i = 0; i < 1000; i++)
        total += HalfSum(a, row);
    return total;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarytensors/Program.fs repeat -->
```fsharp no-check reason="the temporary_tensors SDK test builds and runs it"
let repeat (a: Tensor<single>) (row: Tensor<single>) =
    let mutable total = 0.0f
    for i in 1 .. 1000 do
        total <- total + halfSum a row
    total
```

The original stock after clearing the pears is 14. A delivery adds 60 to
each shop, so one round gives `(14 + 2 * 60) / 2 = 67`. The thousand rounds
give **67,000**. In the native SDK tests on macOS and Linux,
`GC.GetTotalAllocatedBytes()` stayed at its warmed-up value.

The checked examples cover `float` tensors and the boolean mask above.
Other element types and overloads can still give `ZERO036`. If you need
the numbers after the scope closes, keep the array outside and edit it
through a view, as in the pear example. Return a scalar if you need only
a total. A temporary view cannot outlive the scope, even when the original
array can.

<a id="math-on-plain-spans-tensorprimitives"></a>

## Calculate with plain arrays: TensorPrimitives

If your numbers are in an ordinary array and have no rows and columns, you don't need a tensor. `TensorPrimitives` has the same math for whole arrays and [spans](../../concepts/glossary.html#span). The last argument is where the result goes, and it may be the input:

<!-- sample: samples/Tensors.cs inplace -->
```csharp
// The destination may be an input: this scales x in place.
float[] v = { 1, 2, 3, 4, 5 };
TensorPrimitives.Multiply(v, 10, v);
Check("in place", v[0] == 10 && v[4] == 50);
```

Afterwards `v` is `{ 10, 20, 30, 40, 50 }`. (`Check` is a helper of the sample. It prints whether the condition is true.)

`TensorPrimitives` never makes objects. It has arithmetic, the usual math functions, sums and other totals, `SoftMax`, `CosineSimilarity`, and conversions from and to `Half`. Two rules: the destination must be long enough, and it may be the same as an input, but not overlap it only partly.

Arithmetic, sums, `Exp`, `Sigmoid`, `Tanh` and `SoftMax` use [SIMD](use-simd.html), so they calculate several numbers at once on processors that can.
[TensorPrimitives](../../concepts/vectors-and-tensors.html#tensorprimitives) lists the targets and compares the speed with .NET's.

A method marked [`[NoAlloc]`](../memory/noalloc-library-calls.html), which the build checks for allocations, may call `TensorPrimitives.Multiply`, `Sum`, `Dot` and `SoftMax`. If you make a tensor in such a method, you get a warning, even inside an object scope. So make the tensors
outside, and pass spans.

## What differs from .NET

The biggest difference: **the math is only for `float`**. You can store any type in a tensor, and slice, reshape, transpose, stack or resize it. But `Tensor.Sum` of a `Tensor<double>` doesn't compile:

```text
error CS0315: The type 'double' cannot be used as type parameter 'T' in the
generic type or method 'Tensor.Sum<T>(scoped in ReadOnlyTensorSpan<T>)'. There
is no boxing conversion from 'double' to
'System.Numerics.Tensors.IFloatTensorElement'.
```

`IFloatTensorElement` is an interface that only `float` has. Convert the numbers to `float` first.

These parts are missing:

| Missing | Use instead |
|---|---|
| Integer operations (`BitwiseAnd`, `ShiftLeft`, `PopCount`, ...) | a loop |
| Conversions (`ConvertChecked` and the others) | a loop |
| `FillGaussianNormalDistribution`, `FillUniformDistribution` | fill the array with `Random`'s `NextSingle` |
| `Round` with a number of digits or a `MidpointRounding` | |
| Constructors from arrays with several dimensions | an ordinary array and a shape |
| `GetPinnedHandle` | not needed: nothing moves in memory |

These behave a little differently:

| | Here | In .NET's package |
|---|---|---|
| `Tensor.Sum(t)` without `<float>` | Compiles | Needs the type argument |
| `Sin`, `Log`, `CosPi` and most other functions | Give what `MathF` gives for a single number | Can differ in the last digits |
| `ExpM1`, `Exp2M1`, `Exp10M1` | Calculated in `double` | `Exp(x) - 1`, which loses digits near 0 |
| The type's name in `ToString` | Only for simple types such as `Single`. Others show `T` | For every type |
| An error, such as shapes that don't fit | The same exception and message. It ends the program unless [`Catch.Run`](../../concepts/glossary.html#catch.run) catches it | An exception |

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

The examples come from `samples/TensorTypes.cs`, and the `TensorPrimitives` one from `samples/Tensors.cs`. The types are in zerocore. `scripts/tensor-type-fuzz` runs zerocore's tensors and .NET's package side by side on random tensors, and compares every result and every error.

The scoped examples come from `sdk/test/fixtures/temporarytensors/`.
Run them with `sdk/test/run.sh temporary_tensors` on macOS or
`sdk/test/linux.sh temporary_tensors` in Docker.

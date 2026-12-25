#nullable enable
using System;
using System.Buffers;
using System.Numerics.Tensors;

static class Program
{
    // docs:fill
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
    // docs:end

    // docs:show
    static void ShowTable(float[] values)
    {
        using var scope = Temporary.Open();
        nint[] shape = { 2, 3 };
        var table = Tensor.Create(values, shape);
        Console.WriteLine(table.ToString(shape));
    }
    // docs:end

    // docs:half
    static float HalfSum(Tensor<float> a, Tensor<float> row)
    {
        using var scope = Temporary.Open();
        var next = Tensor.Multiply(a + row, 0.5f);
        return Tensor.Sum<float>(next);
    }
    // docs:end

    // docs:views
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
    // docs:end

    // docs:product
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
    // docs:end

    // docs:join
    static float JoinedMean(Tensor<float> a, Tensor<float> row)
    {
        using var scope = Temporary.Open();
        var stacked = Tensor.Stack<float>(new[] { row, row });
        var joined = Tensor.Concatenate<float>(new[] { a, stacked });
        return Tensor.Average<float>(joined);
    }
    // docs:end

    static bool CheckMaximum(Tensor<float> a, Tensor<float> row)
    {
        using var scope = Temporary.Open();
        var stacked = Tensor.Stack<float>(new[] { row, row });
        var joined = Tensor.Concatenate<float>(new[] { a, stacked });
        return Tensor.Max<float>(joined) == 30 &&
            Tensor.IndexOfMax<float>(joined) == 8;
    }

    // docs:mask
    static void ClearNegatives(Tensor<float> a)
    {
        using var scope = Temporary.Open();
        ReadOnlyTensorSpan<bool> mask = Tensor.LessThan<float>(a, 0f);
        Tensor.FilteredUpdate<float>(a, mask, 0f);
    }
    // docs:end

    // docs:repeat
    static float Repeat(Tensor<float> a, Tensor<float> row)
    {
        float total = 0;
        for (int i = 0; i < 1000; i++)
            total += HalfSum(a, row);
        return total;
    }
    // docs:end

#if REJECT
    static Tensor<float>? saved;
    static string? text;

    static void BadSave(Tensor<float> a, Tensor<float> row)
    {
        using var scope = Temporary.Open();
        saved = a + row;
    }

    static Tensor<float> BadReturn(Tensor<float> a)
    {
        using var scope = Temporary.Open();
        return Tensor.Transpose(a);
    }

    static Tensor<bool> BadMask(Tensor<float> a)
    {
        using var scope = Temporary.Open();
        return Tensor.LessThan<float>(a, 0f);
    }

    static void BadText(Tensor<float> a, nint[] shape)
    {
        using var scope = Temporary.Open();
        text = a.ToString(shape);
    }

    static void BadOuter(Tensor<float>[] older, Tensor<float> row)
    {
        using var scope = Temporary.Open();
        older[0] = Tensor.Stack<float>(new[] { row, row });
    }

    static void BadType(Tensor<string> a)
    {
        using var scope = Temporary.Open();
        Tensor.Transpose(a);
    }

    static Tensor<float> BadWrap(float[] values, nint[] shape)
    {
        using var scope = Temporary.Open();
        return Tensor.Create(values, shape);
    }

    static Tensor<float> BadChoice(Tensor<float> a, bool scale, float factor)
    {
        using var scope = Temporary.Open();
        return scale ? Tensor.Multiply(a, factor) : a;
    }

    static void BadCached(Tensor<float> a)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(a.ToString(new nint[] { 3, 2 }));
    }

    static float BadLate(Tensor<float> a)
    {
        ReadOnlyTensorSpan<float> view;
        using (var scope = Temporary.Open())
            view = Tensor.Transpose(a);
        return Tensor.Sum<float>(view);
    }
#endif

    static int Main()
    {
        float[] stock = { 1, 2, 3, 4, 5, 6 };
        var a = Tensor.Create(stock, [2, 3]);
        var row = Tensor.Create(new float[] { 10, 20, 30 }, [3]);
        var y = Tensor.Create(new float[] { 1, 0, 0, 1, 2, 2 }, [3, 2]);
        float[] values = { -2, -0.5f, 0, 0.5f, 2, -1 };
        var h = Tensor.Create(values, [2, 3]);
        float[] sums = new float[9], products = new float[9];
        var left = Tensor.Create(sums, [3, 3]);
        var right = Tensor.Create(products, [3, 3]);
        long before = 0;
        for (int i = 0; i < 3; i++)
        {
            FillInputs(left.AsTensorSpan(), right.AsTensorSpan(), 3);
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                    if (sums[r * 3 + c] != r + c - 3 ||
                        products[r * 3 + c] != (r - 2) * (c - 1)) return 9;
            stock[1] = 2;
            stock[4] = 5;
            values[0] = -2;
            ShowTable(stock);
            if (ProductSum(a, y) != 48) return 1;
            if (ClearPears(a) != 7 || stock[1] != 0 || stock[4] != 0) return 2;
            if (JoinedMean(a, row) != 134f / 12) return 3;
            if (!CheckMaximum(a, row)) return 8;
            ClearNegatives(h);
            if (values[0] != 0 || values[3] != 0.5f || values[5] != 0) return 4;
            if (HalfSum(a, row) != 67) return 5;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (Repeat(a, row) != 67000) return 6;
        if (GC.GetTotalAllocatedBytes() != before) return 7;
        return 0;
    }
}

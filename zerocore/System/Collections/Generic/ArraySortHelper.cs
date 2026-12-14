// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// The introspective sort of .NET's ArraySortHelper, adapted: List<T>.Sort
// (and Array.Sort, when it comes) put items that compare equal in the same
// order as .NET does, which only the same algorithm gives (it isn't stable).
// Comparers are structs here, so sorting with a Comparison<T> allocates
// nothing. Differences: a comparer that throws isn't wrapped in
// InvalidOperationException ("Failed to compare two elements in the array."),
// since zerocore has no try/catch; a comparer whose answers contradict
// themselves gives some order instead of an exception.

#nullable enable annotations
namespace System.Collections.Generic
{
    internal interface ISortComparer<T>
    {
        int Compare(T x, T y);
    }

    internal readonly struct ComparerSort<T> : ISortComparer<T>
    {
        private readonly IComparer<T> _comparer;
        internal ComparerSort(IComparer<T> comparer) => _comparer = comparer;
        public int Compare(T x, T y) => _comparer.Compare(x, y);
    }

    internal readonly struct ComparisonSort<T> : ISortComparer<T>
    {
        private readonly Comparison<T> _comparison;
        internal ComparisonSort(Comparison<T> comparison) => _comparison = comparison;
        public int Compare(T x, T y) => _comparison(x, y);
    }

    internal static class ArraySortHelper
    {
        private const int IntrosortSizeThreshold = 16;

        // Sorts keys with comparer (null: Comparer<T>.Default, which puts the
        // NaNs of float and double first, as .NET does).
        internal static void Sort<T>(Span<T> keys, IComparer<T>? comparer)
        {
            if (comparer == null || ReferenceEquals(comparer, Comparer<T>.Default))
            {
                keys = keys.Slice(MoveNaNsToFront(keys));
                comparer = Comparer<T>.Default;
            }
            IntrospectiveSort(keys, new ComparerSort<T>(comparer));
        }

        internal static void Sort<T>(Span<T> keys, Comparison<T> comparison) =>
            IntrospectiveSort(keys, new ComparisonSort<T>(comparison));

        // The NaNs of a float or double span moved to its front: how many.
        private static int MoveNaNsToFront<T>(Span<T> keys)
        {
            int left = 0;
            if (typeof(T) == typeof(double))
            {
                Span<double> d = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref System.Runtime.CompilerServices.Unsafe.As<T, double>(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(keys)), keys.Length);
                for (int i = 0; i < d.Length; i++)
                {
                    if (double.IsNaN(d[i]))
                    {
                        double t = d[left];
                        d[left] = d[i];
                        d[i] = t;
                        left++;
                    }
                }
            }
            else if (typeof(T) == typeof(float))
            {
                Span<float> f = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref System.Runtime.CompilerServices.Unsafe.As<T, float>(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(keys)), keys.Length);
                for (int i = 0; i < f.Length; i++)
                {
                    if (float.IsNaN(f[i]))
                    {
                        float t = f[left];
                        f[left] = f[i];
                        f[i] = t;
                        left++;
                    }
                }
            }
            return left;
        }

        internal static void IntrospectiveSort<T, TComparer>(Span<T> keys, TComparer comparer)
            where TComparer : ISortComparer<T>
        {
            if (keys.Length > 1)
                IntroSort(keys, 2 * (Log2((uint)keys.Length) + 1), comparer);
        }

        internal static int Log2(uint value)
        {
            int log = 0;
            while ((value >>= 1) != 0)
                log++;
            return log;
        }

        private static void IntroSort<T, TComparer>(Span<T> keys, int depthLimit, TComparer comparer)
            where TComparer : ISortComparer<T>
        {
            int partitionSize = keys.Length;
            while (partitionSize > 1)
            {
                if (partitionSize <= IntrosortSizeThreshold)
                {
                    if (partitionSize == 2)
                    {
                        SwapIfGreater(keys, comparer, 0, 1);
                        return;
                    }
                    if (partitionSize == 3)
                    {
                        SwapIfGreater(keys, comparer, 0, 1);
                        SwapIfGreater(keys, comparer, 0, 2);
                        SwapIfGreater(keys, comparer, 1, 2);
                        return;
                    }
                    InsertionSort(keys.Slice(0, partitionSize), comparer);
                    return;
                }

                if (depthLimit == 0)
                {
                    HeapSort(keys.Slice(0, partitionSize), comparer);
                    return;
                }
                depthLimit--;

                int p = PickPivotAndPartition(keys.Slice(0, partitionSize), comparer);
                IntroSort(keys.Slice(p + 1, partitionSize - (p + 1)), depthLimit, comparer);
                partitionSize = p;
            }
        }

        private static void SwapIfGreater<T, TComparer>(Span<T> keys, TComparer comparer, int i, int j)
            where TComparer : ISortComparer<T>
        {
            if (comparer.Compare(keys[i], keys[j]) > 0)
            {
                T key = keys[i];
                keys[i] = keys[j];
                keys[j] = key;
            }
        }

        private static void Swap<T>(Span<T> a, int i, int j)
        {
            T t = a[i];
            a[i] = a[j];
            a[j] = t;
        }

        private static int PickPivotAndPartition<T, TComparer>(Span<T> keys, TComparer comparer)
            where TComparer : ISortComparer<T>
        {
            int hi = keys.Length - 1;

            // Median of three.
            int middle = hi >> 1;
            SwapIfGreater(keys, comparer, 0, middle);
            SwapIfGreater(keys, comparer, 0, hi);
            SwapIfGreater(keys, comparer, middle, hi);

            T pivot = keys[middle];
            Swap(keys, middle, hi - 1);
            int left = 0, right = hi - 1;

            while (left < right)
            {
                while (comparer.Compare(keys[++left], pivot) < 0) { }
                while (comparer.Compare(pivot, keys[--right]) < 0) { }

                if (left >= right)
                    break;
                Swap(keys, left, right);
            }

            if (left != hi - 1)
                Swap(keys, left, hi - 1);
            return left;
        }

        private static void HeapSort<T, TComparer>(Span<T> keys, TComparer comparer)
            where TComparer : ISortComparer<T>
        {
            int n = keys.Length;
            for (int i = n >> 1; i >= 1; i--)
                DownHeap(keys, i, n, comparer);

            for (int i = n; i > 1; i--)
            {
                Swap(keys, 0, i - 1);
                DownHeap(keys, 1, i - 1, comparer);
            }
        }

        private static void DownHeap<T, TComparer>(Span<T> keys, int i, int n, TComparer comparer)
            where TComparer : ISortComparer<T>
        {
            T d = keys[i - 1];
            while (i <= n >> 1)
            {
                int child = 2 * i;
                if (child < n && comparer.Compare(keys[child - 1], keys[child]) < 0)
                    child++;
                if (!(comparer.Compare(d, keys[child - 1]) < 0))
                    break;
                keys[i - 1] = keys[child - 1];
                i = child;
            }
            keys[i - 1] = d;
        }

        private static void InsertionSort<T, TComparer>(Span<T> keys, TComparer comparer)
            where TComparer : ISortComparer<T>
        {
            for (int i = 0; i < keys.Length - 1; i++)
            {
                T t = keys[i + 1];
                int j = i;
                while (j >= 0 && comparer.Compare(t, keys[j]) < 0)
                {
                    keys[j + 1] = keys[j];
                    j--;
                }
                keys[j + 1] = t;
            }
        }
    }
}

using System.Runtime.InteropServices;

namespace System.Numerics.Tensors
{
    // TensorPrimitives' searches over a tensor's elements, apart from the
    // span code so that scripts/tensor-fuzz can build TensorPrimitives.cs
    // into a .NET program without zerocore's tensor types.
    public static unsafe partial class TensorPrimitives
    {
        // IndexOfMax and the others on a tensor (Tensor.IndexOfMax): the same
        // search over its elements in order, so a strided tensor gives the
        // index a dense copy of it would. which: 0 Max, 1 MaxMagnitude, 2 Min,
        // 3 MinMagnitude.
        internal static nint IndexOf(in ReadOnlyTensorSpan<float> x, int which)
        {
            if (x.IsDense && x.FlattenedLength <= int.MaxValue)
            {
                ReadOnlySpan<float> span = MemoryMarshal.CreateReadOnlySpan(in x._reference, (int)x.FlattenedLength);
                return which == 0 ? IndexOfMax(span) : which == 1 ? IndexOfMaxMagnitude(span) : which == 2 ? IndexOfMin(span) : IndexOfMinMagnitude(span);
            }
            return which == 0 ? IndexOf<MaxOperator>(x) : which == 1 ? IndexOf<MaxMagnitudeOperator>(x)
                : which == 2 ? IndexOf<MinOperator>(x) : IndexOf<MinMagnitudeOperator>(x);
        }

        private static nint IndexOf<TOp>(in ReadOnlyTensorSpan<float> x) where TOp : IBinary
        {
            ReadOnlyTensorSpan<float>.Enumerator e = x.GetEnumerator();
            if (!e.MoveNext())
                return -1;
            float result = e.Current;
            nint index = 0;
            for (nint i = 1; !float.IsNaN(result) && e.MoveNext(); i++)
            {
                float next = TOp.Invoke(result, e.Current);
                if (!next.Equals(result) || (next == 0 && float.IsNegative(next) != float.IsNegative(result)))
                {
                    result = next;
                    index = i;
                }
            }
            return index;
        }
    }
}

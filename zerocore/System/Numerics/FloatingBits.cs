namespace System.Numerics;

// Raw binary16, binary32 and binary64. Keep NaN payloads and signed zeros
// intact when examining a value or moving to its neighbour.
internal readonly struct FloatingBits
{
    internal static FloatingBits Binary16 => new FloatingBits(10, 15);
    internal static FloatingBits Binary32 => new FloatingBits(23, 127);
    internal static FloatingBits Binary64 => new FloatingBits(52, 1023);

    private readonly int _fraction, _bias;
    private FloatingBits(int fraction, int bias) { _fraction = fraction; _bias = bias; }
    private ulong Unit => 1UL << _fraction;
    private ulong Infinity => (ulong)(2 * _bias + 1) << _fraction;
    private ulong Sign => Infinity + Unit;

    internal int Exponent(ulong bits) => (int)((bits & Infinity) >> _fraction) - _bias;
    internal ulong Significand(ulong bits) =>
        (bits & (Unit - 1)) | ((bits & Infinity) == 0 ? 0 : Unit);

    internal static int ExponentLength(int exponent) => exponent < 0
        ? 33 - BitOperations.LeadingZeroCount((uint)~exponent)
        : 32 - BitOperations.LeadingZeroCount((uint)exponent);

    internal int ILogB(ulong bits)
    {
        ulong magnitude = bits & (Sign - 1);
        if (magnitude == 0) return int.MinValue;
        if (magnitude >= Infinity) return int.MaxValue;
        return magnitude >= Unit ? Exponent(bits) :
            1 - _bias - _fraction + BitOperations.Log2(magnitude);
    }

    internal bool PreferMagnitude(ulong x, ulong y, bool max, bool number) =>
        NumberBounds.PreferFloat(x, y, Sign, Infinity, max, number);

    // .NET widens Half for Min/MaxMagnitude, quieting a signaling NaN.
    // The Number variants select the original operand without widening.
    internal static ushort HalfMagnitude(ushort x, ushort y, bool max, bool number)
    {
        ushort result = Binary16.PreferMagnitude(x, y, max, number) ? x : y;
        if (!number && (result & 0x7FFF) > 0x7C00) result |= 0x0200;
        return result;
    }

    internal ulong Step(ulong bits, bool up) =>
        NumberBounds.FloatStep(bits, Sign, Infinity, up);

    internal ulong ScaleB(ulong bits, int n)
    {
        ulong magnitude = bits & (Sign - 1);
        if (magnitude == 0 || magnitude >= Infinity) return bits;
        // Clamp before adding to avoid overflow even for int.MinValue.
        int exponent = ILogB(bits) + Math.Clamp(n, -4096, 4096);
        ulong significand = Significand(bits);
        ulong high = significand << (62 - BitOperations.Log2(significand));
        return Pack(bits & Sign, exponent, high, 0);
    }

    // The leading one is at bit 62 of high. Keep low until the final
    // rounding, including when the rounded result becomes subnormal.
    private ulong Pack(ulong sign, int exponent, ulong high, ulong low)
    {
        if (exponent > _bias) return sign | Infinity;
        int extra = Math.Max(0, 1 - _bias - exponent);
        if (extra > _fraction + 1) return sign;
        int drop = 62 - _fraction + extra;
        ulong half = 1UL << (drop - 1);
        ulong retained = high >> drop;
        if ((high & half) != 0 && ((high & (half - 1)) | low | (retained & 1)) != 0)
            retained++;
        // The implicit one supplies one exponent unit, including a carry.
        ulong scale = (ulong)Math.Max(0, exponent + _bias - 1) << _fraction;
        return sign | (scale + retained);
    }

    // A product has at most 106 significant bits. Two words leave room
    // for alignment, a carry, and cancellation without heap allocation.
    private struct Wide
    {
        internal ulong High, Low;

        internal Wide(ulong x, ulong y)
        {
            ulong lo = (ulong)(uint)x * (uint)y;
            ulong middle = (x >> 32) * (uint)y + (y >> 32) * (uint)x + (lo >> 32);
            Low = (middle << 32) | (uint)lo;
            High = (x >> 32) * (y >> 32) + (middle >> 32);
        }

        // Return the exponent of the leading bit before normalization.
        internal int Normalize(int exponent)
        {
            if (High == 0) { High = Low; Low = 0; exponent -= 64; }
            int shift = BitOperations.LeadingZeroCount(High) - 1;
            if (shift < 0) ShiftRight(1);
            else if (shift > 0)
            {
                High = (High << shift) | (Low >> (64 - shift));
                Low <<= shift;
            }
            return exponent + 126 - shift;
        }

        // The low bit records whether any nonzero bit was discarded.
        internal void ShiftRight(int distance)
        {
            if (distance == 0) return;
            if (distance >= 128) { Low = 1; High = 0; return; }
            if (distance >= 64)
            {
                ulong sticky = Low == 0 ? 0UL : 1UL;
                Low = (High >> (distance - 64)) | sticky;
                if (distance > 64 && (High << (128 - distance)) != 0) Low |= 1;
                High = 0;
                return;
            }
            ulong lost = Low << (64 - distance);
            Low = (Low >> distance) | (High << (64 - distance)) | (lost == 0 ? 0UL : 1UL);
            High >>= distance;
        }
    }

    internal ulong FusedMultiplyAdd(ulong x, ulong y, ulong z)
    {
        ulong mask = Sign - 1;
        ulong a = x & mask, b = y & mask, c = z & mask;
        ulong sign = (x ^ y) & Sign;
        ulong quiet = Unit >> 1;
        if (a > Infinity) return x | quiet;
        if (b > Infinity) return y | quiet;
        if (c > Infinity) return z | quiet;
        if (a == Infinity || b == Infinity)
        {
            if (a == 0 || b == 0 || (c == Infinity && (z & Sign) != sign))
                return Sign | Infinity | quiet;
            return sign | Infinity;
        }
        if (c == Infinity) return z;
        if (a == 0 || b == 0) return c == 0 ? sign & z : z;

        Wide product = new Wide(Significand(x), Significand(y));
        int min = 1 - _bias;
        int exponent = product.Normalize(Math.Max(min, Exponent(x)) +
            Math.Max(min, Exponent(y)) - 2 * _fraction);
        if (c == 0) return Pack(sign, exponent, product.High, product.Low);

        Wide add = new Wide(Significand(z), 1);
        int other = add.Normalize(Math.Max(min, Exponent(z)) - _fraction);
        bool subtract = sign != (z & Sign);
        if (other > exponent || (other == exponent && (add.High > product.High ||
            (add.High == product.High && add.Low > product.Low))))
        {
            (product, add) = (add, product);
            (exponent, other) = (other, exponent);
            sign = z & Sign;
        }
        add.ShiftRight(exponent - other);
        if (subtract)
        {
            product.High -= add.High + (product.Low < add.Low ? 1UL : 0);
            product.Low -= add.Low;
            if ((product.High | product.Low) == 0) return 0;
        }
        else
        {
            product.Low += add.Low;
            product.High += add.High + (product.Low < add.Low ? 1UL : 0);
        }
        exponent = product.Normalize(exponent - 126);
        return Pack(sign, exponent, product.High, product.Low);
    }
}

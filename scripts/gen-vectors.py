#!/usr/bin/env python3
"""Writes zerocore's Vector64, Vector128 and Vector256 (zerocore/Intrinsics/).

    python3 scripts/gen-vectors.py

The three types have the same API at three widths, so one template makes all
of them and keeps them alike. Each operation has .NET 11's name, signature and
[Intrinsic] mark, and a C# body:

- RyuJIT (bflat: Linux, macOS, Windows, Android, UEFI) replaces an [Intrinsic]
  call with its SIMD instruction when the target has one, and calls the body
  otherwise (Vector256 on arm64, or on x64 without -m x86-64-v3).
- NativeAOT-LLVM (WebAssembly, DOS, C64, microcontrollers) replaces nothing,
  so the body always runs.

The bodies work element by element (Vector64, Vector128) or half by half
(Vector256, as .NET does: each half is a Vector128 operation, which RyuJIT can
still replace). A body must never call its own method: the JIT treats a call
to itself as "must expand", and NativeAOT-LLVM turns that into a
PlatformNotSupportedException.

The per-element arithmetic is in Scalar<T> (VectorScalar.cs, also written by
this script): one branch per element type, which the compiler folds to the
one that applies. The test is `default(T) is int`, not `typeof(T) ==
typeof(int)`: the compiler folds a box and isinst for a value type, but
zerocore's Type doesn't mark == as an intrinsic (a Type isn't unique per type
there), so the typeof form would keep every branch: 2.5 KB for an int Add on
the C64.
"""

import os

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
OUT = os.path.join(ROOT, "zerocore", "Intrinsics")

# keyword, .NET name (for As<Name>), size in bytes (None: pointer-sized),
# signed, floating point, unsigned twin
TYPES = [
    ("byte", "Byte", 1, False, False, "byte"),
    ("sbyte", "SByte", 1, True, False, "byte"),
    ("short", "Int16", 2, True, False, "ushort"),
    ("ushort", "UInt16", 2, False, False, "ushort"),
    ("int", "Int32", 4, True, False, "uint"),
    ("uint", "UInt32", 4, False, False, "uint"),
    ("long", "Int64", 8, True, False, "ulong"),
    ("ulong", "UInt64", 8, False, False, "ulong"),
    ("nint", "NInt", None, True, False, "nuint"),
    ("nuint", "NUInt", None, False, False, "nuint"),
    ("float", "Single", 4, True, True, "uint"),
    ("double", "Double", 8, True, True, "ulong"),
]
INTEGERS = [t for t in TYPES if not t[4]]
FLOATS = [t for t in TYPES if t[4]]

HEADER = """// Written by scripts/gen-vectors.py: change that script, not this file.
"""

# ---------------------------------------------------------------- Scalar<T>


def scalar_method(sig, branches, fallback="throw new NotSupportedException();"):
    """branches: list of (type keyword, statement returning)."""
    lines = [f"        public static {sig}", "        {"]
    for t, stmt in branches:
        lines.append(f"            if (default(T) is {t}) {stmt}")
    lines.append(f"            {fallback}")
    lines.append("        }")
    return "\n".join(lines)


def mask(t):
    kw, _, size = t[0], t[1], t[2]
    if size is None:
        return "(Unsafe.SizeOf<nint>() * 8 - 1)"
    return str(size * 8 - 1)


def gen_scalar():
    out = []

    def un(name, expr):
        # expr(t) -> C# expression of type t over a
        br = []
        for t in TYPES:
            e = expr(t)
            if e is not None:
                kw = t[0]
                br.append((kw, f"{{ {kw} a = From<{kw}>(value); return To(({kw})({e})); }}"))
        out.append(scalar_method(f"T {name}(T value)", br))

    def bi(name, expr, types=TYPES):
        br = []
        for t in types:
            e = expr(t)
            if e is not None:
                kw = t[0]
                br.append((kw, f"{{ {kw} a = From<{kw}>(left), b = From<{kw}>(right); return To(({kw})({e})); }}"))
        out.append(scalar_method(f"T {name}(T left, T right)", br))

    def pred(name, op):
        br = [(t[0], f"return From<{t[0]}>(left) {op} From<{t[0]}>(right);") for t in TYPES]
        out.append(scalar_method(f"bool {name}(T left, T right)", br))

    bi("Add", lambda t: "a + b")
    bi("Subtract", lambda t: "a - b")
    bi("Multiply", lambda t: "a * b")
    bi("Divide", lambda t: "a / b")
    # .NET's Min and Max: for float and double, IEEE 754:2019 minimum and
    # maximum (NaN wins, -0 is less than +0), as Math.Min and Math.Max.
    bi("Min", lambda t: ("MathF.Min(a, b)" if t[0] == "float" else "Math.Min(a, b)") if t[4] else "a < b ? a : b")
    bi("Max", lambda t: ("MathF.Max(a, b)" if t[0] == "float" else "Math.Max(a, b)") if t[4] else "a > b ? a : b")
    un("Negate", lambda t: "-a" if t[4] else "0 - a")
    un("Abs", lambda t: ("MathF.Abs(a)" if t[0] == "float" else "Math.Abs(a)") if t[4]
       else ("a < 0 ? 0 - a : a" if t[3] else "a"))
    # As .NET: the small integers through float, the others through double.
    un("Sqrt", lambda t: "MathF.Sqrt(a)" if t[0] in ("byte", "sbyte", "short", "ushort", "float") else "Math.Sqrt(a)")

    pred("Equals", "==")
    pred("LessThan", "<")
    pred("LessThanOrEqual", "<=")
    pred("GreaterThan", ">")
    pred("GreaterThanOrEqual", ">=")

    # Equals(object) and Equals(Vector128<T>): NaN equals NaN, as double.Equals.
    br = []
    for t in TYPES:
        kw = t[0]
        if t[4]:
            br.append((kw, f"{{ {kw} a = From<{kw}>(left), b = From<{kw}>(right); return a == b || ({kw}.IsNaN(a) && {kw}.IsNaN(b)); }}"))
        else:
            br.append((kw, f"return From<{kw}>(left) == From<{kw}>(right);"))
    out.append(scalar_method("bool ObjectEquals(T left, T right)", br))

    # Shifts: the count is masked to the element's width, as .NET does.
    # Floating-point elements shift their bits, as .NET does (int for float,
    # long for double).
    def shift(name, expr):
        br = []
        for t in INTEGERS:
            kw = t[0]
            br.append((kw, f"{{ {kw} a = From<{kw}>(value); int n = shiftCount & {mask(t)}; return To(({kw})({expr(t)})); }}"))
        for t, bits in ((("int", "Int32", 4, True, False, "uint"), 31), (("long", "Int64", 8, True, False, "ulong"), 63)):
            fkw = "float" if t[0] == "int" else "double"
            kw = t[0]
            br.append((fkw, f"{{ {kw} a = From<{kw}>(value); int n = shiftCount & {bits}; return To(({kw})({expr(t)})); }}"))
        out.append(scalar_method(f"T {name}(T value, int shiftCount)", br))

    shift("ShiftLeft", lambda t: "a << n")
    shift("ShiftRightArithmetic", lambda t: "a >> n")
    shift("ShiftRightLogical", lambda t: f"({t[5]})a >> n" if t[3] else "a >> n")

    # The sign bit, as bit 0 of a uint.
    br = []
    for t in TYPES:
        kw, size = t[0], t[2]
        if t[4]:
            u = t[5]
            br.append((kw, f"return (uint)(From<{u}>(value) >> {size * 8 - 1});"))
        else:
            br.append((kw, f"return (uint)(({t[5]})From<{kw}>(value) >> {mask(t)}) & 1;"))
    out.append(scalar_method("uint ExtractMostSignificantBit(T value)", br))

    # Every bit set: -1 for the integers, a NaN for float and double.
    br = []
    for t in TYPES:
        kw = t[0]
        if t[4]:
            u = t[5]
            br.append((kw, f"{{ {u} bits = {u}.MaxValue; return Unsafe.As<{u}, T>(ref bits); }}"))
        else:
            br.append((kw, f"return To(unchecked(({kw})(-1)));"))
    out.append(scalar_method("T AllBitsSet()", br))

    br = [(t[0], f"return To(({t[0]})1);") for t in TYPES]
    out.append(scalar_method("T One()", br))

    br = [(t[0], f"return To(({t[0]})value);") for t in TYPES]
    out.append(scalar_method("T FromInt32(int value)", br))

    # ToString of a vector: each element as .NET formats it, invariant culture.
    br = [(t[0], f"return From<{t[0]}>(value).ToString(\"G\", CultureInfo.InvariantCulture);") for t in TYPES]
    out.append(scalar_method("string ToString(T value)", br))

    br = [(t[0], "return true;") for t in TYPES]
    out.append(scalar_method("bool IsSupported()", br, "return false;"))

    # The check before a vector reads or writes its elements: an element type
    # .NET's vectors don't take (a 3-byte struct, a Guid) would give a wrong
    # Count and read or write past the vector. One expression, so it folds to
    # nothing for a supported T.
    supported = " || ".join(f"default(T) is {t[0]}" for t in TYPES)
    out.append(f"""        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ThrowIfUnsupported()
        {{{{
            if (!({supported}))
                ThrowUnsupported();
        }}}}

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ThrowUnsupported() => throw new NotSupportedException("Specified type is not supported");""".replace("{{", "{").replace("}}", "}"))

    body = "\n\n".join(out)
    return HEADER + f"""
using System.Globalization;
using System.Runtime.CompilerServices;

namespace System.Runtime.Intrinsics
{{
    // The arithmetic of one vector element, for the vector bodies that run
    // when the compiler has no instruction for an operation. Each method has a
    // branch for each element type .NET's vectors take (byte to double, nint
    // and nuint); the compiler keeps only the branch for T (`default(T) is
    // int` folds; see scripts/gen-vectors.py for why not typeof). Any other T
    // is NotSupportedException, as in .NET.
    internal static class Scalar<T> where T : struct
    {{
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static U From<U>(T value) => Unsafe.As<T, U>(ref value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static T To<U>(U value) => Unsafe.As<U, T>(ref value);

{body}
    }}

    // Float to integer, as .NET 9 and later convert vector elements on every
    // processor: NaN is 0, and a value out of range is the nearest end.
    internal static class VectorMath
    {{
        public static int ToInt32(float x)
            => float.IsNaN(x) ? 0 : x <= -2147483648f ? int.MinValue : x >= 2147483648f ? int.MaxValue : (int)x;

        public static uint ToUInt32(float x)
            => float.IsNaN(x) || x <= 0 ? 0 : x >= 4294967296f ? uint.MaxValue : (uint)x;

        public static long ToInt64(double x)
            => double.IsNaN(x) ? 0 : x <= -9223372036854775808.0 ? long.MinValue : x >= 9223372036854775808.0 ? long.MaxValue : (long)x;

        public static ulong ToUInt64(double x)
            => double.IsNaN(x) || x <= 0 ? 0 : x >= 18446744073709551616.0 ? ulong.MaxValue : (ulong)x;
    }}
}}
"""


# ---------------------------------------------------------------- vectors


class V:
    def __init__(self, bits):
        self.bits = bits
        self.bytes = bits // 8
        self.name = f"Vector{bits}"
        self.g = f"Vector{bits}<T>"
        self.halves = bits == 256
        self.half = {128: "Vector64", 256: "Vector128"}.get(bits)
        self.double = {64: "Vector128", 128: "Vector256"}.get(bits)

    def gt(self, t):
        return f"{self.name}<{t}>"

    def count(self, t):
        return None if t[2] is None else self.bytes // t[2]


def intr():
    return "        [Intrinsic]"


def gen_struct(v):
    n, g = v.name, v.g
    o = []
    if v.halves:
        fields = f"""        internal readonly Vector128<T> _lower;
        internal readonly Vector128<T> _upper;"""
    elif v.bits == 128:
        fields = """        internal readonly ulong _00;
        internal readonly ulong _01;"""
    else:
        fields = """        internal readonly ulong _00;"""

    def un_op(op, expr_elem, half_expr):
        if v.halves:
            return f"""{intr()}
        public static {g} operator {op}({g} vector) => {n}.Combine({half_expr("vector._lower")}, {half_expr("vector._upper")});"""
        return f"""{intr()}
        public static {g} operator {op}({g} vector)
        {{
            Unsafe.SkipInit(out {g} result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, {expr_elem("vector.GetElementUnsafe(i)")});
            return result;
        }}"""

    def bin_op(op, scalar, lt=g, rt=g):
        # lt/rt: the operand types (the vector, or T for a scalar operand)
        le = "left.GetElementUnsafe(i)" if lt == g else "left"
        re = "right.GetElementUnsafe(i)" if rt == g else "right"
        if v.halves:
            lh = lambda h: f"left.{h}" if lt == g else "left"
            rh = lambda h: f"right.{h}" if rt == g else "right"
            return f"""{intr()}
        public static {g} operator {op}({lt} left, {rt} right) => {n}.Combine({lh("_lower")} {op} {rh("_lower")}, {lh("_upper")} {op} {rh("_upper")});"""
        return f"""{intr()}
        public static {g} operator {op}({lt} left, {rt} right)
        {{
            Unsafe.SkipInit(out {g} result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.{scalar}({le}, {re}));
            return result;
        }}"""

    def bit_op(op):
        if v.halves:
            return f"""{intr()}
        public static {g} operator {op}({g} left, {g} right) => {n}.Combine(left._lower {op} right._lower, left._upper {op} right._upper);"""
        return f"""{intr()}
        public static {g} operator {op}({g} left, {g} right)
        {{
            Unsafe.SkipInit(out {g} result);
            for (int i = 0; i < {v.bytes // 8}; i++)
                {n}.Lane(ref result, i) = {n}.Lane(ref left, i) {op} {n}.Lane(ref right, i);
            return result;
        }}"""

    def shift_op(op, scalar):
        if v.halves:
            return f"""{intr()}
        public static {g} operator {op}({g} value, int shiftCount) => {n}.Combine(value._lower {op} shiftCount, value._upper {op} shiftCount);"""
        return f"""{intr()}
        public static {g} operator {op}({g} value, int shiftCount)
        {{
            Unsafe.SkipInit(out {g} result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.{scalar}(value.GetElementUnsafe(i), shiftCount));
            return result;
        }}"""

    o.append(f"""        public static int Count
        {{
            [Intrinsic]
            get
            {{
                Scalar<T>.ThrowIfUnsupported();
                return {v.bytes} / Unsafe.SizeOf<T>();
            }}
        }}

        public static {g} Zero
        {{
            [Intrinsic]
            get => default;
        }}

        public static {g} One
        {{
            [Intrinsic]
            get => {n}.Create(Scalar<T>.One());
        }}

        public static {g} AllBitsSet
        {{
            [Intrinsic]
            get => {n}.Create(Scalar<T>.AllBitsSet());
        }}

        // 0, 1, 2, ...
        public static {g} Indices
        {{
            [Intrinsic]
            get
            {{
                Unsafe.SkipInit(out {g} result);
                for (int i = 0; i < Count; i++)
                    result.SetElementUnsafe(i, Scalar<T>.FromInt32(i));
                return result;
            }}
        }}

        public static bool IsSupported
        {{
            [Intrinsic]
            get => Scalar<T>.IsSupported();
        }}

        public T this[int index] => this.GetElement(index);""")

    o.append(bin_op("+", "Add"))
    o.append(bin_op("-", "Subtract"))
    o.append(bin_op("*", "Multiply"))
    o.append(bin_op("*", "Multiply", g, "T"))
    o.append(bin_op("*", "Multiply", "T", g))
    o.append(bin_op("/", "Divide"))
    o.append(bin_op("/", "Divide", g, "T"))
    o.append(un_op("-", lambda e: f"Scalar<T>.Negate({e})", lambda h: f"-{h}"))
    o.append(f"""{intr()}
        public static {g} operator +({g} value) => value;""")
    o.append(bit_op("&"))
    o.append(bit_op("|"))
    o.append(bit_op("^"))
    if v.halves:
        o.append(f"""{intr()}
        public static {g} operator ~({g} vector) => {n}.Combine(~vector._lower, ~vector._upper);""")
    else:
        o.append(f"""{intr()}
        public static {g} operator ~({g} vector)
        {{
            Unsafe.SkipInit(out {g} result);
            for (int i = 0; i < {v.bytes // 8}; i++)
                {n}.Lane(ref result, i) = ~{n}.Lane(ref vector, i);
            return result;
        }}""")
    o.append(shift_op("<<", "ShiftLeft"))
    o.append(shift_op(">>", "ShiftRightArithmetic"))
    o.append(shift_op(">>>", "ShiftRightLogical"))

    if v.halves:
        o.append(f"""{intr()}
        public static bool operator ==({g} left, {g} right) => left._lower == right._lower && left._upper == right._upper;

{intr()}
        public static bool operator !=({g} left, {g} right) => left._lower != right._lower || left._upper != right._upper;

        public bool Equals({g} other) => _lower.Equals(other._lower) && _upper.Equals(other._upper);""")
    else:
        o.append(f"""{intr()}
        public static bool operator ==({g} left, {g} right)
        {{
            for (int i = 0; i < Count; i++)
            {{
                if (!Scalar<T>.Equals(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }}
            return true;
        }}

{intr()}
        public static bool operator !=({g} left, {g} right)
        {{
            for (int i = 0; i < Count; i++)
            {{
                if (!Scalar<T>.Equals(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }}
            return false;
        }}

        // Unlike ==, a NaN element equals a NaN element, as double.Equals.
        public bool Equals({g} other)
        {{
            for (int i = 0; i < Count; i++)
            {{
                if (!Scalar<T>.ObjectEquals(GetElementUnsafe(i), other.GetElementUnsafe(i)))
                    return false;
            }}
            return true;
        }}""")

    o.append(f"""        public override bool Equals(object? obj) => obj is {g} other && Equals(other);

        public override int GetHashCode()
        {{
            HashCode hash = default;
            for (int i = 0; i < Count; i++)
                hash.Add(this.GetElementUnsafe(i));
            return hash.ToHashCode();
        }}

        // "<1, 2, 3, 4>", in the invariant culture, as .NET.
        public override string ToString()
        {{
            string separator = NumberFormatInfo.InvariantInfo.NumberGroupSeparator;
            var s = new StringBuilder();
            s.Append('<');
            for (int i = 0; i < Count; i++)
            {{
                if (i > 0)
                {{
                    s.Append(separator);
                    s.Append(' ');
                }}
                s.Append(Scalar<T>.ToString(this.GetElementUnsafe(i)));
            }}
            s.Append('>');
            return s.ToString();
        }}""")

    if not v.halves:
        o.append(f"""        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal T GetElementUnsafe(int index)
        {{
            Scalar<T>.ThrowIfUnsupported();
            return Unsafe.Add(ref Unsafe.As<{g}, T>(ref Unsafe.AsRef(in this)), index);
        }}

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetElementUnsafe(int index, T value)
        {{
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.Add(ref Unsafe.As<{g}, T>(ref Unsafe.AsRef(in this)), index) = value;
        }}""")
    else:
        o.append(f"""        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal T GetElementUnsafe(int index)
        {{
            Scalar<T>.ThrowIfUnsupported();
            return Unsafe.Add(ref Unsafe.As<{g}, T>(ref Unsafe.AsRef(in this)), index);
        }}

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetElementUnsafe(int index, T value)
        {{
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.Add(ref Unsafe.As<{g}, T>(ref Unsafe.AsRef(in this)), index) = value;
        }}

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetLowerUnsafe(Vector128<T> value) => Unsafe.AsRef(in _lower) = value;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetUpperUnsafe(Vector128<T> value) => Unsafe.AsRef(in _upper) = value;""")

    members = "\n\n".join(o)
    iface = f" : IEquatable<{g}>"
    return f"""    [Intrinsic]
    public readonly struct {g}{iface} where T : struct
    {{
{fields}

{members}
    }}"""


def gen_static(v):
    n, g = v.name, v.g
    o = []
    W = "where T : struct"

    def unary(name, scalar, half=None, sig_t="T", generic=True, ret=None):
        tg = f"<{sig_t}>" if generic else ""
        vt = v.gt(sig_t)
        rt = ret or vt
        if v.halves:
            return f"""{intr()}
        public static {rt} {name}{tg}({vt} vector){" " + W if generic else ""}
            => Combine(Vector128.{name}(vector._lower), Vector128.{name}(vector._upper));"""
        return f"""{intr()}
        public static {rt} {name}{tg}({vt} vector){" " + W if generic else ""}
        {{
            Unsafe.SkipInit(out {rt} result);
            for (int i = 0; i < {vt}.Count; i++)
                result.SetElementUnsafe(i, {scalar("vector.GetElementUnsafe(i)")});
            return result;
        }}"""

    def compare(name, scalar):
        if v.halves:
            return f"""{intr()}
        public static {g} {name}<T>({g} left, {g} right) {W}
            => Combine(Vector128.{name}(left._lower, right._lower), Vector128.{name}(left._upper, right._upper));"""
        return f"""{intr()}
        public static {g} {name}<T>({g} left, {g} right) {W}
        {{
            Unsafe.SkipInit(out {g} result);
            for (int i = 0; i < {g}.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.{scalar}(left.GetElementUnsafe(i), right.GetElementUnsafe(i)) ? Scalar<T>.AllBitsSet() : default);
            return result;
        }}"""

    def all_any(name, scalar):
        if v.halves:
            return f"""{intr()}
        public static bool {name}All<T>({g} left, {g} right) {W}
            => Vector128.{name}All(left._lower, right._lower) && Vector128.{name}All(left._upper, right._upper);

{intr()}
        public static bool {name}Any<T>({g} left, {g} right) {W}
            => Vector128.{name}Any(left._lower, right._lower) || Vector128.{name}Any(left._upper, right._upper);"""
        return f"""{intr()}
        public static bool {name}All<T>({g} left, {g} right) {W}
        {{
            for (int i = 0; i < {g}.Count; i++)
            {{
                if (!Scalar<T>.{scalar}(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }}
            return true;
        }}

{intr()}
        public static bool {name}Any<T>({g} left, {g} right) {W}
        {{
            for (int i = 0; i < {g}.Count; i++)
            {{
                if (Scalar<T>.{scalar}(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }}
            return false;
        }}"""

    o.append(f"""        public static bool IsHardwareAccelerated
        {{
            [Intrinsic]
            get => false;
        }}""")

    # Reinterpreting casts.
    o.append(f"""{intr()}
        public static {v.gt("TTo")} As<TFrom, TTo>(this {v.gt("TFrom")} vector)
            where TFrom : struct
            where TTo : struct
        {{
            Scalar<TFrom>.ThrowIfUnsupported();
            Scalar<TTo>.ThrowIfUnsupported();
            return Unsafe.As<{v.gt("TFrom")}, {v.gt("TTo")}>(ref vector);
        }}""")
    for t in TYPES:
        o.append(f"""{intr()}
        public static {v.gt(t[0])} As{t[1]}<T>(this {g} vector) {W} => vector.As<T, {t[0]}>();""")

    # Create: every element the same.
    o.append(f"""{intr()}
        public static {g} Create<T>(T value) {W}
        {{""" + (f"""
            Vector128<T> half = Vector128.Create(value);
            return Combine(half, half);
        }}""" if v.halves else f"""
            Unsafe.SkipInit(out {g} result);
            for (int i = 0; i < {g}.Count; i++)
                result.SetElementUnsafe(i, value);
            return result;
        }}"""))
    for t in TYPES:
        o.append(f"""{intr()}
        public static {v.gt(t[0])} Create({t[0]} value) => Create<{t[0]}>(value);""")

    # Create: one value for each element.
    for t in TYPES:
        c = v.count(t)
        if c is None or c < 2:
            continue
        kw = t[0]
        params = ", ".join(f"{kw} e{i}" for i in range(c))
        if v.halves:
            h = c // 2
            lo = ", ".join(f"e{i}" for i in range(h))
            hi = ", ".join(f"e{i}" for i in range(h, c))
            body = f" => Combine(Vector128.Create({lo}), Vector128.Create({hi}));"
            o.append(f"""{intr()}
        public static {v.gt(kw)} Create({params})
           {body}""")
        else:
            sets = "\n".join(f"            result.SetElementUnsafe({i}, e{i});" for i in range(c))
            o.append(f"""{intr()}
        public static {v.gt(kw)} Create({params})
        {{
            Unsafe.SkipInit(out {v.gt(kw)} result);
{sets}
            return result;
        }}""")

    # Create from halves.
    if v.half:
        for t in TYPES:
            kw = t[0]
            o.append(f"""        public static {v.gt(kw)} Create({v.half}<{kw}> lower, {v.half}<{kw}> upper) => Combine(lower, upper);""")
        o.append(f"""        public static {g} Create<T>({v.half}<T> lower, {v.half}<T> upper) {W} => Combine(lower, upper);

        // The value in each half.
        public static {g} Create<T>({v.half}<T> value) {W} => Combine(value, value);""")
        if v.halves:
            o.append(f"""        // The value in each quarter.
        public static {g} Create<T>(Vector64<T> value) {W}
        {{
            Vector128<T> half = Vector128.Create(value);
            return Combine(half, half);
        }}""")
        o.append(f"""        internal static {g} Combine<T>({v.half}<T> lower, {v.half}<T> upper) {W}
        {{
            Unsafe.SkipInit(out {g} result);
            Unsafe.As<{g}, {v.half}<T>>(ref result) = lower;
            Unsafe.Add(ref Unsafe.As<{g}, {v.half}<T>>(ref result), 1) = upper;
            return result;
        }}""")

    # Create from memory.
    o.append(f"""        public static {g} Create<T>(ReadOnlySpan<T> values) {W}
        {{
            if (values.Length < {g}.Count)
                throw new ArgumentOutOfRangeException(nameof(values));
            return LoadUnsafe(ref MemoryMarshal.GetReference(values));
        }}

        public static {g} Create<T>(T[] values) {W}
        {{
            if (values.Length < {g}.Count)
                throw new ArgumentOutOfRangeException(nameof(values));
            return LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(values));
        }}

        public static {g} Create<T>(T[] values, int index) {W}
        {{
            if (index < 0 || values.Length - index < {g}.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(values), (nuint)index);
        }}""")

    # CreateScalar: element 0, the rest zero. CreateScalarUnsafe: the rest unset.
    o.append(f"""{intr()}
        public static {g} CreateScalar<T>(T value) {W}
        {{
            {g} result = default;
            result.SetElementUnsafe(0, value);
            return result;
        }}

{intr()}
        public static {g} CreateScalarUnsafe<T>(T value) {W}
        {{
            Unsafe.SkipInit(out {g} result);
            result.SetElementUnsafe(0, value);
            return result;
        }}""")
    for t in TYPES:
        kw = t[0]
        o.append(f"""{intr()}
        public static {v.gt(kw)} CreateScalar({kw} value) => CreateScalar<{kw}>(value);

{intr()}
        public static {v.gt(kw)} CreateScalarUnsafe({kw} value) => CreateScalarUnsafe<{kw}>(value);""")

    # Elements and halves.
    o.append(f"""{intr()}
        public static T GetElement<T>(this {g} vector, int index) {W}
        {{
            if ((uint)index >= (uint){g}.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return vector.GetElementUnsafe(index);
        }}

{intr()}
        public static {g} WithElement<T>(this {g} vector, int index, T value) {W}
        {{
            if ((uint)index >= (uint){g}.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            {g} result = vector;
            result.SetElementUnsafe(index, value);
            return result;
        }}

{intr()}
        public static T ToScalar<T>(this {g} vector) {W} => vector.GetElementUnsafe(0);""")
    if v.half:
        h = f"{v.half}<T>"
        o.append(f"""{intr()}
        public static {h} GetLower<T>(this {g} vector) {W}
            => Unsafe.As<{g}, {h}>(ref vector);

{intr()}
        public static {h} GetUpper<T>(this {g} vector) {W}
            => Unsafe.Add(ref Unsafe.As<{g}, {h}>(ref vector), 1);

{intr()}
        public static {g} WithLower<T>(this {g} vector, {h} value) {W}
            => Combine(value, vector.GetUpper());

{intr()}
        public static {g} WithUpper<T>(this {g} vector, {h} value) {W}
            => Combine(vector.GetLower(), value);""")
    if v.double:
        d = f"{v.double}<T>"
        o.append(f"""{intr()}
        public static {d} To{v.double}<T>(this {g} vector) {W}
            => {v.double}.Combine(vector, default({g}));

{intr()}
        public static {d} To{v.double}Unsafe<T>(this {g} vector) {W}
        {{
            Unsafe.SkipInit(out {d} result);
            Unsafe.As<{d}, {g}>(ref result) = vector;
            return result;
        }}""")

    # Arithmetic, as the operators.
    for name, op in [("Add", "+"), ("Subtract", "-"), ("Multiply", "*"), ("Divide", "/")]:
        o.append(f"""{intr()}
        public static {g} {name}<T>({g} left, {g} right) {W} => left {op} right;""")
    o.append(f"""{intr()}
        public static {g} Multiply<T>({g} left, T right) {W} => left * right;

{intr()}
        public static {g} Multiply<T>(T left, {g} right) {W} => left * right;

{intr()}
        public static {g} Divide<T>({g} left, T right) {W} => left / right;

{intr()}
        public static {g} Negate<T>({g} vector) {W} => -vector;

{intr()}
        public static {g} OnesComplement<T>({g} vector) {W} => ~vector;

{intr()}
        public static {g} BitwiseAnd<T>({g} left, {g} right) {W} => left & right;

{intr()}
        public static {g} BitwiseOr<T>({g} left, {g} right) {W} => left | right;

{intr()}
        public static {g} Xor<T>({g} left, {g} right) {W} => left ^ right;

{intr()}
        public static {g} AndNot<T>({g} left, {g} right) {W} => left & ~right;

{intr()}
        public static {g} ConditionalSelect<T>({g} condition, {g} left, {g} right) {W}
            => (left & condition) | (right & ~condition);""")

    o.append(unary("Abs", lambda e: f"Scalar<T>.Abs({e})"))
    o.append(unary("Sqrt", lambda e: f"Scalar<T>.Sqrt({e})"))

    for name in ["Min", "Max"]:
        if v.halves:
            o.append(f"""{intr()}
        public static {g} {name}<T>({g} left, {g} right) {W}
            => Combine(Vector128.{name}(left._lower, right._lower), Vector128.{name}(left._upper, right._upper));""")
        else:
            o.append(f"""{intr()}
        public static {g} {name}<T>({g} left, {g} right) {W}
        {{
            Unsafe.SkipInit(out {g} result);
            for (int i = 0; i < {g}.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.{name}(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }}""")

    # Rounding, for float and double only.
    for name, f32, f64 in [("Floor", "MathF.Floor", "Math.Floor"), ("Ceiling", "MathF.Ceiling", "Math.Ceiling"),
                           ("Round", "MathF.Round", "Math.Round"), ("Truncate", "MathF.Truncate", "Math.Truncate")]:
        for t, fn in [("float", f32), ("double", f64)]:
            o.append(unary(name, lambda e, fn=fn: f"{fn}({e})", sig_t=t, generic=False))
    for t in ["float", "double"]:
        vt = v.gt(t)
        if v.halves:
            o.append(f"""{intr()}
        public static {vt} Round({vt} vector, MidpointRounding mode)
            => Combine(Vector128.Round(vector._lower, mode), Vector128.Round(vector._upper, mode));""")
        else:
            # Rounding a float through double is exact: the result is a whole
            # number, which a float holds whenever the input could need it.
            fn = "(float)Math.Round((double)vector.GetElementUnsafe(i), mode)" if t == "float" else "Math.Round(vector.GetElementUnsafe(i), mode)"
            o.append(f"""{intr()}
        public static {vt} Round({vt} vector, MidpointRounding mode)
        {{
            Unsafe.SkipInit(out {vt} result);
            for (int i = 0; i < {vt}.Count; i++)
                result.SetElementUnsafe(i, {fn});
            return result;
        }}""")

    # Comparisons: each element all ones (true) or zero (false).
    for name in ["Equals", "LessThan", "LessThanOrEqual", "GreaterThan", "GreaterThanOrEqual"]:
        o.append(compare(name, name))
        o.append(all_any(name, name))

    # Shifts, under .NET's per-type names.
    for name, types in [("ShiftLeft", INTEGERS), ("ShiftRightLogical", INTEGERS),
                        ("ShiftRightArithmetic", [t for t in INTEGERS if t[3]])]:
        op = {"ShiftLeft": "<<", "ShiftRightLogical": ">>>", "ShiftRightArithmetic": ">>"}[name]
        for t in types:
            vt = v.gt(t[0])
            o.append(f"""{intr()}
        public static {vt} {name}({vt} vector, int shiftCount) => vector {op} shiftCount;""")

    # Conversions. Float to integer saturates, and NaN is 0, as .NET 9 and
    # later do on every processor.
    convs = [
        ("ConvertToDouble", "long", "double", "(double){e}"),
        ("ConvertToDouble", "ulong", "double", "(double){e}"),
        ("ConvertToSingle", "int", "float", "(float){e}"),
        ("ConvertToSingle", "uint", "float", "(float){e}"),
        ("ConvertToInt32", "float", "int", "VectorMath.ToInt32({e})"),
        ("ConvertToUInt32", "float", "uint", "VectorMath.ToUInt32({e})"),
        ("ConvertToInt64", "double", "long", "VectorMath.ToInt64({e})"),
        ("ConvertToUInt64", "double", "ulong", "VectorMath.ToUInt64({e})"),
    ]
    for name, src, dst, expr in convs:
        if v.bits == 64 and (src in ("long", "ulong", "double") or dst in ("long", "ulong", "double")):
            continue  # .NET's Vector64 has no 64-bit conversions
        vs, vd = v.gt(src), v.gt(dst)
        if v.halves:
            o.append(f"""{intr()}
        public static {vd} {name}({vs} vector)
            => Combine(Vector128.{name}(vector._lower), Vector128.{name}(vector._upper));""")
        else:
            o.append(f"""{intr()}
        public static {vd} {name}({vs} vector)
        {{
            Unsafe.SkipInit(out {vd} result);
            for (int i = 0; i < {vs}.Count; i++)
                result.SetElementUnsafe(i, {expr.format(e="vector.GetElementUnsafe(i)")});
            return result;
        }}""")

    # Reductions.
    if v.halves:
        o.append(f"""{intr()}
        public static T Sum<T>({g} vector) {W}
            => Scalar<T>.Add(Vector128.Sum(vector._lower), Vector128.Sum(vector._upper));

{intr()}
        public static T Dot<T>({g} left, {g} right) {W}
            => Scalar<T>.Add(Vector128.Dot(left._lower, right._lower), Vector128.Dot(left._upper, right._upper));

{intr()}
        public static uint ExtractMostSignificantBits<T>(this {g} vector) {W}
            => Vector128.ExtractMostSignificantBits(vector._lower)
               | (Vector128.ExtractMostSignificantBits(vector._upper) << Vector128<T>.Count);""")
    elif v.half:
        # As .NET: the sum of the two Vector64 sums (which is what x64's
        # instruction gives, so float sums agree on every processor), and Dot
        # as the Sum of the products.
        o.append(f"""{intr()}
        public static T Sum<T>({g} vector) {W}
            => Scalar<T>.Add(Vector64.Sum(vector.GetLower()), Vector64.Sum(vector.GetUpper()));

{intr()}
        public static T Dot<T>({g} left, {g} right) {W} => Sum(left * right);

{intr()}
        public static uint ExtractMostSignificantBits<T>(this {g} vector) {W}
        {{
            uint bits = 0;
            for (int i = 0; i < {g}.Count; i++)
                bits |= Scalar<T>.ExtractMostSignificantBit(vector.GetElementUnsafe(i)) << i;
            return bits;
        }}""")
    else:
        o.append(f"""{intr()}
        public static T Sum<T>({g} vector) {W}
        {{
            T sum = default;
            for (int i = 0; i < {g}.Count; i++)
                sum = Scalar<T>.Add(sum, vector.GetElementUnsafe(i));
            return sum;
        }}

{intr()}
        public static T Dot<T>({g} left, {g} right) {W}
        {{
            T sum = default;
            for (int i = 0; i < {g}.Count; i++)
                sum = Scalar<T>.Add(sum, Scalar<T>.Multiply(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return sum;
        }}

{intr()}
        public static uint ExtractMostSignificantBits<T>(this {g} vector) {W}
        {{
            uint bits = 0;
            for (int i = 0; i < {g}.Count; i++)
                bits |= Scalar<T>.ExtractMostSignificantBit(vector.GetElementUnsafe(i)) << i;
            return bits;
        }}""")

    # Memory.
    o.append(f"""#pragma warning disable CS8500 // a pointer to T, which may be any struct, as in .NET
{intr()}
        public static unsafe {g} Load<T>(T* source) {W} => LoadUnsafe(ref *source);

{intr()}
        public static unsafe void Store<T>(this {g} source, T* destination) {W} => source.StoreUnsafe(ref *destination);
#pragma warning restore CS8500

{intr()}
        public static {g} LoadUnsafe<T>(ref readonly T source) {W}
        {{
            Scalar<T>.ThrowIfUnsupported();
            return Unsafe.ReadUnaligned<{g}>(in Unsafe.As<T, byte>(ref Unsafe.AsRef(in source)));
        }}

{intr()}
        public static {g} LoadUnsafe<T>(ref readonly T source, nuint elementOffset) {W}
        {{
            Scalar<T>.ThrowIfUnsupported();
            return Unsafe.ReadUnaligned<{g}>(in Unsafe.As<T, byte>(ref Unsafe.Add(ref Unsafe.AsRef(in source), (nint)elementOffset)));
        }}

{intr()}
        public static void StoreUnsafe<T>(this {g} source, ref T destination) {W}
        {{
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.WriteUnaligned(ref Unsafe.As<T, byte>(ref destination), source);
        }}

{intr()}
        public static void StoreUnsafe<T>(this {g} source, ref T destination, nuint elementOffset) {W}
        {{
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.WriteUnaligned(ref Unsafe.As<T, byte>(ref Unsafe.Add(ref destination, (nint)elementOffset)), source);
        }}

        public static void CopyTo<T>(this {g} vector, T[] destination) {W}
        {{
            if (destination.Length < {g}.Count)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            vector.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(destination));
        }}

        public static void CopyTo<T>(this {g} vector, T[] destination, int startIndex) {W}
        {{
            if ((uint)startIndex >= (uint)destination.Length)
                throw new ArgumentOutOfRangeException(nameof(startIndex));
            if (destination.Length - startIndex < {g}.Count)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            vector.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(destination), (nuint)startIndex);
        }}

        public static void CopyTo<T>(this {g} vector, Span<T> destination) {W}
        {{
            if (destination.Length < {g}.Count)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            vector.StoreUnsafe(ref MemoryMarshal.GetReference(destination));
        }}

        public static bool TryCopyTo<T>(this {g} vector, Span<T> destination) {W}
        {{
            if (destination.Length < {g}.Count)
                return false;
            vector.StoreUnsafe(ref MemoryMarshal.GetReference(destination));
            return true;
        }}""")

    if not v.halves:
        o.append(f"""        // Lane i of the vector as a ulong, for the bitwise operators.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref ulong Lane<T>(ref {g} vector, int i) {W}
            => ref Unsafe.Add(ref Unsafe.As<{g}, ulong>(ref vector), i);""")

    members = "\n\n".join(o)
    return f"""    public static class {n}
    {{
{members}
    }}"""


def gen_vector(v):
    return HEADER + f"""
#nullable enable annotations
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace System.Runtime.Intrinsics
{{
{gen_struct(v)}

{gen_static(v)}
}}
"""


def main():
    files = {
        "VectorScalar.cs": gen_scalar(),
        "Vector64.cs": gen_vector(V(64)),
        "Vector128.cs": gen_vector(V(128)),
        "Vector256.cs": gen_vector(V(256)),
    }
    for name, text in files.items():
        with open(os.path.join(OUT, name), "w") as f:
            f.write(text)
        print(f"{name}: {text.count(chr(10))} lines")


if __name__ == "__main__":
    main()

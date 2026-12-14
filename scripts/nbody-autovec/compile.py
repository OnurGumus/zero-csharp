"""Specialize the NBody scalar loop from the project's NativeAOT-LLVM bitcode."""

import argparse
from pathlib import Path
import re
import subprocess

OUT = Path("bin/nbody-autovec")
OBJ = Path("bin/wasm/obj/NBody")
PROGRAM = "NBody_NBodySample_Program__"
THROW = "S_P_CoreLib_Internal_Runtime_CompilerHelpers_ThrowHelpers__ThrowNullReferenceException"
SCALAR = ["-fno-vectorize", "-fno-slp-vectorize"]


def require(ok, message):
    if not ok:
        raise SystemExit(message)


def method(obj, result, symbol, signature):
    pattern = rf"^define {result} @{symbol}" + re.escape(signature) + r" \{\n(.*?)^\}"
    matches = []
    for path in obj.glob("NBody.*.bc"):
        if symbol.encode() in path.read_bytes():
            ir = subprocess.check_output(
                ["clang", "-Wno-override-module", "-S", "-emit-llvm", "-x", "ir", path, "-o", "-"],
                text=True)
            matches.extend(re.findall(pattern, ir, re.M | re.S))
    require(len(matches) == 1, f"Expected one definition of {symbol}{signature}")
    return matches[0]


def specialize(obj, out, kernel_name, body_type):
    # Discover the constant at the allocation site. The bridge checks the
    # runtime length independently, even for another caller of the same loop.
    source = method(obj, "ptr", PROGRAM + "SolarSystem", "(ptr %0)")
    lengths = re.findall(r'call ptr @RhpNewArrayFastAlign8\(ptr %\d+, ptr '
                         rf'@"__MethodTable___Array<{body_type}>", i32 (\d+)\)', source)
    require(len(lengths) == 1 and 1 < int(lengths[0]) <= 16, "Expected one small Body[] allocation")
    count = int(lengths[0])

    # Only retarget this leaf method. The 32-bit layout has an eight-byte
    # header and a payload of seven doubles per Body, with no object references.
    signature = "(ptr %0, ptr %1, i32 %2)"
    body = method(obj, "void", kernel_name, signature)
    require(re.findall(r"@([\w.]+)", body) == ["llvm.sqrt.f64", THROW, "RhpExceptionThrown"]
            and re.findall(r".*%0\b.*", body) == [f"  call void @{THROW}(ptr %0)"]
            and not re.search(r"\b(?:ptrtoint|alloca|atomic|volatile)\b|\bstore (?!double )"
                              r"|\bload (?!double,|i32,)|<\d+ x ", body),
            "Unsupported runtime dependency, memory access or vector in scalar loop")
    require(not re.search(r"\b(?:fast|contract|reassoc|afn|arcp)\b", body),
            "Expected strict floating-point operations")
    strides = re.findall(r"mul i32 %\d+, (\d+)", body)
    require(strides == ["56", "56"] and "getelementptr i8, ptr %1, i32 8\n" in body,
            "Unexpected Body[] layout")
    stride = int(strides[0])

    # No constant or vector operations are inserted into the loop. Tell
    # LLVM the array length is immutable so it can propagate the store from
    # the inlined caller across the writes to Body fields.
    length = (r"^  (%\d+) = getelementptr inbounds i8, ptr %1, i32 4\n"
              r"  %\d+ = load i32, ptr \1, align 4$")
    body, hits = re.subn(length, r"\g<0>, !invariant.load !0", body, flags=re.M)
    require(hits == 1, "Could not identify the array length load")
    kernel = f"define internal void @kernel{signature} alwaysinline {{\n{body}}}\n!0 = !{{}}\n"
    bridge = Path(__file__).with_name("bridge.ll").read_text()
    size = count * stride
    bridge = bridge.replace("COUNT", str(count)).replace("STRIDE", str(stride))
    bridge = bridge.replace("TOTAL", str(size + 8)).replace("BYTES", str(size))
    (out / "input.ll").write_text(kernel + bridge)
    print(f"Compiling {kernel_name} for {count} bodies of {stride} bytes")
    return count * (count - 1) // 2


def compile_kernel(obj, out, kernel_name, body_type):
    pairs = specialize(obj, out, kernel_name, body_type)
    clang = ["clang", "-Wno-override-module", "-mcpu=native", "-ffp-contract=off",
             "-O3", "-mllvm", "-unroll-threshold=2000", "-S"]
    # Finish unrolling and promoting fields before SLP chooses what to pair.
    first = out / "unrolled.ll"
    subprocess.run(clang + SCALAR + ["-emit-llvm", out / "input.ll", "-o", first], check=True)
    scalar = out / "scalar.ll"
    scalar.write_text(first.read_text().replace("@auto_vec(", "@no_vec("))
    for name, path, flags in [("unroll", scalar, SCALAR), ("auto", first, [])]:
        dest = out / (name + ".s")
        subprocess.run(clang + flags + [path, "-o", dest], check=True)
        asm = dest.read_text()
        require(not re.search(r"^\s*f(?:n?madd|n?msub|mla|mls)\b", asm, re.M),
                f"Unexpected floating-point contraction in {dest}")
        for op in ("fsqrt", "fdiv"):
            packed = len(re.findall(rf"^\s*{op}\.2d\s", asm, re.M))
            single = len(re.findall(rf"^\s*{op}\s+d", asm, re.M))
            print(f"{name:6} {op}   {packed} paired, {single} scalar")
            require(packed * 2 + single == pairs and bool(packed) == (name == "auto"),
                    f"Unexpected {op} instructions in {dest}. Inspect the assembly.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--fsharp", type=Path, metavar="DIR", help="F# bitcode directory")
    args = parser.parse_args()
    if args.fsharp:
        compile_kernel(args.fsharp, OUT / "fs", "NBodyFS_NBodySample_Kernel__advance",
                       "NBodyFS_NBodySample_Body")
    else:
        compile_kernel(OBJ, OUT, PROGRAM + "AdvanceScalar", "NBody_NBodySample_Program_Body")

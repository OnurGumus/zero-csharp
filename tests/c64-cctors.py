#!/usr/bin/env python3
"""Check generic constructor thunks and fat-pointer guards without ILC."""

import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parent.parent
TOOL = ROOT / "bin/tools/zero-bitcode/zero-bitcode.dll"
MOS = Path(os.environ["LLVM_MOS"])
WASM_CLANG = os.environ.get("WASM_CLANG", "clang")
FAT = "__fatpointer_Holder<String>___cctor"
DATA = f"""
@StringContext = global i32 0
@ObjectContext = global i32 0
@"{FAT}" = global <{{ ptr, ptr }}> <{{ ptr @Shared, ptr @StringContext }}>
@"__fatpointer_Holder<Object>___cctor" = global <{{ ptr, ptr }}>
    <{{ ptr @Shared, ptr @ObjectContext }}>
@StringCctor = global i32 add (i32 ptrtoint (ptr @"{FAT}" to i32), i32 -2147483648)
@ObjectCctor = global i32 add (i32 ptrtoint
    (ptr @"__fatpointer_Holder<Object>___cctor" to i32), i32 -2147483648)
@IntCctor = global ptr @Plain
declare void @Shared(ptr, ptr)
declare void @Plain(ptr)
"""
CODE = """
@Shadow = external global i8
@PlainRuns = global i32 0
define void @Shared(ptr %shadow, ptr %context) {
  %valid = icmp eq ptr %shadow, @Shadow
  %value = select i1 %valid, i32 5, i32 99
  store i32 %value, ptr %context
  ret void
}
define void @Plain(ptr %shadow) {
  store i32 7, ptr @PlainRuns
  ret void
}
"""
HARNESS = """
typedef unsigned long u32;
extern u32 StringCctor, ObjectCctor, IntCctor;
extern u32 StringContext, ObjectContext, PlainRuns;
char Shadow;
int main(void) {
    ((void (*)(void *))(unsigned short)StringCctor)(&Shadow);
    if (StringContext != 5 || ObjectContext != 0) return 1;
    ((void (*)(void *))(unsigned short)ObjectCctor)(&Shadow);
    ((void (*)(void *))(unsigned short)IntCctor)(&Shadow);
    return StringContext != 5 || ObjectContext != 5 || PlainRuns != 7;
}
"""


class ConstructorTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="zero-c64-cctors-")
        self.addCleanup(self.temporary.cleanup)
        self.work = Path(self.temporary.name)
        self.code = self.work / "sample.ll"
        self.code.write_text(CODE)
        self.data = self.work / "input.ll"
        self.output = self.work / "data"

    def run_command(self, *args):
        result = subprocess.run(
            [str(a) for a in args], stdout=subprocess.PIPE,
            stderr=subprocess.PIPE, text=True, timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        return result

    def compile_data(self, text):
        self.data.write_text(text)
        self.run_command(
            WASM_CLANG, "--target=wasm32", "-Wno-override-module",
            "-c", self.data, "-o", self.work / "sample.bc",
        )

    def convert(self):
        self.run_command("dotnet", TOOL, "wasm2mos",
                         self.work / "sample.bc", self.output, self.code)

    def link_failure(self, expected):
        self.run_command(
            MOS / "bin/clang", "--target=wasm32", "-Wno-override-module",
            "-c", "-emit-llvm", self.code, "-o", self.work / "sample.1.bc",
        )
        result = subprocess.run(
            ["dotnet", str(TOOL), "c64-link", str(self.work), "sample",
             str(self.work / "runtime.c"), str(self.work / "sample.prg"),
             "--llvm-mos", str(MOS)], capture_output=True, text=True, timeout=30,
        )
        self.assertNotEqual(result.returncode, 0)
        self.assertIn(expected, result.stderr)
        return result.stderr

    def test_thunks_pass_shadow_stack_and_distinct_contexts(self):
        self.compile_data(DATA)
        self.convert()
        assembly = self.output.with_suffix(".s").read_text()
        self.assertNotIn("2147483648", assembly)
        thunks = self.output.with_suffix(".ll")
        self.assertEqual(thunks.read_text().count("define void"), 2)
        rewritten = self.work / "mos"
        rewritten.mkdir()
        self.run_command("dotnet", TOOL, "ll2mos", rewritten, self.code)
        harness = self.work / "main.c"
        harness.write_text(HARNESS)
        program = self.work / "check"
        self.run_command(
            MOS / "bin/mos-sim-clang", "-Os", "-mlto-zp=0",
            "-Wno-override-module", rewritten / self.code.name, thunks,
            self.output.with_suffix(".s"), harness, "-o", program,
        )
        self.run_command(MOS / "bin/mos-sim", program)
        # A rebuild with no shared constructors must leave no stale thunks.
        self.compile_data("@IntCctor = global ptr @Plain\ndeclare void @Plain(ptr)\n")
        self.convert()
        self.assertFalse(thunks.exists())
        self.assertNotIn("__zero_cctor_", self.output.with_suffix(".s").read_text())

    def test_other_generic_calls_still_fail(self):
        self.compile_data(DATA + """
@"__fatpointer_Plain<String>__Equals" = global <{ ptr, ptr }>
    <{ ptr @Shared, ptr @StringContext }>
@Comparer = global i32 add (i32 ptrtoint
    (ptr @"__fatpointer_Plain<String>__Equals" to i32), i32 -2147483648)
""")
        self.link_failure("a tag a C64's 16-bit pointers lose")

    def test_signed_tag_relocations(self):
        self.compile_data(DATA)
        path = self.work / "sample.bc"
        data = path.read_bytes()
        # Equivalent signed LEB128 addends, as emitted by ILC's object writer.
        positive = b"\x80\x80\x80\x80\x08"
        negative = b"\x80\x80\x80\x80\x78"
        self.assertEqual(data.count(positive), 2)
        path.write_bytes(data.replace(positive, negative))
        self.convert()
        self.assertNotIn("2147483648", self.output.with_suffix(".s").read_text())
        self.assertEqual(self.output.with_suffix(".ll").read_text().count("define void"), 2)

    def test_unhandled_constructor_data_is_named(self):
        self.compile_data(DATA.replace(", i32 -2147483648", ", i32 0"))
        message = self.link_failure("generic type's static constructor")
        self.assertIn("[Comptime]", message)
        self.assertNotIn("IEquatable", message)

    def test_unhandled_constructor_code_is_named(self):
        self.compile_data(DATA)
        self.code.write_text(CODE + f"""
@"{FAT}" = external global [8 x i8]
define ptr @Address() {{
  ret ptr @"{FAT}"
}}
""")
        message = self.link_failure("generic type's static constructor")
        self.assertNotIn("virtual method instead", message)


if __name__ == "__main__":
    unittest.main()

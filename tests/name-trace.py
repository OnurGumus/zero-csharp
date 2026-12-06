#!/usr/bin/env python3
"""Exercise zero-bitcode's trace filter and run.sh's streaming wrapper."""

import os
from pathlib import Path
import selectors
import signal
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parent.parent
TOOL = ROOT / "bin/tools/zero-bitcode/zero-bitcode.dll"
ELF = """\
             VMA              LMA     Size Align Out     In      Symbol
          400100           400100      100     16 .text
          400120           400120       10     1                 S_P_CoreLib_System_Environment__FailFast
          400130           400130       10     1                 Example__Main
"""
COFF = """\
 Preferred load address is 0000000140000000
 0001:00000000 00000200H .text CODE
 0001:00000020 S_P_CoreLib_System_Environment__FailFast 0000000140000120 obj
 0001:00000030 Example__Main 0000000140000130 obj
"""
MACHO = """\
# Path: example
# Sections:
# Address Size Segment Section
0x100000100 0x00000200 __TEXT __text
# Symbols:
# Address Size File Name
0x100000120 0x00000010 [  1] _S_P_CoreLib_System_Environment__FailFast
0x100000130 0x00000010 [  1] _Example__Main
"""
TRACE = b"at +0x121 +0x131\r\n"
NAMED = b"   at Example__Main +0x1\n"


class NameTraceTests(unittest.TestCase):
    def test_map_formats_and_passthrough(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "sample.map"
            for contents in (ELF, COFF, MACHO):
                with self.subTest(format=contents[:16]):
                    path.write_text(contents)
                    data = b"\xff bytes\r\n" + TRACE + b"at +0x10000000000000000\nat +0x"
                    result = subprocess.run(
                        ["dotnet", str(TOOL), "name-trace", str(path)],
                        input=data, stdout=subprocess.PIPE, check=True,
                    )
                    self.assertEqual(result.stdout, b"\xff bytes\r\n" + NAMED +
                                     b"at +0x10000000000000000\nat +0x")
            path.write_text("not a map\n")
            result = subprocess.run(
                ["dotnet", str(TOOL), "name-trace", str(path)],
                input=TRACE, stdout=subprocess.PIPE, check=True,
            )
            self.assertEqual(result.stdout, TRACE)

    def test_run_streaming_and_interrupt(self):
        (ROOT / "bin/sym").mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix="zero-name-trace-") as directory:
            program = Path(directory) / "sample"
            program.write_text("""\
#!/usr/bin/env python3
import os, signal, sys
def interrupted(signum, frame):
    signal.signal(signal.SIGINT, signal.SIG_IGN)
    os.write(2, b"interrupted\\nat +0x121 +0x131\\n")
    sys.exit(42)
signal.signal(signal.SIGINT, interrupted)
os.write(2, b"prompt: ")
sys.stdin.buffer.read(1)
os.write(2, b"\\xff\\nat +0x121 +0x131\\n")
sys.exit(23)
""")
            program.chmod(0o755)
            program.with_suffix(".map").write_text(ELF)
            stub = Path(directory) / "dotnet"
            stub.write_text("#!/bin/sh\nexit 1\n")
            stub.chmod(0o755)
            broken_dotnet = {**os.environ, "PATH": directory + os.pathsep + os.environ["PATH"]}
            # Enough ".." components to reach / from both bin/ and bin/sym/.
            name = "../" * 16 + str(program).lstrip("/")
            for interrupt in ("none", "wrapper", "group", "broken-group"):
                with self.subTest(interrupt=interrupt):
                    process = subprocess.Popen(
                        [str(ROOT / "run.sh"), name], cwd=ROOT, stdin=subprocess.PIPE,
                        stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                        start_new_session=True,
                        env=broken_dotnet if interrupt == "broken-group" else None,
                    )
                    try:
                        with selectors.DefaultSelector() as selector:
                            selector.register(process.stdout, selectors.EVENT_READ)
                            self.assertTrue(selector.select(15), "prompt was held back")
                            self.assertEqual(os.read(process.stdout.fileno(), 8), b"prompt: ")
                        if interrupt in ("group", "broken-group"):
                            os.killpg(process.pid, signal.SIGINT)
                        elif interrupt == "wrapper":
                            os.kill(process.pid, signal.SIGINT)
                        else:
                            process.stdin.write(b"x")
                            process.stdin.flush()
                        process.wait(timeout=15)
                        output, _ = process.communicate(timeout=15)
                        self.assertEqual(process.returncode, 23 if interrupt == "none" else 42)
                        trace = b"at +0x121 +0x131\n" if interrupt == "broken-group" else NAMED
                        self.assertEqual(output, (b"\xff\n" if interrupt == "none" else b"interrupted\n") + trace)
                    finally:
                        if process.poll() is None:
                            os.killpg(process.pid, signal.SIGKILL)
                            process.wait()
            result = subprocess.run(
                [str(ROOT / "run.sh"), name], cwd=ROOT, input=b"x",
                stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=15,
            )
            self.assertEqual(result.returncode, 23)
            self.assertEqual(result.stdout, b"")
            self.assertEqual(result.stderr, b"prompt: \xff\n" + NAMED)
            result = subprocess.run(
                [str(ROOT / "run.sh"), name], cwd=ROOT, input=b"x",
                stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=15,
                env=broken_dotnet,
            )
            self.assertEqual(result.returncode, 23)
            self.assertEqual(result.stderr, b"prompt: \xff\nat +0x121 +0x131\n")
            program.with_suffix(".map").unlink()
            result = subprocess.run(
                [str(ROOT / "run.sh"), name], cwd=ROOT, input=b"x",
                stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=15,
            )
            self.assertEqual(result.returncode, 23)
            self.assertEqual(result.stderr, b"prompt: \xff\nat +0x121 +0x131\n")

    def test_windows_crash_check(self):
        with tempfile.TemporaryDirectory(prefix="zero-crash-check-") as directory:
            path = Path(directory)
            program = path / "Guards.exe"
            program.write_text("#!/bin/sh\nprintf 'at +0x121 +0x131\\r\\n' >&2\nexit 1\n")
            program.chmod(0o755)
            (path / "Guards.map").write_text(
                COFF.replace("S_P_CoreLib_System_Environment__FailFast", "Guards_GuardsSample_Program__Throw")
                .replace("Example__Main", "Guards_GuardsSample_Program__Main")
            )
            result = subprocess.run(
                [str(ROOT / "scripts/check-crash-trace.sh"), os.path.relpath(path, ROOT)],
                cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=15,
            )
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)


if __name__ == "__main__":
    unittest.main()

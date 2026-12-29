#!/usr/bin/env python3
"""Regression tests for the file and stdin interfaces of the Metal samples."""
import os
from pathlib import Path
import subprocess
import tempfile

BIN = Path(__file__).resolve().parents[1] / "bin/gpu"
GREP = BIN / "GpuGrep"
JSON = BIN / "GpuJson"


def check(args, code, output=None, stdin=b""):
    result = subprocess.run(args, input=stdin, capture_output=True, timeout=20)
    if result.returncode != code or (output is not None and result.stdout != output):
        raise RuntimeError(f"{args}: expected {code}, {output!r}, got {result}")


def main(folder):
    ids, log = folder / "ids", folder / "valid"
    key = b"a" * 32
    ids.write_bytes(key + b"\n")
    log.write_bytes(key + b"\n")
    empty = folder / "empty"
    empty.touch()
    fifo = folder / "pipe"
    os.mkfifo(fifo)
    check([JSON, log], 0)
    check([JSON, empty], 1)
    invalid = [fifo, folder, folder / "missing"]
    for name, data in (("empty-denied", b""), ("denied", key + b"\n")):
        path = folder / name
        path.write_bytes(data)
        path.chmod(0)
        if os.access(path, os.R_OK):
            print(f"SKIP {name}: process can read files with mode 000")
        else:
            invalid.append(path)

    for flags in ([], ["--auto"]):
        check([GREP, "-c", ids, empty, *flags], 1, b"")
        for path in invalid:
            check([GREP, "-c", ids, path, *flags], 2, b"")
            check([GREP, "-c", path, log, *flags], 2, b"")
    for path in invalid:
        check([JSON, path], 1)

    # A decoder that substitutes U+FFFD would search this real file.
    replacement = folder / "file-\ufffd"
    replacement.write_bytes(key + b"\n")
    prefix = os.fsencode(folder / "file-")
    bad = [os.fsencode(path) for path in invalid]
    bad += [prefix + b"\xff", prefix + b"\xe2\x82", prefix + b"\xc0\x80",
            os.fsencode(log) + b"\0ignored", b"x" * 8192, b""]
    requests = b"\n".join(bad) + b"\n" + os.fsencode(empty) + b"\n"
    requests += os.fsencode(replacement) + b"\r\n" + os.fsencode(log)
    check([GREP, "-c", "--serve", ids], 0,
          b"-1\n" * len(bad) + b"0\n1\n1\n", requests)
    check([GREP, "--serve", ids], 0,
          b"-1\n\n" * len(bad) + b"\n" + (key + b"\n\n") * 2, requests)

    # A bare CR at EOF belongs to the ID. Strip it only as part of CRLF.
    cr = key[:-1] + b"\r"
    log.write_bytes(key + b"\n" + cr + b"\n")
    for flags in ([], ["--auto"]):
        ids.write_bytes(cr)
        check([GREP, ids, log, *flags], 0, cr + b"\n")
        ids.write_bytes(key + b"\r")
        check([GREP, ids, log, *flags], 2, b"")
        ids.write_bytes(key + b"\r\n")
        check([GREP, ids, log, *flags], 0, key + b"\n")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as name:
        main(Path(name))
    print("ok   GPU file and worker input")

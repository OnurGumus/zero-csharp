"""Run the temporary cryptography examples with disposable local test files."""
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

from tls_certificate import openssl


def test(client):
    Path('data.txt').write_bytes(b'pay 10 to Ada')
    Path('changed.txt').write_bytes(b'pay 90 to Ada')
    openssl('genrsa', '-out', 'private.pem', '2048')
    openssl('rsa', '-in', 'private.pem', '-pubout', '-outform', 'DER', '-out', 'public.der')
    openssl('dgst', '-sha256', '-sign', 'private.pem', '-out', 'data.sig', 'data.txt')
    result = subprocess.run([client], stdout=subprocess.PIPE, check=True, timeout=45)
    lines = result.stdout.splitlines()
    assert len(lines) == 34, lines
    assert all(re.fullmatch(rb'[0-9A-F]{32}', line) for line in lines[::2]), lines
    assert lines[1::2] == [b'meet at noon'] * 17, lines


if __name__ == '__main__':
    exe = Path(sys.argv[1]).resolve()
    with tempfile.TemporaryDirectory() as work:
        os.chdir(work)
        test(exe)

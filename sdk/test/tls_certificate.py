"""Create a loopback certificate and test-only trust root in a temporary directory."""
from pathlib import Path
import subprocess


def openssl(*args):
    subprocess.run(['openssl', *args], check=True, stdout=subprocess.DEVNULL)


def create_certificate():
    # A fresh root for this fixture only. Keep normal host and chain checks.
    openssl('req', '-new', '-x509', '-newkey', 'ec', '-pkeyopt',
            'ec_paramgen_curve:prime256v1', '-nodes', '-subj', '/CN=Pool root',
            '-days', '1', '-keyout', 'root.key', '-out', 'root.pem',
            '-addext', 'basicConstraints=critical,CA:TRUE',
            '-addext', 'keyUsage=critical,keyCertSign')
    openssl('req', '-new', '-newkey', 'ec', '-pkeyopt', 'ec_paramgen_curve:prime256v1',
            '-nodes', '-subj', '/CN=localhost', '-keyout', 'server.key', '-out', 'server.csr')
    Path('ext').write_text('basicConstraints=critical,CA:FALSE\nextendedKeyUsage=serverAuth\n'
                           'subjectAltName=IP:127.0.0.1\n')
    openssl('x509', '-req', '-in', 'server.csr', '-CA', 'root.pem', '-CAkey', 'root.key',
            '-CAcreateserial', '-extfile', 'ext', '-days', '1', '-out', 'server.pem')

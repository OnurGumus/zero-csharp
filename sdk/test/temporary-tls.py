"""Check repeated temporary connections with a local, process-only trust root."""
import os
from pathlib import Path
import socket
import ssl
import subprocess
import sys
import tempfile

from tls_certificate import create_certificate, openssl


def test(client):
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.minimum_version = ssl.TLSVersion.TLSv1_3
    context.load_cert_chain('server.pem', 'server.key')
    env = dict(os.environ, SSL_CERT_FILE=str(Path('root.pem').resolve()))
    with socket.socket() as server:
        server.settimeout(15)
        server.bind(('127.0.0.1', 0))
        server.listen()
        with subprocess.Popen([client, str(server.getsockname()[1])], env=env, stdout=subprocess.PIPE) as app:
            try:
                for _ in range(11):
                    with server.accept()[0] as conn:
                        conn.settimeout(15)
                        with context.wrap_socket(conn, server_side=True) as peer:
                            request = b''
                            while b'\r\n\r\n' not in request:
                                chunk = peer.recv(1024)
                                assert chunk, request
                                request += chunk
                            assert request == b'GET / HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n'
                            peer.sendall(b'HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n')
                    # With the wrong host, authentication must fail before any GET.
                    with server.accept()[0] as conn:
                        conn.settimeout(15)
                        try:
                            with context.wrap_socket(conn, server_side=True) as peer:
                                assert not peer.recv(1024)
                        except (ssl.SSLError, ConnectionResetError):
                            pass
                output, _ = app.communicate(timeout=15)
                assert app.returncode == 0, (app.returncode, output)
                lines = output.decode().splitlines()
                assert lines[::2] == ['HTTP/1.1 200 OK'] * 11, lines
                assert len(lines) == 22 and all("isn't for wrong.invalid" in s for s in lines[1::2]), lines
            finally:
                if app.poll() is None:
                    app.kill()


if __name__ == '__main__':
    exe = Path(sys.argv[1]).resolve()
    with tempfile.TemporaryDirectory() as work:
        os.chdir(work)
        create_certificate()
        if sys.argv[2:] == ['certificates']:
            openssl('x509', '-in', 'server.pem', '-outform', 'DER', '-out', 'server.der')
            env = dict(os.environ, SSL_CERT_FILE=str(Path('root.pem').resolve()))
            subprocess.run([exe], env=env, timeout=30, check=True)
        else:
            test(exe)

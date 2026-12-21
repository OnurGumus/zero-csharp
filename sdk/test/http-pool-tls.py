"""Exercise the SDK HTTP fixture against a trusted, single-accept TLS 1.3 peer."""
from pathlib import Path
import os
import select
import socket
import subprocess
import sys
import tempfile
import time
from tls_certificate import create_certificate


def until(process, marker):
    end = time.monotonic() + 15
    data = b''
    while marker not in data:
        left = end - time.monotonic()
        if left <= 0 or not select.select([process.stdout], [], [], left)[0]:
            raise TimeoutError((marker, data[-300:]))
        part = os.read(process.stdout.fileno(), 8192)
        if not part:
            raise RuntimeError((marker, data[-300:]))
        data += part
    return data


def send(process, data):
    process.stdin.write(data)
    process.stdin.flush()


def test(client):
    create_certificate()
    with socket.socket() as s:
        s.bind(('127.0.0.1', 0))
        address = '127.0.0.1:' + str(s.getsockname()[1])
    server = subprocess.Popen(['openssl', 's_server', '-accept', address, '-cert', 'server.pem',
                               '-key', 'server.key', '-tls1_3', '-naccept', '1', '-msg'],
                              stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    app = None
    try:
        until(server, b'ACCEPT')
        app = subprocess.Popen([client, 'pool-tls', 'https://' + address],
                               stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                               env=dict(os.environ, SSL_CERT_FILE=str(Path('root.pem').resolve())))
        ok = b'HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok'
        assert b'GET /first HTTP/1.1' in until(server, b'\r\n\r\n')
        send(server, ok)
        until(app, b'first complete')
        # Issue a KeyUpdate after the client has destroyed the request arena.
        send(server, b'K\n')
        until(server, b'KeyUpdate')
        send(app, b'continue\n')
        assert b'GET /stream HTTP/1.1' in until(server, b'\r\n\r\n')
        send(server, b'HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n1\r\na\r\n')
        until(app, b'first chunk')
        send(server, b'1\r\nb\r\n0\r\n\r\n')
        for value, expected in [(b'A', []), (b'B', []), (b'C', [b'Cookie: __Host-widget=A'])]:
            head = until(server, b'\r\n\r\n')
            assert b'GET /widget HTTP/1.1' in head, head
            cookies = [line for line in head.splitlines() if line.lower().startswith(b'cookie:')]
            assert cookies == expected, cookies
            send(server, b'HTTP/1.1 200 OK\r\nContent-Length: 2\r\nSet-Cookie: __Host-widget=' +
                 value + b'; Secure; HttpOnly; Path=/; SameSite=None; Partitioned\r\n\r\nok')
        until(server, b'GET /secure HTTP/1.1')
        send(server, b'HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:1/plain\r\nContent-Length: 2\r\n\r\nno')
        until(server, b'GET /first HTTP/1.1')
        # Fill the pipe block exactly. Extra plaintext stays inside SslStream.
        pad = b'X-Pad: '
        response = ok[:-4] + pad + b'x' * (4096 - len(ok) - len(pad) - 2) + b'\r\n\r\nok'
        assert len(response) == 4096
        send(server, response + b'extra')
        until(app, b'second complete')
        # The client must discard the socket before we let it dispose the handler.
        server.wait(timeout=10)
        send(app, b'finish\n')
        if app.wait(timeout=10):
            raise RuntimeError('HTTPS fixture failed')
        print('HTTPS pool passed')
    finally:
        for process in (app, server):
            if process and process.poll() is None:
                process.kill()
                process.wait()


if __name__ == '__main__':
    exe = Path(sys.argv[1]).resolve()
    with tempfile.TemporaryDirectory() as work:
        os.chdir(work)
        test(exe)

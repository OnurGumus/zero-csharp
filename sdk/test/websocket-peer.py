"""Check client wire bytes independently of the SDK's WebSocket server."""
import base64
from contextlib import ExitStack
import hashlib
import os
from pathlib import Path
import socket
import ssl
import subprocess
import sys
import tempfile
from tls_certificate import create_certificate


def frame(stream):
    header, size = stream.read(2)
    assert size & 128, 'unmasked client frame'
    size &= 127
    if size >= 126:
        width = 2 if size == 126 else 8
        size = int.from_bytes(stream.read(width), 'big')
        assert (126 <= size < 65536) if width == 2 else size == 65536
    mask = stream.read(4)
    return header, bytes(b ^ mask[i % 4] for i, b in enumerate(stream.read(size)))


def exchange(conn, address, mode, selection, case):
    conn.settimeout(15)
    with conn.makefile('rb') as stream:
        assert stream.readline() == b'GET /echo?q=a%20b HTTP/1.1\r\n'
        fields = {}
        while True:
            line = stream.readline()
            if line == b'\r\n':
                break
            name, value = line.split(b':', 1)
            assert name.lower() not in fields
            fields[name.lower()] = value.strip()
        assert fields[b'host'] == address.encode()
        assert fields[b'upgrade'].lower() == b'websocket'
        assert fields[b'connection'].lower() == b'upgrade'
        assert fields[b'sec-websocket-version'] == b'13'
        if mode in ('protocol', 'reject'):
            assert fields[b'sec-websocket-protocol'] == b'echo.v2, echo.v1'
        else:
            assert b'sec-websocket-protocol' not in fields
        key = fields[b'sec-websocket-key']
        assert len(base64.b64decode(key, validate=True)) == 16
        if case is not None and case[0] is None:
            # Withhold the upgrade until the client's timeout closes the socket.
            assert not stream.read(1)
            return
        accept = hashlib.sha1(key + b'258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest()
        # The upgrade reader may already hold the first frame.
        first = b'\x82\x80abcd' if mode == 'masked' else b'\x89\x02hi'
        if mode == 'duplex':
            first = b''
        conn.sendall(b'HTTP/1.1 101 Switching Protocols\r\nUpgrade: WebSocket\r\n'
                     b'Connection: keep-alive, Upgrade\r\nSec-WebSocket-Accept: ' +
                     base64.b64encode(accept) + b'\r\n' + selection + b'\r\n' + first)
        if mode == 'duplex':
            size = 8 * 1024 * 1024
            conn.sendall(b'\x82\x7f' + size.to_bytes(8, 'big') + bytes(size))
            assert stream.read(2) == b'\x82\xff'
            assert int.from_bytes(stream.read(8), 'big') == size
            mask = stream.read(4)
            assert stream.read(size) == mask * (size // 4)
            assert frame(stream) == (0x88, b'\x03\xe8')
            conn.sendall(b'\x88\x02\x03\xe8')
            return
        if case is not None:
            answer(conn, stream, *case)
            return
        if mode == 'reject':
            return
        if mode == 'masked':
            assert frame(stream) == (0x88, b'\x03\xea')  # protocol error
            return
        data = bytes(range(256)) * 256
        expected = {0x8a: b'hi', 0x82: data}
        for _ in range(2):
            opcode, payload = frame(stream)
            assert expected.pop(opcode) == payload
        conn.sendall(b'\x82\x7f' + len(data).to_bytes(8, 'big') + data)
        assert frame(stream) == (1, b'\xe2')
        assert frame(stream) == (128, b'\x82\xac')
        conn.sendall(b'\x81\x03\xe2\x82\xac')
        assert frame(stream) == (0x88, b'\x03\xe8bye')
        conn.sendall(b'\x88\x05\x03\xe8bye')


def answer(peer, stream, data, expected):
    assert {frame(stream), frame(stream)} == {(0x8a, b'hi'), (0x81, b'hello')}
    if not data:
        assert not stream.read(1)
        return
    peer.sendall(data)
    if expected is not None:
        assert frame(stream) == (0x88, b'\x03\xe8bye')
        peer.sendall(b'\x88\x02\x03\xe8')
    elif data[0] == 0x88:
        assert frame(stream) == (0x88, b'\x03\xe8')


def temporary(client, secure):
    # Warm up all reply shapes, repeat them, then recover from a timeout.
    replies = [
        (b'\x01\x01\xc3\x80\x01\xa9', 'é'),
        (b'\x81\x00', ''),
        (b'\x01\x7e\x00\x80' + b'x' * 128 + b'\x80\x00', 'x' * 128),
        (b'\x81\x7e\x00\x81' + b'x' * 129, None),
        (b'\x82\x01x', None),
        (b'\x88\x02\x03\xe8', None),
    ]
    # An immediate upgrade can skip the socket's shared cancellation callback.
    # Force a pending upgrade read in both the warm-up and the measured round.
    timeouts = [(b'', 'No answer in time.'), (None, 'No answer in time.')]
    cases = (replies + timeouts) * 2 + [replies[0]]
    test(client, secure, cases=cases)


def test(client, secure, mode='', selection=b'', cases=None):
    with socket.socket() as listener:
        listener.settimeout(15)
        listener.bind(('127.0.0.1', 0))
        listener.listen()
        address = '127.0.0.1:' + str(listener.getsockname()[1])
        url = ('wss://' if secure else 'ws://') + address + '/echo?q=a%20b'
        env = dict(os.environ, SSL_CERT_FILE=str(Path('root.pem').resolve()))
        args = [client, url, mode] if mode else [client, url]
        if secure:
            context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
            context.minimum_version = ssl.TLSVersion.TLSv1_3
            context.load_cert_chain('server.pem', 'server.key')
        with subprocess.Popen(args, env=env, stdout=subprocess.PIPE if cases else None) as app:
            try:
                for case in cases or [None]:
                    conn, _ = listener.accept()
                    with conn:
                        conn.settimeout(15)
                        with (context.wrap_socket(conn, server_side=True) if secure else conn) as peer:
                            exchange(peer, address, mode, selection, case)
                output, _ = app.communicate(timeout=15)
                assert app.returncode == 0, (app.returncode, output)
                if cases:
                    assert output.decode().splitlines() == [
                        'WebSocket exchange failed.' if text is None else text for _, text in cases
                    ], output
            finally:
                if app.poll() is None:
                    app.kill()


if __name__ == '__main__':
    exe = Path(sys.argv[1]).resolve()
    with tempfile.TemporaryDirectory() as work, ExitStack() as cleanup:
        # Windows cannot remove the process's current directory.
        cleanup.callback(os.chdir, Path.cwd())
        os.chdir(work)
        if sys.argv[2:3] == ['temporary']:
            temporary(exe, False)
            if 'tls' in sys.argv[3:]:
                create_certificate()
                temporary(exe, True)
            sys.exit(0)
        create_certificate()
        test(exe, False)
        test(exe, True)
        test(exe, True, 'duplex')
        test(exe, False, 'masked')
        header = b'Sec-WebSocket-Protocol: '
        test(exe, False, 'protocol', header + b'ECHO.V1\r\n')
        test(exe, True, 'protocol', header + b'echo.v1\r\n')
        for value in (b'', b'other', b'echo.v2, echo.v1', b'echo.v1\r\n' + header + b'echo.v1'):
            test(exe, False, 'reject', header + value + b'\r\n')

#!/usr/bin/env bash
# Runs samples/Https.cs against OpenSSL's s_server on this machine, once per
# case: each cipher suite, RSA and ECDSA certificates (P-256 and P-384), a
# server that asks for a client certificate, and the cases that must fail
# cleanly, with TryAuthenticateAsClient's reason and no exception
# (TLS 1.2 only, a P-384 key share only, a wrong host name, an unknown root),
# servers that hang up mid-handshake (scripts/tls-hangup.py), a server
# that wants P-256 and asks for it with a HelloRetryRequest, and a server that
# stops reading, where a write cut off by WriteTimeout (a record, or the
# answer to a KeyUpdate) must throw IOException.
#
# Usage:  scripts/tls-interop.sh [--mac | other ./run.sh target flags]
#         scripts/tls-interop.sh --dotnet    the sample built for .NET, where the TLS is the
#                                            platform's, over lib/'s sockets (dotnet/Faithful/TlsBridge.cs;
#                                            dotnet build dotnet/Faithful -c Release -p:Sample=Https).
#                                            The platform's TLS also speaks TLS 1.2 and offers a
#                                            P-384 key share: those two cases connect there.
# Needs:  OpenSSL 3.0 or newer (CI uses Ubuntu 24.04's), and the Https sample built for the target
#         (./build.sh [--mac] Https). Ports 24330 and up on 127.0.0.1: below Linux's
#         ephemeral range (32768-60999), where a client socket from an earlier
#         case can still hold the port, so the server can't bind it.
set -uo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
work=$(mktemp -d)
trap 'kill $(jobs -p) 2>/dev/null; kill -CONT $(jobs -p) 2>/dev/null; rm -rf "$work"' EXIT
cd "$work"

# A root, and leaf certificates for "localhost" with each key type.
openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:prime256v1 -out root.key 2>/dev/null
openssl req -new -x509 -key root.key -subj "/CN=Interop Root" -days 30 -out root.pem \
    -addext "basicConstraints=critical,CA:TRUE" -addext "keyUsage=critical,keyCertSign" 2>/dev/null
printf '%s\n' "[x]" "basicConstraints=critical,CA:FALSE" "extendedKeyUsage=serverAuth" \
    "subjectAltName=DNS:localhost,IP:127.0.0.1" > leaf.ext
leaf() { # name, genpkey arguments
    local name=$1; shift
    openssl genpkey "$@" -out "$name.key" 2>/dev/null
    openssl req -new -key "$name.key" -subj "/CN=localhost" -out "$name.csr" 2>/dev/null
    openssl x509 -req -in "$name.csr" -CA root.pem -CAkey root.key -days 30 -extfile leaf.ext -extensions x \
        -out "$name.pem" 2>/dev/null
}
leaf p256 -algorithm EC -pkeyopt ec_paramgen_curve:prime256v1
leaf p384 -algorithm EC -pkeyopt ec_paramgen_curve:secp384r1
leaf rsa -algorithm RSA -pkeyopt rsa_keygen_bits:2048
openssl req -new -x509 -key p256.key -subj "/CN=localhost" -days 30 -out self.pem 2>/dev/null
# For the name check: a certificate for "localhost" only, reached as 127.0.0.1.
printf '%s\n' "[x]" "basicConstraints=critical,CA:FALSE" "subjectAltName=DNS:localhost" > leaf.ext
leaf named -algorithm EC -pkeyopt ec_paramgen_curve:prime256v1

export SSL_CERT_FILE=$work/root.pem
port=24330
pass=0
fail=0

# case name, expect (ok|fail), client host, then s_server arguments
check() {
    local name=$1 expect=$2 host=$3; shift 3
    port=$((port + 1))
    openssl s_server -accept "127.0.0.1:$port" -www -quiet "$@" >server.log 2>&1 &
    local server=$!
    for _ in $(seq 50); do
        (echo > /dev/tcp/127.0.0.1/$port) 2>/dev/null && break
        sleep 0.1
    done
    run_client "$name" "$expect" "$host" $server
}

# The same against scripts/tls-hangup.py, which hangs up mid-handshake.
hangup() {
    local name=$1 mode=$2
    port=$((port + 1))
    rm -f ready
    python3 "$root/scripts/tls-hangup.py" "$port" "$mode" ready >server.log 2>&1 &
    local server=$!
    # It takes one connection, so wait for its file rather than knocking.
    for _ in $(seq 50); do
        [ -f ready ] && break
        sleep 0.1
    done
    run_client "$name" fail localhost $server
}

# Runs Https against the server just started; a failure must be a clean one:
# TryAuthenticateAsClient's reason ("SslStream: ..."), not an exception.
run_client() {
    local name=$1 expect=$2 host=$3 server=$4
    if [ -n "$DOTNET" ]; then
        out=$(cd "$root" && timeout 30 dotnet dotnet/Faithful/bin/Https/Release/net11.0/Https.dll "$host:$port" / </dev/null 2>&1)
    else
        out=$(cd "$root" && timeout 30 ./run.sh "${TARGET[@]}" Https "$host:$port" / </dev/null 2>&1)
    fi
    code=$?
    kill $server 2>/dev/null
    wait $server 2>/dev/null
    local got=other
    if [ $code -eq 0 ] && printf '%s' "$out" | grep -q "200 ok"; then
        got=ok
    elif [ $code -eq 1 ] && printf '%s' "$out" | head -1 | grep -q "^SslStream: "; then
        got=fail
    fi
    if [ "$got" = "$expect" ]; then
        pass=$((pass + 1))
        echo "ok   $name"
    else
        fail=$((fail + 1))
        echo "FAIL $name (expected $expect)"
        printf '%s\n' "$out" | sed 's/^/     /' | tail -5
        echo "     server log:"
        tail -5 server.log | sed 's/^/     /'
    fi
    if [ "$expect" = fail ]; then
        printf '%s\n' "$out" | head -1 | sed 's/^/     -> /'
    fi
}

# Https in a write mode (samples/Https.cs) against s_server stopped (SIGSTOP)
# after the handshake, so it reads nothing more: a record that WriteTimeout
# cuts off must end in SslStream's IOException, not pass as sent. For
# keyupdate, s_server first sends a KeyUpdate that asks for an answer.
stalled() {
    local name=$1 mode=$2
    port=$((port + 1))
    rm -f to-server to-client client.log
    mkfifo to-server to-client
    openssl s_server -state -accept "127.0.0.1:$port" -cert p256.pem -key p256.key <to-server >server.log 2>&1 &
    local server=$!
    exec 3>to-server
    for _ in $(seq 50); do
        (echo > /dev/tcp/127.0.0.1/$port) 2>/dev/null && break
        sleep 0.1
    done
    if [ -n "$DOTNET" ]; then
        (cd "$root" && timeout 60 dotnet dotnet/Faithful/bin/Https/Release/net11.0/Https.dll "localhost:$port" / "$mode") \
            <to-client >client.log 2>&1 &
    else
        (cd "$root" && timeout 60 ./run.sh "${TARGET[@]}" Https "localhost:$port" / "$mode") <to-client >client.log 2>&1 &
    fi
    local client=$!
    exec 4>to-client
    for _ in $(seq 300); do
        grep -q '^ready' client.log && break
        sleep 0.1
    done
    local updated=1
    if [ "$mode" = keyupdate ]; then
        updated=0
        (trap '' PIPE; echo K >&3) 2>/dev/null
        for _ in $(seq 100); do
            if grep -qi 'write server key update' server.log; then updated=1; break; fi
            kill -0 "$server" 2>/dev/null || break
            sleep 0.1
        done
        if [ "$updated" = 0 ]; then
            echo "s_server did not report sending KeyUpdate"
            tail -10 server.log
        fi
    fi
    kill -STOP $server 2>/dev/null
    # A subshell, so a client that already exited fails this case instead of
    # SIGPIPE ending the script.
    (trap '' PIPE; echo >&4) 2>/dev/null
    wait $client
    local code=$?
    exec 3>&- 4>&-
    kill -CONT $server 2>/dev/null
    kill $server 2>/dev/null
    wait $server 2>/dev/null
    # Only a send failure counts, and only after the handshake ("ready"). In
    # zero mode the KeyUpdate's answer goes from Read, so Read must throw; .NET
    # sends it with the next record, so there Write does.
    local sent_error="^Unable to write data to the transport connection:"
    local thrown_ok=$updated
    if [ "$mode" = keyupdate ] && [ -z "$DOTNET" ] && ! grep -q '^thrown by Read' client.log; then
        thrown_ok=0
    fi
    if [ $code -eq 1 ] && [ $thrown_ok = 1 ] && grep -q '^ready' client.log && grep -q '^socket write failed' client.log \
        && tail -1 client.log | grep -q "$sent_error"; then
        pass=$((pass + 1))
        echo "ok   $name"
        tail -1 client.log | sed 's/^/     -> /'
    else
        fail=$((fail + 1))
        echo "FAIL $name (exit $code)"
        tail -5 client.log | sed 's/^/     /'
    fi
}

# What lib/'s client refuses and the platform's TLS (--dotnet) accepts.
DOTNET=
beyond=fail
if [ "${1:-}" = --dotnet ]; then
    DOTNET=1
    beyond=ok
    shift
fi
TARGET=("$@")
# Reject a misspelled mode before opening a connection.
if [ -n "$DOTNET" ]; then
    (cd "$root" && dotnet dotnet/Faithful/bin/Https/Release/net11.0/Https.dll localhost / bad-mode) >usage.log 2>&1
else
    (cd "$root" && ./run.sh "${TARGET[@]}" Https localhost / bad-mode) >usage.log 2>&1
fi
if [ $? -eq 2 ] && grep -q '^Usage: Https' usage.log; then
    echo "ok   unknown mode"
    pass=$((pass + 1))
else
    echo "FAIL unknown mode"
    fail=$((fail + 1))
fi

check "AES-128-GCM"            ok   localhost -cert p256.pem -key p256.key -ciphersuites TLS_AES_128_GCM_SHA256
check "AES-256-GCM"            ok   localhost -cert p256.pem -key p256.key -ciphersuites TLS_AES_256_GCM_SHA384
check "ChaCha20-Poly1305"      ok   localhost -cert p256.pem -key p256.key -ciphersuites TLS_CHACHA20_POLY1305_SHA256
check "P-384 certificate"      ok   localhost -cert p384.pem -key p384.key
check "RSA certificate (PSS)"  ok   localhost -cert rsa.pem -key rsa.key
check "IP address"             ok   127.0.0.1 -cert p256.pem -key p256.key
check "client certificate asked" ok localhost -cert p256.pem -key p256.key -verify 1
check "TLS 1.2 only"           $beyond localhost -cert p256.pem -key p256.key -no_tls1_3
check "P-256 (HelloRetryRequest)" ok localhost -cert p256.pem -key p256.key -groups P-256
check "P-384 key share only"   $beyond localhost -cert p256.pem -key p256.key -groups P-384
check "wrong host name"        fail 127.0.0.1 -cert named.pem -key named.key
check "unknown root"           fail localhost -cert self.pem -key p256.key
hangup "hang-up: closed after ClientHello"      close
hangup "hang-up: reset after ClientHello"       reset
hangup "hang-up: half a record, then closed"    half
hangup "hang-up: reset after ServerHello"       hello-reset
hangup "hang-up: bad record, alert into a reset" bad-record
stalled "write timeout: records to a stopped server" write
# The platform TLS on some Macs only negotiates TLS 1.2. The preceding
# write case uses the same client and server settings and logs the protocol.
if [ -n "$DOTNET" ] && [ "$(uname -s)" = Darwin ] && grep -q '^TLS 1.2,' client.log; then
    echo "skip KeyUpdate: macOS .NET negotiated TLS 1.2"
else
    stalled "write timeout: KeyUpdate answer to a stopped server" keyupdate
fi
echo "$pass passed, $fail failed"
exit $fail

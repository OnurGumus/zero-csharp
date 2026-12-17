# WebSocket loopback checks

Use Python 3.9 or newer and the local zero SDK feed built for this host.
From the repository root run `sdk/test/run.sh http_server` to pack and test
the server. Use `ZERO_FEED` to point to a different feed. Give each build a
distinct test version if using multiple feeds with the same NuGet cache.

## Measure an echo server

```sh
python3 scripts/websocket/run.py --connections 1000 --rounds 200
```

The script builds the native C# echo server in Release, binds a system-assigned
loopback port and opens clients in groups of 50. It verifies the handshake,
warms every connection and then times 200 binary round trips per connection.
Each client has one outstanding 64-byte message at a time. The script prepares
the masked frames before timing, verifies every reply and checks close replies
after timing. The rate includes Python client overhead and loopback I/O.

The server's resident memory comes from `ps` at startup, after warmup and
after the timed messages. The estimate per connection is the increase from
startup to warmup divided by the connection count. It includes the server's
workers and arenas, excludes the client and does not measure kernel socket
buffers or reserved virtual stack space. The executable size is in bytes.
Allow enough open files for the requested count in both processes.

## Memory comparison on macOS arm64

The [paired runs](macos-arm64-memory.jsonl) used the command above with
the same client and two Release builds. Four pairs alternated which build
ran first. Each trial started a new server and verified 200,000 echoes
across 1,000 connections. The table shows medians.

| Reader | Extra RSS per warm connection | Echoes/s | Executable |
|---|---:|---:|---:|
| Dedicated fiber (`4b6b1307`) | 130.4 KiB | 69,614 | 295.4 KiB |
| Async socket and smaller starting arenas | 67.1 KiB | 73,054 | 311.6 KiB |

The earlier [standalone trials](macos-arm64.jsonl) ran at a different
time. Rates vary with host load, so compare the paired runs. The last
row of the paired data records a separate capacity check with 4,096
connections and 25 rounds. It is excluded from both medians.

## Run the Autobahn conformance tests

Use Docker Desktop on macOS or Docker Engine on Linux. Supply a new report
directory. The tool runs the [Autobahn testsuite](https://github.com/crossbario/autobahn-testsuite)
25.10.1 container against the locally built echo server. Linux uses the host
network to reach loopback. The test server never binds a public address.

```sh
python3 scripts/websocket/run.py --autobahn /tmp/zero-websocket-report
```

Open `servers/index.html` in that directory for the individual cases. The
runner expects 247 cases and checks both behavior and closing behavior.
It accepts OK and informational results. Group 9 covers bulk performance
and groups 12 and 13 use compression. These groups are excluded.

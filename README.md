# mcmessage

A minimal Minecraft: Java Edition connection listener written in **GNU Forth (gforth)**.

It listens on a TCP port, speaks just enough of the Minecraft protocol to
reach the login phase, and immediately disconnects the client with a
custom text message (shown to the player as the familiar red
"disconnected" screen). Verified against the handshake/login flow used
by Java Edition 26.2 (protocol version 776), which is also compatible
with essentially every modern client version since this part of the
protocol changes very rarely.

This project exists mainly as a fun / educational exercise in an
unusual language, not as a hardened production service. See
"Limitations" below.

## Requirements

- GNU Forth (`gforth`), with its Unix socket wordset (`unix/socket.fs`)
- `libtool` available on `PATH` (gforth's socket library compiles a
  small C shim the first time it's loaded, and needs `libtool` to do
  so). On Debian/Ubuntu, `apt-get install libtool` is normally
  sufficient. If your system's `libtool` package does not ship a
  ready-to-use `/usr/bin/libtool` script, generate one with a throwaway
  autotools project (`autoreconf -fi && ./configure`) and put the
  resulting `libtool` script on your `PATH`.

## Usage

```sh
gforth mcmessage.fs
```

By default this listens on port `25565` (the standard Minecraft port)
and disconnects every connecting client with:

```json
{"text":"This server is not accepting connections right now.","color":"red"}
```

To change the port or the message, edit the two constants near the top
of `mcmessage.fs`:

```forth
25565 Constant server-port

S\" {\"text\":\"...\",\"color\":\"red\"}"
2Constant disconnect-message
```

The message must be a valid Minecraft JSON text component. Note the
string is defined with `S\"` (backslash-quote), which is gforth's
escape-aware string literal — this is required so that the embedded
`\"` sequences are parsed correctly.

## How it works

1. Accepts a TCP connection.
2. Reads the **Handshake** packet and checks the requested next state.
3. If the client is trying to log in (as opposed to just pinging the
   server list), reads the **Login Start** packet (its contents are
   ignored) and replies with a **Login Disconnect** packet containing
   the configured JSON message.
4. Closes the connection and goes back to accepting the next one.

If the client only sends a Status handshake (e.g. it's just refreshing
the multiplayer server list), the connection is simply closed without
a reply.

## Testing without a real Minecraft client

`test_client.py` is a small script that speaks just enough of the
protocol to simulate a client connecting and logging in, and prints
whatever disconnect message the server sends back. Useful for quickly
verifying the server works without needing to launch the actual game:

```sh
python3 test_client.py 25565
```

## Limitations

This is intentionally a toy implementation:

- No Status/ping protocol support (server list pings are just closed).
- No compression, encryption, or authentication.
- Handles one connection at a time (no concurrency).
- Minimal error handling: malformed input from a non-Minecraft client
  (e.g. a port scanner) is caught and the connection is dropped, but
  there is no protection against slow/partial writes from a hostile
  client tying up the single-threaded accept loop.

It is meant for small personal/hobby use (e.g. showing a maintenance
message on a server that's temporarily offline), not as a
production-grade gateway.

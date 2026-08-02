import socket
import struct
import sys

def encode_varint(value):
    out = b""
    while True:
        byte = value & 0x7F
        value >>= 7
        if value != 0:
            out += bytes([byte | 0x80])
        else:
            out += bytes([byte])
            break
    return out

def decode_varint(sock):
    result = 0
    shift = 0
    while True:
        b = sock.recv(1)
        if not b:
            raise ConnectionError("connection closed while reading varint")
        byte = b[0]
        result |= (byte & 0x7F) << shift
        shift += 7
        if not (byte & 0x80):
            break
    return result

def encode_string(s):
    data = s.encode("utf-8")
    return encode_varint(len(data)) + data

def recv_exact(sock, n):
    buf = b""
    while len(buf) < n:
        chunk = sock.recv(n - len(buf))
        if not chunk:
            raise ConnectionError("connection closed early")
        buf += chunk
    return buf

host = "127.0.0.1"
port = int(sys.argv[1]) if len(sys.argv) > 1 else 25565

s = socket.create_connection((host, port), timeout=5)

# --- Handshake packet (state 0x00) ---
protocol_version = encode_varint(776)     # Minecraft 26.2
server_address = encode_string("localhost")
server_port = struct.pack(">H", port)
next_state = encode_varint(2)             # 2 = login

handshake_body = encode_varint(0x00) + protocol_version + server_address + server_port + next_state
packet = encode_varint(len(handshake_body)) + handshake_body
s.sendall(packet)

# --- Login Start packet (state 0x00 in login phase) ---
login_body = encode_varint(0x00) + encode_string("TestPlayer")
packet = encode_varint(len(login_body)) + login_body
s.sendall(packet)

# --- Read the server's response packet ---
length = decode_varint(s)
body = recv_exact(s, length)

packet_id = body[0]
# rest of body: varint string length + utf8 bytes
idx = 1
str_len = 0
shift = 0
while True:
    b = body[idx]
    idx += 1
    str_len |= (b & 0x7F) << shift
    shift += 7
    if not (b & 0x80):
        break
message = body[idx:idx + str_len].decode("utf-8")

print("packet id:", hex(packet_id))
print("disconnect message:", message)

s.close()

\ mcmessage.fs
\
\ A minimal Minecraft: Java Edition connection listener.
\
\ It speaks just enough of the Minecraft protocol (as used by
\ Java Edition 26.2 / protocol version 776, and virtually every
\ modern version, since this part of the protocol rarely changes)
\ to reach the login phase, then immediately disconnects the
\ client with a custom text message.
\
\ It does NOT implement:
\   - the Status/ping protocol (server list ping just gets closed)
\   - compression, encryption or authentication
\   - concurrent clients (one connection is handled at a time)
\
\ This is intentionally a toy: it exists to demonstrate that the
\ trick works and to be a strange, fun exercise in Forth, not to
\ be a hardened production service.
\
\ Requires GNU Forth (gforth) with its Unix socket wordset.

include unix/socket.fs

\ ---------------------------------------------------------------
\ Configuration
\ ---------------------------------------------------------------

25565 Constant server-port

S\" {\"text\":\"This server is not accepting connections right now.\",\"color\":\"red\"}"
2Constant disconnect-message

\ ---------------------------------------------------------------
\ Scratch buffers
\ ---------------------------------------------------------------

300 Constant buf-size

Create rxbuf   buf-size allot   \ incoming packet body
Create bodybuf buf-size allot   \ outgoing packet body under construction
Create rbyte   1 allot          \ scratch for reading a single byte
Create lenbyte 1 allot          \ scratch for the outer Length varint

Variable buf-base \ base address of the buffer currently in use
Variable cursor    \ offset into that buffer

: cur@ ( -- addr ) buf-base @ cursor @ + ;

\ ---------------------------------------------------------------
\ Reading a fixed number of bytes straight off a socket
\ ---------------------------------------------------------------

: read-exact ( socket buf n -- )
    \G Blocks until exactly n bytes have been read into buf.
    { socket buf n }
    0 { got }
    BEGIN got n < WHILE
        socket buf got + n got - read-socket nip { size }
        size 0> IF size got + to got THEN
    REPEAT ;

: read-byte-socket ( socket -- byte )
    rbyte 1 read-exact rbyte c@ ;

: read-varint-socket ( socket -- n )
    \G Reads a VarInt one byte at a time directly from the socket.
    \G Used only for the outer packet-length prefix.
    { socket }
    0 { result } 0 { shift }
    BEGIN
        socket read-byte-socket { byte }
        byte 127 AND shift LSHIFT result OR TO result
        shift 7 + TO shift
        byte 128 AND 0=
    UNTIL
    result ;

: read-packet ( socket -- len )
    \G Reads one length-prefixed packet body into rxbuf.
    { socket }
    socket read-varint-socket { len }
    socket rxbuf len read-exact
    len ;

\ ---------------------------------------------------------------
\ Parsing fields out of an in-memory buffer (rxbuf)
\ ---------------------------------------------------------------

: read-varint-buf ( -- n )
    0 { result } 0 { shift }
    BEGIN
        cur@ c@ { byte }
        1 cursor +!
        byte 127 AND shift LSHIFT result OR TO result
        shift 7 + TO shift
        byte 128 AND 0=
    UNTIL
    result ;

: skip-string-buf ( -- )
    \G Skips a VarInt-length-prefixed string field.
    read-varint-buf cursor +! ;

: skip-short-buf ( -- )
    \G Skips a fixed 2-byte field (used for the port).
    2 cursor +! ;

: parse-handshake ( -- next-state )
    \G Parses the Handshake packet already sitting in rxbuf and
    \G returns the requested next state (1 = Status, 2 = Login).
    rxbuf buf-base ! 0 cursor !
    read-varint-buf DROP   \ packet ID (always 0x00 for Handshake)
    read-varint-buf DROP   \ protocol version, ignored
    skip-string-buf        \ server address, ignored
    skip-short-buf         \ server port, ignored
    read-varint-buf ;      \ next state

\ ---------------------------------------------------------------
\ Building and sending an outgoing packet
\ ---------------------------------------------------------------

: put-byte ( byte -- ) cur@ c! 1 cursor +! ;

: put-varint ( n -- )
    { n }
    BEGIN
        n $7F AND { low7 }
        n 7 RSHIFT TO n
        n 0<> IF low7 $80 OR ELSE low7 THEN put-byte
        n 0=
    UNTIL ;

: put-bytes ( addr u -- )
    { addr u }
    addr cur@ u move
    u cursor +! ;

: build-disconnect-packet ( msg-addr msg-len -- body-addr body-len )
    \G Builds a Login-phase Disconnect packet (packet ID 0x00)
    \G whose payload is a JSON chat component string.
    { msg-addr msg-len }
    bodybuf buf-base ! 0 cursor !
    0 put-varint              \ packet ID: Disconnect (login)
    msg-len put-varint        \ string length prefix
    msg-addr msg-len put-bytes
    bodybuf cursor @ ;

: write-varint ( socket n -- )
    \G Sends a VarInt one byte at a time. Used for the outer
    \G packet-length prefix.
    { socket n }
    BEGIN
        n $7F AND { low7 }
        n 7 RSHIFT TO n
        n 0<> IF low7 $80 OR ELSE low7 THEN lenbyte c!
        lenbyte 1 socket write-socket
        n 0=
    UNTIL ;

: send-packet ( socket body-addr body-len -- )
    { socket body-addr body-len }
    socket body-len write-varint
    body-addr body-len socket write-socket ;

\ ---------------------------------------------------------------
\ The stock `create-server` word in gforth's socket.fs packs the
\ sockaddr_in family/port fields into a single cell in a way that
\ does not match this platform's struct layout, so binding always
\ fails here. `>inetaddr` (also from socket.fs) fills in the same
\ struct correctly field-by-field, so we build our own listening
\ socket out of that instead.
\ ---------------------------------------------------------------

: create-server-fixed ( port -- lsocket )
    { port }
    0 port sockaddr-tmp >inetaddr
    PF_INET SOCK_STREAM 0 socket
    dup 0< ABORT" no free socket" { sock }
    sock sockaddr-tmp sockaddr_in %size bind 0< ABORT" bind :: failed"
    sock ;

\ ---------------------------------------------------------------
\ Connection handling
\ ---------------------------------------------------------------

: handle-client ( socket -- )
    { socket }
    socket read-packet DROP        \ Handshake packet
    parse-handshake { next-state }
    next-state 2 = IF
        socket read-packet DROP    \ Login Start packet, ignored
        disconnect-message build-disconnect-packet { body-addr body-len }
        socket body-addr body-len send-packet
    THEN
    socket close-socket ;

: safe-handle-client ( socket -- )
    \G Runs handle-client but never lets a malformed connection
    \G (e.g. a plain port scan) bring the whole server down.
    { socket }
    socket ['] handle-client CATCH IF
        cr ." [mcmessage] a connection was dropped due to an error" cr
        socket close-socket
    THEN ;

\ ---------------------------------------------------------------
\ Main loop
\ ---------------------------------------------------------------

: run-server ( port -- )
    { port }
    port create-server-fixed { lsock }
    lsock 50 listen
    cr ." mcmessage: listening on port " port . cr
    BEGIN
        lsock accept-socket { csock }
        cr ." mcmessage: connection received, sending disconnect message" cr
        csock safe-handle-client
    AGAIN ;

server-port run-server

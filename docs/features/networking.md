# Networking

M20 adds DNS, sockets, TCP, UDP, URI parsing, a TLS client and HTTP/1.1
clients and servers. This step delivers the address, endpoint and DNS
foundations, the socket, TCP and UDP APIs, URI parsing and a TLS client.
Network operations use the M18 scheduler: a pending socket, DNS or TLS
request does not block the cooperative scheduler or occupy a `Task.Run`
worker.

## Foundations

`IPAddress` parses and formats IPv4 and IPv6 addresses and exposes the
loopback and any constants. `IPEndPoint` pairs an address with a port.
`Dns.GetHostAddresses` and `GetHostAddressesAsync` resolve a host name.
Literal addresses skip DNS. A pre-cancelled token cancels even literal
resolution. Resolution runs on a dedicated native thread. Cancelling an
in-flight resolution completes its task while the native resolver retains the
request until the platform DNS call returns.
Failures raise `SocketException` with a `SocketError` value.

Windows sockets use Winsock. Other targets use POSIX sockets. Every socket is
non-blocking. A readiness poller completes connect, accept, send and receive
operations. Synchronous send and receive wait for readiness on the calling
thread, so asynchronous overloads are the supported way to overlap network
work with other tasks.

The `IPAddress` constants are static roots. A program that touches them
reports those objects as live at exit.

## Sockets, TCP and UDP

The supported surface includes `Socket`, `TcpClient`, `TcpListener`,
`NetworkStream`, `UdpClient` and `UdpReceiveResult`. Bind, listen, accept,
connect, send, receive, datagram send and receive, shutdown and disposal are
available, including asynchronous overloads. A remote close returns zero from
a receive. UDP preserves datagram boundaries. `UdpClient.ReceiveAsync` submits
a datagram receive to the readiness poller and captures the sender endpoint
when the operation completes.

Pending asynchronous operations retain the socket and buffer until completion.
Disposal retires pending native requests under the scheduler lock before the
handle can be reused, and their tasks report a socket error. Cancellation
tokens can cancel pending TCP operations. One read and one write may be
pending on a socket at a time.

## URI

`Uri` and `UriBuilder` parse absolute HTTP and HTTPS URIs, resolve a relative
reference against a base URI, and escape or unescape a data string. Port `0`
is accepted so a later listener prefix can request an ephemeral port.

URI parsing uses Unicode tables that remain live for the process. A program
that constructs a `Uri` reports those objects as live at exit.

## TLS

See [TLS client transport](tls.md). Certificate-chain and hostname validation
stay enabled. A fixture may set `ARCSHARP_TLS_TEST_ROOT` to an extra trust
root for that process.

## Verification

The samples `m20_net_foundations` and `m20_sockets` cover IPv4 and IPv6
parsing, DNS, loopback TCP and asynchronous UDP exchanges, IPv6 loopback TCP,
a refused connection, cancellation, TCP half-close and disposal during a
pending accept or datagram receive.

The samples `m20_net_foundations`, `m20_sockets`, `m20_uri` and `m20_tls`
cover IPv4 and IPv6 parsing, DNS, loopback TCP and UDP exchanges, URI
parsing, a TLS client handshake against `tools/https-fixture.ps1`, and
rejected certificates. The HTTPS fixture uses a scoped test root and does
not use the public internet.

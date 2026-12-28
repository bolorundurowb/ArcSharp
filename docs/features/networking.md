# Networking

M20 adds DNS, sockets, TCP, UDP, URI parsing, a TLS client and HTTP/1.1
clients and servers. This step delivers the address, endpoint and DNS
foundations. Network operations use the M18 scheduler: a pending DNS request
does not block the cooperative scheduler or occupy a `Task.Run` worker.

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
operations.

The `IPAddress` constants are static roots. A program that touches them
reports those objects as live at exit.

## Verification

The sample `m20_net_foundations` covers IPv4 and IPv6 parsing, the loopback
and any constants, endpoint formatting, literal resolution, an invalid host
name and asynchronous `localhost` resolution.

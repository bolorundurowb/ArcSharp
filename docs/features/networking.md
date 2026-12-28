# Networking

M20 adds DNS, sockets, TCP, UDP, URI parsing, a TLS client and HTTP/1.1
clients and servers. This step delivers the address, endpoint and DNS
foundations together with the socket, TCP and UDP APIs. Network operations
use the M18 scheduler: a pending socket or DNS request does not block the
cooperative scheduler or occupy a `Task.Run` worker.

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

## Verification

The samples `m20_net_foundations` and `m20_sockets` cover IPv4 and IPv6
parsing, DNS, loopback TCP and asynchronous UDP exchanges, IPv6 loopback TCP,
a refused connection, cancellation, TCP half-close and disposal during a
pending accept or datagram receive.

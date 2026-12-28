# Networking

M20 adds DNS, sockets, TCP, UDP, URI parsing, a TLS client and HTTP/1.1
clients and servers. The APIs follow the corresponding .NET types. Network
operations use the M18 scheduler: a pending socket, DNS or TLS request does
not block the cooperative scheduler or occupy a `Task.Run` worker.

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
root for that process. `HttpClient` uses `SslStream` for an `https` URI and
wraps a handshake failure in `HttpRequestException`.

## HTTP client

`HttpClient` supports GET, POST, PUT and DELETE through `SendAsync` and the
convenience methods, request and response headers, `StringContent`,
`ByteArrayContent` and `StreamContent`, content-length and chunked responses,
bounded redirects, a size limit and a timeout. Content-length and chunked responses complete at the framing boundary. Ambiguous, truncated and malformed responses fail, and request headers reject control characters. Connections close after each
response.

HTTP reads and writes use asynchronous socket operations. A synchronous
`NetworkStream` read waits on the calling thread and can stall the scheduler
if the peer has not yet written.

## HTTP server

`HttpListener` accepts HTTP/1.1 requests on one prefix. `Start`, `Stop`,
`GetContextAsync`, the request method, raw URL, headers and body, and a
response with a status code, content type, redirect location, content-length
or chunked body, and `Close` are supported. Port `0` in the prefix binds an
ephemeral port, which `Port` then reports. HTTPS listeners stay outside this
surface.

The listener reads one request per accepted connection and closes the
connection after the response. Ambiguous `Content-Length` and chunked
framing is rejected. Header and body size limits apply. `GetContextAsync`
accepts the next connection; overlapping clients wait until the previous
accept completes.

The listener rejects duplicate or conflicting length headers, oversized and truncated bodies, invalid chunk delimiters and invalid Host headers. Stopping the listener closes accepted clients, including those waiting for a request, and response writes use scheduler-owned asynchronous transport.

## Verification

The samples `m20_net_foundations`, `m20_sockets`, `m20_uri`, `m20_tls`,
`m20_http_client`, `m20_https`, `m20_http`, `m20_http_json`,
`m20_dotnet_client` and `m20_arc_server` cover IPv4 and IPv6 parsing, DNS,
loopback TCP and UDP exchanges, URI parsing, a TLS client handshake, HTTP
and HTTPS clients, a loopback `HttpListener` exchange, a JSON request
round trip, and interoperation with .NET. The HTTPS samples use
`tools/https-fixture.ps1`. The HTTP client sample uses
`tools/http-client-fixture.ps1`. Interoperation with .NET uses
`tools/dotnet-net-fixture.ps1` and a .NET client against the ArcSharp
server sample. The fixtures use loopback and a scoped test root. They do
not use the public internet.

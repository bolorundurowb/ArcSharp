# TLS client transport

M20 needs HTTPS with certificate-chain and hostname validation. The TLS
backend is chosen before the client API is implemented.

## Backend

Windows uses Schannel through SSPI (`secur32`) and CryptoAPI (`crypt32`).
Those libraries ship with the operating system, so a Windows executable does
not carry a third-party TLS stack.

Linux and macOS use OpenSSL 1.1.1 or later (`libssl` and `libcrypto`). OpenSSL
is the maintained TLS implementation on those platforms. Its Apache-2.0
licence is compatible with this repository. Linux builds expect the
distribution development packages. macOS builds expect OpenSSL from Homebrew
(`openssl@3`) or another prefix recorded in `ARCSHARP_OPENSSL_PREFIX`.

A Windows program that does not use networking does not load its network and TLS
libraries. Linux and macOS programs always depend on OpenSSL. See
[Smaller native binaries](link-size.md).

The runtime does not implement TLS itself. Certificate validation bypass and
custom cryptography stay outside the supported surface.

## Validation

A handshake requires a trusted chain and a hostname that matches the peer
certificate. The platform trust store is the default. A fixture may set
`ARCSHARP_TLS_TEST_ROOT` to a PEM or DER file that holds an extra trust root
for that process only. The handshake fails if the configured trust file
cannot be loaded. Schannel also bounds accumulated encrypted input to 1 MiB
while processing incomplete TLS messages.

Handshake failure raises `AuthenticationException`. The HTTPS client wraps
that failure in `HttpRequestException`.

## Ownership

`SslStream` owns a native TLS session bound to a connected socket. Handshake,
read and write run as scheduler-owned network operations, so they do not
block the cooperative scheduler. The poller waits on the direction the
session still needs: write while a handshake flight is queued, otherwise
read. Closing the stream retires pending operations before freeing the session. Active operations retain the stream, and its finaliser releases abandoned sessions. One TLS operation may be pending per session. The inner stream is closed
unless the constructor was asked to leave it open.

## Supported surface

`System.Net.Security.SslStream` supports construction over a `NetworkStream`,
`AuthenticateAsClient(string)` and `AuthenticateAsClientAsync(string)`,
and the ordinary `Stream` read and write members, including the asynchronous
overloads. Server authentication, client certificates and application
protocol negotiation are outside M20.

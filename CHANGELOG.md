# Changelog

## 0.5.1

### Added

- Add `windows-arm64` (`aarch64-pc-windows-msvc`) native target support in the compiler, SDK, verification harness and CI matrix.

### Fixed

- Harden runtime ownership, synchronisation and native boundaries.
- Patch documentation site dependency vulnerabilities.

## 0.5.0

### Added

- Support `IPAddress`, `IPEndPoint`, DNS resolution and `SocketException` mapping (M20.1).
- Support sockets, TCP, UDP, `NetworkStream` and asynchronous socket operations (M20.2).
- Support `Uri`, `UriBuilder` and a TLS client with certificate-chain and hostname validation (M20.3).
- Support an HTTP/1.1 `HttpClient` with HTTPS, streaming content, redirects, timeouts and size limits (M20.4).
- Support an HTTP/1.1 `HttpListener` with concurrent clients, framing checks and graceful shutdown (M20.5).
- Verify HTTP JSON, .NET interoperation, overlapping requests, cancellation, bounds and shutdown (M20.6).

### Changed

- Lower only reachable core library types, so unused library code is omitted from a compilation.

## 0.4.2

### Added

- Support `Math`, `MathF`, `Random`, invariant primitive parsing, `Convert` and decimal rounding (M19.1).
- Support string splitting and editing, invariant character classification, `Guid` and a bounded regular-expression surface (M19.2).
- Support array utilities, span and memory copying, and collection contracts (M19.3).
- Support file copy, move and path utilities, and asynchronous memory-buffer stream overloads (M19.4).
- Support `JsonDocument`, `JsonElement` and typed `JsonSerializer` (M19.5).
- Support `Monitor`, `lock`, `SemaphoreSlim`, scalar `Volatile` operations, task completion sources, cancellation registration and concurrent collections (M19.6).
- Verify a data-transformation program that parses, sorts, processes files asynchronously, emits typed JSON and uses concurrent collections (M19.7).
- Support overlapped asynchronous file operations (`ReadAsync`, `WriteAsync`, `FlushAsync`) on a bounded native I/O executor (M18.3).
- Support asynchronous stream disposal (`IAsyncDisposable`, `DisposeAsync`), `Stream.CopyToAsync`, and `File.ReadAllBytesAsync`/`WriteAllBytesAsync`/`ReadAllTextAsync`/`WriteAllTextAsync` convenience methods with safe shutdown drain (M18.4, M18.5).

### Fixed

- Correct Base64 padding and whitespace, empty regular-expression repetitions, self-addition to a list, and preservation of a file when a self-copy is rejected.

## 0.4.1

### Added

- Support monotonic asynchronous task delays and external completion without occupying a worker thread (M18.1).
- Support cancellation tokens and task composition with `WhenAll` and `WhenAny` (M18.2).
- Bundle ArcSharp application development and memory diagnostics agent skills with both NuGet packages, with installation instructions.

## 0.4.0

### Added

- Support source libraries through local project references and transitive NuGet source packages, including `--check`, origin-labelled diagnostics, `--nowarn` and reserved library namespaces (M14).
- Emit native shared libraries with explicit C ABI exports, generated C headers, thread-affine lifecycle and exception status codes (M15).
- Support process arguments, redirected console streams, environment lookup, files, directories, UTF-8 text, integer parsing, clocks, in-memory streams and streaming JSON (M16).
- Execute parallel `Task.Run` jobs on a native worker pool with `Task.WhenAll`, selective atomic reference counting, safe shared-slot acquisition, integer `Interlocked` operations and thread-local unwinding (M17).

### Changed

- Extend the verification harness to exercise source libraries, native exports, streaming I/O and shared-object lifetimes across native targets.

## 0.3.1

### Added

- Pass compiler arguments in response files using `@<file>`. Each line supplies one argument, including paths with spaces. ([#70](https://github.com/bolorundurowb/ArcSharp/pull/70))
- Use `--origin <label>` to label subsequent source inputs. The compiler includes the origin in missing-source errors. ([#70](https://github.com/bolorundurowb/ArcSharp/pull/70))
- Include a README with installation and usage instructions in the SDK NuGet package.

### Changed

- Run sample verification only for relevant changes on pull requests. Tagged releases still run the full verification matrix. ([#72](https://github.com/bolorundurowb/ArcSharp/pull/72))
- Publish the GitHub release after both NuGet pushes succeed. Test the SDK package with each compiler archive during release verification. ([#71](https://github.com/bolorundurowb/ArcSharp/pull/71))

## 0.3.0

### Added

- Add the ArcSharp language server with editor diagnostics and navigation. ([#66](https://github.com/bolorundurowb/ArcSharp/pull/66))
- Add per-user installers for Windows x64, Linux x64 and macOS ARM64. ([#64](https://github.com/bolorundurowb/ArcSharp/pull/64))
- Publish the user guides on GitHub Pages. ([#65](https://github.com/bolorundurowb/ArcSharp/pull/65))

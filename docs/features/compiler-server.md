# Compiler server

`arcsharp --server` keeps one compiler process alive and accepts compile
requests on standard input. The verification harness uses this mode so each
sample still compiles as its own program, without paying process start, LLVM
library load and core-library parse on every invocation.

## Protocol

The server reads one JSON object per line from standard input and writes one
JSON object per line to standard output.

A compile request looks like this:

```json
{"args":["samples/inherit.cs","-o","inherit","--target","windows","--verify","--run"],"environment":{"ARC_CHECK":"1"}}
```

`args` is the ordinary compiler command line. `environment` is optional and
applies only to child processes started for that request, such as Clang and
`--run`. The response is:

```json
{"exitCode":0,"out":"sum=42\r\n","err":"[arcsharp] wrote inherit.exe\r\n"}
```

`{"quit":true}` stops the server. A request that throws is reported as
`exitCode` 1 and the server stays up for the next request.

Standard output of the server is reserved for these responses. Compiler
progress, diagnostics and `--run` output travel in the `out` and `err` fields.

## What stays the same

Each request parses its own options, reparses user and source-library inputs,
creates its own Roslyn compilation and semantic models, and writes its own
output files. The process reuses immutable syntax trees for the embedded core
library and global using directive. It also reuses the reference metadata
while the assembly bytes match. A reference replacement or missing file is
observed on the next request, including replacements with the same size and
timestamp.

Syntax-only inventories identify type declarations, finalisers and export
candidates. Partial methods remain candidates because another declaration can
supply their attributes. Semantic diagnostics and lifetime rules still run
against each compilation, including embedded source. `--lower-all` retains
full library lowering and export inspection. A failed compile does not
change the next request. `--emit-llvm`, `--check`, `--library` and `--verify`
behave as they do on the ordinary command line.

`tools/verify.ps1` starts servers on demand and reuses idle servers across
samples. Each server processes one request at a time. The harness stops all
servers on exit. Child processes receive end of input so they cannot consume
protocol messages.

## Verification and measurements

On Windows x64 with the Release compiler and .NET SDK 11.0.101, five
`samples/inherit.cs --check` requests after a warm-up gave these medians.

| Mode | Before | After |
|---|---:|---:|
| Cold CLI process | 1,336.9 ms | 1,267.1 ms |
| Warm compiler server | 287.7 ms | 188.0 ms |

Separate instrumented builds measured five warm requests after five warm-up
requests. Phase medians are independent measurements. Lowering includes
export discovery.

| Phase | Before (ms) | After (ms) |
|---|---:|---:|
| Create compilation inputs | 62.206 | 1.689 |
| Roslyn diagnostics | 84.736 | 73.132 |
| Unsupported syntax walker | 29.166 | 28.702 |
| Lifetime walker | 50.180 | 58.329 |
| Finaliser discovery and checks | 18.540 | 0.251 |
| Export discovery | 23.205 | 0.025 |
| Total lowering | 169.090 | 129.141 |

The full native verification harness passed 387 checks. The server alternated
executable, library, invalid and edited inputs, comparing their diagnostic
text, exit codes and emitted IR with independent CLI requests. The same
comparison against the original compiler produced matching results. A
separate test replaced the reference assembly with a same-length image whose
timestamp was preserved, observed `CS0117`, restored the original and obtained
a successful check. Removing the assembly produced `ARC2001`; restoring it
again succeeded without restarting the server.

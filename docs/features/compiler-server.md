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

Each request parses its own options, binds its own inputs with the embedded
core library, and writes its own output files. A failed compile does not
change the next request. `--emit-llvm`, `--check`, `--library` and `--verify`
behave as they do on the ordinary command line.

`tools/verify.ps1` starts servers on demand and reuses idle servers across
samples. Each server processes one request at a time. The harness stops all
servers on exit. Child processes receive end of input so they cannot consume
protocol messages.

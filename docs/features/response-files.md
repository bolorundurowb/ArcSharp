# Response files and input origins

The compiler accepts `@<file>` and `--origin <label>` as part of
[M14, shared source libraries](../roadmap.md#m14--shared-source-libraries).
The [command-line reference](../cli-reference.md#response-files-and-origin-labels)
describes the format and gives a complete example.

Each response-file line supplies a single argument. This lets a future SDK
writer put a path containing spaces on its own line without shell quoting.
Expansion happens before option parsing, so the same options work on either
side of a response-file boundary. Rejecting nested files keeps expansion
finite and gives a file and line for a misplaced include.

The driver keeps each source's path and optional origin together in the
supplied order. Roslyn receives those paths in the same order, and the first
path still supplies the default output name. A missing-file error can
identify the owner immediately. The [library diagnostics](library-diagnostics.md) use the same labels. When the SDK assembles a dependency list in steps 6 and 7, it
will put application inputs first, then order libraries with dependencies
before dependants and paths in ordinal order within each source group.

The verification harness builds the existing two-file sample with a direct
application input and a response file containing the library source and
compiler options. It also checks a missing response file, a nested reference,
a missing origin value and a label change that carries across the boundary.

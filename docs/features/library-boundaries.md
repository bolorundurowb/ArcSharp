# Source library boundaries

ArcSharp compiles an application and its libraries together. Pass the
application files first, then use `--origin` before each library's files.
The label identifies the owner of a diagnostic and marks those inputs for
the namespace check. Without a label the compiler treats a file as
application source, even in `--check` mode.

## Rules for library authors

- Choose a namespace you control. Two packages that declare the same type
  can prevent a consumer from compiling.
- Keep `Main` in the application. Put runnable examples in a separate project
  so they cannot compete with the application's entry point.
- Use ordinary `using` directives. A `global using` changes name resolution
  in the application and other libraries.
- Assume consumers can access `internal` types and members. Origin labels
  create no assembly boundary. Use `private` for implementation details
  that only the declaring type needs.
- Break strong cycles in the library with `WeakReference<T>`. Every consumer
  that builds the same cycle will leak it. See the [memory model](../memory-model.md#why-cycles-leak).

## What the compiler enforces

The embedded core library can add types anywhere under `System`. To avoid
future collisions, `ARC2018` rejects a labelled type declaration there,
even when the name is available today. The other authoring rules rely on
the library author and ordinary C# diagnostics.

The frontend checks each declaration's Roslyn namespace before lowering.
This covers escaped identifiers, file-scoped namespaces, nested namespace
blocks and open generics. Each part of a partial type is checked in its
own file, so the diagnostic points to the labelled declaration even when
the application declares another part first. A reference to a core type
or an import of `System` remains valid.

## Verification

The [multi-file sample](../../samples/mf_main.cs) calls an `internal`
method on an `internal` [library type](../../samples/mf_lib.cs).
`tools/verify.ps1` runs it with direct inputs and again with a labelled
response file. Both runs must print `twice=42` and finish with no live
objects. The harness also checks reserved names, similar legal names,
partial types, origin labels and the exemption for application files.

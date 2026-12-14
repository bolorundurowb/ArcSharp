# Library diagnostics

Pass the application files first, then label each library with `--origin`.
The label can be a project name or a package ID and version. For example,
from the repository root after a Release build, run

```powershell
dotnet bin/Release/net11.0/arcsharp.dll --check --origin Graph/1.0 samples/cycle_strong.cs
```

The `ARC3100` warning points to `cycle_strong.cs(1,7)`, the declaration of
`Parent`, and ends with `[from Graph/1.0]`. A cycle spanning several files
gets one warning at the first type listed. Use `WeakReference<T>` to break
a real cycle.

## How the compiler finds the owner

The frontend keeps the label with the Roslyn syntax tree. Two libraries
can ship files with the same name. Looking up the tree also lets the
compiler distinguish separate inputs that use the same path. For duplicate
types, Roslyn identifies the conflicting declaration. The frontend looks up
the other declarations in the same scope by name and generic arity and
includes their paths and labels in the error.

## Warning scope

`--nowarn ARC3100` applies to every input, even files before the option.
This lets a consumer suppress a warning without editing restored source,
but also hides the same warning in the application. Supply an uppercase `ARC` or `CS` prefix and at least four digits.
Repeat the option to suppress another code. Filtering happens before `-Werror` and the warning
count. It preserves errors and information messages and leaves ARC unchanged.

## Verification

`tools/verify.ps1` checks both owners of a duplicate type, the location and
label of a cross-library cycle, selective and repeated suppression, invalid
arguments, and diagnostics that must remain visible. See the
[CLI reference](../cli-reference.md) and [diagnostic guide](../diagnostics.md).

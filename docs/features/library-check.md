# Checking source libraries

From the repository root, check the library half of the multi-file sample with:

```sh
dotnet bin/Release/net11.0/arcsharp.dll --check samples/mf_lib.cs
```

A clean check exits with code 0. Roslyn binds the supplied files together as a
library, so they need no entry point. ArcSharp runs its ordinary syntax,
lifetime and finaliser rules. When Roslyn binding succeeds, ArcSharp lowers
the bodies, checks definite assignment and strong cycles, and reports the
same frontend diagnostics as an application build. Errors exit with code 1.
Warnings also exit with code 1 when `-Werror` is present.

On a successful check the driver finishes ownership analysis, including any
requested `--dump-ownership` output, before it creates an LLVM context.
Checking writes no build artefacts, even with `-o`, `--emit-llvm` or `--run`.
It exercises neither native code generation nor runtime ARC accounting.

## Coverage of generic code

Roslyn binds generic definitions and the source-tree rules visit them even
when nothing instantiates them. The verification harness checks that an
unknown name produces `CS0103` and a throw expression produces `ARC3001` in
the same unused generic type. A separate check of an unused generic class
also reported `ARC2015` for a method call on an `in` struct parameter and
`ARC2016` for storing `this` in a static field in the finaliser.

Lowering and the analyses of the bound tree cover the specialisations
requested by the inputs. In the harness, a generic class with a method that
returns an integer literal as `object` passes on its own. Adding a second
source file that calls the method on the closed class exposes the unsupported
boxing conversion (`ARC3001`). To exercise a particular specialisation,
include a source file that uses it in the check.

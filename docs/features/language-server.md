# Language server

This feature is step 4 of [M13, tooling](../roadmap.md#m13--tooling).
`arcsharp-ls` is a Language Server Protocol (LSP) server built on Roslyn's
`AdhocWorkspace`. It gives editors diagnostics, hover information, go-to-definition,
completion, and document symbols for ArcSharp source files without needing a
separate .NET build.

## Build and run

Build the server from the repository root:

```powershell
dotnet build lsp/ArcSharp.LanguageServer/ArcSharp.LanguageServer.csproj -c Release
```

The server communicates over standard input and standard output using JSON-RPC
2.0 with `Content-Length` framing:

```powershell
dotnet lsp/ArcSharp.LanguageServer/bin/Release/net11.0/arcsharp-ls.dll
```

Point any LSP-capable editor at that command for `.cs` files in an ArcSharp
workspace.

## Capabilities

| Feature | LSP method | Behaviour |
|---|---|---|
| Lifecycle | `initialize`, `initialized`, `shutdown`, `exit` | Discovers projects under the workspace root, excluding `bin/`, `obj/`, `.git/`, `.vs/`, and `node_modules/`. Returns exit code `0` after `shutdown`, or `1` otherwise. |
| Document sync | `textDocument/didOpen`, `didChange`, `didSave`, `didClose` | Full-document sync (`TextDocumentSyncKind.Full`). Closing a file reloads it from disk if it exists, or removes it from the workspace. |
| Diagnostics | `textDocument/publishDiagnostics` | Runs Roslyn compilation diagnostics together with `UnsupportedConstructAnalyzer` (`ARC3001`, `ARC3200`) and `StrongCycleAnalyzer` (`ARC3100`). |
| Hover | `textDocument/hover` | Shows the resolved symbol's C# signature in a Markdown code block. |
| Go to definition | `textDocument/definition` | Jumps to symbol declarations across files in the workspace. |
| Completion | `textDocument/completion` | Suggests members after `.` and in-scope symbols elsewhere. |
| Document symbols | `textDocument/documentSymbol` | Returns a hierarchy of namespaces, types, and members. |

## Workspace and diagnostics

Each project uses its evaluated MSBuild `Compile` items, including explicit
includes and exclusions. The server evaluates `.csproj` files under the
workspace roots on startup using `dotnet msbuild -getItem:Compile`. It runs no
build targets. Open trusted workspaces with the SDKs their projects require
available to `dotnet`. Restart the server after changing project membership
on disk. When a project cannot be evaluated, the server reports the failure
to stderr and can still open its files individually.

Files outside these projects are compiled individually. If multiple projects
include a file, its editor buffer updates each project and editor requests use
the first project discovered. Opening, editing, saving or closing a file
refreshes diagnostics for open files in affected projects. Closing a file
clears its diagnostics and restores its on-disk contents to its project.

## Decisions

### Roslyn workspace with the same surface as the compiler

`ArcSharpWorkspace` configures Roslyn's `AdhocWorkspace` with C# 12 parse
options, `ArcSharp.References.dll`, `global using System;`, and the embedded
`corelib/*.cs` sources, matching `RoslynFrontend`. This ensures the editor
reports the same API surface and the same `ARC3xxx` diagnostics as the
compiler.

### No external LSP package

The server implements JSON-RPC 2.0 framing directly with `System.Text.Json`.
This keeps the dependency footprint to `Microsoft.CodeAnalysis.CSharp.Workspaces`
4.8.0 (the same Roslyn line as the compiler and analyser) and avoids third-party
protocol package churn.

### Synthetic documents stay hidden

`global-usings.cs` and embedded `corelib/*.cs` documents are loaded into the
workspace for semantic binding, but diagnostics and go-to-definition results
targeting those synthetic paths are filtered out so editors do not open
non-existent files.

## Verification

`lsp/ArcSharp.LanguageServer.Tests` tests JSON-RPC framing and end-to-end LSP
sessions over anonymous pipes: lifecycle exit codes, clean diagnostics,
`ARC3001` and `ARC3100` reporting, live edits clearing diagnostics, hover,
cross-file go-to-definition, project isolation, cross-file diagnostic refresh, member completion after `.`, and document symbols.
`tools/verify.ps1` runs this test suite as part of the verification harness.

using ArcSharp.Binding;
using ArcSharp.Driver;
using Diagnostic = ArcSharp.Diagnostics.Diagnostic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ArcSharp.Frontend;

public static class RoslynFrontend
{
    public static BoundProgram Bind(IReadOnlyList<SourceInput> inputs, List<(string file, Diagnostic d)> diags, bool library = false, bool lowerAll = false)
    {
        var program = new BoundProgram();
        var reference = ReferenceAssembly();
        if (reference == null)
        {
            diags.Add(("", Error(0, 0, "ARC2001", "the reference assembly ArcSharp.References.dll was not found next to the compiler")));
            return program;
        }

        var parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp12);
        var trees = new List<SyntaxTree>
        {
            // CompilationOptions.Usings is not applied to ordinary compilations.
            CSharpSyntaxTree.ParseText("global using System;", parse, path: "global-usings.cs")
        };
        trees.AddRange(CoreLibrary(parse));
        var origins = new Dictionary<SyntaxTree, string>();
        foreach (var input in inputs)
        {
            var text = File.ReadAllText(input.Path);
            var tree = CSharpSyntaxTree.ParseText(text, parse, path: Path.GetFullPath(input.Path));
            trees.Add(tree);
            if (input.Origin is { } origin)
            {
                origins.Add(tree, origin);
            }
        }

        var options = new CSharpCompilationOptions(
            library ? OutputKind.DynamicallyLinkedLibrary : OutputKind.ConsoleApplication,
            allowUnsafe: true,
            nullableContextOptions: NullableContextOptions.Disable,
            specificDiagnosticOptions: new Dictionary<string, ReportDiagnostic>
            {
                // A trailing '?' is accepted and ignored, matching the current compiler.
                ["CS8632"] = ReportDiagnostic.Suppress,
                // Core library declarations are present in metadata for callers of
                // the reference assembly. ArcSharp binds to their source bodies.
                ["CS0436"] = ReportDiagnostic.Suppress,
                ["CS8019"] = ReportDiagnostic.Suppress
            });
        var compilation = CSharpCompilation.Create(
            "arcsharp-program",
            trees,
            [MetadataReference.CreateFromFile(reference)],
            options);

        var lowering = new RoslynLowering(compilation, diags, origins, lowerAll);
        lowering.CopyRoslynDiagnostics();
        lowering.ReportUnsupportedSyntax();
        lowering.ReportLifetimeRules();
        lowering.ReportFinaliserRules();
        if (lowering.CheckLibraryNamespaces())
        {
            lowering.Lower(program);
        }

        return program;
    }

    // The library written in ArcSharp C#, compiled with every program. The
    // trees come first so that its types are lowered before the program's.
    private static IEnumerable<SyntaxTree> CoreLibrary(CSharpParseOptions parse)
    {
        var assembly = typeof(RoslynFrontend).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith("corelib/", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            yield return CSharpSyntaxTree.ParseText(reader.ReadToEnd(), parse, path: name.Replace('\\', '/'));
        }
    }

    private static string? ReferenceAssembly()
    {
        var dir = Path.GetDirectoryName(typeof(RoslynFrontend).Assembly.Location);
        if (dir == null)
        {
            return null;
        }

        var path = Path.Combine(dir, "ArcSharp.References.dll");
        return File.Exists(path) ? path : null;
    }

    internal static Diagnostic Error(int line, int column, string id, string message) => new()
    {
        Line = line,
        Column = column,
        Id = id,
        Message = message,
        Severity = ArcSharp.Diagnostics.DiagnosticSeverity.Error
    };
}

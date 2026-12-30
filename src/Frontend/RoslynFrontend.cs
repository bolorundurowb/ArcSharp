using System.Collections.Immutable;
using ArcSharp.Binding;
using ArcSharp.Driver;
using Diagnostic = ArcSharp.Diagnostics.Diagnostic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ArcSharp.Frontend;

public static class RoslynFrontend
{
    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp12);
    private static readonly Lazy<ImmutableArray<SyntaxTree>> LibraryTrees = new(() => CoreLibrary().ToImmutableArray());
    private static readonly object ReferenceLock = new();
    private static byte[]? _referenceBytes;
    private static PortableExecutableReference? _reference;

    public static BoundProgram Bind(IReadOnlyList<SourceInput> inputs, List<(string file, Diagnostic d)> diags, bool library = false, bool lowerAll = false)
    {
        var program = new BoundProgram();
        var reference = ReferenceAssembly();
        if (reference == null)
        {
            diags.Add(("", Error(0, 0, "ARC2001", "the reference assembly ArcSharp.References.dll was not found next to the compiler")));
            return program;
        }

        var trees = new List<SyntaxTree>(LibraryTrees.Value);
        var origins = new Dictionary<SyntaxTree, string>();
        foreach (var input in inputs)
        {
            var text = File.ReadAllText(input.Path);
            var tree = CSharpSyntaxTree.ParseText(text, ParseOptions, path: Path.GetFullPath(input.Path));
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
            [reference],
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
    private static IEnumerable<SyntaxTree> CoreLibrary()
    {
        // CompilationOptions.Usings is not applied to ordinary compilations.
        yield return CSharpSyntaxTree.ParseText("global using System;", ParseOptions, path: "global-usings.cs");
        var assembly = typeof(RoslynFrontend).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith("corelib/", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            yield return CSharpSyntaxTree.ParseText(reader.ReadToEnd(), ParseOptions, path: name.Replace('\\', '/'));
        }
    }

    private static PortableExecutableReference? ReferenceAssembly()
    {
        var dir = Path.GetDirectoryName(typeof(RoslynFrontend).Assembly.Location);
        if (dir == null)
        {
            return null;
        }

        var path = Path.Combine(dir, "ArcSharp.References.dll");
        if (!File.Exists(path))
        {
            return null;
        }

        // Compare contents so replacing the reference assembly at the same
        // path (even with unchanged length or timestamp) invalidates the cache.
        // Image-backed references also avoid holding the on-disk file open.
        lock (ReferenceLock)
        {
            var bytes = File.ReadAllBytes(path);
            if (_reference == null || !bytes.AsSpan().SequenceEqual(_referenceBytes))
            {
                _reference = MetadataReference.CreateFromImage(ImmutableArray.CreateRange(bytes), filePath: path);
                _referenceBytes = bytes;
            }

            return _reference;
        }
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

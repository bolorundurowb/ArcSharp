using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ArcSharp.Analyzers.Tests;

// Compiles a snippet in memory and runs one analyser over it. The framework
// reference set comes from the test host, so snippets can use Console,
// WeakReference<T>, arrays, and the rest of the base library.
internal static class AnalyzerTestHost
{
    private static readonly ImmutableArray<MetadataReference> References = LoadReferences();

    public static Task<ImmutableArray<Diagnostic>> AnalyzeAsync(DiagnosticAnalyzer analyzer, string source) =>
        AnalyzeAsync(analyzer, ("Program.cs", source));

    public static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(
        DiagnosticAnalyzer analyzer, params (string Path, string Source)[] inputs)
    {
        var options = new CSharpParseOptions(LanguageVersion.CSharp12);
        var trees = inputs.Select(input => CSharpSyntaxTree.ParseText(input.Source, options, input.Path));
        var compilation = CSharpCompilation.Create(
            "ArcSharpAnalyzerTests",
            trees,
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        return await compilation
            .WithAnalyzers(ImmutableArray.Create(analyzer))
            .GetAnalyzerDiagnosticsAsync();
    }

    private static ImmutableArray<MetadataReference> LoadReferences()
    {
        var trusted = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
            ?? throw new InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES is not available");

        return trusted
            .Split(Path.PathSeparator)
            .Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToImmutableArray();
    }
}

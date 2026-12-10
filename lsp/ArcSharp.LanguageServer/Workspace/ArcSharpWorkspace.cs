using System.Collections.Immutable;
using ArcSharp.Analyzers;
using ArcSharp.LanguageServer.Protocol;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace ArcSharp.LanguageServer.Workspace;

public sealed class ArcSharpWorkspace : IDisposable
{
    private static readonly ImmutableArray<DiagnosticAnalyzer> Analyzers =
    [
        new UnsupportedConstructAnalyzer(),
        new StrongCycleAnalyzer()
    ];

    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        ".git",
        ".vs",
        "node_modules"
    };

    private static readonly SymbolDisplayFormat HoverFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeVariance,
        memberOptions: SymbolDisplayMemberOptions.IncludeParameters
            | SymbolDisplayMemberOptions.IncludeType
            | SymbolDisplayMemberOptions.IncludeContainingType
            | SymbolDisplayMemberOptions.IncludeModifiers,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType
            | SymbolDisplayParameterOptions.IncludeName
            | SymbolDisplayParameterOptions.IncludeParamsRefOut
            | SymbolDisplayParameterOptions.IncludeDefaultValue,
        localOptions: SymbolDisplayLocalOptions.IncludeType,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    private readonly AdhocWorkspace _workspace = new();
    private readonly ImmutableArray<MetadataReference> _references;
    private readonly (string Name, string Source)[] _coreLibrary = LoadEmbeddedCoreLibrary().ToArray();
    private readonly Dictionary<string, List<DocumentId>> _documentsByPath = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ProjectId> _projectsByPath = new(StringComparer.Ordinal);
    private readonly HashSet<string> _syntheticPaths = new(StringComparer.Ordinal);

    public ArcSharpWorkspace(string? referenceAssemblyPath = null)
    {
        var referencePath = referenceAssemblyPath ?? FindReferenceAssembly();
        _references = referencePath is not null
            ? ImmutableArray.Create<MetadataReference>(MetadataReference.CreateFromFile(referencePath))
            : ImmutableArray<MetadataReference>.Empty;
    }

    private ProjectId AddProject(string name, string? projectPath = null)
    {
        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp12);
        var compilationOptions = new CSharpCompilationOptions(
            OutputKind.ConsoleApplication,
            allowUnsafe: true,
            nullableContextOptions: NullableContextOptions.Disable,
            specificDiagnosticOptions: new Dictionary<string, ReportDiagnostic>
            {
                // Match RoslynFrontend: trailing '?' is accepted and ignored,
                // and corelib source bodies shadow reference assembly stubs.
                ["CS8632"] = ReportDiagnostic.Suppress,
                ["CS0436"] = ReportDiagnostic.Suppress,
                ["CS8019"] = ReportDiagnostic.Suppress
            });

        var projectId = ProjectId.CreateNewId(name);
        _workspace.AddProject(ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            name,
            name,
            LanguageNames.CSharp,
            filePath: projectPath,
            compilationOptions: compilationOptions,
            parseOptions: parseOptions,
            metadataReferences: _references));

        AddSyntheticDocument(projectId, "global-usings.cs", "global using System;");
        foreach (var (path, source) in _coreLibrary)
        {
            AddSyntheticDocument(projectId, path, source);
        }

        return projectId;
    }

    public async Task LoadDirectoryAsync(string rootPath, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(rootPath))
        {
            return;
        }

        foreach (var projectPath in EnumerateProjects(Path.GetFullPath(rootPath)).Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var normalisedPath = UriHelpers.NormalizePath(projectPath);
            if (_projectsByPath.ContainsKey(normalisedPath))
            {
                continue;
            }

            var inputs = await ProjectCompileInputs.ReadAsync(projectPath, cancellationToken).ConfigureAwait(false);
            if (inputs is null)
            {
                continue;
            }

            var projectId = AddProject(Path.GetFileNameWithoutExtension(projectPath), projectPath);
            _projectsByPath.Add(normalisedPath, projectId);
            foreach (var file in inputs.DistinctBy(UriHelpers.NormalizePath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var text = ReadSource(file);
                if (text is not null)
                {
                    AddDocument(projectId, file, text);
                }
            }
        }
    }

    public void UpdateDocument(string uri, string text)
    {
        var path = UriHelpers.ToFilePath(uri);
        var key = UriHelpers.NormalizePath(path);
        if (!_documentsByPath.TryGetValue(key, out var documentIds))
        {
            AddDocument(AddProject(Path.GetFileName(path)), path, text);
            return;
        }

        var sourceText = SourceText.From(text);
        var solution = _workspace.CurrentSolution;
        foreach (var documentId in documentIds)
        {
            solution = solution.WithDocumentText(documentId, sourceText);
        }

        _workspace.TryApplyChanges(solution);
    }

    public void CloseDocument(string uri)
    {
        var path = UriHelpers.ToFilePath(uri);
        var key = UriHelpers.NormalizePath(path);
        if (!_documentsByPath.TryGetValue(key, out var documentIds))
        {
            return;
        }

        var solution = _workspace.CurrentSolution;
        var diskText = ReadSource(path);
        foreach (var documentId in documentIds)
        {
            if (solution.GetProject(documentId.ProjectId)?.FilePath is null)
            {
                solution = solution.RemoveProject(documentId.ProjectId);
            }
            else if (diskText is not null)
            {
                solution = solution.WithDocumentText(documentId, SourceText.From(diskText));
            }
            else
            {
                solution = solution.RemoveDocument(documentId);
            }
        }

        documentIds.RemoveAll(id => solution.GetDocument(id) is null);
        if (documentIds.Count == 0)
        {
            _documentsByPath.Remove(key);
        }

        _workspace.TryApplyChanges(solution);
    }

    public IReadOnlyList<ProjectId> GetDocumentProjects(string uri)
    {
        var key = UriHelpers.NormalizePath(UriHelpers.ToFilePath(uri));
        return _documentsByPath.TryGetValue(key, out var documentIds)
            ? documentIds.Select(id => id.ProjectId).ToArray()
            : [];
    }

    public async Task<IReadOnlyDictionary<string, List<LspDiagnostic>>> GetProjectDiagnosticsAsync(
        ProjectId projectId, CancellationToken cancellationToken)
    {
        var results = new Dictionary<string, List<LspDiagnostic>>(StringComparer.Ordinal);
        var project = _workspace.CurrentSolution.GetProject(projectId);
        var compilation = project is null ? null : await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
        if (compilation is null)
        {
            return results;
        }

        var allDiagnostics = await compilation.WithAnalyzers(Analyzers)
            .GetAllDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
        foreach (var diagnostic in allDiagnostics)
        {
            if (diagnostic.Severity == DiagnosticSeverity.Hidden ||
                !diagnostic.Location.IsInSource ||
                diagnostic.Location.SourceTree is not { FilePath: { Length: > 0 } path } ||
                _syntheticPaths.Contains(path))
            {
                continue;
            }

            var key = UriHelpers.NormalizePath(path);
            if (!results.TryGetValue(key, out var diagnostics))
            {
                diagnostics = [];
                results.Add(key, diagnostics);
            }

            diagnostics.Add(new LspDiagnostic(
                Range: ToLspRange(diagnostic.Location.GetLineSpan()),
                Severity: ToLspSeverity(diagnostic.Severity),
                Code: diagnostic.Id,
                Source: "arcsharp",
                Message: diagnostic.GetMessage()));
        }

        return results;
    }

    public async Task<LspHover?> GetHoverAsync(string uri, LspPosition position, CancellationToken cancellationToken)
    {
        var document = GetDocument(uri);
        if (document is null)
        {
            return null;
        }

        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var offset = ToOffset(text, position);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || semanticModel is null)
        {
            return null;
        }

        var token = FindTokenAtOffset(root, offset);
        if (token.IsKind(SyntaxKind.None) || token.Parent is null)
        {
            return null;
        }

        var symbol = ResolveSymbol(semanticModel, token, cancellationToken);
        if (symbol is null)
        {
            return null;
        }

        var display = symbol.ToDisplayString(HoverFormat);
        var markdown = $"```csharp\n{display}\n```";
        var lineSpan = token.GetLocation().GetLineSpan();
        return new LspHover(
            new LspMarkupContent("markdown", markdown),
            ToLspRange(lineSpan));
    }

    public async Task<IReadOnlyList<LspLocation>> GetDefinitionAsync(string uri, LspPosition position, CancellationToken cancellationToken)
    {
        var document = GetDocument(uri);
        if (document is null)
        {
            return [];
        }

        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var offset = ToOffset(text, position);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || semanticModel is null)
        {
            return [];
        }

        var token = FindTokenAtOffset(root, offset);
        if (token.IsKind(SyntaxKind.None) || token.Parent is null)
        {
            return [];
        }

        var symbol = ResolveSymbol(semanticModel, token, cancellationToken);
        if (symbol is null)
        {
            return [];
        }

        var locations = new List<LspLocation>();
        foreach (var location in symbol.Locations)
        {
            if (!location.IsInSource || location.SourceTree is null)
            {
                continue;
            }

            var filePath = location.SourceTree.FilePath;
            if (string.IsNullOrEmpty(filePath) || _syntheticPaths.Contains(filePath))
            {
                continue;
            }

            locations.Add(new LspLocation(
                UriHelpers.FromFilePath(filePath),
                ToLspRange(location.GetLineSpan())));
        }

        return locations;
    }

    public async Task<IReadOnlyList<LspCompletionItem>> GetCompletionAsync(string uri, LspPosition position, CancellationToken cancellationToken)
    {
        var document = GetDocument(uri);
        if (document is null)
        {
            return [];
        }

        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var offset = ToOffset(text, position);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || semanticModel is null)
        {
            return [];
        }

        INamespaceOrTypeSymbol? container = null;
        var searchOffset = offset > 0 ? offset - 1 : 0;
        var token = root.FindToken(searchOffset);
        if (token.IsKind(SyntaxKind.DotToken) && token.Parent is MemberAccessExpressionSyntax memberAccess)
        {
            container = ResolveMemberAccessContainer(semanticModel, memberAccess.Expression, cancellationToken);
        }
        else if (token.Parent is IdentifierNameSyntax && token.Parent.Parent is MemberAccessExpressionSyntax parentAccess && parentAccess.Name == token.Parent)
        {
            container = ResolveMemberAccessContainer(semanticModel, parentAccess.Expression, cancellationToken);
        }

        var symbols = container is not null
            ? semanticModel.LookupSymbols(offset, container)
            : semanticModel.LookupSymbols(offset);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<LspCompletionItem>();
        foreach (var symbol in symbols)
        {
            if (symbol.IsImplicitlyDeclared || string.IsNullOrEmpty(symbol.Name))
            {
                continue;
            }

            if (symbol is IMethodSymbol method && method.MethodKind != MethodKind.Ordinary && method.MethodKind != MethodKind.ReducedExtension)
            {
                continue;
            }

            if (!seen.Add(symbol.Name))
            {
                continue;
            }

            items.Add(new LspCompletionItem(
                Label: symbol.Name,
                Kind: ToCompletionKind(symbol),
                Detail: symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
        }

        items.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.Ordinal));
        return items;
    }

    public async Task<IReadOnlyList<LspDocumentSymbol>> GetDocumentSymbolsAsync(string uri, CancellationToken cancellationToken)
    {
        var document = GetDocument(uri);
        if (document is null)
        {
            return [];
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return [];
        }

        return CollectDocumentSymbols(root.ChildNodes());
    }

    public void Dispose()
    {
        _workspace.Dispose();
    }

    private Document? GetDocument(string uri)
    {
        var key = UriHelpers.NormalizePath(UriHelpers.ToFilePath(uri));
        return _documentsByPath.TryGetValue(key, out var documentIds)
            ? _workspace.CurrentSolution.GetDocument(documentIds[0])
            : null;
    }

    private void AddDocument(ProjectId projectId, string filePath, string text)
    {
        var fullPath = Path.GetFullPath(filePath);
        var key = UriHelpers.NormalizePath(fullPath);
        var documentId = AddWorkspaceDocument(projectId, fullPath, text);
        if (!_documentsByPath.TryGetValue(key, out var documentIds))
        {
            documentIds = [];
            _documentsByPath.Add(key, documentIds);
        }

        documentIds.Add(documentId);
    }

    private void AddSyntheticDocument(ProjectId projectId, string path, string text)
    {
        AddWorkspaceDocument(projectId, path, text);
        _syntheticPaths.Add(path);
    }

    private DocumentId AddWorkspaceDocument(ProjectId projectId, string path, string text)
    {
        var documentId = DocumentId.CreateNewId(projectId, path);
        var documentInfo = DocumentInfo.Create(
            documentId,
            name: Path.GetFileName(path),
            loader: TextLoader.From(TextAndVersion.Create(SourceText.From(text), VersionStamp.Create(), path)),
            filePath: path);
        _workspace.AddDocument(documentInfo);
        return documentId;
    }

    private static IEnumerable<string> EnumerateProjects(string rootPath)
    {
        var options = new EnumerationOptions
        {
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = true
        };
        var pending = new Stack<string>();
        pending.Push(rootPath);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            foreach (var project in Directory.EnumerateFiles(current, "*.csproj", options))
            {
                yield return project;
            }

            foreach (var directory in Directory.EnumerateDirectories(current, "*", options))
            {
                if (!IgnoredDirectories.Contains(Path.GetFileName(directory)))
                {
                    pending.Push(directory);
                }
            }
        }
    }

    private static string? ReadSource(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static IEnumerable<(string name, string source)> LoadEmbeddedCoreLibrary()
    {
        var assembly = typeof(ArcSharpWorkspace).Assembly;
        foreach (var name in assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("corelib/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null)
            {
                continue;
            }

            using var reader = new StreamReader(stream);
            yield return (name.Replace('\\', '/'), reader.ReadToEnd());
        }
    }

    private static string? FindReferenceAssembly()
    {
        var dir = Path.GetDirectoryName(typeof(ArcSharpWorkspace).Assembly.Location);
        if (dir is null)
        {
            return null;
        }

        var path = Path.Combine(dir, "ArcSharp.References.dll");
        return File.Exists(path) ? path : null;
    }

    private static int ToOffset(SourceText text, LspPosition position)
    {
        if (text.Lines.Count == 0)
        {
            return 0;
        }

        var lineIndex = Math.Clamp(position.Line, 0, text.Lines.Count - 1);
        var line = text.Lines[lineIndex];
        var character = Math.Clamp(position.Character, 0, line.Span.Length);
        return line.Start + character;
    }

    private static SyntaxToken FindTokenAtOffset(SyntaxNode root, int offset)
    {
        var clamped = Math.Clamp(offset, 0, Math.Max(0, root.FullSpan.End - 1));
        var token = root.FindToken(clamped);
        if (token.Span.Contains(offset))
        {
            return token;
        }

        if (offset > 0)
        {
            var previous = root.FindToken(offset - 1);
            if (previous.Span.End == offset)
            {
                return previous;
            }
        }

        return token;
    }

    private static ISymbol? ResolveSymbol(SemanticModel semanticModel, SyntaxToken token, CancellationToken cancellationToken)
    {
        var node = token.Parent;
        if (node is null)
        {
            return null;
        }

        var declared = semanticModel.GetDeclaredSymbol(node, cancellationToken);
        if (declared is not null)
        {
            return declared;
        }

        var info = semanticModel.GetSymbolInfo(node, cancellationToken);
        if (info.Symbol is not null)
        {
            return info.Symbol;
        }

        if (info.CandidateSymbols.Length > 0)
        {
            return info.CandidateSymbols[0];
        }

        var typeInfo = semanticModel.GetTypeInfo(node, cancellationToken);
        return typeInfo.Type;
    }

    private static INamespaceOrTypeSymbol? ResolveMemberAccessContainer(
        SemanticModel semanticModel,
        ExpressionSyntax expression,
        CancellationToken cancellationToken)
    {
        var typeInfo = semanticModel.GetTypeInfo(expression, cancellationToken);
        if (typeInfo.Type is not null && typeInfo.Type.TypeKind != TypeKind.Error)
        {
            return typeInfo.Type;
        }

        var symbolInfo = semanticModel.GetSymbolInfo(expression, cancellationToken);
        return symbolInfo.Symbol as INamespaceOrTypeSymbol;
    }

    private static LspRange ToLspRange(FileLinePositionSpan span) => new(
        new LspPosition(span.StartLinePosition.Line, span.StartLinePosition.Character),
        new LspPosition(span.EndLinePosition.Line, span.EndLinePosition.Character));

    private static int ToLspSeverity(DiagnosticSeverity severity) => severity switch
    {
        DiagnosticSeverity.Error => LspDiagnosticSeverity.Error,
        DiagnosticSeverity.Warning => LspDiagnosticSeverity.Warning,
        DiagnosticSeverity.Info => LspDiagnosticSeverity.Information,
        _ => LspDiagnosticSeverity.Hint
    };

    private static int ToCompletionKind(ISymbol symbol) => symbol switch
    {
        IMethodSymbol => LspCompletionItemKind.Method,
        IPropertySymbol => LspCompletionItemKind.Property,
        IFieldSymbol field when field.ContainingType?.TypeKind == TypeKind.Enum => LspCompletionItemKind.EnumMember,
        IFieldSymbol field when field.IsConst => LspCompletionItemKind.Constant,
        IFieldSymbol => LspCompletionItemKind.Field,
        IEventSymbol => LspCompletionItemKind.Event,
        ILocalSymbol or IParameterSymbol => LspCompletionItemKind.Variable,
        INamedTypeSymbol type => type.TypeKind switch
        {
            TypeKind.Interface => LspCompletionItemKind.Interface,
            TypeKind.Struct => LspCompletionItemKind.Struct,
            TypeKind.Enum => LspCompletionItemKind.Enum,
            _ => LspCompletionItemKind.Class
        },
        ITypeParameterSymbol => LspCompletionItemKind.TypeParameter,
        INamespaceSymbol => LspCompletionItemKind.Module,
        _ => LspCompletionItemKind.Variable
    };

    private static List<LspDocumentSymbol> CollectDocumentSymbols(IEnumerable<SyntaxNode> nodes)
    {
        var results = new List<LspDocumentSymbol>();
        foreach (var node in nodes)
        {
            switch (node)
            {
                case BaseNamespaceDeclarationSyntax ns:
                    results.Add(new LspDocumentSymbol(
                        Name: ns.Name.ToString(),
                        Detail: null,
                        Kind: LspSymbolKind.Namespace,
                        Range: ToLspRange(ns.GetLocation().GetLineSpan()),
                        SelectionRange: ToLspRange(ns.Name.GetLocation().GetLineSpan()),
                        Children: CollectDocumentSymbols(ns.Members)));
                    break;

                case TypeDeclarationSyntax typeDecl:
                    var kind = typeDecl switch
                    {
                        InterfaceDeclarationSyntax => LspSymbolKind.Interface,
                        StructDeclarationSyntax => LspSymbolKind.Struct,
                        _ => LspSymbolKind.Class
                    };
                    results.Add(new LspDocumentSymbol(
                        Name: typeDecl.Identifier.Text,
                        Detail: null,
                        Kind: kind,
                        Range: ToLspRange(typeDecl.GetLocation().GetLineSpan()),
                        SelectionRange: ToLspRange(typeDecl.Identifier.GetLocation().GetLineSpan()),
                        Children: CollectDocumentSymbols(typeDecl.Members)));
                    break;

                case EnumDeclarationSyntax enumDecl:
                    var enumMembers = enumDecl.Members.Select(member => new LspDocumentSymbol(
                        Name: member.Identifier.Text,
                        Detail: null,
                        Kind: LspSymbolKind.EnumMember,
                        Range: ToLspRange(member.GetLocation().GetLineSpan()),
                        SelectionRange: ToLspRange(member.Identifier.GetLocation().GetLineSpan()))).ToList();
                    results.Add(new LspDocumentSymbol(
                        Name: enumDecl.Identifier.Text,
                        Detail: null,
                        Kind: LspSymbolKind.Enum,
                        Range: ToLspRange(enumDecl.GetLocation().GetLineSpan()),
                        SelectionRange: ToLspRange(enumDecl.Identifier.GetLocation().GetLineSpan()),
                        Children: enumMembers));
                    break;

                case MethodDeclarationSyntax method:
                    results.Add(new LspDocumentSymbol(
                        Name: method.Identifier.Text,
                        Detail: method.ParameterList.ToString(),
                        Kind: LspSymbolKind.Method,
                        Range: ToLspRange(method.GetLocation().GetLineSpan()),
                        SelectionRange: ToLspRange(method.Identifier.GetLocation().GetLineSpan())));
                    break;

                case ConstructorDeclarationSyntax ctor:
                    results.Add(new LspDocumentSymbol(
                        Name: ctor.Identifier.Text,
                        Detail: ctor.ParameterList.ToString(),
                        Kind: LspSymbolKind.Constructor,
                        Range: ToLspRange(ctor.GetLocation().GetLineSpan()),
                        SelectionRange: ToLspRange(ctor.Identifier.GetLocation().GetLineSpan())));
                    break;

                case PropertyDeclarationSyntax prop:
                    results.Add(new LspDocumentSymbol(
                        Name: prop.Identifier.Text,
                        Detail: prop.Type.ToString(),
                        Kind: LspSymbolKind.Property,
                        Range: ToLspRange(prop.GetLocation().GetLineSpan()),
                        SelectionRange: ToLspRange(prop.Identifier.GetLocation().GetLineSpan())));
                    break;

                case FieldDeclarationSyntax field:
                    var isConst = field.Modifiers.Any(SyntaxKind.ConstKeyword);
                    foreach (var variable in field.Declaration.Variables)
                    {
                        results.Add(new LspDocumentSymbol(
                            Name: variable.Identifier.Text,
                            Detail: field.Declaration.Type.ToString(),
                            Kind: isConst ? LspSymbolKind.Constant : LspSymbolKind.Field,
                            Range: ToLspRange(field.GetLocation().GetLineSpan()),
                            SelectionRange: ToLspRange(variable.Identifier.GetLocation().GetLineSpan())));
                    }
                    break;

                case EventFieldDeclarationSyntax eventField:
                    foreach (var variable in eventField.Declaration.Variables)
                    {
                        results.Add(new LspDocumentSymbol(
                            Name: variable.Identifier.Text,
                            Detail: eventField.Declaration.Type.ToString(),
                            Kind: LspSymbolKind.Event,
                            Range: ToLspRange(eventField.GetLocation().GetLineSpan()),
                            SelectionRange: ToLspRange(variable.Identifier.GetLocation().GetLineSpan())));
                    }
                    break;

                case DelegateDeclarationSyntax del:
                    results.Add(new LspDocumentSymbol(
                        Name: del.Identifier.Text,
                        Detail: del.ParameterList.ToString(),
                        Kind: LspSymbolKind.Class,
                        Range: ToLspRange(del.GetLocation().GetLineSpan()),
                        SelectionRange: ToLspRange(del.Identifier.GetLocation().GetLineSpan())));
                    break;
            }
        }

        return results;
    }
}

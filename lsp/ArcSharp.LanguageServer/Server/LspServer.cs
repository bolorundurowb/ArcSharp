using System.Text.Json;
using ArcSharp.LanguageServer.Protocol;
using ArcSharp.LanguageServer.Workspace;
using Microsoft.CodeAnalysis;

namespace ArcSharp.LanguageServer.Server;

public sealed class LspServer
{
    private readonly JsonRpcTransport _transport;
    private readonly ArcSharpWorkspace _workspace;
    private readonly Dictionary<string, string> _openDocuments = new(StringComparer.Ordinal);
    private bool _shutdownRequested;
    private bool _exitRequested;

    public LspServer(JsonRpcTransport transport, ArcSharpWorkspace workspace)
    {
        _transport = transport;
        _workspace = workspace;
    }

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        while (!_exitRequested && !cancellationToken.IsCancellationRequested)
        {
            using var message = await _transport.ReadMessageAsync(cancellationToken).ConfigureAwait(false);
            if (message is null)
            {
                break;
            }

            await HandleMessageAsync(message.RootElement, cancellationToken).ConfigureAwait(false);
        }

        return _shutdownRequested ? 0 : 1;
    }

    private async Task HandleMessageAsync(JsonElement root, CancellationToken cancellationToken)
    {
        if (!root.TryGetProperty("method", out var methodProp) || methodProp.ValueKind != JsonValueKind.String)
        {
            return;
        }

        var method = methodProp.GetString()!;
        var hasId = root.TryGetProperty("id", out var idElement) && idElement.ValueKind != JsonValueKind.Undefined;
        var hasParams = root.TryGetProperty("params", out var paramsElement) && paramsElement.ValueKind != JsonValueKind.Undefined;

        switch (method)
        {
            case "initialize":
                if (hasParams)
                {
                    await LoadWorkspaceFoldersAsync(paramsElement, cancellationToken).ConfigureAwait(false);
                }

                if (hasId)
                {
                    await SendResultAsync(idElement, CreateInitializeResult(), cancellationToken).ConfigureAwait(false);
                }
                break;

            case "initialized":
                break;

            case "shutdown":
                _shutdownRequested = true;
                if (hasId)
                {
                    await SendResultAsync(idElement, null, cancellationToken).ConfigureAwait(false);
                }
                break;

            case "exit":
                _exitRequested = true;
                break;

            case "textDocument/didOpen":
                if (hasParams)
                {
                    await HandleDidOpenAsync(paramsElement, cancellationToken).ConfigureAwait(false);
                }
                break;

            case "textDocument/didChange":
                if (hasParams)
                {
                    await HandleDidChangeAsync(paramsElement, cancellationToken).ConfigureAwait(false);
                }
                break;

            case "textDocument/didSave":
                if (hasParams)
                {
                    await HandleDidSaveAsync(paramsElement, cancellationToken).ConfigureAwait(false);
                }
                break;

            case "textDocument/didClose":
                if (hasParams)
                {
                    await HandleDidCloseAsync(paramsElement, cancellationToken).ConfigureAwait(false);
                }
                break;

            case "textDocument/hover":
                if (hasId)
                {
                    var hover = hasParams
                        ? await HandleHoverAsync(paramsElement, cancellationToken).ConfigureAwait(false)
                        : null;
                    await SendResultAsync(idElement, hover, cancellationToken).ConfigureAwait(false);
                }
                break;

            case "textDocument/definition":
                if (hasId)
                {
                    var locations = hasParams
                        ? await HandleDefinitionAsync(paramsElement, cancellationToken).ConfigureAwait(false)
                        : Array.Empty<LspLocation>();
                    await SendResultAsync(idElement, locations, cancellationToken).ConfigureAwait(false);
                }
                break;

            case "textDocument/completion":
                if (hasId)
                {
                    var items = hasParams
                        ? await HandleCompletionAsync(paramsElement, cancellationToken).ConfigureAwait(false)
                        : Array.Empty<LspCompletionItem>();
                    await SendResultAsync(idElement, items, cancellationToken).ConfigureAwait(false);
                }
                break;

            case "textDocument/documentSymbol":
                if (hasId)
                {
                    var symbols = hasParams
                        ? await HandleDocumentSymbolAsync(paramsElement, cancellationToken).ConfigureAwait(false)
                        : Array.Empty<LspDocumentSymbol>();
                    await SendResultAsync(idElement, symbols, cancellationToken).ConfigureAwait(false);
                }
                break;

            default:
                if (hasId)
                {
                    await SendErrorAsync(idElement, -32601, $"Method not found: {method}", cancellationToken).ConfigureAwait(false);
                }
                break;
        }
    }

    private async Task LoadWorkspaceFoldersAsync(JsonElement initializeParams, CancellationToken cancellationToken)
    {
        if (initializeParams.TryGetProperty("workspaceFolders", out var folders) && folders.ValueKind == JsonValueKind.Array)
        {
            var loadedAny = false;
            foreach (var folder in folders.EnumerateArray())
            {
                if (folder.TryGetProperty("uri", out var uriProp) && uriProp.ValueKind == JsonValueKind.String)
                {
                    var uri = uriProp.GetString();
                    if (!string.IsNullOrEmpty(uri))
                    {
                        await _workspace.LoadDirectoryAsync(UriHelpers.ToFilePath(uri), cancellationToken).ConfigureAwait(false);
                        loadedAny = true;
                    }
                }
            }

            if (loadedAny)
            {
                return;
            }
        }

        if (initializeParams.TryGetProperty("rootUri", out var rootUriProp) && rootUriProp.ValueKind == JsonValueKind.String)
        {
            var rootUri = rootUriProp.GetString();
            if (!string.IsNullOrEmpty(rootUri))
            {
                await _workspace.LoadDirectoryAsync(UriHelpers.ToFilePath(rootUri), cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        if (initializeParams.TryGetProperty("rootPath", out var rootPathProp) && rootPathProp.ValueKind == JsonValueKind.String)
        {
            var rootPath = rootPathProp.GetString();
            if (!string.IsNullOrEmpty(rootPath))
            {
                await _workspace.LoadDirectoryAsync(rootPath, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task HandleDidOpenAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        if (!parameters.TryGetProperty("textDocument", out var doc))
        {
            return;
        }

        var uri = doc.GetProperty("uri").GetString();
        var text = doc.GetProperty("text").GetString();
        if (uri is null || text is null)
        {
            return;
        }

        _openDocuments[UriHelpers.NormalizePath(UriHelpers.ToFilePath(uri))] = uri;
        _workspace.UpdateDocument(uri, text);
        await PublishProjectDiagnosticsAsync(uri, cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleDidChangeAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        if (!parameters.TryGetProperty("textDocument", out var doc) ||
            !parameters.TryGetProperty("contentChanges", out var changes) ||
            changes.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var uri = doc.GetProperty("uri").GetString();
        if (uri is null)
        {
            return;
        }

        string? latestText = null;
        foreach (var change in changes.EnumerateArray())
        {
            if (change.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
            {
                latestText = textProp.GetString();
            }
        }

        if (latestText is null)
        {
            return;
        }

        _workspace.UpdateDocument(uri, latestText);
        await PublishProjectDiagnosticsAsync(uri, cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleDidSaveAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        if (!parameters.TryGetProperty("textDocument", out var doc))
        {
            return;
        }

        var uri = doc.GetProperty("uri").GetString();
        if (uri is null)
        {
            return;
        }

        if (parameters.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
        {
            var text = textProp.GetString();
            if (text is not null)
            {
                _workspace.UpdateDocument(uri, text);
            }
        }

        await PublishProjectDiagnosticsAsync(uri, cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleDidCloseAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        if (!parameters.TryGetProperty("textDocument", out var doc))
        {
            return;
        }

        var uri = doc.GetProperty("uri").GetString();
        if (uri is null)
        {
            return;
        }

        _openDocuments.Remove(UriHelpers.NormalizePath(UriHelpers.ToFilePath(uri)));
        var affectedProjects = _workspace.GetDocumentProjects(uri);
        _workspace.CloseDocument(uri);
        await PublishDiagnosticsListAsync(uri, [], cancellationToken).ConfigureAwait(false);
        await PublishProjectDiagnosticsAsync(affectedProjects, cancellationToken).ConfigureAwait(false);
    }

    private async Task<LspHover?> HandleHoverAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        if (!TryGetDocumentAndPosition(parameters, out var uri, out var position))
        {
            return null;
        }

        return await _workspace.GetHoverAsync(uri, position, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<LspLocation>> HandleDefinitionAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        if (!TryGetDocumentAndPosition(parameters, out var uri, out var position))
        {
            return Array.Empty<LspLocation>();
        }

        return await _workspace.GetDefinitionAsync(uri, position, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<LspCompletionItem>> HandleCompletionAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        if (!TryGetDocumentAndPosition(parameters, out var uri, out var position))
        {
            return Array.Empty<LspCompletionItem>();
        }

        return await _workspace.GetCompletionAsync(uri, position, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<LspDocumentSymbol>> HandleDocumentSymbolAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        if (!parameters.TryGetProperty("textDocument", out var doc) ||
            !doc.TryGetProperty("uri", out var uriProp) ||
            uriProp.ValueKind != JsonValueKind.String)
        {
            return Array.Empty<LspDocumentSymbol>();
        }

        var uri = uriProp.GetString();
        if (uri is null)
        {
            return Array.Empty<LspDocumentSymbol>();
        }

        return await _workspace.GetDocumentSymbolsAsync(uri, cancellationToken).ConfigureAwait(false);
    }

    private Task PublishProjectDiagnosticsAsync(string uri, CancellationToken cancellationToken) =>
        PublishProjectDiagnosticsAsync(_workspace.GetDocumentProjects(uri), cancellationToken);

    private async Task PublishProjectDiagnosticsAsync(IReadOnlyList<ProjectId> affectedProjects, CancellationToken cancellationToken)
    {
        var projectDiagnostics = new Dictionary<ProjectId, IReadOnlyDictionary<string, List<LspDiagnostic>>>();
        foreach (var (path, uri) in _openDocuments)
        {
            var projectId = _workspace.GetDocumentProjects(uri).FirstOrDefault();
            if (projectId is null || !affectedProjects.Contains(projectId))
            {
                continue;
            }

            if (!projectDiagnostics.TryGetValue(projectId, out var diagnostics))
            {
                diagnostics = await _workspace.GetProjectDiagnosticsAsync(projectId, cancellationToken).ConfigureAwait(false);
                projectDiagnostics.Add(projectId, diagnostics);
            }

            IReadOnlyList<LspDiagnostic> fileDiagnostics = diagnostics.TryGetValue(path, out var items) ? items : [];
            await PublishDiagnosticsListAsync(uri, fileDiagnostics, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task PublishDiagnosticsListAsync(string uri, IReadOnlyList<LspDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        var notification = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "textDocument/publishDiagnostics",
            ["params"] = new Dictionary<string, object?>
            {
                ["uri"] = uri,
                ["diagnostics"] = diagnostics
            }
        };

        return _transport.WriteMessageAsync(notification, cancellationToken);
    }

    private Task SendResultAsync(JsonElement id, object? result, CancellationToken cancellationToken)
    {
        var response = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = ExtractId(id),
            ["result"] = result
        };

        return _transport.WriteMessageAsync(response, cancellationToken);
    }

    private Task SendErrorAsync(JsonElement id, int code, string message, CancellationToken cancellationToken)
    {
        var response = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = ExtractId(id),
            ["error"] = new Dictionary<string, object?>
            {
                ["code"] = code,
                ["message"] = message
            }
        };

        return _transport.WriteMessageAsync(response, cancellationToken);
    }

    private static object? ExtractId(JsonElement id) => id.ValueKind switch
    {
        JsonValueKind.Number when id.TryGetInt64(out var l) => l,
        JsonValueKind.String => id.GetString(),
        _ => null
    };

    private static bool TryGetDocumentAndPosition(JsonElement parameters, out string uri, out LspPosition position)
    {
        uri = "";
        position = new LspPosition(0, 0);

        if (!parameters.TryGetProperty("textDocument", out var doc) ||
            !doc.TryGetProperty("uri", out var uriProp) ||
            uriProp.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        if (!parameters.TryGetProperty("position", out var posProp) ||
            !posProp.TryGetProperty("line", out var lineProp) ||
            !posProp.TryGetProperty("character", out var charProp))
        {
            return false;
        }

        var parsedUri = uriProp.GetString();
        if (parsedUri is null)
        {
            return false;
        }

        uri = parsedUri;
        position = new LspPosition(lineProp.GetInt32(), charProp.GetInt32());
        return true;
    }

    private static Dictionary<string, object?> CreateInitializeResult() => new()
    {
        ["capabilities"] = new Dictionary<string, object?>
        {
            ["textDocumentSync"] = new Dictionary<string, object?>
            {
                ["openClose"] = true,
                ["change"] = 1,
                ["save"] = new Dictionary<string, object?> { ["includeText"] = true }
            },
            ["hoverProvider"] = true,
            ["definitionProvider"] = true,
            ["completionProvider"] = new Dictionary<string, object?>
            {
                ["triggerCharacters"] = new[] { "." }
            },
            ["documentSymbolProvider"] = true
        },
        ["serverInfo"] = new Dictionary<string, object?>
        {
            ["name"] = "arcsharp-ls",
            ["version"] = "0.2.0"
        }
    };
}

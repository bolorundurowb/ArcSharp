using System.IO.Pipes;
using System.Text.Json;
using ArcSharp.LanguageServer.Protocol;
using ArcSharp.LanguageServer.Server;
using ArcSharp.LanguageServer.Workspace;
using Xunit;

namespace ArcSharp.LanguageServer.Tests;

public sealed class LspServerTests
{
    [Fact]
    public async Task InitializeShutdownAndExitReturnsZero()
    {
        await using var harness = new ServerTestHarness();
        var init = await harness.SendRequestAsync("initialize", new { rootUri = (string?)null });
        Assert.True(init.GetProperty("result").GetProperty("capabilities").GetProperty("hoverProvider").GetBoolean());
        Assert.True(init.GetProperty("result").GetProperty("capabilities").GetProperty("definitionProvider").GetBoolean());
        Assert.True(init.GetProperty("result").GetProperty("capabilities").GetProperty("documentSymbolProvider").GetBoolean());

        await harness.SendNotificationAsync("initialized", new { });
        var shutdown = await harness.SendRequestAsync("shutdown", null);
        Assert.Equal(JsonValueKind.Null, shutdown.GetProperty("result").ValueKind);

        await harness.SendNotificationAsync("exit", null);
        var exitCode = await harness.WaitForExitAsync();
        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task ExitWithoutShutdownReturnsOne()
    {
        await using var harness = new ServerTestHarness();
        await harness.SendNotificationAsync("exit", null);
        var exitCode = await harness.WaitForExitAsync();
        Assert.Equal(1, exitCode);
    }

    [Fact]
    public async Task DidOpenValidArcSharpCodePublishesNoDiagnostics()
    {
        await using var harness = new ServerTestHarness();
        await harness.InitializeAsync();

        var uri = harness.FileUri("Valid.cs");
        await harness.OpenDocumentAsync(uri, """
            class Program
            {
                static void Main()
                {
                    Console.WriteLine("hello");
                }
            }
            """);

        var notification = await harness.ReadNotificationAsync("textDocument/publishDiagnostics");
        var diagnostics = notification.GetProperty("params").GetProperty("diagnostics");
        Assert.Equal(0, diagnostics.GetArrayLength());
    }

    [Fact]
    public async Task DidOpenUnsupportedConstructPublishesArc3001()
    {
        await using var harness = new ServerTestHarness();
        await harness.InitializeAsync();

        var uri = harness.FileUri("Unsupported.cs");
        await harness.OpenDocumentAsync(uri, """
            class Program
            {
                static void Main()
                {
                    object gate = new object();
                    lock (gate) { }
                }
            }
            """);

        var notification = await harness.ReadNotificationAsync("textDocument/publishDiagnostics");
        var codes = GetDiagnosticCodes(notification);
        Assert.Contains("ARC3001", codes);
    }

    [Fact]
    public async Task DidOpenStrongCyclePublishesArc3100()
    {
        await using var harness = new ServerTestHarness();
        await harness.InitializeAsync();

        var uri = harness.FileUri("Cycle.cs");
        await harness.OpenDocumentAsync(uri, """
            class Node
            {
                public Node Next;
            }

            class Program
            {
                static void Main()
                {
                    var n = new Node();
                }
            }
            """);

        var notification = await harness.ReadNotificationAsync("textDocument/publishDiagnostics");
        var codes = GetDiagnosticCodes(notification);
        Assert.Contains("ARC3100", codes);
    }

    [Fact]
    public async Task DidChangeClearsDiagnosticWhenFixed()
    {
        await using var harness = new ServerTestHarness();
        await harness.InitializeAsync();

        var uri = harness.FileUri("Edit.cs");
        await harness.OpenDocumentAsync(uri, """
            class Program
            {
                static void Main()
                {
                    object gate = new object();
                    lock (gate) { }
                }
            }
            """);

        var initial = await harness.ReadNotificationAsync("textDocument/publishDiagnostics");
        Assert.Contains("ARC3001", GetDiagnosticCodes(initial));

        await harness.ChangeDocumentAsync(uri, """
            class Program
            {
                static void Main()
                {
                    Console.WriteLine("fixed");
                }
            }
            """);

        var updated = await harness.ReadNotificationAsync("textDocument/publishDiagnostics");
        Assert.Equal(0, updated.GetProperty("params").GetProperty("diagnostics").GetArrayLength());
    }

    [Fact]
    public async Task WorkspaceKeepsProjectCompileItemsAndLooseFilesSeparate()
    {
        await using var harness = new ServerTestHarness();
        const string program = "class Program { static void Main() { } }";
        const string project = """
            <Project Sdk="Microsoft.NET.Sdk">
                <ItemGroup>
                    <Compile Remove="Excluded.cs" />
                </ItemGroup>
            </Project>
            """;
        harness.WriteFile("First/First.csproj", project);
        harness.WriteFile("First/Program.cs", program);
        harness.WriteFile("First/Excluded.cs", program);
        harness.WriteFile("Second/Second.csproj", project);
        harness.WriteFile("Second/Program.cs", program);
        harness.WriteFile("Standalone.cs", program);
        await harness.InitializeAsync();

        foreach (var path in new[] { "First/Program.cs", "Second/Program.cs", "First/Excluded.cs", "Standalone.cs" })
        {
            var uri = harness.FileUri(path);
            await harness.OpenDocumentAsync(uri, program);
            var notification = await harness.ReadNotificationAsync("textDocument/publishDiagnostics", uri);
            Assert.Empty(GetDiagnosticCodes(notification));
        }
    }

    [Fact]
    public async Task DidChangeAndDidCloseRefreshDiagnosticsInOtherOpenDocuments()
    {
        await using var harness = new ServerTestHarness();
        const string program = "class Program { static void Main() { Helper.Run(); } }";
        const string incompleteHelper = "class Helper { }";
        const string completeHelper = "class Helper { public static void Run() { } }";
        harness.WriteFile("Example.csproj", """<Project Sdk="Microsoft.NET.Sdk" />""");
        harness.WriteFile("Program.cs", program);
        harness.WriteFile("Helper.cs", incompleteHelper);
        await harness.InitializeAsync();

        var helperUri = harness.FileUri("Helper.cs");
        var programUri = harness.FileUri("Program.cs");
        await harness.OpenDocumentAsync(helperUri, incompleteHelper);
        await harness.ReadNotificationAsync("textDocument/publishDiagnostics", helperUri);
        await harness.OpenDocumentAsync(programUri, program);
        var broken = await harness.ReadNotificationAsync("textDocument/publishDiagnostics", programUri);
        Assert.Contains("CS0117", GetDiagnosticCodes(broken));

        await harness.ChangeDocumentAsync(helperUri, completeHelper);
        var fixedDiagnostics = await harness.ReadNotificationAsync("textDocument/publishDiagnostics", programUri);
        Assert.Empty(GetDiagnosticCodes(fixedDiagnostics));

        await harness.SendNotificationAsync("textDocument/didClose", new { textDocument = new { uri = helperUri } });
        var restored = await harness.ReadNotificationAsync("textDocument/publishDiagnostics", programUri);
        Assert.Contains("CS0117", GetDiagnosticCodes(restored));
    }

    [Fact]
    public async Task HoverReturnsSymbolSignature()
    {
        await using var harness = new ServerTestHarness();
        await harness.InitializeAsync();

        var uri = harness.FileUri("Hover.cs");
        await harness.OpenDocumentAsync(uri, """
            class Greeter
            {
                public int Greet(string name) => name.Length;
            }

            class Program
            {
                static void Main()
                {
                    var greeter = new Greeter();
                    int len = greeter.Greet("world");
                }
            }
            """);
        await harness.ReadNotificationAsync("textDocument/publishDiagnostics");

        // Line 10: "        int len = greeter.Greet(\"world\");" — "Greet" starts at column 26.
        var response = await harness.SendRequestAsync("textDocument/hover", new
        {
            textDocument = new { uri },
            position = new { line = 10, character = 27 }
        });

        var value = response.GetProperty("result").GetProperty("contents").GetProperty("value").GetString();
        Assert.NotNull(value);
        Assert.Contains("Greeter.Greet(string name)", value);
    }

    [Fact]
    public async Task DefinitionJumpsToDeclarationAcrossWorkspaceFiles()
    {
        await using var harness = new ServerTestHarness();
        harness.WriteFile("Example.csproj", """<Project Sdk="Microsoft.NET.Sdk" />""");
        harness.WriteFile("Helper.cs", "");
        harness.WriteFile("Main.cs", "");
        await harness.InitializeAsync();

        var libUri = harness.FileUri("Helper.cs");
        await harness.OpenDocumentAsync(libUri, """
            class Helper
            {
                public static int Compute(int x) => x + 1;
            }
            """);
        await harness.ReadNotificationAsync("textDocument/publishDiagnostics");

        var mainUri = harness.FileUri("Main.cs");
        await harness.OpenDocumentAsync(mainUri, """
            class Program
            {
                static void Main()
                {
                    int y = Helper.Compute(41);
                }
            }
            """);
        await harness.ReadNotificationAsync("textDocument/publishDiagnostics");

        // Line 4: "        int y = Helper.Compute(41);" — "Compute" starts at column 23.
        var response = await harness.SendRequestAsync("textDocument/definition", new
        {
            textDocument = new { uri = mainUri },
            position = new { line = 4, character = 24 }
        });

        var locations = response.GetProperty("result");
        Assert.Equal(1, locations.GetArrayLength());
        var loc = locations[0];
        Assert.Equal(
            UriHelpers.NormalizePath(UriHelpers.ToFilePath(libUri)),
            UriHelpers.NormalizePath(UriHelpers.ToFilePath(loc.GetProperty("uri").GetString()!)));
        Assert.Equal(2, loc.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
    }

    [Fact]
    public async Task CompletionReturnsClassMembersAfterDot()
    {
        await using var harness = new ServerTestHarness();
        await harness.InitializeAsync();

        var uri = harness.FileUri("Completion.cs");
        await harness.OpenDocumentAsync(uri, """
            class Counter
            {
                public int Value;
                public void Increment() { Value = Value + 1; }
            }

            class Program
            {
                static void Main()
                {
                    var counter = new Counter();
                    counter.
                }
            }
            """);
        await harness.ReadNotificationAsync("textDocument/publishDiagnostics");

        // Line 11: "        counter." — cursor immediately after '.'.
        var response = await harness.SendRequestAsync("textDocument/completion", new
        {
            textDocument = new { uri },
            position = new { line = 11, character = 16 }
        });

        var labels = response.GetProperty("result")
            .EnumerateArray()
            .Select(item => item.GetProperty("label").GetString()!)
            .ToList();

        Assert.Contains("Value", labels);
        Assert.Contains("Increment", labels);
    }

    [Fact]
    public async Task DocumentSymbolsReturnsTypesAndMembers()
    {
        await using var harness = new ServerTestHarness();
        await harness.InitializeAsync();

        var uri = harness.FileUri("Symbols.cs");
        await harness.OpenDocumentAsync(uri, """
            namespace Demo;

            class Widget
            {
                public int Count;
                public void Reset() { Count = 0; }
            }
            """);
        await harness.ReadNotificationAsync("textDocument/publishDiagnostics");

        var response = await harness.SendRequestAsync("textDocument/documentSymbol", new
        {
            textDocument = new { uri }
        });

        var symbols = response.GetProperty("result");
        Assert.Equal(1, symbols.GetArrayLength());
        var ns = symbols[0];
        Assert.Equal("Demo", ns.GetProperty("name").GetString());

        var nsChildren = ns.GetProperty("children");
        Assert.Equal(1, nsChildren.GetArrayLength());
        var widget = nsChildren[0];
        Assert.Equal("Widget", widget.GetProperty("name").GetString());

        var memberNames = widget.GetProperty("children")
            .EnumerateArray()
            .Select(child => child.GetProperty("name").GetString()!)
            .ToList();
        Assert.Contains("Count", memberNames);
        Assert.Contains("Reset", memberNames);
    }

    private static List<string> GetDiagnosticCodes(JsonElement publishNotification)
    {
        return publishNotification
            .GetProperty("params")
            .GetProperty("diagnostics")
            .EnumerateArray()
            .Select(d => d.GetProperty("code").GetString()!)
            .ToList();
    }

    private sealed class ServerTestHarness : IAsyncDisposable
    {
        private readonly AnonymousPipeServerStream _clientToServerWrite;
        private readonly AnonymousPipeClientStream _clientToServerRead;
        private readonly AnonymousPipeServerStream _serverToClientWrite;
        private readonly AnonymousPipeClientStream _serverToClientRead;
        private readonly JsonRpcTransport _clientTransport;
        private readonly ArcSharpWorkspace _workspace;
        private readonly Task<int> _serverTask;
        private readonly string _tempDir;
        private int _nextId = 1;

        public ServerTestHarness()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "arcsharp-lsp-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);

            _clientToServerWrite = new AnonymousPipeServerStream(PipeDirection.Out);
            _clientToServerRead = new AnonymousPipeClientStream(PipeDirection.In, _clientToServerWrite.GetClientHandleAsString());
            _serverToClientWrite = new AnonymousPipeServerStream(PipeDirection.Out);
            _serverToClientRead = new AnonymousPipeClientStream(PipeDirection.In, _serverToClientWrite.GetClientHandleAsString());

            _clientTransport = new JsonRpcTransport(_serverToClientRead, _clientToServerWrite);
            var serverTransport = new JsonRpcTransport(_clientToServerRead, _serverToClientWrite);

            _workspace = new ArcSharpWorkspace();
            var server = new LspServer(serverTransport, _workspace);
            _serverTask = Task.Run(() => server.RunAsync(CancellationToken.None));
        }

        public string FileUri(string fileName) => UriHelpers.FromFilePath(Path.Combine(_tempDir, fileName));

        public void WriteFile(string relativePath, string text)
        {
            var path = Path.Combine(_tempDir, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? _tempDir);
            File.WriteAllText(path, text);
        }

        public async Task InitializeAsync()
        {
            await SendRequestAsync("initialize", new { rootUri = UriHelpers.FromFilePath(_tempDir) });
            await SendNotificationAsync("initialized", new { });
        }

        public Task OpenDocumentAsync(string uri, string text) => SendNotificationAsync("textDocument/didOpen", new
        {
            textDocument = new
            {
                uri,
                languageId = "csharp",
                version = 1,
                text
            }
        });

        public Task ChangeDocumentAsync(string uri, string text) => SendNotificationAsync("textDocument/didChange", new
        {
            textDocument = new { uri, version = 2 },
            contentChanges = new[] { new { text } }
        });

        public async Task<JsonElement> SendRequestAsync(string method, object? parameters)
        {
            var id = _nextId++;
            await _clientTransport.WriteMessageAsync(new
            {
                jsonrpc = "2.0",
                id,
                method,
                @params = parameters
            }, CancellationToken.None);

            while (true)
            {
                using var doc = await _clientTransport.ReadMessageAsync(CancellationToken.None);
                Assert.NotNull(doc);
                var root = doc!.RootElement;
                if (root.TryGetProperty("id", out var idProp) && idProp.GetInt32() == id)
                {
                    return root.Clone();
                }
            }
        }

        public Task SendNotificationAsync(string method, object? parameters)
        {
            return _clientTransport.WriteMessageAsync(new
            {
                jsonrpc = "2.0",
                method,
                @params = parameters
            }, CancellationToken.None);
        }

        public async Task<JsonElement> ReadNotificationAsync(string expectedMethod, string? uri = null)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (true)
            {
                using var doc = await _clientTransport.ReadMessageAsync(timeout.Token);
                Assert.NotNull(doc);
                var root = doc!.RootElement;
                if (root.TryGetProperty("method", out var methodProp) && methodProp.GetString() == expectedMethod &&
                    (uri is null || root.GetProperty("params").GetProperty("uri").GetString() == uri))
                {
                    return root.Clone();
                }
            }
        }

        public Task<int> WaitForExitAsync() => _serverTask;

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!_serverTask.IsCompleted)
                {
                    await SendNotificationAsync("exit", null);
                }

                await _serverTask.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch
            {
                // Best-effort cleanup during test teardown.
            }

            _workspace.Dispose();
            await _clientToServerWrite.DisposeAsync();
            await _clientToServerRead.DisposeAsync();
            await _serverToClientWrite.DisposeAsync();
            await _serverToClientRead.DisposeAsync();

            if (Directory.Exists(_tempDir))
            {
                try
                {
                    Directory.Delete(_tempDir, recursive: true);
                }
                catch (IOException)
                {
                    // Ignore transient cleanup locks.
                }
            }
        }
    }
}

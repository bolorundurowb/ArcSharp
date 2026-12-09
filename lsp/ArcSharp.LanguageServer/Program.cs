using ArcSharp.LanguageServer.Protocol;
using ArcSharp.LanguageServer.Server;
using ArcSharp.LanguageServer.Workspace;

namespace ArcSharp.LanguageServer;

public static class Program
{
    public static async Task<int> Main()
    {
        using var workspace = new ArcSharpWorkspace();
        var transport = new JsonRpcTransport(Console.OpenStandardInput(), Console.OpenStandardOutput());
        var server = new LspServer(transport, workspace);
        return await server.RunAsync(CancellationToken.None).ConfigureAwait(false);
    }
}

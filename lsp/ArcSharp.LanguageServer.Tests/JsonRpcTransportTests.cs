using System.Text;
using ArcSharp.LanguageServer.Protocol;
using Xunit;

namespace ArcSharp.LanguageServer.Tests;

public sealed class JsonRpcTransportTests
{
    [Fact]
    public async Task RoundTripsUtf8MessageWithByteAccurateContentLength()
    {
        using var stream = new MemoryStream();
        var writer = new JsonRpcTransport(Stream.Null, stream);
        await writer.WriteMessageAsync(new { jsonrpc = "2.0", method = "test", text = "héllo — 世界" }, CancellationToken.None);

        stream.Position = 0;
        var reader = new JsonRpcTransport(stream, Stream.Null);
        using var doc = await reader.ReadMessageAsync(CancellationToken.None);

        Assert.NotNull(doc);
        Assert.Equal("test", doc!.RootElement.GetProperty("method").GetString());
        Assert.Equal("héllo — 世界", doc.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task ReturnsNullOnEndOfStream()
    {
        using var empty = new MemoryStream(Encoding.ASCII.GetBytes(""));
        var reader = new JsonRpcTransport(empty, Stream.Null);
        using var doc = await reader.ReadMessageAsync(CancellationToken.None);

        Assert.Null(doc);
    }
}

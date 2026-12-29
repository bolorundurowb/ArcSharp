using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

class Message
{
    public string Text;
    public int Count;
}

class Program
{
    static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    static async Task<int> Main()
    {
        HttpListener listener = new HttpListener();
        listener.AddPrefix("http://127.0.0.1:0/");
        listener.Start();
        int port = listener.Port;
        Task serve = Serve(listener);

        HttpClient client = new HttpClient();
        Message outgoing = new Message();
        outgoing.Text = "hello-json";
        outgoing.Count = 2;
        HttpResponseMessage posted = await client.PostAsync(
            "http://127.0.0.1:" + port + "/json",
            new StringContent(JsonSerializer.Serialize(outgoing)));
        Message incoming = JsonSerializer.Deserialize<Message>(await posted.Content.ReadAsStringAsync());
        if (incoming.Text != "hello-json" || incoming.Count != 3)
        {
            return Fail("json roundtrip");
        }

        listener.Stop();
        await serve;

        listener.Start();
        var cancellation = new CancellationTokenSource();
        Task<HttpListenerContext> stalled = listener.GetContextAsync(cancellation.Token);
        var idle = new TcpClient();
        await idle.ConnectAsync("127.0.0.1", listener.Port);
        Task<HttpListenerContext> next = listener.GetContextAsync();
        Task<string> progressing = client.GetStringAsync("http://127.0.0.1:" + listener.Port + "/progress");
        HttpListenerContext completed = await next;
        byte[] progress = Encoding.UTF8.GetBytes("progress");
        completed.Response.OutputStream.Write(progress, 0, progress.Length);
        completed.Response.Close();
        if (await progressing != "progress")
        {
            return Fail("independent request stalled");
        }

        cancellation.Cancel();
        try
        {
            await stalled;
            return Fail("cancelled request completed");
        }
        catch (OperationCanceledException)
        {
        }
        cancellation.Dispose();
        idle.Close();

        client.Timeout = TimeSpan.FromMilliseconds(1500);
        Task<HttpListenerContext> timeoutContext = listener.GetContextAsync();
        Task<string> timed = client.GetStringAsync("http://127.0.0.1:" + listener.Port + "/timeout");
        HttpListenerContext timedRequest = await timeoutContext;
        try
        {
            await timed;
            return Fail("request timeout did not cancel");
        }
        catch (OperationCanceledException)
        {
        }
        listener.Stop();
        client.Timeout = TimeSpan.FromSeconds(5);

        try
        {
            HttpRequestMessage excessive = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:1/");
            excessive.Content = new ByteArrayContent(new byte[1048577]);
            await client.SendAsync(excessive);
            return Fail("oversized request content accepted");
        }
        catch (HttpRequestException)
        {
        }

        Console.WriteLine("m20 http json PASS");
        return 0;
    }

    static async Task Serve(HttpListener listener)
    {
        HttpListenerContext context = await listener.GetContextAsync();
        byte[] buffer = new byte[256];
        int read = context.Request.InputStream.Read(buffer, 0, buffer.Length);
        Message incoming = JsonSerializer.Deserialize<Message>(Encoding.UTF8.GetString(buffer, 0, read));
        incoming.Count = incoming.Count + 1;
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(incoming));
        context.Response.ContentType = "application/json";
        context.Response.OutputStream.Write(bytes, 0, bytes.Length);
        context.Response.Close();
    }
}

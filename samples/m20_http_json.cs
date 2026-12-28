using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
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

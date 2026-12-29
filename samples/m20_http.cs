using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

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
        string body = await client.GetStringAsync("http://127.0.0.1:" + port + "/hello");
        if (body != "hello-http")
        {
            return Fail("get body");
        }

        HttpResponseMessage posted = await client.PostAsync("http://127.0.0.1:" + port + "/echo", new StringContent("ping"));
        string echoed = await posted.Content.ReadAsStringAsync();
        if (echoed != "ping")
        {
            return Fail("post body");
        }

        string redirected = await client.GetStringAsync("http://127.0.0.1:" + port + "/go");
        if (redirected != "hello-http")
        {
            return Fail("redirect");
        }

        string chunked = await client.GetStringAsync("http://127.0.0.1:" + port + "/chunked");
        if (chunked != "hello-http")
        {
            return Fail("chunked");
        }

        Task<string> first = client.GetStringAsync("http://127.0.0.1:" + port + "/hello");
        Task<string> second = client.GetStringAsync("http://127.0.0.1:" + port + "/hello");
        await Task.WhenAll(first, second);
        if (await first != "hello-http" || await second != "hello-http")
        {
            return Fail("concurrent get");
        }

        listener.Stop();
        await serve;

        listener.Start();
        if (!await Reject(listener, "POST / HTTP/1.1\r\nHost: localhost\r\nContent-Length: 0\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n") ||
            !await Reject(listener, "POST / HTTP/1.1\r\nHost: localhost\r\nContent-Length: 1048577\r\n\r\n") ||
            !await Reject(listener, "POST / HTTP/1.1\r\nHost: localhost\r\nContent-Length: 8\r\n\r\nshort") ||
            !await Reject(listener, "POST / HTTP/1.1\r\nHost: localhost\r\nTransfer-Encoding: chunked\r\n\r\n1\r\nx!!0\r\n\r\n"))
        {
            return Fail("malformed request accepted");
        }

        Task<HttpListenerContext> pending = listener.GetContextAsync();
        TcpClient idle = new TcpClient();
        await idle.ConnectAsync("127.0.0.1", listener.Port);
        await Task.Delay(20);
        listener.Stop();
        try
        {
            await pending;
            return Fail("stopped listener accepted request");
        }
        catch (SocketException)
        {
        }
        catch (HttpListenerException)
        {
        }
        idle.Close();

        Console.WriteLine("m20 http PASS");
        return 0;
    }

    static async Task<bool> Reject(HttpListener listener, string raw)
    {
        Task<HttpListenerContext> pending = listener.GetContextAsync();
        TcpClient client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", listener.Port);
        byte[] bytes = Encoding.UTF8.GetBytes(raw);
        await client.GetStream().WriteAsync(bytes, 0, bytes.Length);
        client.Client.Shutdown(SocketShutdown.Send);
        try
        {
            await pending;
            return false;
        }
        catch (HttpListenerException)
        {
            return true;
        }
        finally
        {
            client.Close();
        }
    }

    static async Task Serve(HttpListener listener)
    {
        for (int i = 0; i < 7; i++)
        {
            HttpListenerContext context = await listener.GetContextAsync();
            string path = context.Request.RawUrl;
            if (path == "/go")
            {
                context.Response.StatusCode = 302;
                context.Response.RedirectLocation = "/hello";
                context.Response.Close();
                continue;
            }

            string response = "hello-http";
            if (path == "/echo")
            {
                byte[] buffer = new byte[64];
                int read = context.Request.InputStream.Read(buffer, 0, buffer.Length);
                response = Encoding.UTF8.GetString(buffer, 0, read);
            }

            if (path == "/chunked")
            {
                context.Response.SendChunked = true;
            }

            byte[] bytes = Encoding.UTF8.GetBytes(response);
            context.Response.ContentType = "text/plain";
            context.Response.OutputStream.Write(bytes, 0, bytes.Length);
            context.Response.Close();
        }
    }
}

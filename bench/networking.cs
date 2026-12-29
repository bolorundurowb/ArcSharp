using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

class Program
{
    static async Task Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "idle")
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            Task<TcpClient> pending = listener.AcceptTcpClientAsync();
            await Task.Delay(2000);
            listener.Stop();
            try
            {
                await pending;
            }
            catch (SocketException)
            {
            }
            Console.WriteLine("idle complete");
            return;
        }

        await Run(1);
        await Run(8);
    }

    static async Task Run(int concurrency)
    {
        const int requests = 64;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/";
        var client = new HttpClient();
        long latencyTicks = 0;
        var elapsed = Stopwatch.StartNew();
        for (int batch = 0; batch < requests / concurrency; batch++)
        {
            var servers = new Task[concurrency];
            var calls = new Task<long>[concurrency];
            for (int i = 0; i < concurrency; i++)
            {
                servers[i] = Respond(listener);
                calls[i] = Request(client, url);
            }
            for (int i = 0; i < concurrency; i++)
            {
                long requestTicks = await calls[i];
                latencyTicks += requestTicks;
                await servers[i];
            }
        }
        elapsed.Stop();
        listener.Stop();
        client.Dispose();
        Console.WriteLine("concurrency=" + concurrency + " requests=" + requests + " elapsedMs=" + elapsed.Elapsed.TotalMilliseconds + " meanMs=" + ((double)latencyTicks / requests / Stopwatch.Frequency * 1000.0));
    }

    static async Task<long> Request(HttpClient client, string url)
    {
        long start = Stopwatch.GetTimestamp();
        string body = await client.GetStringAsync(url);
        if (body != "network-benchmark")
        {
            throw new InvalidOperationException("The response was incorrect.");
        }
        return Stopwatch.GetTimestamp() - start;
    }

    static async Task Respond(TcpListener listener)
    {
        var client = await listener.AcceptTcpClientAsync();
        try
        {
            var stream = client.GetStream();
            byte[] buffer = new byte[1024];
            string header = "";
            while (header.IndexOf("\r\n\r\n") < 0)
            {
                int count = await stream.ReadAsync(buffer, 0, buffer.Length);
                if (count == 0)
                {
                    throw new InvalidOperationException("The request was truncated.");
                }
                header += Encoding.UTF8.GetString(buffer, 0, count);
            }
            byte[] response = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 17\r\nConnection: close\r\n\r\nnetwork-benchmark");
            await stream.WriteAsync(response, 0, response.Length);
        }
        finally
        {
            client.Close();
        }
    }
}

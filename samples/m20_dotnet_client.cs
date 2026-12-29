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
        string httpPort = Environment.GetEnvironmentVariable("ARCSHARP_DOTNET_HTTP_PORT");
        string tcpPort = Environment.GetEnvironmentVariable("ARCSHARP_DOTNET_TCP_PORT");
        string udpPort = Environment.GetEnvironmentVariable("ARCSHARP_DOTNET_UDP_PORT");
        if (httpPort == null || tcpPort == null || udpPort == null)
        {
            return Fail("missing ports");
        }

        HttpClient client = new HttpClient();
        string body = await client.GetStringAsync("http://127.0.0.1:" + httpPort + "/hello");
        if (body != "hello-from-dotnet")
        {
            return Fail("http body");
        }

        int tcp;
        int udp;
        if (!int.TryParse(tcpPort, out tcp) || !int.TryParse(udpPort, out udp))
        {
            return Fail("port parse");
        }

        TcpClient tcpClient = new TcpClient();
        await tcpClient.ConnectAsync(IPAddress.Loopback, tcp);
        NetworkStream stream = tcpClient.GetStream();
        byte[] payload = Encoding.UTF8.GetBytes("hello-tcp");
        await stream.WriteAsync(payload, 0, payload.Length);
        byte[] received = new byte[32];
        int read = 0;
        while (read < payload.Length)
        {
            int count = await stream.ReadAsync(received, read, payload.Length - read);
            if (count == 0)
            {
                return Fail("tcp echo truncated");
            }
            read += count;
        }
        if (Encoding.UTF8.GetString(received, 0, read) != "hello-tcp")
        {
            return Fail("tcp echo");
        }

        tcpClient.Close();

        UdpClient udpClient = new UdpClient();
        byte[] datagram = Encoding.UTF8.GetBytes("hello-udp");
        Task<UdpReceiveResult> receive = udpClient.ReceiveAsync();
        await udpClient.SendAsync(datagram, datagram.Length, new IPEndPoint(IPAddress.Loopback, udp));
        UdpReceiveResult udpResult = await receive;
        if (Encoding.UTF8.GetString(udpResult.Buffer) != "hello-udp" || udpResult.RemoteEndPoint.Port != udp)
        {
            return Fail("udp echo");
        }

        udpClient.Close();
        Console.WriteLine("m20 dotnet client PASS");
        return 0;
    }
}

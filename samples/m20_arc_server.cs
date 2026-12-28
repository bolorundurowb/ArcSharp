using System;
using System.IO;
using System.Net;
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
        string portFile = Environment.GetEnvironmentVariable("ARCSHARP_PORT_FILE");
        if (portFile == null || portFile.Length == 0)
        {
            return Fail("missing port file");
        }

        HttpListener http = new HttpListener();
        http.AddPrefix("http://127.0.0.1:0/");
        http.Start();

        TcpListener tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        IPEndPoint tcpLocal = (IPEndPoint)tcp.LocalEndpoint;

        UdpClient udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        IPEndPoint udpLocal = (IPEndPoint)udp.Client.LocalEndPoint;

        File.WriteAllText(portFile, "http=" + http.Port + "\ntcp=" + tcpLocal.Port + "\nudp=" + udpLocal.Port + "\n");

        HttpListenerContext context = await http.GetContextAsync();
        byte[] hello = Encoding.UTF8.GetBytes("hello-from-arcsharp");
        context.Response.ContentType = "text/plain";
        context.Response.OutputStream.Write(hello, 0, hello.Length);
        context.Response.Close();

        TcpClient tcpClient = await tcp.AcceptTcpClientAsync();
        NetworkStream stream = tcpClient.GetStream();
        byte[] buffer = new byte[32];
        int read = await stream.ReadAsync(buffer, 0, buffer.Length);
        await stream.WriteAsync(buffer, 0, read);

        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
        byte[] datagram = udp.Receive(ref remote);
        udp.Send(datagram, datagram.Length, remote);

        tcpClient.Close();
        tcp.Stop();
        udp.Close();
        http.Stop();
        Console.WriteLine("m20 arc server PASS");
        return 0;
    }
}

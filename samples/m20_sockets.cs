using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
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
        TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        IPEndPoint local = (IPEndPoint)listener.LocalEndpoint;
        Task<TcpClient> acceptTask = listener.AcceptTcpClientAsync();

        TcpClient client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, local.Port);
        TcpClient server = await acceptTask;

        NetworkStream clientStream = client.GetStream();
        NetworkStream serverStream = server.GetStream();
        byte[] payload = Encoding.UTF8.GetBytes("hello-tcp");
        await clientStream.WriteAsync(payload, 0, payload.Length);
        byte[] received = new byte[32];
        int read = await serverStream.ReadAsync(received, 0, received.Length);
        string text = Encoding.UTF8.GetString(received, 0, read);
        if (text != "hello-tcp")
        {
            return Fail("tcp payload");
        }

        using (var cancellation = new CancellationTokenSource())
        {
            Task<int> cancelledRead = serverStream.ReadAsync(received, 0, received.Length, cancellation.Token);
            cancellation.Cancel();
            try
            {
                await cancelledRead;
                return Fail("cancelled tcp receive succeeded");
            }
            catch (TaskCanceledException)
            {
            }
        }

        client.Client.Shutdown(SocketShutdown.Send);
        if (await serverStream.ReadAsync(received, 0, received.Length) != 0)
        {
            return Fail("tcp half-close did not return EOF");
        }

        client.Close();
        server.Close();
        listener.Stop();

        UdpClient udpServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        UdpClient udpClient = new UdpClient();
        IPEndPoint udpLocal = (IPEndPoint)udpServer.Client.LocalEndPoint;
        byte[] datagram = Encoding.UTF8.GetBytes("hello-udp");
        Task<UdpReceiveResult> receive = udpServer.ReceiveAsync();
        await udpClient.SendAsync(datagram, datagram.Length, udpLocal);
        UdpReceiveResult udpReceived = await receive;
        if (Encoding.UTF8.GetString(udpReceived.Buffer) != "hello-udp" || udpReceived.RemoteEndPoint.Port != ((IPEndPoint)udpClient.Client.LocalEndPoint).Port)
        {
            return Fail("udp payload");
        }

        Task<UdpReceiveResult> pending = udpServer.ReceiveAsync();
        udpServer.Close();
        try
        {
            await pending;
            return Fail("disposed udp receive succeeded");
        }
        catch (SocketException)
        {
        }

        udpClient.Close();

        TcpListener stopped = new TcpListener(IPAddress.Loopback, 0);
        stopped.Start();
        Task<Socket> pendingAccept = stopped.AcceptSocketAsync();
        stopped.Stop();
        try
        {
            await pendingAccept;
            return Fail("disposed accept succeeded");
        }
        catch (SocketException)
        {
        }

        TcpListener v6 = new TcpListener(IPAddress.IPv6Loopback, 0);
        v6.Start();
        IPEndPoint v6Local = (IPEndPoint)v6.LocalEndpoint;
        Task<TcpClient> v6Accept = v6.AcceptTcpClientAsync();
        TcpClient v6Client = new TcpClient(AddressFamily.InterNetworkV6);
        await v6Client.ConnectAsync(IPAddress.IPv6Loopback, v6Local.Port);
        TcpClient v6Server = await v6Accept;
        NetworkStream v6ClientStream = v6Client.GetStream();
        NetworkStream v6ServerStream = v6Server.GetStream();
        byte[] v6Payload = Encoding.UTF8.GetBytes("hello-tcp6");
        await v6ClientStream.WriteAsync(v6Payload, 0, v6Payload.Length);
        byte[] v6Received = new byte[32];
        int v6Read = await v6ServerStream.ReadAsync(v6Received, 0, v6Received.Length);
        if (Encoding.UTF8.GetString(v6Received, 0, v6Read) != "hello-tcp6")
        {
            return Fail("ipv6 tcp payload");
        }

        v6Client.Close();
        v6Server.Close();
        v6.Stop();

        bool refused = false;
        try
        {
            TcpClient missing = new TcpClient();
            missing.Connect(IPAddress.Loopback, local.Port);
            missing.Close();
        }
        catch (SocketException ex)
        {
            refused = ex.SocketErrorCode == SocketError.ConnectionRefused || ex.ErrorCode == 10061;
        }

        if (!refused)
        {
            return Fail("refused connection");
        }

        Console.WriteLine("m20 sockets PASS");
        return 0;
    }
}

using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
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
        string portText = Environment.GetEnvironmentVariable("ARCSHARP_HTTPS_PORT");
        if (portText == null || portText.Length == 0)
        {
            return Fail("missing port");
        }

        int port;
        if (!int.TryParse(portText, out port))
        {
            return Fail("port parse");
        }

        bool expectFailure = Environment.GetEnvironmentVariable("ARCSHARP_HTTPS_EXPECT_FAILURE") != null;
        TcpClient client = new TcpClient();
        try
        {
            await client.ConnectAsync("127.0.0.1", port);
            NetworkStream network = client.GetStream();
            SslStream ssl = new SslStream(network, false);
            await ssl.AuthenticateAsClientAsync("127.0.0.1");
            byte[] request = Encoding.UTF8.GetBytes("GET /secure HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n");
            await ssl.WriteAsync(request, 0, request.Length);
            byte[] buffer = new byte[512];
            string text = "";
            while (true)
            {
                int read = await ssl.ReadAsync(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    break;
                }

                text += Encoding.UTF8.GetString(buffer, 0, read);
            }

            if (expectFailure)
            {
                return Fail("expected validation failure");
            }

            if (text.IndexOf("hello-https") < 0)
            {
                return Fail("tls body");
            }
        }
        catch (AuthenticationException)
        {
            if (!expectFailure)
            {
                return Fail("tls authentication");
            }
        }
        catch (IOException)
        {
            if (!expectFailure)
            {
                return Fail("tls request");
            }
        }

        client.Close();
        if (!expectFailure)
        {
            var pendingClient = new TcpClient();
            await pendingClient.ConnectAsync("127.0.0.1", port);
            var pendingStream = new SslStream(pendingClient.GetStream(), true);
            await pendingStream.AuthenticateAsClientAsync("127.0.0.1");
            Task<int> pendingRead = pendingStream.ReadAsync(new byte[16], 0, 16);
            pendingStream.Dispose();
            try
            {
                await pendingRead;
                return Fail("disposed TLS read succeeded");
            }
            catch (TaskCanceledException)
            {
            }
            pendingClient.Close();
        }

        Console.WriteLine(expectFailure ? "m20 tls reject PASS" : "m20 tls PASS");
        return 0;
    }
}

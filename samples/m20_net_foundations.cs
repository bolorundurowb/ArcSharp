using System;
using System.Net;
using System.Net.Sockets;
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
        if (!IPAddress.TryParse("127.0.0.1", out IPAddress loopback) || loopback.ToString() != "127.0.0.1")
        {
            return Fail("ipv4 parse");
        }

        if (!IPAddress.TryParse("::1", out IPAddress v6) || v6.ToString() != "::1")
        {
            return Fail("ipv6 parse");
        }

        IPAddress ignored;
        if (IPAddress.TryParse("999.0.0.1", out ignored) || IPAddress.TryParse("not-an-address", out ignored))
        {
            return Fail("invalid address accepted");
        }

        if (IPAddress.Loopback.ToString() != "127.0.0.1" || IPAddress.IPv6Loopback.ToString() != "::1")
        {
            return Fail("loopback constants");
        }

        if (IPAddress.Any.ToString() != "0.0.0.0" || IPAddress.IPv6Any.ToString() != "::")
        {
            return Fail("any constants");
        }

        var endpoint = new IPEndPoint(IPAddress.Loopback, 80);
        if (endpoint.ToString() != "127.0.0.1:80")
        {
            return Fail("endpoint format");
        }

        IPAddress[] resolved = Dns.GetHostAddresses("127.0.0.1");
        if (resolved.Length != 1 || resolved[0].ToString() != "127.0.0.1")
        {
            return Fail("literal resolve");
        }

        try
        {
            Dns.GetHostAddresses("invalid host name");
            return Fail("invalid host accepted");
        }
        catch (SocketException)
        {
        }

        using (var cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel();
            try
            {
                await Dns.GetHostAddressesAsync("127.0.0.1", cancellation.Token);
                return Fail("cancelled literal resolve succeeded");
            }
            catch (TaskCanceledException)
            {
            }
        }

        IPAddress[] asyncResolved = await Dns.GetHostAddressesAsync("localhost");
        if (asyncResolved.Length == 0)
        {
            return Fail("localhost resolve");
        }

        bool sawLoopback = false;
        for (int i = 0; i < asyncResolved.Length; i++)
        {
            if (IPAddress.IsLoopback(asyncResolved[i]) || asyncResolved[i].ToString() == "127.0.0.1" || asyncResolved[i].ToString() == "::1")
            {
                sawLoopback = true;
            }
        }

        if (!sawLoopback)
        {
            return Fail("localhost is not loopback");
        }

        Console.WriteLine("m20 net foundations PASS");
        return 0;
    }
}

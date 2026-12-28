using System;

class Program
{
    static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    static int Main()
    {
        var uri = new Uri("http://127.0.0.1:8080/path/to?x=1#frag");
        if (uri.Scheme != "http" || uri.Host != "127.0.0.1" || uri.Port != 8080)
        {
            return Fail("authority");
        }

        if (uri.AbsolutePath != "/path/to" || uri.Query != "?x=1" || uri.PathAndQuery != "/path/to?x=1")
        {
            return Fail("path");
        }

        var secure = new Uri("https://example.com/");
        if (secure.Port != 443 || !secure.IsDefaultPort)
        {
            return Fail("https default port");
        }

        var relative = new Uri(uri, "other");
        if (relative.AbsolutePath != "/path/other")
        {
            return Fail("relative");
        }

        if (Uri.EscapeDataString("a b") != "a%20b" || Uri.UnescapeDataString("a%20b") != "a b")
        {
            return Fail("escape");
        }

        var builder = new UriBuilder(secure);
        builder.Port = 8443;
        builder.Path = "/v1";
        if (builder.Uri.AbsoluteUri != "https://example.com:8443/v1")
        {
            return Fail("builder");
        }

        Console.WriteLine("m20 uri PASS");
        return 0;
    }
}

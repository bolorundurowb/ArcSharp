using System;
using System.Net;
using System.Net.Http;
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
        string portText = Environment.GetEnvironmentVariable("ARCSHARP_HTTP_PORT");
        if (portText == null || portText.Length == 0)
        {
            return Fail("missing port");
        }

        int port;
        if (!int.TryParse(portText, out port))
        {
            return Fail("port parse");
        }

        string root = "http://127.0.0.1:" + port;
        HttpClient client = new HttpClient();
        string body = await client.GetStringAsync(root + "/hello");
        if (body != "hello-http")
        {
            return Fail("get body");
        }

        HttpResponseMessage posted = await client.PostAsync(root + "/echo", new StringContent("ping"));
        string echoed = await posted.Content.ReadAsStringAsync();
        if (echoed != "ping")
        {
            return Fail("post body");
        }

        HttpRequestMessage put = new HttpRequestMessage(HttpMethod.Put, root + "/echo");
        put.Content = new StringContent("pong");
        HttpResponseMessage putResponse = await client.SendAsync(put);
        if (await putResponse.Content.ReadAsStringAsync() != "pong")
        {
            return Fail("put body");
        }

        HttpResponseMessage deleted = await client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, root + "/gone"));
        if (deleted.StatusCode != HttpStatusCode.NoContent)
        {
            return Fail("delete status");
        }

        string redirected = await client.GetStringAsync(root + "/go");
        if (redirected != "hello-http")
        {
            return Fail("redirect");
        }

        HttpResponseMessage preserved = await client.PostAsync(root + "/redirect-post", new StringContent("retained"));
        if (await preserved.Content.ReadAsStringAsync() != "retained")
        {
            return Fail("redirect body");
        }

        string[] malformed = new string[3];
        malformed[0] = "/truncated";
        malformed[1] = "/ambiguous";
        malformed[2] = "/bad-chunk";
        for (int i = 0; i < malformed.Length; i++)
        {
            try
            {
                await client.GetAsync(root + malformed[i]);
                return Fail("malformed response accepted");
            }
            catch (HttpRequestException)
            {
            }
        }

        try
        {
            new HttpRequestMessage().Headers.Add("X-Test", "value\r\nInjected: yes");
            return Fail("header injection accepted");
        }
        catch (ArgumentException)
        {
        }

        string chunked = await client.GetStringAsync(root + "/chunked");
        if (chunked != "hello-http")
        {
            return Fail("chunked");
        }

        HttpResponseMessage missing = await client.GetAsync(root + "/missing");
        if (missing.StatusCode != HttpStatusCode.NotFound)
        {
            return Fail("missing status");
        }

        Task<string> first = client.GetStringAsync(root + "/hello");
        Task<string> second = client.GetStringAsync(root + "/hello");
        await Task.WhenAll(first, second);
        if (await first != "hello-http" || await second != "hello-http")
        {
            return Fail("concurrent get");
        }

        client.Timeout = TimeSpan.FromMilliseconds(800);
        if (await client.GetStringAsync(root + "/keep-open") != "ok")
        {
            return Fail("content-length response waited for close");
        }

        Console.WriteLine("m20 http client PASS");
        return 0;
    }
}

using System;
using System.Net.Http;
using System.Security.Authentication;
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
        string port = Environment.GetEnvironmentVariable("ARCSHARP_HTTPS_PORT");
        if (port == null || port.Length == 0)
        {
            return Fail("missing port");
        }

        string url = "https://127.0.0.1:" + port + "/secure";
        bool expectFailure = Environment.GetEnvironmentVariable("ARCSHARP_HTTPS_EXPECT_FAILURE") != null;
        HttpClient client = new HttpClient();
        try
        {
            string body = await client.GetStringAsync(url);
            if (expectFailure)
            {
                return Fail("expected validation failure");
            }

            if (body != "hello-https")
            {
                return Fail("https body");
            }
        }
        catch (HttpRequestException)
        {
            if (!expectFailure)
            {
                return Fail("https request");
            }
        }
        catch (AuthenticationException)
        {
            if (!expectFailure)
            {
                return Fail("https authentication");
            }
        }

        Console.WriteLine(expectFailure ? "m20 https reject PASS" : "m20 https PASS");
        return 0;
    }
}

using System.Text;
using System.Text.Json;

namespace ArcSharp.Driver;

// One process stays alive for the verification harness. Each request is a
// normal compiler command line, so the harness still compiles every sample
// as its own program. Core library parsing and LLVM target setup stay warm.
static class CompilerServer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static int Run()
    {
        Compilation.CaptureChildOutput = true;
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))
        {
            AutoFlush = true
        };

        while (input.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            ServerRequest? request;
            try
            {
                request = JsonSerializer.Deserialize<ServerRequest>(line, JsonOptions);
            }
            catch (JsonException ex)
            {
                Write(output, 2, "", $"error: invalid compiler server request: {ex.Message}");
                continue;
            }

            if (request?.Quit == true)
            {
                return 0;
            }

            if (request?.Args is null)
            {
                Write(output, 2, "", "error: compiler server request requires args");
                continue;
            }

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            var previousOut = Console.Out;
            var previousError = Console.Error;
            Console.SetOut(stdout);
            Console.SetError(stderr);
            Compilation.ChildEnvironment = request.Environment;
            var exitCode = 2;
            try
            {
                exitCode = CommandLine.Run(request.Args);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                exitCode = 1;
            }
            finally
            {
                Compilation.ChildEnvironment = null;
                Console.SetOut(previousOut);
                Console.SetError(previousError);
            }

            Write(output, exitCode, stdout.ToString(), stderr.ToString());
        }

        return 0;
    }

    private static void Write(StreamWriter output, int exitCode, string stdout, string stderr)
    {
        var response = new ServerResponse
        {
            ExitCode = exitCode,
            Out = stdout,
            Err = stderr
        };
        output.WriteLine(JsonSerializer.Serialize(response, JsonOptions));
    }

    private sealed class ServerRequest
    {
        public string[]? Args { get; set; }
        public Dictionary<string, string?>? Environment { get; set; }
        public bool Quit { get; set; }
    }

    private sealed class ServerResponse
    {
        public int ExitCode { get; set; }
        public string Out { get; set; } = "";
        public string Err { get; set; } = "";
    }
}

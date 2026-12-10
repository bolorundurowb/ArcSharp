using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace ArcSharp.LanguageServer.Workspace;

internal static class ProjectCompileInputs
{
    public static async Task<string[]?> ReadAsync(string projectPath, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            WorkingDirectory = Path.GetDirectoryName(projectPath) ?? Directory.GetCurrentDirectory(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("msbuild");
        startInfo.ArgumentList.Add(projectPath);
        startInfo.ArgumentList.Add("-nologo");
        startInfo.ArgumentList.Add("-noAutoResponse");
        startInfo.ArgumentList.Add("-getItem:Compile");

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                throw;
            }

            var json = await output.ConfigureAwait(false);
            var errorText = await errors.ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                Console.Error.WriteLine($"Could not evaluate '{projectPath}': {errorText}{json}");
                return null;
            }

            using var result = JsonDocument.Parse(json);
            return result.RootElement.GetProperty("Items").GetProperty("Compile").EnumerateArray()
                .Select(item => item.GetProperty("FullPath").GetString())
                .OfType<string>()
                .ToArray();
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or JsonException)
        {
            Console.Error.WriteLine($"Could not evaluate '{projectPath}': {exception.Message}");
            return null;
        }
    }
}

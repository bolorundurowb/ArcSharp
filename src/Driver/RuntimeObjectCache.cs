using System.Security.Cryptography;
using System.Text;

namespace ArcSharp.Driver;

// Clang used to compile arc_runtime.c on every native link. The runtime is the
// same translation unit for a given target and set of defines, so the compiler
// keeps the object file and reuses it until those inputs change.
static class RuntimeObjectCache
{
    public static int TryGetObject(Options options, string triple, bool windows, out string objectPath)
    {
        objectPath = "";
        var runtimePath = Path.GetFullPath(options.Runtime);
        if (!File.Exists(runtimePath))
        {
            Console.Error.WriteLine($"error: runtime source '{options.Runtime}' was not found");
            return 2;
        }

        var runtimeDirectory = Path.GetDirectoryName(runtimePath)!;
        var sources = new List<string> { runtimePath };
        sources.AddRange(Directory.GetFiles(runtimeDirectory, "*.inc").Order(StringComparer.Ordinal));

        var key = BuildKey(options, triple, windows, sources);
        var cacheDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "arcsharp-runtime-cache");
        Directory.CreateDirectory(cacheDirectory);
        objectPath = Path.Combine(cacheDirectory, key + (windows ? ".obj" : ".o"));
        if (File.Exists(objectPath))
        {
            return 0;
        }

        var temporaryPath = objectPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var compileArgs = new List<string> { $"--target={triple}", $"-O{options.OptLevel}" };
        // One section for each function and object lets the linker drop the parts
        // of the runtime that a program does not use.
        compileArgs.Add("-ffunction-sections");
        compileArgs.Add("-fdata-sections");
        if (options.Verify)
        {
            compileArgs.Add("-DARC_VERIFY");
        }

        if (options.Library)
        {
            compileArgs.Add("-DARC_LIBRARY");
            if (!windows)
            {
                compileArgs.Add("-fPIC");
                compileArgs.Add("-fvisibility=hidden");
            }
        }

        if (windows)
        {
            compileArgs.Add("-g");
            compileArgs.Add("-gcodeview");
        }
        else if (options.Target == "macos-arm64")
        {
            var openssl = Environment.GetEnvironmentVariable("ARCSHARP_OPENSSL_PREFIX");
            if (string.IsNullOrEmpty(openssl))
            {
                if (Directory.Exists("/opt/homebrew/opt/openssl@3"))
                {
                    openssl = "/opt/homebrew/opt/openssl@3";
                }
                else if (Directory.Exists("/usr/local/opt/openssl@3"))
                {
                    openssl = "/usr/local/opt/openssl@3";
                }
            }

            if (!string.IsNullOrEmpty(openssl))
            {
                compileArgs.Add("-I" + Path.Combine(openssl, "include"));
            }
        }

        compileArgs.Add("-c");
        compileArgs.Add(runtimePath);
        compileArgs.Add("-o");
        compileArgs.Add(temporaryPath);

        var compileExit = Compilation.Exec(options.Clang, [.. compileArgs]);
        if (compileExit != 0)
        {
            TryDelete(temporaryPath);
            Console.Error.WriteLine("error: clang build failed");
            return compileExit;
        }

        try
        {
            File.Move(temporaryPath, objectPath);
        }
        catch (IOException)
        {
            // Another compiler process published the same object first.
            TryDelete(temporaryPath);
            if (!File.Exists(objectPath))
            {
                Console.Error.WriteLine("error: clang build failed");
                return 1;
            }
        }

        return 0;
    }

    private static string BuildKey(Options options, string triple, bool windows, List<string> sources)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hasher, "runtime-cache-v4");
        Append(hasher, triple);
        Append(hasher, options.Clang);
        AppendClangIdentity(hasher, options.Clang);
        Append(hasher, windows ? "windows" : "unix");
        Append(hasher, options.Verify ? "verify" : "release");
        Append(hasher, options.Library ? "library" : "executable");
        Append(hasher, $"-O{options.OptLevel}");
        foreach (var source in sources)
        {
            Append(hasher, Path.GetFileName(source));
            hasher.AppendData(File.ReadAllBytes(source));
        }

        return Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
    }

    private static void AppendClangIdentity(IncrementalHash hasher, string clang)
    {
        try
        {
            var path = Path.GetFullPath(clang);
            if (!File.Exists(path))
            {
                return;
            }

            var info = new FileInfo(path);
            Append(hasher, info.Length.ToString());
            Append(hasher, info.LastWriteTimeUtc.Ticks.ToString());
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            // Keep the path-only key when the Clang file cannot be inspected.
        }
    }

    private static void Append(IncrementalHash hasher, string value)
    {
        hasher.AppendData(Encoding.UTF8.GetBytes(value));
        hasher.AppendData([0]);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

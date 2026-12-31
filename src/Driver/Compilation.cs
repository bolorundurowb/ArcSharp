using System.ComponentModel;
using System.Diagnostics;
using ArcSharp.Binding;
using ArcSharp.CodeGen;
using ArcSharp.Frontend;
using ArcSharp.Diagnostics;

namespace ArcSharp.Driver;

public sealed record SourceInput(string Path, string? Origin);

public sealed class Options
{
    public List<SourceInput> Inputs { get; } = [];
    public string Output = "";
    public string Target = "windows";
    public bool Library;
    public bool Check;
    public bool EmitLlvmOnly;
    public bool DumpOwnership;
    public bool Run;
    public bool BoundsChecks = true;
    public HashSet<string> SuppressedWarnings { get; } = [];
    public bool WarnAsError; // treat warnings as errors
    public string Runtime = File.Exists("runtime/arc_runtime.c")
        ? "runtime/arc_runtime.c"
        : Path.Combine(AppContext.BaseDirectory, "runtime", "arc_runtime.c");
    public string Clang = "clang";
    public int OptLevel;
    public bool Verify; // build the runtime with ARC_VERIFY: accounting, checks and the [arc] line
    public bool LowerAll; // lower every core library type, including unused ones
}

public static class Compilation
{
    // The compiler server redirects child output so --run stays inside one
    // request and does not mix with the JSON protocol on stdout.
    internal static bool CaptureChildOutput;
    internal static Dictionary<string, string?>? ChildEnvironment;

    public static int Run(Options o)
    {
        if (o.Inputs.Count == 0)
        {
            Console.Error.WriteLine("error: no input file");
            return 2;
        }

        var triple = o.Target switch
        {
            "windows" => "x86_64-pc-windows-msvc",
            "windows-arm64" => "aarch64-pc-windows-msvc",
            "linux-x64" => "x86_64-pc-linux-gnu",
            "linux-arm64" => "aarch64-unknown-linux-gnu",
            "macos-arm64" => "arm64-apple-macosx11.0.0",
            _ => null
        };
        if (triple is null)
        {
            Console.Error.WriteLine($"error: unknown target '{o.Target}'");
            return 2;
        }

        if (o.Library && o.Run)
        {
            Console.Error.WriteLine("error: --run cannot be used with --library");
            return 2;
        }

        var windows = o.Target is "windows" or "windows-arm64";
        string[] linkLibraries = o.Target is "linux-x64" or "linux-arm64"
            ? ["-lm", "-lpthread", "-lssl", "-lcrypto"]
            : [];
        if (windows)
        {
            linkLibraries = ["-lws2_32", "-lsecur32", "-lcrypt32"];
        }
        else if (o.Target == "macos-arm64")
        {
            linkLibraries = ["-lssl", "-lcrypto"];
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
                linkLibraries = ["-L" + Path.Combine(openssl, "lib"), "-lssl", "-lcrypto"];
            }
        }
        var diags = new List<(string file, Diagnostic d)>();
        foreach (var input in o.Inputs)
        {
            if (!File.Exists(input.Path))
            {
                var origin = input.Origin is null ? "" : $" [from {input.Origin}]";
                Console.Error.WriteLine($"error: input not found: {input.Path}{origin}");
                return 2;
            }
        }

        var program = RoslynFrontend.Bind(o.Inputs, diags, o.Check || o.Library, o.LowerAll);
        diags.RemoveAll(x => x.d.Severity == DiagnosticSeverity.Warning && o.SuppressedWarnings.Contains(x.d.Id));

        foreach (var (file, d) in diags)
        {
            Console.Error.WriteLine($"{file}{d}");
        }

        var errors = diags.Count(x => x.d.Severity == DiagnosticSeverity.Error
                                      || (o.WarnAsError && x.d.Severity == DiagnosticSeverity.Warning));
        var warnings = diags.Count(x => x.d.Severity == DiagnosticSeverity.Warning);
        if (errors > 0)
        {
            Console.Error.WriteLine($"compilation failed: {errors} error(s), {warnings} warning(s)");
            return 1;
        }

        if (warnings > 0)
        {
            Console.Error.WriteLine($"[arcsharp] {warnings} warning(s)");
        }

        var lifetime = LifetimeAnalysis.Analyze(program, o.DumpOwnership ? Console.Error : null);
        if (o.Check)
        {
            return 0;
        }

        var emitter = new Emitter(program, triple, lifetime, o.BoundsChecks, o.Library, o.Verify);
        using var context = LlvmObjectWriter.CreateContext();
        if (!emitter.TryEmitModule(context, out var emittedModule, out var emitError))
        {
            Console.Error.WriteLine($"error: could not build LLVM module: {emitError.Trim()}");
            return 1;
        }

        using var module = emittedModule;

        var baseName = string.IsNullOrEmpty(o.Output)
            ? Path.GetFileNameWithoutExtension(o.Inputs[0].Path)
            : o.Output;
        if (o.EmitLlvmOnly)
        {
            var llPath = baseName + ".ll";
            if (!module.TryPrintToFile(llPath, out var printError))
            {
                Console.Error.WriteLine($"error: could not write {llPath}: {printError.Trim()}");
                return 1;
            }

            Console.Error.WriteLine($"[arcsharp] wrote {llPath}");
            return 0;
        }

        var outputPath = o.Library
            ? baseName + (o.Target switch
            {
                "windows" or "windows-arm64" => ".dll",
                "macos-arm64" => ".dylib",
                _ => ".so"
            })
            : baseName + (windows ? ".exe" : "");
        var objPath = baseName + (windows ? ".obj" : ".o");
        if (!LlvmObjectWriter.TryWriteObject(module, triple, objPath, o.OptLevel, out var objectError))
        {
            Console.Error.WriteLine($"error: could not build {objPath}: {objectError.Trim()}");
            return 1;
        }

        Console.Error.WriteLine($"[arcsharp] wrote {objPath}");
        var pdbPath = baseName + ".pdb";
        string[] sharedFlags = !o.Library
            ? []
            : o.Target switch
            {
                "windows" or "windows-arm64" => ["-shared"],
                "macos-arm64" => ["-dynamiclib", "-fPIC", "-fvisibility=hidden"],
                _ => ["-shared", "-fPIC", "-fvisibility=hidden"]
            };
        var runtimeExit = RuntimeObjectCache.TryGetObject(o, triple, windows, out var runtimeObject);
        if (runtimeExit != 0)
        {
            return runtimeExit;
        }

        // Drop unreferenced runtime code and the system libraries that only it
        // needs. Folding identical functions stays off because delegate equality
        // compares function addresses.
        string[] stripFlags = windows
            ? ["-Xlinker", "/OPT:REF", "-Xlinker", "/OPT:NOICF"]
            : o.Target == "macos-arm64"
                ? ["-Wl,-dead_strip", "-Wl,-dead_strip_dylibs"]
                : ["-Wl,--gc-sections", "-Wl,--as-needed"];
        string[] linkArgs = windows
            ? [$"--target={triple}", .. sharedFlags, objPath, runtimeObject, "-g", "-gcodeview", "-o", outputPath,
                "-Xlinker", "/DEBUG:FULL", "-Xlinker", $"/PDB:{Path.GetFullPath(pdbPath)}", .. stripFlags, .. linkLibraries]
            : [$"--target={triple}", .. sharedFlags, objPath, runtimeObject, "-o", outputPath, .. stripFlags, .. linkLibraries];
        var linkExitCode = Exec(o.Clang, linkArgs);
        if (linkExitCode != 0)
        {
            Console.Error.WriteLine("error: clang build failed");
            return linkExitCode;
        }

        Console.Error.WriteLine($"[arcsharp] wrote {outputPath}");
        if (windows)
        {
            Console.Error.WriteLine($"[arcsharp] wrote {pdbPath}");
        }

        if (o.Library && program.Exports.Count > 0)
        {
            var headerPath = baseName + ".h";
            WriteExportsHeader(headerPath, program.Exports);
            Console.Error.WriteLine($"[arcsharp] wrote {headerPath}");
        }

        if (o.Run)
        {
            Console.Error.WriteLine($"[arcsharp] running {outputPath}");
            return Exec(Path.IsPathRooted(outputPath) || outputPath.Contains('/') || outputPath.Contains('\\') ? outputPath : "./" + outputPath, []);
        }

        return 0;
    }

    private static void WriteExportsHeader(string path, IReadOnlyList<NativeExport> exports)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("#ifndef ARCSHARP_EXPORTS_H");
        sb.AppendLine("#define ARCSHARP_EXPORTS_H");
        sb.AppendLine();
        sb.AppendLine("#include <stdint.h>");
        sb.AppendLine();
        sb.AppendLine("#ifdef __cplusplus");
        sb.AppendLine("extern \"C\" {");
        sb.AppendLine("#endif");
        sb.AppendLine();
        sb.AppendLine("enum {");
        sb.AppendLine("    ARCSHARP_OK = 0,");
        sb.AppendLine("    ARCSHARP_EXCEPTION = 1,");
        sb.AppendLine("    ARCSHARP_INVALID_STATE = 2,");
        sb.AppendLine("    ARCSHARP_BUSY = 3,");
        sb.AppendLine("    ARCSHARP_WRONG_THREAD = 4,");
        sb.AppendLine("    ARCSHARP_INVALID_ARGUMENT = 5");
        sb.AppendLine("};");
        sb.AppendLine();
        sb.AppendLine("int32_t arc_library_init(void);");
        sb.AppendLine("int32_t arc_library_shutdown(void);");
        sb.AppendLine();
        foreach (var export in exports)
        {
            var parameters = export.Method.Parameters.Select(p => CTypeName(p.Type)).ToList();
            if (export.Method.ReturnType.Kind != TypeKind.Void)
            {
                parameters.Add($"{CTypeName(export.Method.ReturnType)} *result");
            }

            sb.AppendLine($"int32_t {export.EntryPoint}({(parameters.Count == 0 ? "void" : string.Join(", ", parameters))});");
        }

        sb.AppendLine();
        sb.AppendLine("#ifdef __cplusplus");
        sb.AppendLine("}");
        sb.AppendLine("#endif");
        sb.AppendLine();
        sb.AppendLine("#endif");
        File.WriteAllText(path, sb.ToString());
    }

    private static string CTypeName(TypeSymbol type) => type.Name switch
    {
        "void" => "void",
        "sbyte" => "int8_t",
        "byte" => "uint8_t",
        "short" => "int16_t",
        "ushort" => "uint16_t",
        "int" => "int32_t",
        "uint" => "uint32_t",
        "long" => "int64_t",
        "ulong" => "uint64_t",
        "float" => "float",
        "double" => "double",
        _ => throw new InvalidOperationException($"unsupported C export type '{type.Name}'")
    };

    internal static int Exec(string file, string[] args)
    {
        var psi = new ProcessStartInfo { FileName = file, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        if (CaptureChildOutput)
        {
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
        }

        if (ChildEnvironment != null)
        {
            foreach (var pair in ChildEnvironment)
            {
                if (pair.Value is null)
                {
                    psi.Environment.Remove(pair.Key);
                }
                else
                {
                    psi.Environment[pair.Key] = pair.Value;
                }
            }
        }

        try
        {
            using var process = Process.Start(psi);
            if (process == null)
            {
                Console.Error.WriteLine($"error: could not run '{file}'");
                return 2;
            }

            if (CaptureChildOutput)
            {
                process.StandardInput.Close();
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                process.WaitForExit();
                Console.Out.Write(stdout.Result);
                Console.Error.Write(stderr.Result);
                return process.ExitCode;
            }

            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Win32Exception ex)
        {
            Console.Error.WriteLine($"error: could not run '{file}': {ex.Message}");
            return 2;
        }
    }
}

using System.ComponentModel;
using System.Diagnostics;
using ArcSharp.Binding;
using ArcSharp.CodeGen;
using ArcSharp.Frontend;
using ArcSharp.Lexing;

namespace ArcSharp.Driver;

public sealed class Options
{
    public List<string> Inputs = new(); // one or more .cs source files
    public string Output = "";
    public string Target = "windows";
    public bool EmitLlvmOnly;
    public bool DumpOwnership;
    public bool Run;
    public bool BoundsChecks = true;
    public bool WarnAsError; // treat warnings as errors
    public string Runtime = "runtime/arc_runtime.c";
    public string Llc = "llc";
    public string Cc = "gcc";
    public string Clang = "";
    public int OptLevel; // 0-3; 0 keeps today's unoptimised output
}

public static class Compilation
{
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
            "linux-x64" or "host" => "x86_64-pc-linux-gnu",
            "linux-arm64" => "aarch64-unknown-linux-gnu",
            "macos-arm64" => "arm64-apple-macosx11.0.0",
            _ => null
        };
        if (triple is null)
        {
            Console.Error.WriteLine($"error: unknown target '{o.Target}'");
            return 2;
        }

        var windows = o.Target == "windows";
        string[] linkLibraries = o.Target is "linux-x64" or "linux-arm64" or "host" ? ["-lm"] : [];
        var diags = new List<(string file, Diagnostic d)>();
        foreach (var input in o.Inputs)
        {
            if (!File.Exists(input))
            {
                Console.Error.WriteLine($"error: input not found: {input}");
                return 2;
            }
        }

        var program = RoslynFrontend.Bind(o.Inputs, diags);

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
        var emitter = new Emitter(program, triple, lifetime, o.BoundsChecks);
        var ir = emitter.Emit();

        var baseName = string.IsNullOrEmpty(o.Output)
            ? Path.GetFileNameWithoutExtension(o.Inputs[0])
            : o.Output;
        var llPath = baseName + ".ll";
        File.WriteAllText(llPath, ir);
        Console.Error.WriteLine($"[arcsharp] wrote {llPath}");

        if (o.EmitLlvmOnly)
        {
            return 0;
        }

        // ---- clang path: the LLVM C API writes the object, clang links it with the runtime
        if (!string.IsNullOrEmpty(o.Clang))
        {
            var exe = baseName + (windows ? ".exe" : "");
            var clangObjPath = baseName + (windows ? ".obj" : ".o");
            if (!LlvmObjectWriter.TryWriteObject(ir, triple, clangObjPath, o.OptLevel, out var objectError))
            {
                Console.Error.WriteLine($"error: could not build {clangObjPath}: {objectError.Trim()}");
                return 1;
            }

            Console.Error.WriteLine($"[arcsharp] wrote {clangObjPath}");
            var pdbPath = baseName + ".pdb";
            string[] linkArgs = windows
                ? [$"--target={triple}", clangObjPath, o.Runtime, "-g", "-gcodeview", "-o", exe,
                    "-Xlinker", "/DEBUG:FULL", "-Xlinker", $"/PDB:{Path.GetFullPath(pdbPath)}"]
                : [$"--target={triple}", clangObjPath, o.Runtime, "-o", exe, .. linkLibraries];
            var crc = Exec(o.Clang, linkArgs);
            if (crc != 0)
            {
                Console.Error.WriteLine("error: clang build failed");
                return crc;
            }

            Console.Error.WriteLine($"[arcsharp] wrote {exe}");
            if (windows)
            {
                Console.Error.WriteLine($"[arcsharp] wrote {pdbPath}");
            }

            if (o.Run)
            {
                Console.Error.WriteLine($"[arcsharp] running {exe}");
                return Exec(Path.IsPathRooted(exe) || exe.Contains('/') || exe.Contains('\\') ? exe : "./" + exe, []);
            }

            return 0;
        }

        // ---- llc + linker path ---------------------------------------------------
        var objPath = baseName + (windows ? ".obj" : ".o");
        var rc = Exec(o.Llc, ["-filetype=obj", "-relocation-model=pic", llPath, "-o", objPath]);
        if (rc != 0)
        {
            Console.Error.WriteLine("error: llc failed");
            return rc;
        }

        Console.Error.WriteLine($"[arcsharp] wrote {objPath}");

        if (windows)
        {
            Console.Error.WriteLine("[arcsharp] Windows object emitted. Link on Windows with, e.g.:");
            Console.Error.WriteLine($"           clang --target={triple} \"{objPath}\" \"{o.Runtime}\" -g -gcodeview -o \"{baseName}.exe\" -Xlinker /DEBUG:FULL -Xlinker \"/PDB:{baseName}.pdb\"");
            Console.Error.WriteLine(
                "           (or pass --clang \"C:/Program Files/LLVM/bin/clang.exe\" to build the .exe directly)");
            return 0;
        }

        var exePath = baseName;
        rc = Exec(o.Cc, [objPath, o.Runtime, "-o", exePath, .. linkLibraries]);
        if (rc != 0)
        {
            Console.Error.WriteLine("error: link failed");
            return rc;
        }

        Console.Error.WriteLine($"[arcsharp] wrote {exePath}");

        if (o.Run)
        {
            Console.Error.WriteLine($"[arcsharp] running {exePath}");
            return Exec(Path.IsPathRooted(exePath) ? exePath : "./" + exePath, []);
        }

        return 0;
    }

    private static int Exec(string file, string[] args)
    {
        var psi = new ProcessStartInfo { FileName = file, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        try
        {
            using var process = Process.Start(psi);
            if (process == null)
            {
                Console.Error.WriteLine($"error: could not run '{file}'");
                return 2;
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

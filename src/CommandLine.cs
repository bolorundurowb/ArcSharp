using ArcSharp.Driver;

static class CommandLine
{
    public static int Run(string[] args)
    {
        if (args.Length == 1 && args[0] == "--server")
        {
            return CompilerServer.Run();
        }

        if (!TryExpandResponseFiles(args, out var arguments))
        {
            return 2;
        }

        var o = new Options();
        string? origin = null;
        for (var i = 0; i < arguments.Count; i++)
        {
            var a = arguments[i];
            switch (a)
            {
                case "-o":
                {
                    if (!TryTakeValue(arguments, ref i, a, out var output))
                    {
                        return 2;
                    }

                    o.Output = output;
                    break;
                }
                case "--target":
                {
                    if (!TryTakeValue(arguments, ref i, a, out var target))
                    {
                        return 2;
                    }

                    o.Target = target;
                    break;
                }
                case "--origin":
                {
                    if (!TryTakeValue(arguments, ref i, a, out var label))
                    {
                        return 2;
                    }

                    if (string.IsNullOrWhiteSpace(label) || label.StartsWith('-'))
                    {
                        Console.Error.WriteLine("error: option --origin requires a label that does not start with '-'");
                        return 2;
                    }

                    origin = label;
                    break;
                }
                case "--nowarn":
                {
                    if (!TryTakeValue(arguments, ref i, a, out var code))
                    {
                        return 2;
                    }

                    if (!System.Text.RegularExpressions.Regex.IsMatch(code, @"\A(?:ARC|CS)[0-9]{4,}\z"))
                    {
                        Console.Error.WriteLine("error: option --nowarn requires a diagnostic code such as ARC3100");
                        return 2;
                    }

                    o.SuppressedWarnings.Add(code);
                    break;
                }
                case "--check": o.Check = true; break;
                case "--library": o.Library = true; break;
                case "--emit-llvm": o.EmitLlvmOnly = true; break;
                case "--dump-ownership": o.DumpOwnership = true; break;
                case "--run": o.Run = true; break;
                case "--no-bounds": o.BoundsChecks = false; break;
                case "--verify": o.Verify = true; break;
                case "-Werror": o.WarnAsError = true; break;
                case "--runtime":
                {
                    if (!TryTakeValue(arguments, ref i, a, out var runtime))
                    {
                        return 2;
                    }

                    o.Runtime = runtime;
                    break;
                }
                case "--clang":
                {
                    if (!TryTakeValue(arguments, ref i, a, out var clang))
                    {
                        return 2;
                    }

                    o.Clang = clang;
                    break;
                }
                case "-O0":
                case "-O1":
                case "-O2":
                case "-O3": o.OptLevel = a[2] - '0'; break;
                case "-h":
                case "--help":
                    Console.WriteLine(
                        "usage: arcsharp <input.cs> [input2.cs ...] [@file] [--origin label] [-o name] [--target windows|linux-x64|linux-arm64|macos-arm64] [--library] [--check] [--emit-llvm] [--dump-ownership] [--run] [--no-bounds] [--verify] [-O0|-O1|-O2|-O3] [-Werror] [--nowarn code] [--runtime path] [--clang path] [--server]");
                    return 0;
                default:
                    if (a.StartsWith('-'))
                    {
                        if (a.Length == 3 && a.StartsWith("-O"))
                        {
                            Console.Error.WriteLine($"error: unknown optimisation level '{a[2]}', expected 0, 1, 2 or 3");
                            return 2;
                        }

                        Console.Error.WriteLine($"unknown option {a}");
                        return 2;
                    }

                    o.Inputs.Add(new SourceInput(a, origin));
                    break;
            }
        }

        return Compilation.Run(o);
    }

    private static bool TryExpandResponseFiles(string[] args, out List<string> arguments)
    {
        arguments = [];
        foreach (var argument in args)
        {
            if (!argument.StartsWith('@'))
            {
                arguments.Add(argument);
                continue;
            }

            var path = argument[1..];
            if (path.Length == 0)
            {
                Console.Error.WriteLine("error: @ requires a response file path");
                return false;
            }

            try
            {
                var lineNumber = 0;
                foreach (var line in File.ReadLines(path))
                {
                    lineNumber++;
                    var value = line.Trim();
                    if (value.Length == 0 || value.StartsWith('#'))
                    {
                        continue;
                    }

                    if (value.StartsWith('@'))
                    {
                        Console.Error.WriteLine($"error: nested response file in '{path}' at line {lineNumber}");
                        return false;
                    }

                    arguments.Add(value);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Console.Error.WriteLine($"error: could not read response file '{path}': {e.Message}");
                return false;
            }
        }

        return true;
    }

    private static bool TryTakeValue(IReadOnlyList<string> args, ref int i, string option, out string value)
    {
        if (i + 1 >= args.Count)
        {
            Console.Error.WriteLine($"error: option {option} requires a value");
            value = "";
            return false;
        }

        i++;
        value = args[i];
        return true;
    }
}

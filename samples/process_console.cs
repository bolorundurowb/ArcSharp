using System;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length != 5 || args[0] != "two words" || args[1] != "a\"b"
            || args[2] != "" || args[3] != "ends in \\" || args[4] != "\u00e9\U0001f642")
        {
            return 1;
        }

        var line = Console.ReadLine();
        if (line == null || line.Length != 302 || line[301] != '\u00e9'
            || Console.In.ReadLine() != "" || Console.ReadLine() != "last"
            || Console.ReadLine() != null)
        {
            return 2;
        }

        if (Environment.GetEnvironmentVariable("ARCSHARP_PROCESS_PRESENT") != "value \u00e9\U0001f642"
            || Environment.GetEnvironmentVariable("ARCSHARP_PROCESS_MISSING") != null)
        {
            return 3;
        }

        try
        {
            Environment.GetEnvironmentVariable(null);
            return 4;
        }
        catch (ArgumentNullException)
        {
            Console.Out.Write("process ");
            Console.Out.WriteLine("ok");
            Console.Error.Write("process ");
            Console.Error.WriteLine("diagnostic");
            Console.Error.WriteLine();
            return 23;
        }
    }
}

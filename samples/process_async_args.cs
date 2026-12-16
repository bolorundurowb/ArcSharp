using System;
using System.Threading.Tasks;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        await Task.Yield();
        Console.Write("async arguments=");
        Console.WriteLine(args.Length);
        return args.Length;
    }
}

using System.Text;

class Program
{
    static void Main(string[] args)
    {
        int count = args.Length == 0 ? 10000 : int.Parse(args[0]);
        var builder = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            builder.Append((char)('a' + i % 26));
        }

        string result = builder.ToString();
        long checksum = 0;
        for (int i = 0; i < result.Length; i++)
        {
            checksum += result[i];
        }

        long expected = (long)(count / 26) * 2847 + (long)(count % 26) * (193 + count % 26) / 2;
        if (result.Length != count || checksum != expected)
        {
            throw new InvalidOperationException("StringBuilder checksum mismatch");
        }

        Console.WriteLine("chars=" + count + " checksum=" + checksum);
    }
}

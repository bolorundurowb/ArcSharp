using System.Text;

class Program
{
    static void Require(bool value)
    {
        if (!value)
        {
            throw new InvalidOperationException("StringBuilder growth or snapshot mismatch");
        }
    }

    static void Main()
    {
        var builder = new StringBuilder();
        var nullBuilder = new StringBuilder((string)null);
        string empty = builder.Append((string)null).Append("").ToString();
        Require(builder.Length == 0 && empty == "" && nullBuilder.Length == 0 && nullBuilder.ToString() == "");

        for (int i = 0; i < 16; i++)
        {
            builder.Append((char)('a' + i));
        }
        string first = builder.ToString();
        Require(first == "abcdefghijklmnop" && builder.ToString() == first);
        builder.Append('q');
        string second = builder.ToString();
        Require(first.Length == 16 && second == "abcdefghijklmnopq");
        for (int i = 17; i < 32; i++)
        {
            builder.Append((char)('a' + i % 26));
        }
        string third = builder.ToString();
        Require(third == "abcdefghijklmnopqrstuvwxyzabcdef" && second.Length == 17);

        builder.Append('\0').Append("\u00e9\U0001F600").Append('\uD800');
        string unicode = builder.ToString();
        Require(unicode.Length == 37 && unicode[32] == '\0' && unicode[33] == '\u00e9'
            && unicode[34] == '\uD83D' && unicode[35] == '\uDE00' && unicode[36] == '\uD800');
        string bulk = "012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789";
        builder.Append(bulk);
        Require(builder.Length == unicode.Length + bulk.Length && builder.ToString().EndsWith(bulk));
        Require(unicode.Length == 37 && third.Length == 32 && first.Length == 16 && empty.Length == 0);

        string initial = "\u00e9\0\U0001F600";
        var seeded = new StringBuilder(initial);
        string snapshot = seeded.ToString();
        seeded.Append(seeded.ToString());
        Require(snapshot == initial && seeded.ToString() == initial + initial);
        Require(builder.Clear().Append((string)null).Append("").Length == 0);
        Require(builder.AppendLine("reset").ToString() == "reset" + Environment.NewLine);
        Require(unicode[36] == '\uD800' && third[31] == 'f');
        Console.WriteLine("StringBuilder growth PASS");
    }
}

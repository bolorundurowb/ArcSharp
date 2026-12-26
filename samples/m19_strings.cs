using System;
using System.Text.RegularExpressions;

class Program
{
    static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    static int Main()
    {
        string[] parts = " a, ,b ".Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || parts[0] != "a" || parts[1] != "b")
        {
            return Fail("split");
        }

        if (string.Join("-", "x", "y", "z") != "x-y-z")
        {
            return Fail("join");
        }

        if ("  cafe  ".TrimStart() != "cafe  " || "  cafe  ".TrimEnd() != "  cafe")
        {
            return Fail("trim");
        }

        if ("é".ToUpperInvariant() != "É" || "A".ToLowerInvariant() != "a")
        {
            return Fail("case");
        }

        if (!char.IsLetter('é') || !char.IsDigit('３') || char.ToUpperInvariant('a') != 'A')
        {
            return Fail("char");
        }

        if ("ab".PadLeft(4, '0') != "00ab" || "hello".Insert(5, "!") != "hello!" || "hello".Remove(1, 2) != "hlo")
        {
            return Fail("edit");
        }

        if ("abcabc".LastIndexOf("bc") != 4 || "abc".ToCharArray().Length != 3)
        {
            return Fail("search");
        }

        Guid parsed = Guid.Parse("{00112233-4455-6677-8899-aabbccddeeff}");
        if (parsed.ToString("N") != "00112233445566778899aabbccddeeff" || parsed != Guid.Parse(parsed.ToString()))
        {
            return Fail("guid");
        }

        Guid fresh = Guid.NewGuid();
        if (fresh == Guid.Empty || fresh.ToString().Length != 36)
        {
            return Fail("newguid");
        }

        Match match = Regex.Match("Café-42", "(?<word>\\w+)-(\\d+)");
        if (!match.Success || match.Groups["word"].Value != "Café" || match.Groups[2].Value != "42")
        {
            return Fail("regex");
        }

        if (Regex.Replace("ab", "a+", "X") != "Xb" || Regex.Split("a-b-c", "-").Length != 3)
        {
            return Fail("regex edit");
        }

        bool rejected = false;
        try
        {
            Regex.IsMatch("a", "(a)\\1");
        }
        catch (ArgumentException)
        {
            rejected = true;
        }

        if (!rejected)
        {
            return Fail("regex reject");
        }

        bool timedOut = false;
        try
        {
            var slow = new Regex("(a+)+$");
            slow.IsMatch("aaaaaaaaaaaaaaaaaaaaaaaaaaaaab");
        }
        catch (RegexMatchTimeoutException)
        {
            timedOut = true;
        }

        if (!timedOut)
        {
            return Fail("regex timeout");
        }

        Console.WriteLine("m19 strings PASS");
        return 0;
    }
}

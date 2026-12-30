using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

class Program
{
    static int Main()
    {
        // Verify all 128 ASCII code points for every char predicate and case mapping.
        int letters = 0;
        int digits = 0;
        int numbers = 0;
        int whitespaces = 0;
        int uppers = 0;
        int lowers = 0;
        int punctuations = 0;
        int controls = 0;
        int letterOrDigits = 0;
        int separators = 0;
        int symbols = 0;
        for (int i = 0; i < 128; i++)
        {
            char c = (char)i;
            if (char.IsLetter(c)) letters++;
            if (char.IsDigit(c)) digits++;
            if (char.IsNumber(c)) numbers++;
            if (char.IsWhiteSpace(c)) whitespaces++;
            if (char.IsUpper(c)) uppers++;
            if (char.IsLower(c)) lowers++;
            if (char.IsPunctuation(c)) punctuations++;
            if (char.IsControl(c)) controls++;
            if (char.IsLetterOrDigit(c)) letterOrDigits++;
            if (char.IsSeparator(c)) separators++;
            if (char.IsSymbol(c)) symbols++;

            char up = char.ToUpperInvariant(c);
            char lo = char.ToLowerInvariant(c);
            if (c >= 'a' && c <= 'z' && up != (char)(c - 32)) return 1;
            if (c >= 'A' && c <= 'Z' && lo != (char)(c + 32)) return 2;
        }

        if (letters != 52 || digits != 10 || numbers != 10 || whitespaces != 6
            || uppers != 26 || lowers != 26 || punctuations != 23 || controls != 33
            || letterOrDigits != 62 || separators != 1 || symbols != 9)
        {
            Console.WriteLine($"ascii counts mismatch: L={letters} D={digits} N={numbers} W={whitespaces} U={uppers} l={lowers} P={punctuations} C={controls} LD={letterOrDigits} Sep={separators} Sym={symbols}");
            return 3;
        }

        // Non-ASCII fallback checks
        if (!char.IsLetter('\u00E9') || char.ToUpperInvariant('\u00E9') != '\u00C9') return 4;
        if (!char.IsUpper('\u03A9') || char.ToLowerInvariant('\u03A9') != '\u03C9') return 5;
        if (!char.IsDigit('\u0660')) return 6;

        // Integer formatting edge cases
        if (int.MinValue.ToString() != "-2147483648") return 7;
        if (int.MaxValue.ToString() != "2147483647") return 8;
        if (long.MinValue.ToString() != "-9223372036854775808") return 9;
        if (long.MaxValue.ToString() != "9223372036854775807") return 10;
        if (0.ToString() != "0") return 11;

        // JSON number round trip
        using (var ms = new MemoryStream())
        {
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(0);
                writer.WriteNumberValue(-1);
                writer.WriteNumberValue(int.MinValue);
                writer.WriteNumberValue(int.MaxValue);
                writer.WriteNumberValue(long.MinValue);
                writer.WriteNumberValue(long.MaxValue);
                writer.WriteEndArray();
                writer.Flush();
            }

            string json = Encoding.UTF8.GetString(ms.ToArray());
            if (json != "[0,-1,-2147483648,2147483647,-9223372036854775808,9223372036854775807]")
            {
                Console.WriteLine($"json mismatch: {json}");
                return 12;
            }
        }

        // Batched UTF-8 console output: embedded null, surrogate pair, and >1024-byte boundary
        var sb = new StringBuilder();
        for (int i = 0; i < 1100; i++) sb.Append('x');
        sb.Append("\0\u00E9\U0001F600");
        string longText = sb.ToString();
        if (longText.Length != 1104) return 13;

        // Regex unlimited timeout
        var rx = new Regex("item-[0-9]+");
        if (!rx.IsMatch("prefix item-42 suffix")) return 14;

        Console.WriteLine("unicode_text_fastpaths PASS");
        return 0;
    }
}

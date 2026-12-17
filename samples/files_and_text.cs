using System;
using System.IO;
using System.Text;

class Program
{
    static int Main(string[] args)
    {
        string baseDir = args.Length > 0 ? args[0] : ".";
        string workDir = Path.Combine(baseDir, "arcsharp_m16_step2_test");
        if (Directory.Exists(workDir))
        {
            Directory.Delete(workDir, true);
        }

        Directory.CreateDirectory(workDir);
        string subDir = Path.Combine(workDir, "sub");
        Directory.CreateDirectory(subDir);

        // 1. Path composition
        string dataPath = Path.Combine(workDir, "records.txt");
        string fileName = Path.GetFileName(dataPath);
        string stem = Path.GetFileNameWithoutExtension(dataPath);
        string ext = Path.GetExtension(dataPath);
        string parent = Path.GetDirectoryName(dataPath);
        if (!string.Equals(fileName, "records.txt", StringComparison.Ordinal)
            || !string.Equals(stem, "records", StringComparison.Ordinal)
            || !string.Equals(ext, ".txt", StringComparison.Ordinal)
            || !string.Equals(parent, workDir, StringComparison.Ordinal))
        {
            Console.Error.WriteLine("path check failed");
            return 1;
        }

        // 2. Buffered StreamWriter and StreamReader across small buffer boundaries with UTF-8
        using (var writer = new StreamWriter(dataPath, false, Encoding.UTF8, 32))
        {
            for (int i = 0; i < 12; i++)
            {
                writer.WriteLine("item-" + i.ToString() + ":caf\u00E9:\u2603");
            }
        }

        int lineCount = 0;
        int parsedSum = 0;
        using (var fs = File.OpenRead(dataPath))
        using (var reader = new StreamReader(fs, Encoding.UTF8, false, 32))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                lineCount++;
                int dash = line.IndexOf("-", StringComparison.Ordinal);
                int colon = line.IndexOf(":", StringComparison.Ordinal);
                if (dash >= 0 && colon > dash)
                {
                    string num = line.Substring(dash + 1, colon - dash - 1);
                    if (int.TryParse(num, out int val))
                    {
                        parsedSum += val;
                    }
                }
            }
        }

        // 3. Directory enumeration
        string subFile = Path.Combine(subDir, "note.txt");
        File.WriteAllText(subFile, "hello");
        int enumeratedFiles = 0;
        foreach (string f in Directory.EnumerateFiles(workDir))
        {
            if (f.EndsWith("records.txt", StringComparison.OrdinalIgnoreCase))
            {
                enumeratedFiles++;
            }
        }

        string[] dirs = Directory.GetDirectories(workDir);
        if (enumeratedFiles != 1 || dirs.Length != 1)
        {
            Console.Error.WriteLine("dir enum failed");
            return 2;
        }

        // 4. UTF-8 encoding: valid round-trip, replacement, and strict exception
        byte[] utf8 = Encoding.UTF8.GetBytes("A\u00E9\u2603");
        string decoded = Encoding.UTF8.GetString(utf8);
        if (!string.Equals(decoded, "A\u00E9\u2603", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("utf8 roundtrip failed");
            return 3;
        }

        byte[] invalidUtf8 = new byte[3];
        invalidUtf8[0] = 0x41;
        invalidUtf8[1] = 0xFF;
        invalidUtf8[2] = 0x42;
        string replaced = Encoding.UTF8.GetString(invalidUtf8);
        bool strictThrew = false;
        try
        {
            var strict = new UTF8Encoding(false, true);
            strict.GetString(invalidUtf8);
        }
        catch (DecoderFallbackException)
        {
            strictThrew = true;
        }

        // 5. Integer TryParse edge cases
        bool okInt = int.TryParse("  -42 ", out int negVal) && negVal == -42;
        bool badInt = !int.TryParse("999999999999", out int overflowVal) && overflowVal == 0;
        bool okLong = long.TryParse("9000000000", out long bigVal) && bigVal == 9000000000L;
        bool badByte = !byte.TryParse("-1", out byte negByte) && negByte == 0;

        // 6. Ordinal string comparison
        bool cmpOk = string.CompareOrdinal("abc", "abd") < 0
            && string.Compare("Hello", "hello", StringComparison.OrdinalIgnoreCase) == 0
            && "ArcSharp".StartsWith("arc", StringComparison.OrdinalIgnoreCase)
            && "ArcSharp".Contains("SHARP", StringComparison.OrdinalIgnoreCase);

        // 7. File exceptions and handle cleanup on exception unwind
        bool missingFileThrew = false;
        try
        {
            using (var missing = File.OpenRead(Path.Combine(workDir, "does_not_exist.txt")))
            {
            }
        }
        catch (FileNotFoundException)
        {
            missingFileThrew = true;
        }

        bool missingDirThrew = false;
        try
        {
            Directory.GetFiles(Path.Combine(workDir, "no_such_dir"));
        }
        catch (DirectoryNotFoundException)
        {
            missingDirThrew = true;
        }

        string unwindPath = Path.Combine(workDir, "unwind.bin");
        bool unwindCaught = false;
        try
        {
            using (var fs = File.Create(unwindPath))
            {
                byte[] payload = new byte[4];
                payload[0] = 1;
                payload[1] = 2;
                payload[2] = 3;
                payload[3] = 4;
                fs.Write(payload, 0, payload.Length);
                throw new InvalidOperationException("boom");
            }
        }
        catch (InvalidOperationException)
        {
            unwindCaught = true;
        }

        // Deleting unwindPath succeeds only if the handle was closed during unwind.
        File.Delete(unwindPath);
        Directory.Delete(workDir, true);

        Console.WriteLine(
            "lines=" + lineCount.ToString()
            + " sum=" + parsedSum.ToString()
            + " replaced=" + replaced.Length.ToString()
            + " strict=" + strictThrew.ToString()
            + " parse=" + (okInt && badInt && okLong && badByte).ToString()
            + " cmp=" + cmpOk.ToString()
            + " ex=" + (missingFileThrew && missingDirThrew && unwindCaught).ToString());
        return 0;
    }
}

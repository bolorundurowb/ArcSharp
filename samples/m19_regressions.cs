using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

class Program
{
    static bool RejectsBase64(string text)
    {
        try
        {
            Convert.FromBase64String(text);
            return false;
        }
        catch (FormatException)
        {
            return true;
        }
    }

    static int Main()
    {
        if (!RejectsBase64("AA=A") || !RejectsBase64("AA==AAAA")
            || !RejectsBase64("A===") || Convert.FromBase64String(" A Q = = \n")[0] != 1)
        {
            return 1;
        }

        if (!Regex.IsMatch("", "^(?:){2}$") || !Regex.IsMatch("a", "^(?:){3}a$")
            || !Regex.IsMatch("aa", "^(a?){2}$"))
        {
            return 2;
        }

        var list = new List<int>();
        list.Add(1);
        list.Add(2);
        list.AddRange(list);
        if (list.Count != 4 || list[0] != 1 || list[1] != 2 || list[2] != 1 || list[3] != 2)
        {
            return 3;
        }

        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "keep me");
            bool rejected = false;
            try
            {
                File.Copy(path, path, true);
            }
            catch (IOException)
            {
                rejected = true;
            }

            if (!rejected || File.ReadAllText(path) != "keep me")
            {
                return 4;
            }
        }
        finally
        {
            File.Delete(path);
        }

        Console.WriteLine("m19 regressions PASS");
        return 0;
    }
}

class Program
{
    static void Main()
    {
        string text = "A\0\u00e9\U0001F600Z";
        string zeros = "\0\0";
        string unpaired = "\uD800";
        string empty = "";
        if (text.Length != 6 || text[0] != 'A' || text[1] != '\0'
            || text[2] != '\u00e9' || text[3] != '\uD83D' || text[4] != '\uDE00' || text[5] != 'Z'
            || zeros.Length != 2 || zeros[0] != '\0' || zeros[1] != '\0'
            || unpaired.Length != 1 || unpaired[0] != '\uD800' || empty.Length != 0)
        {
            throw new InvalidOperationException("string literal code units did not survive emission");
        }

        Console.WriteLine("literal constants PASS");
    }
}

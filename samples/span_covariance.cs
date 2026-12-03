class Program
{
    static void Main()
    {
        string[] strings = new string[1];
        strings[0] = "value";
        object[] covariant = strings;
        try
        {
            new Memory<object>(covariant);
            return;
        }
        catch (ArrayTypeMismatchException)
        {
        }

        try
        {
            new Span<object>(covariant);
            return;
        }
        catch (ArrayTypeMismatchException)
        {
        }

        try
        {
            ref object writable = ref covariant[0];
            writable = "replacement";
            return;
        }
        catch (ArrayTypeMismatchException)
        {
        }

        ref readonly object readOnly = ref covariant[0];
        ReadOnlySpan<object> view = new ReadOnlySpan<object>(covariant);
        if (view.Length == 1 && view[0] == readOnly && readOnly == strings[0] && view.ToArray()[0] == strings[0])
        {
            Console.WriteLine("array covariance PASS");
        }
    }
}

class Program
{
    static Span<int> Escape()
    {
        Span<int> view = stackalloc int[1];
        return view;
    }

    static void Main()
    {
    }
}

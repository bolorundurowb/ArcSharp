ref struct View
{
    public int Value;
}

class Program
{
    static View Escape(scoped View view)
    {
        return view;
    }

    static void Main()
    {
    }
}

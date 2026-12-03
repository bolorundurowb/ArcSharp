class Box
{
}

class Crate
{
}

static class Program
{
    static void Show(Box box)
    {
    }

    static void Show(Crate crate)
    {
    }

    static void Main()
    {
        dynamic any = new Box();
        Show(any);
    }
}

class Box
{
    public int Size;

    public Box()
    {
    }

    public Box(Box other)
    {
    }

    public string Label()
    {
        return "box";
    }

    public void Grow(int by)
    {
        Size += by;
    }

    public T Echo<T>(T value)
    {
        return value;
    }
}
class Safe
{
    int code = 7;

    public int Show()
    {
        return code;
    }
}

static class Program
{
    static void Main()
    {
        dynamic safe = new Safe();
        int code = safe.code;
    }
}

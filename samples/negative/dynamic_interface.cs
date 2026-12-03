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
interface IShape
{
}

static class Program
{
    static void Main()
    {
        dynamic box = new Box();
        IShape shape = box;
    }
}

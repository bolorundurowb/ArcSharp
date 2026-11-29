using System.Threading.Tasks;

class AsyncShutdownProbe
{
    public bool Resumed;

    ~AsyncShutdownProbe()
    {
        if (!Resumed)
        {
            Console.WriteLine("async shutdown PASS");
        }
    }
}

class AsyncShutdown
{
    private static async Task Detached()
    {
        var probe = new AsyncShutdownProbe();
        await Task.Yield();
        probe.Resumed = true;
    }

    private static async Task Waiting()
    {
        await Detached();
        Console.WriteLine("waiting continuation ran");
    }

    private static void Main()
    {
        if (Waiting().IsCompleted)
        {
            throw new InvalidOperationException("detached tasks should still be pending");
        }
    }
}

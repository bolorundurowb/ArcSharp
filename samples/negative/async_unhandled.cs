using System.Threading.Tasks;

class AsyncUnhandled
{
    private static async Task Detached()
    {
        await Task.Yield();
        await Task.Yield();
        Console.WriteLine("not reached");
    }

    private static async Task Main()
    {
        if (Detached().IsCompleted)
        {
            throw new InvalidOperationException("detached task should still be pending");
        }
        await Task.Yield();
        throw new InvalidOperationException("async entry fault");
    }
}

using System.Threading.Tasks;

class AsyncResource : IAsyncDisposable
{
    public static int Order;
    public static int Started;
    public int Tag;
    public bool Fail;

    public async ValueTask DisposeAsync()
    {
        Started++;
        await Task.Yield();
        Order = Order * 10 + Tag;
        if (Fail)
        {
            throw new InvalidOperationException("dispose fault");
        }
    }
}

class AsyncUsing
{
    private static async Task<int> ReturnThroughCleanup()
    {
        await using var outer = new AsyncResource { Tag = 1 };
        await using (IAsyncDisposable inner = new AsyncResource { Tag = 2 })
        {
            return 7;
        }
    }

    private static async Task LoopCleanup()
    {
        for (int i = 0; i < 3; i++)
        {
            await using var resource = new AsyncResource { Tag = i + 4 };
            if (i == 0)
            {
                continue;
            }

            break;
        }
    }

    private static async Task Main()
    {
        var task = ReturnThroughCleanup();
        if (task.IsCompleted || AsyncResource.Started != 1 || AsyncResource.Order != 0)
        {
            return;
        }

        var result = await task;
        if (result != 7 || AsyncResource.Order != 21)
        {
            return;
        }

        await LoopCleanup();
        if (AsyncResource.Order != 2145)
        {
            return;
        }

        try
        {
            await using var resource = new AsyncResource { Tag = 3, Fail = true };
            throw new ArgumentException("body fault");
        }
        catch (InvalidOperationException error)
        {
            if (error.Message == "dispose fault" && AsyncResource.Order == 21453)
            {
                Console.WriteLine("async using PASS");
            }
        }
    }
}

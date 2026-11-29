using System.Threading.Tasks;

class AsyncDispatchPayload
{
    public int Value;
}

class AsyncWorker
{
    public static int Order;

    public virtual async Task<T> Run<T>(T value)
    {
        await Task.Yield();
        Order = Order * 10 + 2;
        return value;
    }
}

class AsyncWorkerChild : AsyncWorker
{
    public override async Task<T> Run<T>(T value)
    {
        await Task.Yield();
        Order = Order * 10 + 1;
        return await base.Run(value);
    }
}

class AsyncDispatch
{
    private static async Task Execute()
    {
        AsyncWorker worker = new AsyncWorkerChild();
        var result = await worker.Run(new AsyncDispatchPayload { Value = 42 });
        if (result.Value == 42 && AsyncWorker.Order == 12)
        {
            Console.WriteLine("async dispatch PASS");
        }
    }

    private static Task Main() => Execute();
}

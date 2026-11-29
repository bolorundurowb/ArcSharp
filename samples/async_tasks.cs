using System.Threading.Tasks;

class AsyncPayload
{
    public int Value;
}

class AsyncTasks
{
    private static int _order;

    private static async Task<AsyncPayload> Produce(int value)
    {
        var payload = new AsyncPayload { Value = value };
        _order = _order * 10 + value;
        await Task.Yield();
        _order = _order * 10 + value;
        return payload;
    }

    private static async Task Completed()
    {
        await Task.FromResult(0);
    }

    private static async Task<int> Main()
    {
        var first = Produce(1);
        var second = Produce(2);
        if (_order != 12 || first.IsCompleted || second.IsCompleted)
        {
            return 1;
        }

        var left = await first;
        var right = await second;
        await Completed();
        if (left.Value != 1 || right.Value != 2 || _order != 1212)
        {
            return 2;
        }

        Console.WriteLine("async tasks PASS");
        return 17;
    }
}

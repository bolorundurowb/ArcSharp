using System.Threading.Tasks;

class AsyncControl
{
    private static int _order;
    private static int _tests;

    private static int Left()
    {
        _order = _order * 10 + 1;
        return 1;
    }

    private static async Task<int> Right()
    {
        _order = _order * 10 + 2;
        await Task.Yield();
        _order = _order * 10 + 3;
        return 2;
    }

    private static async Task<bool> Test(int value)
    {
        _tests++;
        await Task.Yield();
        return value < 1;
    }

    private static async Task Empty() => await Task.Yield();

    private static async Task<int> ReturnThroughFinally()
    {
        try
        {
            return 9;
        }
        finally
        {
            await Task.Yield();
            _order = _order * 10 + 4;
        }
    }

    private static async Task Main()
    {
        var total = Left() + await Right();
        var binary = await Right() + await Right();
        var conditional = false ? Left() : await Right();
        var shortCircuit = true || await Test(-1);
        int count = 0;
        while (await Test(count))
        {
            count++;
        }

        for (int i = 0; await Test(i); i = await Task.FromResult(i + 1))
        {
            count++;
        }

        do
        {
            count++;
        }
        while (await Test(count));

        var pending = ReturnThroughFinally();
        if (pending.IsCompleted)
        {
            return;
        }

        var value = await pending;
        await Empty();
        if (total == 3 && binary == 4 && conditional == 2 && shortCircuit && count == 3 && value == 9
            && _order == 1232323234 && _tests == 5)
        {
            Console.WriteLine("async control PASS");
        }
    }
}

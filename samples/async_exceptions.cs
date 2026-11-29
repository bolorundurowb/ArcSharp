using System.Threading.Tasks;

class AsyncExceptionPayload
{
    public static bool Finalised;

    ~AsyncExceptionPayload()
    {
        Finalised = true;
    }
}

class AsyncExceptions
{
    private static int _cleanups;

    private static async Task Fault(bool suspend)
    {
        try
        {
            if (suspend)
            {
                await Task.Yield();
            }

            throw new InvalidOperationException("async fault");
        }
        finally
        {
            _cleanups++;
        }
    }

    private static async Task Rethrow()
    {
        try
        {
            throw new InvalidOperationException("original fault");
        }
        catch (InvalidOperationException error)
        {
            error = new InvalidOperationException("replacement fault");
            await Task.Yield();
            throw;
        }
        finally
        {
            await Task.Yield();
            _cleanups++;
        }
    }

    private static async Task<AsyncExceptionPayload> FailAfterYield()
    {
        await Task.Yield();
        throw new InvalidOperationException("operand fault");
    }

    private static async Task Main()
    {
        var early = Fault(false);
        var late = Fault(true);
        if (_cleanups != 1 || !early.IsCompleted || late.IsCompleted)
        {
            return;
        }

        var caught = 0;
        try
        {
            await early;
        }
        catch (InvalidOperationException error)
        {
            if (error.Message == "async fault")
            {
                caught++;
            }
        }

        try
        {
            await late;
        }
        catch (InvalidOperationException error)
        {
            if (error.Message == "async fault")
            {
                caught++;
            }
        }

        try
        {
            await Rethrow();
        }
        catch (InvalidOperationException error)
        {
            if (error.Message == "original fault")
            {
                caught++;
            }
        }

        try
        {
            var same = new AsyncExceptionPayload() == await FailAfterYield();
            if (same)
            {
                return;
            }
        }
        catch (InvalidOperationException error)
        {
            if (error.Message == "operand fault" && AsyncExceptionPayload.Finalised)
            {
                caught++;
            }
        }

        if (caught == 4 && _cleanups == 3)
        {
            Console.WriteLine("async exceptions PASS");
        }
    }
}

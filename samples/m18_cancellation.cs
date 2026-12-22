using System.Threading;
using System.Threading.Tasks;

class Program
{
    static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    static async Task CheckCancellation(Task task)
    {
        bool caught = false;
        try
        {
            await task;
        }
        catch (TaskCanceledException ex)
        {
            caught = ex.CancellationToken.IsCancellationRequested;
        }
        Require(caught && task.IsCanceled, "expected cancellation");
    }

    static async Task Main()
    {
        CancellationToken none = CancellationToken.None;
        Require(!none.CanBeCanceled && !none.IsCancellationRequested, "none");
        none.ThrowIfCancellationRequested();

        using (CancellationTokenSource source = new CancellationTokenSource())
        {
            CancellationToken token = source.Token;
            Require(token.CanBeCanceled && !token.IsCancellationRequested, "token");
            Task first = Task.Delay(-1, token);
            Task second = Task.Delay(TimeSpan.FromSeconds(1), token);
            source.Cancel();
            source.Cancel();
            Require(token.IsCancellationRequested, "cancel flag");
            await CheckCancellation(first);
            await CheckCancellation(second);
            Task zero = Task.Delay(0, token);
            await CheckCancellation(zero);
            bool threw = false;
            try
            {
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException ex)
            {
                threw = ex.CancellationToken.IsCancellationRequested;
            }
            Require(threw, "throw token");
        }

        using (CancellationTokenSource source = new CancellationTokenSource())
        {
            Task pending = Task.Delay(-1, source.Token);
            source.CancelAfter(1);
            await CheckCancellation(pending);
        }

        CancellationTokenSource reset = new CancellationTokenSource();
        reset.CancelAfter(10000);
        reset.CancelAfter(-1);
        await Task.Delay(1, reset.Token);
        Require(!reset.IsCancellationRequested, "timer disabled");
        reset.Dispose();
        reset.Dispose();
        bool disposed = false;
        try
        {
            reset.Cancel();
        }
        catch (ObjectDisposedException)
        {
            disposed = true;
        }
        Require(disposed, "disposed source");
        Console.WriteLine("m18 cancellation PASS");
    }
}

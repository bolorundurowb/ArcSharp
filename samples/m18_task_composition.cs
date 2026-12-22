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

    static Task[] Pair(Task first, Task second)
    {
        Task[] tasks = new Task[2];
        tasks[0] = first;
        tasks[1] = second;
        return tasks;
    }

    static void Fail()
    {
        throw new InvalidOperationException("worker fault");
    }

    static async Task Main()
    {
        using (CancellationTokenSource source = new CancellationTokenSource())
        {
            Task loser = Task.Delay(-1, source.Token);
            Task winner = Task.Delay(1);
            Task[] candidates = Pair(loser, winner);
            Task<Task> any = Task.WhenAny(candidates);
            candidates[0] = Task.CompletedTask;
            Task selected = await any;
            Require(selected == winner && !loser.IsCompleted, "winner");
            source.Cancel();
            Task selectedCancelled = await Task.WhenAny(Pair(loser, winner));
            Require(selectedCancelled == loser && selectedCancelled.IsCanceled, "cancelled winner");
        }

        using (CancellationTokenSource source = new CancellationTokenSource())
        {
            Task fault = Task.Run(Fail);
            Task[] faultOnly = new Task[1];
            faultOnly[0] = fault;
            await Task.WhenAny(faultOnly);
            Task cancelled = Task.Delay(-1, source.Token);
            Task all = Task.WhenAll(Pair(fault, cancelled));
            Require(!all.IsCompleted, "whenall must wait after a fault");
            source.Cancel();
            bool sawFault = false;
            try
            {
                await all;
            }
            catch (InvalidOperationException ex)
            {
                sawFault = ex.Message == "worker fault";
            }
            Require(sawFault && cancelled.IsCanceled && all.IsCompleted && !all.IsCanceled, "fault precedence");
            Task[] single = new Task[1];
            single[0] = fault;
            Task anyFault = await Task.WhenAny(single);
            Require(anyFault == fault, "faulted winner");
            Task allCancelled = Task.WhenAll(cancelled, Task.CompletedTask);
            bool sawCancellation = false;
            try
            {
                await allCancelled;
            }
            catch (OperationCanceledException)
            {
                sawCancellation = true;
            }
            Require(sawCancellation && allCancelled.IsCanceled, "cancelled all");
        }

        bool invalid = false;
        try
        {
            Task<Task> empty = Task.WhenAny(new Task[0]);
        }
        catch (ArgumentException)
        {
            invalid = true;
        }
        Require(invalid, "empty whenany");
        bool nullTask = false;
        try
        {
            Task invalidAll = Task.WhenAll(new Task[1]);
        }
        catch (ArgumentException)
        {
            nullTask = true;
        }
        Require(nullTask, "null task");
        await Task.WhenAll(new Task[0]);
        Console.WriteLine("m18 composition PASS");
    }
}

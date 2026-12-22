using System.Threading.Tasks;

class Program
{
    static async Task Main()
    {
        if (!Task.Delay(0).IsCompleted)
        {
            throw new Exception("zero delay");
        }
        Task abandoned = Task.Delay(-1);
        if (abandoned.IsCompleted)
        {
            throw new Exception("infinite delay");
        }
        bool invalid = false;
        try
        {
            Task.Delay(-2);
        }
        catch (ArgumentOutOfRangeException)
        {
            invalid = true;
        }
        if (!invalid)
        {
            throw new Exception("invalid delay");
        }
        Task first = Task.Delay(10);
        Task second = Task.Delay(TimeSpan.FromMilliseconds(20));
        await Task.Yield();
        await first;
        await second;
        if (!first.IsCompleted || !second.IsCompleted || abandoned.IsCompleted)
        {
            throw new Exception("timer completion");
        }
        Console.WriteLine("m18 timers PASS");
    }
}

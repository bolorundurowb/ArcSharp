using System.IO;
using System.Threading;
using System.Threading.Tasks;

class AsyncFilesWorkers
{
    private static int _started;
    private static int _release;

    private static void Work()
    {
        Interlocked.Increment(ref _started);
        while (Interlocked.CompareExchange(ref _release, 0, 0) == 0)
        {
        }
    }

    static async Task Main()
    {
        Task[] workers = new Task[4];
        for (int i = 0; i < workers.Length; i++)
        {
            workers[i] = Task.Run(Work);
        }
        string path = "arc_async_workers.tmp";
        try
        {
            while (Interlocked.CompareExchange(ref _started, 0, 0) != workers.Length)
            {
            }
            using (Stream stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite))
            {
                byte[] buffer = new byte[3];
                buffer[0] = 17;
                buffer[1] = 22;
                buffer[2] = 31;
                Task written = stream.WriteAsync(buffer, 0, 3);
                buffer[0] = 99;
                await written;
                stream.Position = 0;
                int count = await stream.ReadAsync(buffer, 0, 3);
                if (count != 3 || buffer[0] != 17 || buffer[1] != 22 || buffer[2] != 31)
                {
                    throw new Exception("File write snapshot failed.");
                }
                Console.WriteLine("async files workers PASS");
            }
        }
        finally
        {
            Interlocked.Exchange(ref _release, 1);
            File.Delete(path);
        }
        await Task.WhenAll(workers);
    }
}

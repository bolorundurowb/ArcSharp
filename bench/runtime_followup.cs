using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

class Item
{
    public int Value;
}

class WideItem
{
    public int Value;
    public long Extra;
}

class Program
{
    static void Check(bool condition)
    {
        if (!condition)
        {
            throw new Exception("follow-up benchmark check failed");
        }
    }

    // Keep a fixed working set alive while replacing mixed-size objects.
    // The reuse control explicitly owns a private mutable working set.
    static long Mixed(int rounds, int size, bool reuse)
    {
        Item[] small = new Item[size];
        WideItem[] wide = new WideItem[size];
        if (reuse)
        {
            for (int j = 0; j < size; j++)
            {
                small[j] = new Item();
                wide[j] = new WideItem();
            }
        }

        long sum = 0;
        for (int i = 0; i < rounds; i++)
        {
            int index = i % size;
            if (!reuse)
            {
                small[index] = new Item();
                wide[index] = new WideItem();
            }
            small[index].Value = i;
            wide[index].Value = i;
            wide[index].Extra = i;
            sum += small[index].Value + wide[index].Value + wide[index].Extra;
        }
        return sum;
    }

    static long LiteralRing(int rounds, int size, bool reuse)
    {
        string[] ring = new string[size];
        string first = reuse ? "alpha" : null;
        string second = reuse ? "bravo" : null;
        string third = reuse ? "delta" : null;
        string fourth = reuse ? "gamma" : null;
        long sum = 0;
        for (int i = 0; i < rounds; i++)
        {
            int index = i % size;
            int kind = i % 4;
            string value = kind == 0 ? (reuse ? first : "alpha")
                : kind == 1 ? (reuse ? second : "bravo")
                : kind == 2 ? (reuse ? third : "delta")
                : (reuse ? fourth : "gamma");
            ring[index] = value;
            sum += ring[index].Length;
        }
        return sum;
    }

    static long Distinct(int rounds, int size)
    {
        string[] ring = new string[size];
        long sum = 0;
        for (int i = 0; i < rounds; i++)
        {
            int index = i % size;
            string value = "item-" + i;
            ring[index] = value;
            sum += ring[index].Length;
        }
        return sum;
    }

    static long ParallelAllocations(int rounds, int size, bool literals, bool reuse)
    {
        Task<long> a = Task.Run(() => literals ? LiteralRing(rounds, size, reuse) : Mixed(rounds, size, reuse));
        Task<long> b = Task.Run(() => literals ? LiteralRing(rounds, size, reuse) : Mixed(rounds, size, reuse));
        Task<long> c = Task.Run(() => literals ? LiteralRing(rounds, size, reuse) : Mixed(rounds, size, reuse));
        Task<long> d = Task.Run(() => literals ? LiteralRing(rounds, size, reuse) : Mixed(rounds, size, reuse));
        return a.GetAwaiter().GetResult() + b.GetAwaiter().GetResult()
            + c.GetAwaiter().GetResult() + d.GetAwaiter().GetResult();
    }

    static int Job()
    {
        return 7;
    }

    static long Completed(int rounds)
    {
        Task task = Task.CompletedTask;
        long sum = 0;
        for (int i = 0; i < rounds; i++)
        {
            if (task.IsCompleted)
            {
                sum++;
            }
        }
        return sum;
    }

    static long Pending(int rounds)
    {
        long sum = 0;
        for (int i = 0; i < rounds; i++)
        {
            Task<int> task = Task.Run(Job);
            while (!task.IsCompleted)
            {
            }
            sum += task.GetAwaiter().GetResult();
        }
        return sum;
    }

    static long MixedProgress(int rounds)
    {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Task completed = Task.CompletedTask;
        long sum = 0;
        try
        {
            using (Stream stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite))
            {
                byte[] buffer = new byte[64];
                buffer[0] = 42;
                for (int i = 0; i < rounds; i++)
                {
                    stream.Position = 0;
                    stream.Write(buffer, 0, buffer.Length);
                    stream.Position = 0;
                    buffer[0] = 0;
                    Task<int> reading = stream.ReadAsync(buffer, 0, buffer.Length);
                    Task timer = Task.Delay(1);
                    Task<IPAddress[]> dns = Dns.GetHostAddressesAsync("127.0.0.1");
                    for (int j = 0; j < 1000; j++)
                    {
                        Check(completed.IsCompleted);
                    }
                    Check(reading.GetAwaiter().GetResult() == buffer.Length && buffer[0] == 42);
                    timer.GetAwaiter().GetResult();
                    Check(dns.GetAwaiter().GetResult().Length > 0);
                    sum++;
                }
            }
        }
        finally
        {
            File.Delete(path);
        }
        return sum;
    }

    static long BinaryOffset(int rounds, int size)
    {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        byte[] buffer = new byte[size + 2];
        buffer[0] = 91;
        buffer[1] = 17;
        buffer[size] = 23;
        buffer[size + 1] = 93;
        long sum = 0;
        try
        {
            using (Stream stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite))
            {
                for (int i = 0; i < rounds; i++)
                {
                    stream.Position = 0;
                    stream.Write(buffer, 1, size);
                    buffer[1] = 0;
                    buffer[size] = 0;
                    stream.Position = 0;
                    int count = stream.Read(buffer, 1, size + 1);
                    Check(count == size && buffer[0] == 91 && buffer[1] == 17
                        && buffer[size] == 23 && buffer[size + 1] == 93);
                    Check(stream.Read(buffer, 1, 1) == 0);
                    sum += count;
                }
            }
        }
        finally
        {
            File.Delete(path);
        }
        return sum;
    }

    static void Main(string[] args)
    {
        string mode = args[0];
        int rounds = int.Parse(args[1]);
        int size = int.Parse(args[2]);
        long sum = mode == "mixed" ? Mixed(rounds, size, false)
            : mode == "mixed-reuse" ? Mixed(rounds, size, true)
            : mode == "literal-ring" ? LiteralRing(rounds, size, false)
            : mode == "literal-ring-reuse" ? LiteralRing(rounds, size, true)
            : mode == "distinct" ? Distinct(rounds, size)
            : mode == "mixed-parallel" ? ParallelAllocations(rounds, size, false, false)
            : mode == "mixed-parallel-reuse" ? ParallelAllocations(rounds, size, false, true)
            : mode == "literal-parallel" ? ParallelAllocations(rounds, size, true, false)
            : mode == "literal-parallel-reuse" ? ParallelAllocations(rounds, size, true, true)
            : mode == "completed" ? Completed(rounds)
            : mode == "pending" ? Pending(rounds)
            : mode == "progress" ? MixedProgress(rounds)
            : BinaryOffset(rounds, size);
        Console.WriteLine("checksum=" + sum);
    }
}

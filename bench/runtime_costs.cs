using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

class Payload
{
    public int Value;
}

class Slot
{
    public Payload Value;
}

class Program
{
    static void Check(bool condition)
    {
        if (!condition)
        {
            throw new Exception("benchmark check failed");
        }
    }

    static int Work()
    {
        return 1;
    }

    static long Churn(int rounds)
    {
        long sum = 0;
        for (int i = 0; i < rounds; i++)
        {
            Payload value = new Payload();
            value.Value = i;
            sum += value.Value;
        }
        return sum;
    }

    static long Literals(int rounds)
    {
        long sum = 0;
        for (int i = 0; i < rounds; i++)
        {
            string value = "ArcSharp repeated literal";
            sum += value.Length;
        }
        return sum;
    }

    static long ReuseObject(int rounds)
    {
        Payload value = new Payload();
        long sum = 0;
        for (int i = 0; i < rounds; i++)
        {
            value.Value = i;
            sum += value.Value;
        }
        return sum;
    }

    static long ReuseLiteral(int rounds)
    {
        string value = "ArcSharp repeated literal";
        long sum = 0;
        for (int i = 0; i < rounds; i++)
        {
            sum += value.Length;
        }
        return sum;
    }

    static long Poll(int rounds)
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
        Check(sum == rounds);
        return sum;
    }

    static long Queue(int rounds, int width)
    {
        long sum = 0;
        for (int i = 0; i < rounds; i++)
        {
            Task<int>[] pending = new Task<int>[width];
            for (int j = 0; j < width; j++)
            {
                pending[j] = Task.Run(Work);
            }
            for (int j = 0; j < width; j++)
            {
                sum += pending[j].GetAwaiter().GetResult();
                Check(pending[j].IsCompleted);
            }
        }
        Check(sum == (long)rounds * width);
        return sum;
    }

    static void Replace(Slot slot, int rounds)
    {
        for (int i = 0; i < rounds; i++)
        {
            Payload payload = new Payload();
            payload.Value = 1;
            slot.Value = payload;
            Check(slot.Value.Value == 1);
        }
    }

    static long Contention(int rounds, bool shared)
    {
        Slot a = new Slot();
        Slot b = shared ? a : new Slot();
        Slot c = shared ? a : new Slot();
        Slot d = shared ? a : new Slot();
        Task t1 = Task.Run(() => Replace(a, rounds));
        Task t2 = Task.Run(() => Replace(b, rounds));
        Task t3 = Task.Run(() => Replace(c, rounds));
        Task t4 = Task.Run(() => Replace(d, rounds));
        Task.WhenAll(t1, t2).GetAwaiter().GetResult();
        Task.WhenAll(t3, t4).GetAwaiter().GetResult();
        return (long)rounds * 4;
    }

    static long Binary(int rounds, int size, bool asynchronous, bool poll)
    {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        byte[] buffer = new byte[size];
        buffer[0] = 17;
        long sum = 0;
        try
        {
            using (Stream stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite))
            {
                for (int i = 0; i < rounds; i++)
                {
                    stream.Position = 0;
                    if (asynchronous)
                    {
                        stream.WriteAsync(buffer, 0, size).GetAwaiter().GetResult();
                    }
                    else
                    {
                        stream.Write(buffer, 0, size);
                    }
                    buffer[0] = 0;
                    stream.Position = 0;
                    int count;
                    if (asynchronous)
                    {
                        Task<int> task = stream.ReadAsync(buffer, 0, size);
                        while (poll && !task.IsCompleted)
                        {
                        }
                        count = task.GetAwaiter().GetResult();
                    }
                    else
                    {
                        count = stream.Read(buffer, 0, size);
                    }
                    Check(count == size && buffer[0] == 17);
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
        long sum = mode == "churn" ? Churn(rounds)
            : mode == "literal" ? Literals(rounds)
            : mode == "churn-reuse" ? ReuseObject(rounds)
            : mode == "literal-reuse" ? ReuseLiteral(rounds)
            : mode == "poll" ? Poll(rounds)
            : mode == "queue" ? Queue(rounds, size)
            : mode == "shared" ? Contention(rounds, true)
            : mode == "separate" ? Contention(rounds, false)
            : Binary(rounds, size, mode != "binary", mode == "async");
        Console.WriteLine("checksum=" + sum);
    }
}

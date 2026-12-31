using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

class Tracked
{
    public static int Finalised;
    public int Value;

    ~Tracked()
    {
        Interlocked.Increment(ref Finalised);
    }
}

class SharedBox
{
    public Tracked Current;
}

class Program
{
    static void Check(bool condition)
    {
        if (!condition)
        {
            throw new Exception("runtime contract check failed");
        }
    }

    static WeakReference<Tracked> CreateTracked()
    {
        Tracked value = new Tracked();
        Check(value.Value == 0);
        value.Value = 7;
        return new WeakReference<Tracked>(value);
    }

    static WeakReference<string> CreateLiteral()
    {
        string text = "literal identity probe";
        return new WeakReference<string>(text);
    }

    static void CheckIdentity()
    {
        string first = "literal identity probe";
        string second = "literal identity probe";
        Check(first == second && (object)first != (object)second);
        WeakReference<string> weak = CreateLiteral();
        Check(!weak.TryGetTarget(out string dead));
        Check(first.Length == second.Length);
    }

    static void Churn()
    {
        for (int i = 0; i < 2000; i++)
        {
            WeakReference<Tracked> weak = CreateTracked();
            Tracked replacement = new Tracked();
            Check(replacement.Value == 0);
            replacement.Value = i;
            Check(!weak.TryGetTarget(out Tracked dead));
            Check(replacement.Value == i);
            if (i % 100 == 0)
            {
                CheckIdentity();
            }
        }
    }

    static void FileWork()
    {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            using (Stream stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite))
            {
                byte[] buffer = new byte[65538];
                buffer[0] = 41;
                buffer[1] = 17;
                buffer[65536] = 23;
                buffer[65537] = 43;
                for (int i = 0; i < 30; i++)
                {
                    stream.Position = 0;
                    stream.Write(buffer, 1, 65536);
                    buffer[1] = 0;
                    buffer[65536] = 0;
                    stream.Position = 0;
                    Check(stream.Read(buffer, 1, 65537) == 65536);
                    Check(buffer[0] == 41 && buffer[1] == 17
                        && buffer[65536] == 23 && buffer[65537] == 43);
                    Check(stream.Read(buffer, 0, 1) == 0);
                }
                bool invalid = false;
                try
                {
                    stream.Read(buffer, 2, buffer.Length);
                }
                catch (ArgumentException)
                {
                    invalid = true;
                }
                Check(invalid);
                using (CancellationTokenSource source = new CancellationTokenSource())
                {
                    source.Cancel();
                    bool cancelled = false;
                    try
                    {
                        stream.ReadAsync(buffer, 0, 1, source.Token).GetAwaiter().GetResult();
                    }
                    catch (OperationCanceledException)
                    {
                        cancelled = true;
                    }
                    Check(cancelled);
                }
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    static void CheckUnrelatedProgress()
    {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            using (Stream stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite))
            using (CancellationTokenSource source = new CancellationTokenSource())
            {
                byte[] buffer = new byte[1];
                buffer[0] = 42;
                stream.Write(buffer, 0, 1);
                stream.Position = 0;
                buffer[0] = 0;
                Task<int> reading = stream.ReadAsync(buffer, 0, 1);
                Task completed = Task.CompletedTask;
                int callbacks = 0;
                source.Token.Register(() => callbacks++);
                source.CancelAfter(1);
                for (int i = 0; i < 1000000 && (buffer[0] != 42 || callbacks != 1); i++)
                {
                    Check(completed.IsCompleted);
                }
                // Reading the buffer and callback counter cannot poll the scheduler.
                Check(buffer[0] == 42 && callbacks == 1);
                Check(reading.GetAwaiter().GetResult() == 1);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    static void Replace(SharedBox box)
    {
        for (int i = 0; i < 2000; i++)
        {
            Tracked value = new Tracked();
            value.Value = 1;
            box.Current = value;
        }
    }

    static void Acquire(SharedBox box)
    {
        for (int i = 0; i < 2000; i++)
        {
            Tracked value = box.Current;
            WeakReference<Tracked> weak = new WeakReference<Tracked>(value);
            Check(weak.TryGetTarget(out Tracked target) && target.Value == 1);
            Check(value.Value == 1);
        }
    }

    static void SharedReplacement()
    {
        SharedBox box = new SharedBox();
        Tracked initial = new Tracked();
        initial.Value = 1;
        box.Current = initial;
        initial = null;

        Task a = Task.Run(() => Replace(box));
        Task b = Task.Run(() => Replace(box));
        Task c = Task.Run(() => Acquire(box));
        Task d = Task.Run(() => Acquire(box));
        Task.WhenAll(a, b).GetAwaiter().GetResult();
        Task.WhenAll(c, d).GetAwaiter().GetResult();
        box.Current = null;
    }

    static void Main()
    {
        Task a = Task.Run(Churn);
        Task b = Task.Run(Churn);
        Task c = Task.Run(FileWork);
        Task d = Task.Run(FileWork);
        Task.WhenAll(a, b).GetAwaiter().GetResult();
        Task.WhenAll(c, d).GetAwaiter().GetResult();
        Check(Tracked.Finalised == 8000);
        SharedReplacement();
        Check(Tracked.Finalised == 12001);
        CheckUnrelatedProgress();
        Console.WriteLine("checksum=42");
    }
}

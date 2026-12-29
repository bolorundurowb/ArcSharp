using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

class Counter
{
    public int Value;
    public static int Callbacks;
}

class Program
{
    static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    static async Task<int> Main()
    {
        long wide = 1;
        if (Interlocked.Exchange(ref wide, 4) != 1 || Interlocked.CompareExchange(ref wide, 9, 4) != 4 || wide != 9)
        {
            return Fail("interlocked");
        }

        if (Interlocked.Decrement(ref wide) != 8)
        {
            return Fail("decrement");
        }

        int wrapping = int.MaxValue;
        if (Interlocked.Increment(ref wrapping) != int.MinValue)
        {
            return Fail("interlocked int wrap");
        }

        wide = long.MaxValue;
        if (Interlocked.Increment(ref wide) != long.MinValue)
        {
            return Fail("interlocked long wrap");
        }

        int seen = 0;
        Volatile.Write(ref seen, 3);
        if (Volatile.Read(ref seen) != 3)
        {
            return Fail("volatile");
        }

        Counter published = new Counter();
        Volatile.Write(ref published, published);
        if (Volatile.Read(ref published) != published)
        {
            return Fail("volatile ref");
        }

        Counter replacement = new Counter();
        replacement.Value = 42;
        Volatile.Write(ref published, replacement);
        if (Volatile.Read(ref published).Value != 42)
        {
            return Fail("volatile replacement");
        }

        Volatile.Write(ref published, (Counter)null);
        if (Volatile.Read(ref published) != null || replacement.Value != 42)
        {
            return Fail("volatile clear");
        }

        object gate = new object();
        int shared = 0;
        Task[] workers = new Task[4];
        for (int i = 0; i < workers.Length; i++)
        {
            workers[i] = Task.Run(() =>
            {
                for (int n = 0; n < 50; n++)
                {
                    lock (gate)
                    {
                        shared++;
                        lock (gate)
                        {
                            shared++;
                        }
                    }
                }
            });
        }

        await Task.WhenAll(workers);
        if (shared != 400)
        {
            return Fail("lock");
        }

        Monitor.Enter(gate);
        if (Monitor.Wait(gate, 0))
        {
            Monitor.Exit(gate);
            return Fail("monitor zero timeout");
        }
        Monitor.Exit(gate);

        Monitor.Enter(gate);
        if (!Monitor.TryEnter(gate))
        {
            Monitor.Exit(gate);
            return Fail("reenter");
        }

        Monitor.Pulse(gate);
        Monitor.Exit(gate);
        Monitor.Exit(gate);

        try
        {
            Monitor.Pulse(gate);
            return Fail("pulse without ownership");
        }
        catch (SynchronizationLockException)
        {
        }

        try
        {
            Monitor.Pulse(new object());
            return Fail("pulse on new object");
        }
        catch (SynchronizationLockException)
        {
        }

        // A temporary lock object can die with its monitor entered.
        Monitor.Enter(new object());

        int pulseReady = 0;
        Monitor.Enter(gate);
        Task pulser = Task.Run(() =>
        {
            Volatile.Write(ref pulseReady, 1);
            lock (gate)
            {
                Monitor.Pulse(gate);
            }
        });
        while (Volatile.Read(ref pulseReady) == 0)
        {
        }
        bool pulsed = Monitor.Wait(gate, 5000);
        Monitor.Exit(gate);
        await pulser;
        if (!pulsed)
        {
            return Fail("monitor pulse");
        }

        SemaphoreSlim semaphore = new SemaphoreSlim(0, 1);
        Task waiter = semaphore.WaitAsync();
        semaphore.Release();
        await waiter;
        if (semaphore.CurrentCount != 0)
        {
            return Fail("semaphore");
        }

        CancellationTokenSource cancel = new CancellationTokenSource();
        Task cancelled = semaphore.WaitAsync(cancel.Token);
        cancel.Cancel();
        try
        {
            await cancelled;
            return Fail("semaphore cancel");
        }
        catch (OperationCanceledException)
        {
        }

        semaphore.Dispose();

        TaskCompletionSource<int> completion = new TaskCompletionSource<int>();
        Task<int> pending = completion.Task;
        completion.SetResult(7);
        if (await pending != 7 || completion.TrySetResult(8))
        {
            return Fail("completion");
        }

        CancellationTokenSource source = new CancellationTokenSource();
        CancellationTokenRegistration registration = source.Token.Register(() =>
        {
            Counter.Callbacks++;
        });
        source.Cancel();
        if (Counter.Callbacks != 1)
        {
            return Fail("callback");
        }

        registration.Dispose();
        source.Dispose();

        ConcurrentQueue<Counter> queue = new ConcurrentQueue<Counter>();
        ConcurrentStack<int> stack = new ConcurrentStack<int>();
        ConcurrentDictionary<string, int> map = new ConcurrentDictionary<string, int>();
        Task producer = Task.Run(() =>
        {
            for (int i = 0; i < 20; i++)
            {
                Counter item = new Counter();
                item.Value = i;
                queue.Enqueue(item);
                stack.Push(i);
                map.GetOrAdd("k" + i.ToString(), key => 1);
            }
        });
        await producer;

        int sum = 0;
        Counter taken;
        while (queue.TryDequeue(out taken))
        {
            sum += taken.Value;
        }

        int stacked;
        while (stack.TryPop(out stacked))
        {
            sum += stacked;
        }

        if (sum != 380 || map.Count != 20)
        {
            return Fail("concurrent");
        }

        Console.WriteLine("m19 sync PASS");
        return 0;
    }
}

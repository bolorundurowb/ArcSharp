using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

class Reading : IComparable<Reading>
{
    public string Name { get; set; } = "";
    public int Value { get; set; }

    public int CompareTo(Reading other)
    {
        return string.CompareOrdinal(Name, other.Name);
    }
}

class ByValue : IComparer<Reading>
{
    public int Compare(Reading left, Reading right)
    {
        if (left.Value == right.Value)
        {
            return string.CompareOrdinal(left.Name, right.Name);
        }

        return left.Value < right.Value ? -1 : 1;
    }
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
        string input = Path.GetTempFileName();
        string output = null;
        try
        {
            output = Path.GetTempFileName();
            await File.WriteAllTextAsync(input, "beta=20\nalpha=10\ngamma=20\n");
            string text = await File.ReadAllTextAsync(input);
            string[] lines = text.Split('\n');
            var readings = new List<Reading>();
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                int equals = line.IndexOf('=');
                if (equals < 0)
                {
                    return Fail("parse");
                }

                var reading = new Reading();
                reading.Name = line.Substring(0, equals);
                reading.Value = int.Parse(line.Substring(equals + 1));
                readings.Add(reading);
            }

            Reading[] ordered = readings.ToArray();
            Array.Sort(ordered, new ByValue());
            if (!string.Equals(ordered[0].Name, "alpha", StringComparison.Ordinal) || ordered[0].Value != 10)
            {
                return Fail("sort");
            }

            if (!string.Equals(ordered[1].Name, "beta", StringComparison.Ordinal) || !string.Equals(ordered[2].Name, "gamma", StringComparison.Ordinal))
            {
                return Fail("tie");
            }

            var queue = new ConcurrentQueue<Reading>();
            for (int i = 0; i < ordered.Length; i++)
            {
                queue.Enqueue(ordered[i]);
            }

            int sum = 0;
            object gate = new object();
            Task[] workers = new Task[2];
            for (int i = 0; i < workers.Length; i++)
            {
                workers[i] = Task.Run(() =>
                {
                    Reading item;
                    while (queue.TryDequeue(out item))
                    {
                        lock (gate)
                        {
                            sum = Interlocked.Add(ref sum, item.Value);
                        }
                    }
                });
            }

            await Task.WhenAll(workers);
            if (sum != 50 || !queue.IsEmpty)
            {
                return Fail("parallel");
            }

            var records = new List<Reading>();
            for (int i = 0; i < ordered.Length; i++)
            {
                records.Add(ordered[i]);
            }

            string json = JsonSerializer.Serialize(records);
            await File.WriteAllTextAsync(output, json);
            string written = await File.ReadAllTextAsync(output);
            List<Reading> loaded = JsonSerializer.Deserialize<List<Reading>>(written);
            if (loaded.Count != 3 || loaded[2].Value != 20 || !string.Equals(loaded[2].Name, "gamma", StringComparison.Ordinal))
            {
                return Fail("json");
            }

            Console.WriteLine("m19 transform PASS sum=50");
            return 0;
        }
        finally
        {
            if (File.Exists(input))
            {
                File.Delete(input);
            }

            if (File.Exists(output))
            {
                File.Delete(output);
            }
        }
    }
}

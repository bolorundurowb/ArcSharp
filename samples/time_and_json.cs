using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

class Program
{
    static void Check(bool condition, string label)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Failed: " + label);
        }
    }

    static bool ExpectJsonError(string json)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        try
        {
            var reader = new Utf8JsonReader(new ReadOnlySpan<byte>(bytes));
            while (reader.Read())
            {
            }

            return false;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    static void Main()
    {
        // 1. Stopwatch and TimeSpan
        Check(Stopwatch.Frequency > 0, "stopwatch frequency");
        long t0 = Stopwatch.GetTimestamp();
        var sw = Stopwatch.StartNew();
        long sum = 0;
        for (int i = 0; i < 50000; i++)
        {
            sum = sum + i;
        }

        sw.Stop();
        long t1 = Stopwatch.GetTimestamp();
        Check(!sw.IsRunning, "stopwatch stopped");
        Check(sw.ElapsedTicks >= 0, "elapsed ticks >= 0");
        Check(sw.Elapsed >= TimeSpan.Zero, "elapsed >= zero");
        TimeSpan delta = Stopwatch.GetElapsedTime(t0, t1);
        Check(delta.Ticks >= 0, "static elapsed >= 0");

        TimeSpan tsA = new TimeSpan(1, 2, 3, 4, 500);
        TimeSpan tsB = TimeSpan.FromSeconds(30.5);
        TimeSpan tsSum = tsA + tsB;
        Check(tsA.Days == 1 && tsA.Hours == 2 && tsA.Minutes == 3 && tsA.Seconds == 4 && tsA.Milliseconds == 500, "timespan parts");
        Check(tsSum.Seconds == 35 && tsSum.Milliseconds == 0, "timespan add");
        Check(tsA.ToString() == "1.02:03:04.5000000", "timespan tostring");

        // 2. DateTimeOffset.UtcNow and calendar math
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Check(now.Year >= 2024 && now.Offset == TimeSpan.Zero, "utcnow valid");
        Check(now.ToUnixTimeSeconds() > 1700000000L, "utcnow unix seconds");
        DateTimeOffset fixedUtc = new DateTimeOffset(2026, 12, 18, 1, 2, 3, 450, TimeSpan.Zero);
        Check(fixedUtc.ToString("O") == "2026-12-18T01:02:03.4500000+00:00", "dto iso roundtrip");
        DateTimeOffset shifted = fixedUtc.ToOffset(TimeSpan.FromHours(2));
        Check(shifted.Hour == 3 && shifted.Equals(fixedUtc), "dto offset");
        DateTimeOffset epoch = DateTimeOffset.FromUnixTimeSeconds(0);
        Check(epoch.Year == 1970 && epoch.Month == 1 && epoch.Day == 1, "dto epoch");

        // 3. Streaming Utf8JsonWriter with escaped text, numbers, booleans, null, nested containers
        byte[] jsonBytes;
        using (var ms = new MemoryStream())
        {
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteString("greeting", "hello \"world\"\nline2\\path\t\u0001");
                writer.WriteString("unicode", "caf\u00e9");
                writer.WriteNumber("count", 42);
                writer.WriteNumber("big", 9000000000L);
                writer.WriteNumber("ratio", 3.25);
                writer.WriteBoolean("ok", true);
                writer.WriteBoolean("fail", false);
                writer.WriteNull("empty");
                writer.WriteStartArray("items");
                writer.WriteNumberValue(10);
                writer.WriteNumberValue(-20);
                writer.WriteStringValue("split-across-chunks");
                writer.WriteEndArray();
                writer.WriteEndObject();
                writer.Flush();
            }

            jsonBytes = ms.ToArray();
        }

        // 4. Streaming Utf8JsonReader with tiny 7-byte chunks so strings, escapes, numbers and literals split across buffers
        var state = new JsonReaderState(default);
        byte[] carry = new byte[0];
        int pos = 0;
        int chunkSize = 7;

        string gotGreeting = null;
        string gotUnicode = null;
        int gotCount = 0;
        long gotBig = 0;
        double gotRatio = 0.0;
        bool gotOk = false;
        bool gotFail = true;
        bool gotNull = false;
        int itemSum = 0;
        string gotItemText = null;
        string currentProp = null;
        bool inItems = false;

        while (pos < jsonBytes.Length)
        {
            int take = jsonBytes.Length - pos;
            if (take > chunkSize)
            {
                take = chunkSize;
            }

            bool isFinal = (pos + take) >= jsonBytes.Length;
            byte[] window = new byte[carry.Length + take];
            for (int i = 0; i < carry.Length; i++)
            {
                window[i] = carry[i];
            }

            for (int i = 0; i < take; i++)
            {
                window[carry.Length + i] = jsonBytes[pos + i];
            }

            pos = pos + take;

            var reader = new Utf8JsonReader(new ReadOnlySpan<byte>(window), isFinal, state);
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    currentProp = reader.GetString();
                }
                else if (reader.TokenType == JsonTokenType.StartArray && currentProp == "items")
                {
                    inItems = true;
                }
                else if (reader.TokenType == JsonTokenType.EndArray)
                {
                    inItems = false;
                    currentProp = null;
                }
                else if (inItems)
                {
                    if (reader.TokenType == JsonTokenType.Number)
                    {
                        itemSum = itemSum + reader.GetInt32();
                    }
                    else if (reader.TokenType == JsonTokenType.String)
                    {
                        gotItemText = reader.GetString();
                    }
                }
                else if (currentProp == "greeting")
                {
                    gotGreeting = reader.GetString();
                }
                else if (currentProp == "unicode")
                {
                    gotUnicode = reader.GetString();
                }
                else if (currentProp == "count")
                {
                    gotCount = reader.GetInt32();
                }
                else if (currentProp == "big")
                {
                    gotBig = reader.GetInt64();
                }
                else if (currentProp == "ratio")
                {
                    gotRatio = reader.GetDouble();
                }
                else if (currentProp == "ok")
                {
                    gotOk = reader.GetBoolean();
                }
                else if (currentProp == "fail")
                {
                    gotFail = reader.GetBoolean();
                }
                else if (currentProp == "empty")
                {
                    gotNull = reader.TokenType == JsonTokenType.Null;
                }
            }

            state = reader.CurrentState;
            int consumed = (int)reader.BytesConsumed;
            int remaining = window.Length - consumed;
            carry = new byte[remaining];
            for (int i = 0; i < remaining; i++)
            {
                carry[i] = window[consumed + i];
            }
        }

        Check(gotGreeting == "hello \"world\"\nline2\\path\t\u0001", "greeting unescape");
        Check(gotUnicode == "caf\u00e9", "unicode roundtrip");
        Check(gotCount == 42, "count");
        Check(gotBig == 9000000000L, "big");
        Check(gotRatio > 3.24 && gotRatio < 3.26, "ratio");
        Check(gotOk && !gotFail && gotNull, "bools and null");
        Check(itemSum == -10, "itemSum");
        Check(gotItemText == "split-across-chunks", "split string");

        // 5. Escaped surrogate pair and \uXXXX handling
        byte[] escBytes = Encoding.UTF8.GetBytes("{\"s\":\"\\u0041\\uD83D\\uDE00\"}");
        var escReader = new Utf8JsonReader(new ReadOnlySpan<byte>(escBytes));
        Check(escReader.Read() && escReader.TokenType == JsonTokenType.StartObject, "esc start");
        Check(escReader.Read() && escReader.ValueTextEquals("s"), "esc prop");
        Check(escReader.Read() && escReader.TokenType == JsonTokenType.String, "esc val");
        string escVal = escReader.GetString();
        Check(escVal.Length == 3 && escVal[0] == 'A' && escVal[1] == '\uD83D' && escVal[2] == '\uDE00', "surrogate pair");
        Check(escReader.Read() && escReader.TokenType == JsonTokenType.EndObject, "esc end");

        // 6. Malformed JSON inputs must throw JsonException
        Check(ExpectJsonError("{\"a\":}"), "malformed missing value");
        Check(ExpectJsonError("{\"a\":1,}"), "malformed trailing comma");
        Check(ExpectJsonError("{\"a\":01}"), "malformed leading zero");
        Check(ExpectJsonError("{\"a\":\"unterminated"), "malformed unterminated string");
        Check(ExpectJsonError("{\"a\":\"bad\\xescape\"}"), "malformed escape");
        Check(ExpectJsonError("[1, 2"), "malformed unclosed array");
        Check(ExpectJsonError("true false"), "malformed trailing root");
        Check(ExpectJsonError("{\"a\":\"\n\"}"), "malformed control char");

        Console.WriteLine("time_and_json PASS sum=" + sum.ToString());
    }
}

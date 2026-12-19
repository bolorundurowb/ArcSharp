using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

class Program
{
    static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("usage: m16_cli_report <input-json-file>");
            return 2;
        }

        string path = args[0];
        var sw = Stopwatch.StartNew();
        var totals = new Dictionary<string, int>();
        int records = 0;

        try
        {
            // Deliberately small 64-byte read buffer so multi-kilobyte UTF-8 input spans many reads.
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            {
                byte[] chunk = new byte[64];
                byte[] carry = new byte[0];
                var state = new JsonReaderState(default);
                string currentProp = null;
                string category = null;
                int amount = 0;
                bool inRecord = false;

                while (true)
                {
                    int read = fs.Read(chunk, 0, chunk.Length);
                    bool isFinal = read == 0;
                    byte[] window = new byte[carry.Length + read];
                    for (int i = 0; i < carry.Length; i++)
                    {
                        window[i] = carry[i];
                    }

                    for (int i = 0; i < read; i++)
                    {
                        window[carry.Length + i] = chunk[i];
                    }

                    var reader = new Utf8JsonReader(new ReadOnlySpan<byte>(window), isFinal, state);
                    while (reader.Read())
                    {
                        if (reader.TokenType == JsonTokenType.StartObject && reader.CurrentDepth == 2)
                        {
                            inRecord = true;
                            category = null;
                            amount = 0;
                        }
                        else if (reader.TokenType == JsonTokenType.EndObject && inRecord)
                        {
                            inRecord = false;
                            if (category == null)
                            {
                                throw new JsonException("Record missing category.");
                            }

                            if (totals.TryGetValue(category, out int existing))
                            {
                                totals[category] = existing + amount;
                            }
                            else
                            {
                                totals[category] = amount;
                            }

                            records = records + 1;
                        }
                        else if (reader.TokenType == JsonTokenType.PropertyName)
                        {
                            currentProp = reader.GetString();
                        }
                        else if (inRecord && currentProp != null)
                        {
                            if (string.Equals(currentProp, "category", StringComparison.Ordinal))
                            {
                                category = reader.GetString();
                            }
                            else if (string.Equals(currentProp, "amount", StringComparison.Ordinal))
                            {
                                amount = reader.GetInt32();
                            }

                            currentProp = null;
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

                    if (isFinal)
                    {
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            return 2;
        }

        sw.Stop();
        DateTimeOffset timestamp = DateTimeOffset.UtcNow;

        string report;
        using (var ms = new MemoryStream())
        {
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteNumber("records", records);
                writer.WriteNumber("cafe", totals.TryGetValue("caf\u00e9", out int cafeSum) ? cafeSum : 0);
                writer.WriteNumber("books", totals.TryGetValue("books", out int booksSum) ? booksSum : 0);
                writer.WriteString("generatedAt", timestamp.ToString("O"));
                writer.WriteNumber("elapsedMs", sw.ElapsedMilliseconds);
                writer.WriteEndObject();
                writer.Flush();
            }

            report = Encoding.UTF8.GetString(ms.ToArray());
        }

        Console.WriteLine(report);
        Console.Error.WriteLine("processed records=" + records.ToString());
        return 0;
    }
}

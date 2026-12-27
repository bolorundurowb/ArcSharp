using System;
using System.Collections.Generic;
using System.Text.Json;

class Person
{
    public string Name;
    public int Age;
    public Person Next;
}

class Program
{
    static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    static int Main()
    {
        using (JsonDocument document = JsonDocument.Parse("{\"n\":3,\"s\":\"hi\",\"a\":[true,null]}"))
        {
            JsonElement root = document.RootElement;
            if (root.GetProperty("n").GetInt32() != 3)
            {
                return Fail("number");
            }

            if (!string.Equals(root.GetProperty("s").GetString(), "hi", StringComparison.Ordinal))
            {
                return Fail("string");
            }

            JsonElement clone = root.GetProperty("a").Clone();
            if (clone.GetArrayLength() != 2 || !clone[0].GetBoolean() || clone[1].ValueKind != JsonValueKind.Null)
            {
                return Fail("clone");
            }

            int properties = 0;
            JsonElement.ObjectEnumerator objectEnumerator = root.EnumerateObject();
            while (objectEnumerator.MoveNext())
            {
                JsonProperty property = objectEnumerator.Current;
                properties = properties + 1;
                if (property.Name == null)
                {
                    return Fail("property");
                }
            }

            if (properties != 3)
            {
                return Fail("enumerate");
            }
        }

        using (JsonDocument duplicates = JsonDocument.Parse("{\"x\":1,\"y\":5,\"x\":2}"))
        {
            JsonElement root = duplicates.RootElement;
            if (root.GetProperty("x").GetInt32() != 2
                || !root.TryGetProperty("x", out JsonElement last) || last.GetInt32() != 2
                || root.TryGetProperty("missing", out JsonElement missing)
                || root.GetProperty("y").GetInt32() != 5)
            {
                return Fail("duplicate property lookup");
            }
        }

        try
        {
            JsonDocument.Parse("{");
            return Fail("malformed");
        }
        catch (JsonException)
        {
        }

        JsonDocument disposed = JsonDocument.Parse("1");
        disposed.Dispose();
        try
        {
            int unused = disposed.RootElement.GetInt32();
            return Fail("disposed " + unused.ToString());
        }
        catch (ObjectDisposedException)
        {
        }

        var person = new Person();
        person.Name = "Ada";
        person.Age = 36;
        string json = JsonSerializer.Serialize(person);
        Person copy = JsonSerializer.Deserialize<Person>(json);
        if (!string.Equals(copy.Name, "Ada", StringComparison.Ordinal) || copy.Age != 36 || copy.Next != null)
        {
            return Fail("person");
        }

        var options = new JsonSerializerOptions();
        options.CamelCase = true;
        options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        string camel = JsonSerializer.Serialize(person, options);
        if (camel.IndexOf("\"name\"", StringComparison.Ordinal) < 0 || camel.IndexOf("next", StringComparison.Ordinal) >= 0)
        {
            return Fail("camel");
        }

        Person named = JsonSerializer.Deserialize<Person>("{\"name\":\"Grace\",\"age\":40}", options);
        if (!string.Equals(named.Name, "Grace", StringComparison.Ordinal) || named.Age != 40)
        {
            return Fail("camel read");
        }

        var numbers = new List<int>();
        numbers.Add(1);
        numbers.Add(2);
        List<int> listCopy = JsonSerializer.Deserialize<List<int>>(JsonSerializer.Serialize(numbers));
        if (listCopy.Count != 2 || listCopy[1] != 2)
        {
            return Fail("list");
        }

        var map = new Dictionary<string, int>();
        map["a"] = 7;
        Dictionary<string, int> mapCopy = JsonSerializer.Deserialize<Dictionary<string, int>>(JsonSerializer.Serialize(map));
        if (mapCopy["a"] != 7)
        {
            return Fail("dictionary");
        }

        var cycle = new Person();
        cycle.Name = "loop";
        cycle.Next = cycle;
        try
        {
            JsonSerializer.Serialize(cycle);
            return Fail("cycle");
        }
        catch (JsonException)
        {
        }

        cycle.Next = null;
        Console.WriteLine("m19 json PASS");
        return 0;
    }
}

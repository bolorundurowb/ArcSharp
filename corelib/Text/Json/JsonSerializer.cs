namespace System.Text.Json
{
    public static class JsonSerializer
    {
        public static string Serialize<T>(T value)
        {
            return Serialize(value, null);
        }

        public static string Serialize<T>(T value, JsonSerializerOptions options)
        {
            throw new JsonException("JsonSerializer.Serialize was not specialised for this type.");
        }

        public static T Deserialize<T>(string json)
        {
            return Deserialize<T>(json, null);
        }

        public static T Deserialize<T>(string json, JsonSerializerOptions options)
        {
            throw new JsonException("JsonSerializer.Deserialize was not specialised for this type.");
        }
    }
}

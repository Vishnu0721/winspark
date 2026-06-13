using System.Text.Json;

namespace WinSpark.Domain.Utilities;

public static class JsonStringListParser
{
    public static List<string> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return [];

            var list = new List<string>();
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                var value = element.ValueKind switch
                {
                    JsonValueKind.String => element.GetString(),
                    JsonValueKind.Number => element.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Object => element.TryGetProperty("name", out var name) ? name.GetString()
                        : element.TryGetProperty("step", out var step) ? step.GetString()
                        : element.TryGetProperty("controlType", out var controlType) ? controlType.GetString()
                        : element.ToString(),
                    _ => element.ToString()
                };

                if (!string.IsNullOrWhiteSpace(value))
                    list.Add(value);
            }

            return list;
        }
        catch
        {
            return [];
        }
    }
}

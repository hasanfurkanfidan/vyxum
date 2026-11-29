using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Vyxum.Platform;

/// <summary>Renders the info tree as the readable <c>info.txt</c>: the same facts as <c>info.json</c>, indented.</summary>
internal static class SupportInfoText
{
    public static string Render(JsonObject info)
    {
        var text = new StringBuilder("Vyxum support information").AppendLine().AppendLine();
        WriteObject(text, info, 0);
        return text.ToString();
    }

    private static void WriteObject(StringBuilder text, JsonObject obj, int indent)
    {
        foreach (var (key, value) in obj)
        {
            Write(text, key, value, indent);
        }
    }

    private static void Write(StringBuilder text, string label, JsonNode? value, int indent)
    {
        var pad = new string(' ', indent * 2);
        switch (value)
        {
            case JsonObject child:
                text.Append(pad).Append(label).AppendLine(":");
                WriteObject(text, child, indent + 1);
                break;
            case JsonArray array when array.Count == 0:
                text.Append(pad).Append(label).AppendLine(": (none)");
                break;
            case JsonArray array:
                text.Append(pad).Append(label).AppendLine(":");
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonObject item)
                    {
                        text.Append(pad).Append("  - ").Append(i + 1).AppendLine(":");
                        WriteObject(text, item, indent + 2);
                    }
                    else
                    {
                        text.Append(pad).Append("  - ").AppendLine(Scalar(array[i]));
                    }
                }

                break;
            default:
                text.Append(pad).Append(label).Append(": ").AppendLine(Scalar(value));
                break;
        }
    }

    private static string Scalar(JsonNode? value) => value is null ? "-" : value is JsonValue v && v.TryGetValue<string>(out var s)
        ? s
        : Convert.ToString(value.ToJsonString(), CultureInfo.InvariantCulture) ?? "-";
}

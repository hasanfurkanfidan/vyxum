using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace Vyxum.Platform;

/// <summary>
/// Masks secrets before anything goes into a support bundle. It works by key name, not by value: a value under a key whose
/// name contains <c>password</c>, <c>passwd</c>, <c>pwd</c>, <c>secret</c>, <c>key</c>, <c>token</c>, <c>apikey</c> or
/// <c>credential</c> becomes <c>***</c>, and the same rule is applied to <c>name=value</c> parts inside strings (connection
/// strings, URLs, JSON text). Over-masking (for example a key named <c>KeyboardLayout</c>) is accepted on purpose.
/// </summary>
internal static partial class SupportRedactor
{
    /// <summary>What a secret becomes.</summary>
    public const string Mask = "***";

    private static readonly string[] SensitiveWords = ["password", "passwd", "pwd", "secret", "key", "token", "apikey", "credential"];

    private static readonly JsonDocumentOptions ReadOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The configuration sections a bundle shows; everything else (environment variables) is left out.</summary>
    public static readonly string[] ConfigurationSections = ["Vyxum", "ConnectionStrings", "Logging", "Kestrel", "AllowedHosts"];

    /// <summary>True when a key or parameter name names a secret.</summary>
    public static bool IsSensitiveName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        foreach (var word in SensitiveWords)
        {
            if (name.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Masks the secrets inside free text: <c>name=value</c> parts, <c>"name": "value"</c> pairs and passwords in URLs.</summary>
    public static string RedactText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        var result = UrlUserInfo().Replace(text, "${scheme}${user}:***@");
        result = JsonPair().Replace(result, match =>
            IsSensitiveName(match.Groups["name"].Value) ? $"{match.Groups["lead"].Value}\"{Mask}\"" : match.Value);
        result = NameValue().Replace(result, match =>
            IsSensitiveName(match.Groups["name"].Value) ? $"{match.Groups["name"].Value}{match.Groups["eq"].Value}{Mask}" : match.Value);
        return result;
    }

    /// <summary>Masks the secrets in a JSON tree in place: by property name, and inside every string value.</summary>
    public static JsonNode? RedactNode(JsonNode? node, string? propertyName = null)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var property in obj.ToList())
                {
                    var redacted = RedactNode(property.Value, property.Key);
                    if (!ReferenceEquals(redacted, property.Value))
                    {
                        obj[property.Key] = redacted;
                    }
                }

                return obj;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    var redacted = RedactNode(array[i], propertyName);
                    if (!ReferenceEquals(redacted, array[i]))
                    {
                        array[i] = redacted;
                    }
                }

                return array;
            case JsonValue value:
                if (value.TryGetValue<string>(out var text))
                {
                    return JsonValue.Create(IsSensitiveName(propertyName) && text.Length > 0 ? Mask : RedactText(text));
                }

                // A number or a boolean under a secret name (a numeric PIN, say) is masked too.
                return IsSensitiveName(propertyName) ? JsonValue.Create(Mask) : value;
            default:
                return node;
        }
    }

    /// <summary>
    /// Masks a JSON document (the settings file) and returns it indented. A document that cannot be parsed is
    /// treated as text, so a damaged file still never leaks.
    /// </summary>
    public static string RedactJson(string json)
    {
        try
        {
            var node = JsonNode.Parse(json, documentOptions: ReadOptions);
            return RedactNode(node)?.ToJsonString(WriteOptions) ?? "null";
        }
        catch (JsonException)
        {
            return RedactText(json);
        }
    }

    /// <summary>The effective configuration (the sections in <see cref="ConfigurationSections"/> only) as a masked JSON tree.</summary>
    public static JsonObject RedactConfiguration(IConfiguration configuration)
    {
        var root = new JsonObject();
        foreach (var section in configuration.GetChildren().Where(c => ConfigurationSections.Contains(c.Key, StringComparer.OrdinalIgnoreCase)))
        {
            root[section.Key] = ToNode(section);
        }

        return (JsonObject)RedactNode(root)!;
    }

    private static JsonNode? ToNode(IConfigurationSection section)
    {
        var children = section.GetChildren().ToList();
        if (children.Count == 0)
        {
            return section.Value is null ? null : JsonValue.Create(section.Value);
        }

        if (children.All(c => int.TryParse(c.Key, out _)))
        {
            return new JsonArray([.. children.OrderBy(c => int.Parse(c.Key, System.Globalization.CultureInfo.InvariantCulture)).Select(ToNode)]);
        }

        var obj = new JsonObject();
        foreach (var child in children)
        {
            obj[child.Key] = ToNode(child);
        }

        return obj;
    }

    // scheme://user:password@host
    [GeneratedRegex(@"(?<scheme>[A-Za-z][A-Za-z0-9+.-]*://)(?<user>[^\s:/@]*):[^\s/@]+@")]
    private static partial Regex UrlUserInfo();

    // "name": "value" in JSON text
    [GeneratedRegex("(?<lead>\"(?<name>[^\"\\\\]*)\"\\s*:\\s*)\"(?:[^\"\\\\]|\\\\.)*\"")]
    private static partial Regex JsonPair();

    // Name=value; Name="value"; Name='value'. A value ends at ';' or the end of the line.
    [GeneratedRegex("(?<name>[A-Za-z_][\\w .-]*?)(?<eq>\\s*=\\s*)(?<value>\"[^\"]*\"|'[^']*'|[^;\\r\\n]*)")]
    private static partial Regex NameValue();
}

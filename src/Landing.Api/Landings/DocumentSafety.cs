using System.Text.Json;
using System.Text.RegularExpressions;

namespace Landing.Api.Landings;

internal static partial class DocumentSafety
{
    // Only literal formatting tokens. No attributes, embedded media, links or CSS in HTML.
    private static readonly string[] Formatting =
    [
        "<p>", "</p>", "<br>", "<br/>", "<br />", "<strong>", "</strong>", "<b>", "</b>",
        "<em>", "</em>", "<i>", "</i>", "<u>", "</u>", "<s>", "</s>", "<span>", "</span>",
        "<ul>", "</ul>", "<ol>", "</ol>", "<li>", "</li>"
    ];

    [GeneratedRegex(@"\A#(?:[0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})\z")]
    private static partial Regex Color();

    [GeneratedRegex(@"\A(?=[0.]*[1-9])[0-9]{1,4}(?:\.[0-9]{1,3})?(?:px|rem|em|%|vw|vh)\z")]
    private static partial Regex Length();

    [GeneratedRegex(@"\A[\p{L}\p{N} _-]{1,80}\z")]
    private static partial Regex Font();

    public static DocumentError? Check(JsonElement doc)
    {
        try
        {
            return Visit(doc, "content", 0);
        }
        catch (InvalidOperationException)
        {
            // System.Text.Json decodes escaped surrogate pairs lazily.
            return new("content", "Invalid Unicode in document.");
        }
    }

    private static DocumentError? Visit(JsonElement value, string path, int depth)
    {
        if (depth > 24) return new(path, "Document exceeds 24 nesting levels.");
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                var keys = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in value.EnumerateObject())
                {
                    var key = property.Name;
                    if (key.Length is 0 or > 128 || key.Any(char.IsControl) || key.Contains('<') ||
                        key is "__proto__" or "constructor" or "prototype" || !keys.Add(key))
                        return new(path, "Invalid or duplicate property name.");
                    var child = $"{path}.{key}";
                    if (Visit(property.Value, child, depth + 1) is { } error) return error;
                    if (CheckField(key, property.Value, child) is { } issue) return issue;
                }
                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in value.EnumerateArray())
                    if (Visit(item, $"{path}[{index++}]", depth + 1) is { } error) return error;
                break;
            case JsonValueKind.String:
                var text = value.GetString()!;
                if (text.Length > 32768 || text.Contains('\0')) return new(path, "Invalid or oversized text.");
                if (!AllowedMarkup(text)) return new(path, "Use basic formatting without attributes. Encode literal < as &lt;.");
                break;
            case JsonValueKind.Number:
                if (!value.TryGetDouble(out var number) || !double.IsFinite(number))
                    return new(path, "Expected a finite number.");
                break;
        }
        return null;
    }

    private static bool AllowedMarkup(ReadOnlySpan<char> text)
    {
        int start;
        while ((start = text.IndexOf('<')) >= 0)
        {
            text = text[start..];
            var matched = false;
            foreach (var token in Formatting)
            {
                if (!text.StartsWith(token, StringComparison.OrdinalIgnoreCase)) continue;
                text = text[token.Length..];
                matched = true;
                break;
            }
            if (!matched) return false;
        }
        return true;
    }

    private static DocumentError? CheckField(string key, JsonElement value, string path)
    {
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var lower = key.ToLowerInvariant();
        if (lower is "src" or "poster" || lower.EndsWith("url", StringComparison.Ordinal) ||
            lower.EndsWith("href", StringComparison.Ordinal) || lower.EndsWith("link", StringComparison.Ordinal))
        {
            var image = lower is "src" or "poster" || lower.Contains("image") || path.Contains(".image.");
            if (text is null || !AllowedUrl(text, image))
                return new(path, "Use HTTPS, a local /path, or a #fragment for navigation.");
        }
        if (key is "accentColor" or "backgroundColor" or "textColor" or "color")
        {
            if (text is null || !Color().IsMatch(text)) return new(path, "Expected a hex color.");
        }
        if ((key is "headingFont" or "bodyFont") && (text is null || !Font().IsMatch(text)))
            return new(path, "Expected a font name.");
        if (key == "borderRadius" && !InRange(value, 0, 1000))
            return new(path, "Expected a radius from 0 to 1000.");
        if ((key is "width" or "height" or "fontSize" or "maxWidth" or "minHeight") &&
            !InRange(value, 0.01, 10000) && (text is null || !Length().IsMatch(text)))
            return new(path, "Expected a positive number or a CSS length.");
        if (path.Contains(".offsets.") && (key is "x" or "y") && !InRange(value, -10000, 10000))
            return new(path, "Expected an offset between -10000 and 10000.");
        return null;
    }

    private static bool InRange(JsonElement value, double min, double max) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var n) && n >= min && n <= max;

    private static bool AllowedUrl(string url, bool image)
    {
        if (url.Length is 0 or > 2048 || url.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) ||
            c is '\\' or '<' or '>' or '"' or '\'')) return false;
        if (url[0] == '#') return !image && url.Length > 1;
        if (url[0] == '/') return !url.StartsWith("//", StringComparison.Ordinal);
        return url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
            uri.Host.Length > 0 && uri.UserInfo.Length == 0;
    }

    public static DocumentError? CheckBlock(JsonElement block, int index)
    {
        var path = $"content.blocks[{index}]";
        foreach (var key in new[] { "sizes", "offsets", "image" })
            if (block.TryGetProperty(key, out var field) && field.ValueKind != JsonValueKind.Object)
                return new($"{path}.{key}", "Expected an object.");
        if (block.TryGetProperty("showImage", out var show) && show.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return new($"{path}.showImage", "Expected a boolean.");
        if (block.GetProperty("type").ValueEquals("cover"))
        {
            foreach (var key in new[] { "layout", "theme", "spacing" })
                if (block.TryGetProperty(key, out var option) && (option.ValueKind != JsonValueKind.String ||
                    option.GetString() is not { Length: > 0 and <= 64 } token ||
                    token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_'))))
                    return new($"{path}.{key}", "Expected an option name.");
            var content = block.GetProperty("content");
            foreach (var key in new[] { "eyebrow", "title", "subtitle", "primaryButton", "secondaryButton", "badges" })
                if (content.TryGetProperty(key, out var field) && field.ValueKind != JsonValueKind.String)
                    return new($"{path}.content.{key}", "Expected formatted text.");
        }
        return null;
    }
}

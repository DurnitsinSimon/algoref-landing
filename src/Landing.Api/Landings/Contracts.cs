using System.Text.Json;
using System.Text.RegularExpressions;

namespace Landing.Api.Landings;

public sealed record CreateLanding(string Slug, JsonElement Content);
public sealed record SaveDraft(int Revision, JsonElement Content);
public sealed record PublishDraft(int Revision);

public sealed record DraftView(Guid Id, string Slug, int Revision, int? PublishedRevision, JsonElement Content);
public sealed record LandingCard(Guid Id, string Slug, string Name, string Type, int Revision, int? PublishedRevision,
    int BlockCount, DateTimeOffset? UpdatedAt);
public sealed record LandingList(LandingCard[] Items, int Total);
public sealed record PublishedView(string Slug, int Revision, string Name, string Type, JsonElement Theme,
    PublicBlock[] Blocks, int SchemaVersion);
public sealed record EditorPublishedView(string Slug, int Revision, string App, int Version, string Name, string Type,
    JsonElement SiteStyle, Dictionary<string, JsonElement>[] Blocks);
public sealed record PublicBlock(string Id, string Type, JsonElement Props);

internal sealed record DocumentError(string Path, string Message);

internal static partial class DocumentRules
{
    [GeneratedRegex(@"\A[a-z0-9]+(?:-[a-z0-9]+)*\z")]
    private static partial Regex SlugFormat();
    public static bool ValidSlug(string? slug) => slug is { Length: > 0 and <= 100 } && SlugFormat().IsMatch(slug);

    private static JsonElement Field(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value) ? value : default;

    private static string? Text(JsonElement obj, string key) =>
        Field(obj, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    public static bool IsEditor(JsonElement doc) => Field(doc, "app").ValueKind != JsonValueKind.Undefined;

    public static DocumentError? Validate(JsonElement doc)
    {
        if (doc.ValueKind != JsonValueKind.Object) return new("content", "Expected a document object.");
        if (DocumentSafety.Check(doc) is { } problem) return problem;
        var editor = IsEditor(doc);
        var version = Field(doc, "version");
        var schema = Field(doc, "schemaVersion");
        if (editor)
        {
            if (Text(doc, "app") != "lp-editor" || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out var v) || v != 2)
                return new("content.version", "Expected lp-editor version 2.");
        }
        else if (version.ValueKind != JsonValueKind.Undefined ||
                 (schema.ValueKind != JsonValueKind.Undefined &&
                  (schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var v) || v != 1)))
            return new("content.schemaVersion", "Expected schemaVersion 1 or lp-editor version 2.");

        var name = Text(doc, "name");
        if (string.IsNullOrWhiteSpace(name) || name.Length > 160) return new("content.name", "Provide a name of up to 160 characters.");
        if (Text(doc, "type") is not ("event" or "school" or "group" or "course")) return new("content.type", "Unknown landing type.");
        var style = editor ? "siteStyle" : "theme";
        if (Field(doc, style).ValueKind != JsonValueKind.Object) return new($"content.{style}", "Must be an object.");
        var blocks = Field(doc, "blocks");
        if (blocks.ValueKind != JsonValueKind.Array || blocks.GetArrayLength() > 100)
            return new("content.blocks", "Expected an array of up to 100 blocks.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        int i = 0;
        foreach (var block in blocks.EnumerateArray())
        {
            var id = Text(block, "id");
            if (string.IsNullOrWhiteSpace(id) || id.Length > 80 || !ids.Add(id))
                return new($"content.blocks[{i}].id", "Must be present and unique.");
            var type = Text(block, "type");
            if (string.IsNullOrWhiteSpace(type)) return new($"content.blocks[{i}].type", "Is required.");
            if (!editor)
            {
                if (type is not ("hero" or "heading" or "coursegrid" or "promo"))
                    return new($"content.blocks[{i}].type", "Is unsupported in schema v1.");
                if (Field(block, "props").ValueKind != JsonValueKind.Object)
                    return new($"content.blocks[{i}].props", "Must be an object.");
            }
            if (editor && type == "cover" && Field(block, "content").ValueKind != JsonValueKind.Object)
                return new($"content.blocks[{i}].content", "Must be an object.");
            if (editor && DocumentSafety.CheckBlock(block, i) is { } issue) return issue;
            if (editor && type == CalculatorBlock.Type &&
                CalculatorBlock.Read(block, $"content.blocks[{i}]").Error is { } calculatorError)
                return calculatorError;
            if (Field(block, "hidden").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.True or JsonValueKind.False))
                return new($"content.blocks[{i}].hidden", "Must be a boolean.");
            var segments = Field(block, "segments");
            if (segments.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) &&
                (segments.ValueKind != JsonValueKind.Array ||
                 segments.EnumerateArray().Any(s => s.ValueKind != JsonValueKind.String || s.GetString() is not ("guest" or "member"))))
                return new($"content.blocks[{i}].segments", "Must be an array of guest or member.");
            i++;
        }
        return null;
    }

    public static bool Hidden(JsonElement block) => Field(block, "hidden").ValueKind == JsonValueKind.True;

    public static bool Visible(JsonElement block, string segment)
    {
        var segments = Field(block, "segments");
        return !Hidden(block) && (segments.ValueKind != JsonValueKind.Array ||
            segments.GetArrayLength() == 0 || segments.EnumerateArray().Any(s => s.ValueEquals(segment)));
    }
}

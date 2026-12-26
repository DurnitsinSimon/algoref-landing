using System.Text.Json;

namespace Landing.Api.Catalog;

/// <summary>Batch restore of course cards by the saved external IDs: the request rules and the shape of the answer.</summary>
internal static class CourseResolution
{
    public const int MaxIds = 100;

    /// <summary>
    /// The IDs of a resolve request without repeats, in the order of their first appearance, or the reason the body is wrong.
    /// The array holds 1 to <see cref="MaxIds"/> entries as sent, and every entry is a non-empty string.
    /// </summary>
    public static (string[]? Ids, string? Error) ParseIds(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("externalIds", out var list) ||
            list.ValueKind != JsonValueKind.Array)
            return (null, $"externalIds must be an array of 1 to {MaxIds} non-empty strings.");

        var count = list.GetArrayLength();
        if (count is < 1 or > MaxIds) return (null, $"externalIds must hold 1 to {MaxIds} IDs, got {count}.");

        var ids = new List<string>(count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var item in list.EnumerateArray())
        {
            var id = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
            if (string.IsNullOrWhiteSpace(id)) return (null, $"externalIds[{index}] must be a non-empty string.");
            if (seen.Add(id)) ids.Add(id);
            index++;
        }
        return (ids.ToArray(), null);
    }

    /// <summary>
    /// Every requested ID lands in exactly one list, in the order it first appeared: a course the partner can use in
    /// <c>Items</c>, any other ID in <c>UnavailableIds</c>. A foreign and an unknown ID look the same and carry no title.
    /// </summary>
    public static CourseResolveResponse Build(IReadOnlyList<string> ids, IEnumerable<CourseItem> found)
    {
        var byId = new Dictionary<string, CourseItem>(StringComparer.Ordinal);
        foreach (var course in found) byId.TryAdd(course.ExternalId, course);

        var items = new List<CourseItem>();
        var unavailable = new List<string>();
        foreach (var id in ids)
        {
            if (byId.TryGetValue(id, out var course)) items.Add(course);
            else unavailable.Add(id);
        }
        return new CourseResolveResponse(items, unavailable);
    }
}

namespace Landing.Api.Catalog;

internal sealed class DemoCourseCatalog : ICourseCatalog
{
    private static readonly IReadOnlyDictionary<string, CourseItem[]> Courses = new Dictionary<string, CourseItem[]>
    {
        ["partner-a"] =
        [
            new("demo-a-algorithms", "Алгоритмы и структуры данных"),
            new("demo-a-python", "Основы Python"),
            new("demo-a-csharp", "Введение в C#")
        ],
        ["partner-b"] =
        [
            new("demo-b-web", "Веб-разработка"),
            new("demo-b-design", "Дизайн интерфейсов")
        ]
    };

    public Task<IReadOnlyList<CourseItem>> SearchAsync(string partnerId, string query, int limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var available = Courses.GetValueOrDefault(partnerId) ?? [];
        IReadOnlyList<CourseItem> matches = available
            .Where(course => course.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(limit)
            .ToArray();
        return Task.FromResult(matches);
    }

    public Task<IReadOnlyList<CourseItem>> FindAsync(string partnerId, IReadOnlyCollection<string> externalIds, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var wanted = externalIds.ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<CourseItem> found = (Courses.GetValueOrDefault(partnerId) ?? [])
            .Where(course => wanted.Contains(course.ExternalId))
            .ToArray();
        return Task.FromResult(found);
    }
}

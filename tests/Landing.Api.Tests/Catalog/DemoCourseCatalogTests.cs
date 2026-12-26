using Landing.Api.Catalog;

namespace Landing.Api.Tests.Catalog;

public class DemoCourseCatalogTests
{
    private static readonly DemoCourseCatalog Demo = new();

    private static async Task<string[]> Find(string partner, params string[] ids) =>
        (await Demo.FindAsync(partner, ids, CancellationToken.None)).Select(course => course.ExternalId).ToArray();

    [Fact]
    public async Task Finds_the_courses_of_the_partner_by_id()
    {
        var found = await Find("partner-a", "demo-a-python", "demo-a-csharp");

        Assert.Equal(new[] { "demo-a-python", "demo-a-csharp" }, found.OrderByDescending(id => id));
    }

    [Fact]
    public async Task Returns_the_title_of_the_course()
    {
        var course = Assert.Single(await Demo.FindAsync("partner-a", new[] { "demo-a-python" }, CancellationToken.None));

        Assert.Equal("demo-a-python", course.ExternalId);
        Assert.Equal((await Demo.SearchAsync("partner-a", "Python", 20, CancellationToken.None)).Single().Title, course.Title);
    }

    [Fact]
    public async Task A_course_of_another_partner_is_not_found()
    {
        Assert.Empty(await Find("partner-a", "demo-b-web", "demo-b-design"));
        Assert.Empty(await Find("partner-b", "demo-a-python"));
    }

    [Fact]
    public async Task Each_partner_finds_only_their_own_courses_among_mixed_ids()
    {
        var ids = new[] { "demo-a-python", "demo-b-web", "no-such-course" };

        Assert.Equal(new[] { "demo-a-python" }, await Find("partner-a", ids));
        Assert.Equal(new[] { "demo-b-web" }, await Find("partner-b", ids));
    }

    [Fact]
    public async Task Unknown_ids_and_unknown_partners_find_nothing()
    {
        Assert.Empty(await Find("partner-a", "no-such-course"));
        Assert.Empty(await Find("partner-new", "demo-a-python", "demo-b-web"));
    }

    [Fact]
    public async Task Ids_are_matched_exactly()
    {
        Assert.Empty(await Find("partner-a", "DEMO-A-PYTHON", " demo-a-python"));
    }
}

using Landing.Api.Landings;

namespace Landing.Api.Tests.Landings;

public class LandingListFiltersTests
{
    private static LandingPage Page(string slug, int revision = 3, int? published = null, DateTimeOffset? updated = null) =>
        new() { Slug = slug, PartnerId = "partner-a", Draft = "{}", Revision = revision, PublishedRevision = published, UpdatedAt = updated };

    // --- Parameters ----------------------------------------------------------------------------------

    [Fact]
    public void No_parameters_means_no_filters_and_the_default_sort()
    {
        var errors = new Dictionary<string, string[]>();

        var filters = LandingListFilters.Parse(null, null, null, errors);

        Assert.Null(filters.Status);
        Assert.Null(filters.Type);
        Assert.Equal("slug", filters.Sort);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("published")]
    [InlineData("changed")]
    public void Known_statuses_are_accepted(string status)
    {
        var errors = new Dictionary<string, string[]>();

        Assert.Equal(status, LandingListFilters.Parse(status, null, null, errors).Status);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("event")]
    [InlineData("school")]
    [InlineData("group")]
    [InlineData("course")]
    public void Known_types_are_accepted(string type)
    {
        var errors = new Dictionary<string, string[]>();

        Assert.Equal(type, LandingListFilters.Parse(null, type, null, errors).Type);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("slug")]
    [InlineData("updated")]
    public void Known_sorts_are_accepted(string sort)
    {
        var errors = new Dictionary<string, string[]>();

        Assert.Equal(sort, LandingListFilters.Parse(null, null, sort, errors).Sort);
        Assert.Empty(errors);
    }

    [Fact]
    public void Empty_values_count_as_not_set()
    {
        var errors = new Dictionary<string, string[]>();

        var filters = LandingListFilters.Parse("", "", "", errors);

        Assert.Null(filters.Status);
        Assert.Null(filters.Type);
        Assert.Equal("slug", filters.Sort);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("status", "bogus", null, null)]
    [InlineData("status", "Draft", null, null)]    // values are case-sensitive
    [InlineData("type", null, "landing", null)]
    [InlineData("type", null, "COURSE", null)]
    [InlineData("sort", null, null, "newest")]
    [InlineData("sort", null, null, "-updated")]
    public void A_value_outside_the_list_is_reported_by_the_parameter_name(string parameter, string? status, string? type, string? sort)
    {
        var errors = new Dictionary<string, string[]>();

        LandingListFilters.Parse(status, type, sort, errors);

        Assert.Equal(new[] { parameter }, errors.Keys);
        Assert.Contains(parameter, errors[parameter][0]);
    }

    [Fact]
    public void Every_wrong_parameter_is_reported()
    {
        var errors = new Dictionary<string, string[]>();

        LandingListFilters.Parse("x", "y", "z", errors);

        Assert.Equal(new[] { "sort", "status", "type" }, errors.Keys.OrderBy(key => key));
    }

    // --- Status: the state is derived from the two revisions -------------------------------------------

    [Theory]
    [InlineData(3, null, "draft")]       // never published, or unpublished
    [InlineData(3, 3, "published")]      // the active revision is the draft revision
    [InlineData(3, 2, "changed")]        // the draft has unpublished edits
    [InlineData(3, 1, "changed")]
    [InlineData(1, 1, "published")]
    public void Each_page_is_in_exactly_one_status(int revision, int? published, string expected)
    {
        var page = Page("page", revision, published);

        foreach (var status in LandingListFilters.Statuses)
            Assert.Equal(status == expected, LandingListFilters.StatusPredicate(status).Compile()(page));
    }

    [Fact]
    public void An_unknown_status_has_no_predicate()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LandingListFilters.StatusPredicate("bogus"));
    }

    // --- Sorting --------------------------------------------------------------------------------------

    private static string[] Slugs(IEnumerable<LandingPage> pages, string sort) =>
        LandingListFilters.Order(pages.AsQueryable(), sort).Select(page => page.Slug).ToArray();

    private static readonly DateTimeOffset Noon = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Slug_sort_orders_by_slug()
    {
        var pages = new[] { Page("c"), Page("a", updated: Noon), Page("b") };

        Assert.Equal(new[] { "a", "b", "c" }, Slugs(pages, "slug"));
    }

    [Fact]
    public void Updated_sort_puts_the_freshest_first()
    {
        var pages = new[] { Page("a", updated: Noon), Page("b", updated: Noon.AddHours(2)), Page("c", updated: Noon.AddHours(1)) };

        Assert.Equal(new[] { "b", "c", "a" }, Slugs(pages, "updated"));
    }

    [Fact]
    public void Updated_sort_puts_pages_without_a_date_last()
    {
        var pages = new[] { Page("a"), Page("b", updated: Noon), Page("c", updated: Noon.AddDays(1)) };

        Assert.Equal(new[] { "c", "b", "a" }, Slugs(pages, "updated"));
    }

    [Fact]
    public void Updated_sort_breaks_ties_by_slug_with_and_without_dates()
    {
        var pages = new[]
        {
            Page("d"), Page("b", updated: Noon), Page("c", updated: Noon), Page("a"), Page("e", updated: Noon.AddHours(1))
        };

        Assert.Equal(new[] { "e", "b", "c", "a", "d" }, Slugs(pages, "updated"));
    }
}

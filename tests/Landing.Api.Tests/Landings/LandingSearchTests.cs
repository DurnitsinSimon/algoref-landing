using Landing.Api.Landings;

namespace Landing.Api.Tests.Landings;

public class LandingSearchTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t \n")]
    public void An_empty_query_filters_nothing(string? query)
    {
        Assert.Null(LandingSearch.Pattern(query));
    }

    [Theory]
    [InlineData("event", "%event%")]
    [InlineData("  event  ", "%event%")]
    [InlineData("\tseed-event\n", "%seed-event%")]
    public void Spaces_around_the_query_are_ignored(string query, string pattern)
    {
        Assert.Equal(pattern, LandingSearch.Pattern(query));
    }

    [Fact]
    public void Spaces_inside_the_query_are_kept()
    {
        Assert.Equal("%two words%", LandingSearch.Pattern(" two words "));
    }

    [Theory]
    [InlineData("100%", @"%100\%%")]
    [InlineData("a_b", @"%a\_b%")]
    [InlineData(@"a\b", @"%a\\b%")]
    [InlineData("%_%", @"%\%\_\%%")]
    public void Wildcards_and_the_escape_character_are_searched_literally(string query, string pattern)
    {
        Assert.Equal(pattern, LandingSearch.Pattern(query));
    }

    [Fact]
    public void The_case_of_the_query_is_left_for_the_database_to_fold()
    {
        // ILIKE ignores case, including Cyrillic, so the pattern keeps what the visitor typed.
        var mixed = "\u0444\u0415\u0441\u0442\u0418\u0412\u0430\u043B\u044C";   // the word "festival" in mixed case

        Assert.Equal("%" + mixed + "%", LandingSearch.Pattern(mixed));
    }
}

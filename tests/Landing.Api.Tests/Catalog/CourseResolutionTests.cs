using System.Text.Json;
using Landing.Api.Catalog;

namespace Landing.Api.Tests.Catalog;

public class CourseResolutionTests
{
    private static (string[]? Ids, string? Error) Parse(string body) => CourseResolution.ParseIds(JsonElement.Parse(body));

    private static string Ids(params string[] ids) => "{\"externalIds\":[" + string.Join(",", ids.Select(id => $"\"{id}\"")) + "]}";

    // --- Request: the array of IDs ---------------------------------------------------------------

    [Fact]
    public void Ids_keep_the_order_of_their_first_appearance()
    {
        var (ids, error) = Parse(Ids("demo-a-python", "demo-a-csharp"));

        Assert.Null(error);
        Assert.Equal(new[] { "demo-a-python", "demo-a-csharp" }, ids);
    }

    [Fact]
    public void Repeated_ids_are_removed_and_the_first_appearance_decides_the_place()
    {
        var (ids, error) = Parse(Ids("b", "a", "b", "c", "a", "b"));

        Assert.Null(error);
        Assert.Equal(new[] { "b", "a", "c" }, ids);
    }

    [Fact]
    public void Ids_are_compared_exactly()
    {
        var (ids, _) = Parse(Ids("Demo", "demo", " demo"));

        Assert.Equal(new[] { "Demo", "demo", " demo" }, ids);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public void From_1_to_100_ids_are_accepted(int count)
    {
        var (ids, error) = Parse(Ids(Enumerable.Range(1, count).Select(n => $"id-{n}").ToArray()));

        Assert.Null(error);
        Assert.Equal(count, ids!.Length);
    }

    [Fact]
    public void The_limit_counts_the_entries_as_sent_so_repeats_do_not_help()
    {
        var (ids, error) = Parse(Ids(Enumerable.Repeat("demo-a-python", 101).ToArray()));

        Assert.Null(ids);
        Assert.Contains("101", error);
    }

    [Theory]
    [InlineData("""{"externalIds":[]}""")]                          // no ids at all
    [InlineData("""{}""")]                                           // field missing
    [InlineData("""{"externalIds":null}""")]
    [InlineData("""{"externalIds":"demo-a-python"}""")]              // not an array
    [InlineData("""{"externalIds":{"0":"demo-a-python"}}""")]
    [InlineData("""{"externalIds":["a",""]}""")]                     // an empty id
    [InlineData("""{"externalIds":["a","   "]}""")]                  // only spaces
    [InlineData("""{"externalIds":["a",null]}""")]
    [InlineData("""{"externalIds":["a",1]}""")]                      // not a string
    [InlineData("""{"externalIds":["a",["b"]]}""")]
    [InlineData("""["demo-a-python"]""")]                            // the body is not an object
    [InlineData("null")]
    public void An_incorrect_array_is_rejected(string body)
    {
        var (ids, error) = Parse(body);

        Assert.Null(ids);
        Assert.Contains("externalIds", error);
    }

    [Fact]
    public void The_message_points_at_the_wrong_entry()
    {
        var (_, error) = Parse("""{"externalIds":["a","b",""]}""");

        Assert.Contains("externalIds[2]", error);
    }

    // --- Answer: available and unavailable courses ---------------------------------------------------

    private static readonly CourseItem Python = new("demo-a-python", "Python");
    private static readonly CourseItem CSharp = new("demo-a-csharp", "C#");

    [Fact]
    public void Items_follow_the_order_of_the_request_not_the_order_of_the_catalog()
    {
        var answer = CourseResolution.Build(new[] { "demo-a-csharp", "demo-a-python" }, new[] { Python, CSharp });

        Assert.Equal(new[] { CSharp, Python }, answer.Items);
        Assert.Empty(answer.UnavailableIds);
    }

    [Fact]
    public void Every_id_lands_in_exactly_one_list_in_the_order_it_appeared()
    {
        var ids = new[] { "demo-b-web", "demo-a-python", "no-such-course", "demo-a-csharp" };

        var answer = CourseResolution.Build(ids, new[] { Python, CSharp });

        Assert.Equal(new[] { Python, CSharp }, answer.Items);
        Assert.Equal(new[] { "demo-b-web", "no-such-course" }, answer.UnavailableIds);
    }

    [Fact]
    public void Foreign_and_unknown_ids_look_the_same()
    {
        // The catalog returns nothing for either, so the answer cannot tell them apart.
        var answer = CourseResolution.Build(new[] { "demo-b-web", "no-such-course" }, Array.Empty<CourseItem>());

        Assert.Empty(answer.Items);
        Assert.Equal(new[] { "demo-b-web", "no-such-course" }, answer.UnavailableIds);
    }

    [Fact]
    public void A_course_the_catalog_returns_without_being_asked_is_ignored()
    {
        var answer = CourseResolution.Build(new[] { "demo-a-python" }, new[] { Python, CSharp });

        Assert.Equal(new[] { Python }, answer.Items);
        Assert.Empty(answer.UnavailableIds);
    }

    [Fact]
    public void A_repeated_course_from_the_catalog_is_listed_once()
    {
        var answer = CourseResolution.Build(new[] { "demo-a-python" }, new[] { Python, Python });

        Assert.Equal(new[] { Python }, answer.Items);
    }
}

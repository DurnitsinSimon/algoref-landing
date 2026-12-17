using System.Text.Json;
using Landing.Api.Landings;

namespace Landing.Api.Tests.Landings;

public class PublicCalculationTests
{
    private const string Tiers = """[{"from":16,"pct":10},{"from":32,"pct":20}]""";

    private static string Calculator(string id, string price = "1400", string extra = "") =>
        $$"""{"id":"{{id}}","type":"calculator","min":4,"max":48,"step":4,"default":16,"pricePer":{{price}},"discounts":{{Tiers}}{{extra}}}""";

    private const string Cover = """{"id":"intro","type":"cover","content":{"title":"Lessons"}}""";

    // One public price block, one that only members see, one hidden, and a cover.
    private static readonly JsonElement Page = JsonElement.Parse(
        """{"app":"lp-editor","version":2,"name":"Lessons","type":"course","siteStyle":{},"blocks":[""" +
        string.Join(",", Cover, Calculator("calc"), Calculator("members", "800", ""","segments":["member"]"""),
            Calculator("secret", "777", ""","hidden":true"""), Calculator("cheap", "100")) + "]}");

    private static CalculationResult Run(string blockId, string body, string segment = "guest", JsonElement? document = null) =>
        PublicCalculation.Run(document ?? Page, blockId, segment, JsonElement.Parse(body));

    // --- Calculation -----------------------------------------------------------------------------

    [Fact]
    public void Sixteen_lessons_at_1400_give_20160_and_1260_per_lesson()
    {
        var result = Run("calc", """{"quantity":16}""");

        Assert.Equal(CalculationStatus.Ok, result.Status);
        var quote = result.Quote!;
        Assert.Equal(16, quote.Quantity);
        Assert.Equal(22400m, quote.Subtotal);
        Assert.Equal(10m, quote.DiscountPct);
        Assert.Equal(20160m, quote.Total);
        Assert.Equal(1260m, quote.PricePerLesson);
        Assert.Equal("RUB", quote.Currency);
    }

    [Theory]
    [InlineData(4, 0, 5600)]
    [InlineData(32, 20, 35840)]
    [InlineData(48, 20, 53760)]
    public void Other_quantities_follow_the_stored_discounts(int quantity, int pct, int total)
    {
        var quote = Run("calc", $$"""{"quantity":{{quantity}}}""").Quote!;

        Assert.Equal((decimal)pct, quote.DiscountPct);
        Assert.Equal((decimal)total, quote.Total);
    }

    [Fact]
    public void The_block_chosen_by_the_route_decides_the_price()
    {
        Assert.Equal(20160m, Run("calc", """{"quantity":16}""").Quote!.Total);
        Assert.Equal(1440m, Run("cheap", """{"quantity":16}""").Quote!.Total);
    }

    [Fact]
    public void The_request_cannot_change_the_price_or_the_discounts()
    {
        var result = Run("calc", """{"quantity":16,"pricePer":1,"discounts":[{"from":1,"pct":100}],"min":1,"step":1}""");

        Assert.Equal(CalculationStatus.Ok, result.Status);
        Assert.Equal(20160m, result.Quote!.Total);
    }

    // --- 404: the block does not exist for this visitor -----------------------------------------------

    [Theory]
    [InlineData("missing")]   // unknown ID
    [InlineData("intro")]     // a block of another type
    [InlineData("secret")]    // hidden
    [InlineData("members")]   // visible to members only, the visitor is a guest
    public void Guest_gets_404_for_blocks_that_are_not_available(string blockId)
    {
        Assert.Equal(CalculationStatus.NotFound, Run(blockId, """{"quantity":16}""").Status);
    }

    [Fact]
    public void Member_sees_the_member_block_but_still_not_the_hidden_one()
    {
        var shown = Run("members", """{"quantity":16}""", "member");

        Assert.Equal(CalculationStatus.Ok, shown.Status);
        Assert.Equal(11520m, shown.Quote!.Total);   // 800 x 16, 10% off
        Assert.Equal(720m, shown.Quote.PricePerLesson);
        Assert.Equal(CalculationStatus.NotFound, Run("secret", """{"quantity":16}""", "member").Status);
    }

    [Fact]
    public void Legacy_schema_v1_snapshots_have_no_calculator()
    {
        var legacy = JsonElement.Parse(
            """{"schemaVersion":1,"name":"Old","type":"course","theme":{},"blocks":[{"id":"calc","type":"hero","props":{}}]}""");

        Assert.Equal(CalculationStatus.NotFound, Run("calc", """{"quantity":16}""", document: legacy).Status);
    }

    [Fact]
    public void A_missing_block_is_404_even_when_the_body_is_invalid()
    {
        Assert.Equal(CalculationStatus.NotFound, Run("missing", "{}").Status);
    }

    // --- 400: the quantity is reported ---------------------------------------------------------------

    [Theory]
    [InlineData("0")]      // below the range
    [InlineData("17")]     // inside the range, not on the step
    [InlineData("52")]     // above the range
    [InlineData("-4")]
    public void Quantity_outside_the_range_or_the_step_is_rejected(string quantity)
    {
        var result = Run("calc", $$"""{"quantity":{{quantity}}}""");

        Assert.Equal(CalculationStatus.Invalid, result.Status);
        Assert.Equal("quantity", result.Error!.Path);
        Assert.Contains(quantity, result.Error.Message);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"quantity":null}""")]
    [InlineData("""{"quantity":"16"}""")]
    [InlineData("""{"quantity":16.5}""")]
    [InlineData("""{"quantity":3000000000}""")]
    [InlineData("""{"quantity":true}""")]
    [InlineData("[]")]
    [InlineData("16")]
    [InlineData("null")]
    public void A_body_without_an_integer_quantity_is_rejected(string body)
    {
        var result = Run("calc", body);

        Assert.Equal(CalculationStatus.Invalid, result.Status);
        Assert.Equal("quantity", result.Error!.Path);
    }
}

using System.Text.Json;
using Landing.Api.Landings;
using Landing.Api.Pricing;

namespace Landing.Api.Tests.Landings;

public class CalculatorBlockTests
{
    // The working example from the task, with placeholders for the fields the tests vary.
    private const string Template =
        """{"id":"calc","type":"calculator","min":MIN,"max":MAX,"step":STEP,"default":DEF,"pricePer":PRICE,"discounts":TIERS}""";

    private static string Block(string min = "4", string max = "48", string step = "4", string def = "16",
        string price = "1400", string tiers = """[{"from":16,"pct":10},{"from":32,"pct":20}]""") =>
        Template.Replace("MIN", min).Replace("MAX", max).Replace("STEP", step)
            .Replace("DEF", def).Replace("PRICE", price).Replace("TIERS", tiers);

    private const string Cover = """{"id":"intro","type":"cover","content":{"title":"Lessons"}}""";

    private static string EditorDocument(params string[] blocks) =>
        """{"app":"lp-editor","version":2,"name":"Lessons","type":"course","siteStyle":{},"blocks":[""" +
        string.Join(",", blocks) + "]}";

    private static DocumentError? Validate(params string[] blocks) =>
        DocumentRules.Validate(JsonElement.Parse(EditorDocument(blocks)));

    private static CalculatorSettings Read(string block)
    {
        var (settings, error) = CalculatorBlock.Read(JsonElement.Parse(block), "content.blocks[0]");
        Assert.Null(error);
        return settings!;
    }

    // --- Valid blocks -----------------------------------------------------------------------

    [Fact]
    public void Accepts_the_working_example()
    {
        Assert.Null(Validate(Block()));
    }

    [Fact]
    public void Accepts_numeric_strings_in_every_field()
    {
        var block = Block(min: "\"4\"", max: "\"48\"", step: "\"4\"", def: "\"16\"", price: "\"1400\"",
            tiers: """[{"from":"16","pct":"10"}]""");

        Assert.Null(Validate(block));
    }

    [Fact]
    public void Number_and_string_price_give_the_same_settings()
    {
        var number = Read(Block(price: "1400"));
        var text = Read(Block(price: "\"1400\""));

        Assert.Equal(1400m, number.Price.PricePer);
        Assert.Equal(number.Price.PricePer, text.Price.PricePer);
        Assert.Equal(number.Default, text.Default);
    }

    [Fact]
    public void Reads_all_settings_in_one_place()
    {
        var settings = Read(Block());

        Assert.Equal(4, settings.Price.Min);
        Assert.Equal(48, settings.Price.Max);
        Assert.Equal(4, settings.Price.Step);
        Assert.Equal(16, settings.Default);
        Assert.Equal(1400m, settings.Price.PricePer);
        Assert.Equal(new[] { 16, 32 }, settings.Price.Discounts.Select(tier => tier.From));
        Assert.Equal(new[] { 10m, 20m }, settings.Price.Discounts.Select(tier => tier.Pct));
    }

    [Fact]
    public void Settings_feed_the_price_calculator()
    {
        var settings = Read(Block());

        var quote = PriceCalculator.Calculate(settings.Default, settings.Price);

        Assert.Equal(20160m, quote.Total);
        Assert.Equal(1260m, quote.PricePerLesson);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    public void Discounts_are_optional(string tiers)
    {
        Assert.Null(Validate(Block(tiers: tiers)));
    }

    [Fact]
    public void Max_may_sit_between_steps()
    {
        // 4, 8, ... 48 are orderable; 50 only caps the range.
        Assert.Null(Validate(Block(max: "50")));
    }

    // --- Invalid blocks: the exact field is reported ---------------------------------------------

    public static TheoryData<string, string> InvalidBlocks => new()
    {
        { Block(def: "17"), "default" },   // inside the range, not on the step
        { Block(def: "52"), "default" },
        { Block(def: "0"), "default" },
        { Block(def: "\"x\""), "default" },
        { Block().Replace("\"default\":16,", ""), "default" },
        { Block(price: "\"abc\""), "pricePer" },
        { Block(price: "-1"), "pricePer" },
        { Block(price: "true"), "pricePer" },
        { Block(price: "null"), "pricePer" },
        { Block().Replace("\"pricePer\":1400,", ""), "pricePer" },
        { Block(price: "79000000000000000000000000000"), "pricePer" },   // the total would overflow
        { Block(step: "0"), "step" },
        { Block(step: "\"0\""), "step" },
        { Block(step: "1.5"), "step" },
        { Block(min: "0"), "min" },
        { Block(min: "50"), "max" },
        { Block(tiers: """[{"from":16,"pct":101}]"""), "discounts[0].pct" },
        { Block(tiers: """[{"from":16,"pct":"x"}]"""), "discounts[0].pct" },
        { Block(tiers: """[{"from":16}]"""), "discounts[0].pct" },
        { Block(tiers: """[{"from":0,"pct":10}]"""), "discounts[0].from" },
        { Block(tiers: """[{"from":16,"pct":10},{"from":16,"pct":20}]"""), "discounts[1].from" },
        { Block(tiers: """{"from":16,"pct":10}"""), "discounts" },
        { Block(tiers: "[16]"), "discounts[0]" },
    };

    [Theory]
    [MemberData(nameof(InvalidBlocks))]
    public void Reports_the_exact_field(string block, string field)
    {
        Assert.Equal($"content.blocks[0].{field}", Validate(block)?.Path);
    }

    [Fact]
    public void Default_17_with_step_4_and_min_4_is_rejected_with_a_clear_message()
    {
        var error = Validate(Block(def: "17"));

        Assert.Equal("content.blocks[0].default", error?.Path);
        Assert.Contains("default", error?.Message);
        Assert.Contains("17", error?.Message);
    }

    [Fact]
    public void Error_path_uses_the_index_of_the_block()
    {
        Assert.Equal("content.blocks[1].default", Validate(Cover, Block(def: "17"))?.Path);
    }

    [Fact]
    public void Hidden_calculator_is_validated_too()
    {
        var hidden = Block(def: "17").Replace("\"id\":\"calc\"", "\"id\":\"calc\",\"hidden\":true");

        Assert.Equal("content.blocks[0].default", Validate(hidden)?.Path);
    }

    // --- Documents that were already supported ------------------------------------------------------

    [Fact]
    public void Cover_and_calculator_save_together()
    {
        Assert.Null(Validate(Cover, Block()));
    }

    [Fact]
    public void Cover_alone_is_still_valid()
    {
        Assert.Null(Validate(Cover));
    }

    [Fact]
    public void Schema_v1_pages_with_the_four_old_block_types_are_still_valid()
    {
        const string legacy = """
            {"schemaVersion":1,"name":"Old","type":"course","theme":{},"blocks":[
              {"id":"a","type":"heading","props":{"title":"x"}},{"id":"b","type":"hero","props":{}},
              {"id":"c","type":"coursegrid","props":{}},{"id":"d","type":"promo","props":{}}]}
            """;

        Assert.Null(DocumentRules.Validate(JsonElement.Parse(legacy)));
    }

    [Fact]
    public void Calculator_is_not_part_of_schema_v1()
    {
        var legacy = """{"schemaVersion":1,"name":"Old","type":"course","theme":{},"blocks":[""" +
            """{"id":"calc","type":"calculator","props":{}}]}""";

        Assert.Equal("content.blocks[0].type", DocumentRules.Validate(JsonElement.Parse(legacy))?.Path);
    }
}

using Landing.Api.Pricing;

namespace Landing.Api.Tests.Pricing;

public class PriceCalculatorTests
{
    // Settings from the acceptance criteria: 1 400 RUB, 4-48 step 4, 10% from 16, 20% from 32.
    private static readonly DiscountTier[] DefaultDiscounts = { new(16, 10m), new(32, 20m) };

    private static PriceSettings Settings(
        IReadOnlyList<DiscountTier>? discounts = null, int min = 4, int max = 48, int step = 4, decimal price = 1400m)
        => new(min, max, step, price, discounts ?? DefaultDiscounts);

    // --- Acceptance table -------------------------------------------------------------------

    [Theory]
    [InlineData(4, 0, 5600, 5600)]
    [InlineData(16, 10, 22400, 20160)]
    [InlineData(32, 20, 44800, 35840)]
    [InlineData(48, 20, 67200, 53760)]
    public void Acceptance_table(int quantity, int pct, int subtotal, int total)
    {
        var quote = PriceCalculator.Calculate(quantity, Settings());

        Assert.Equal(quantity, quote.Quantity);
        Assert.Equal((decimal)pct, quote.DiscountPct);
        Assert.Equal((decimal)subtotal, quote.Subtotal);
        Assert.Equal((decimal)total, quote.Total);
        Assert.Equal("RUB", quote.Currency);
    }

    [Fact]
    public void Price_per_lesson_for_16_lessons_is_1260()
    {
        Assert.Equal(1260m, PriceCalculator.Calculate(16, Settings()).PricePerLesson);
    }

    // --- Discount thresholds ----------------------------------------------------------------

    [Theory]
    [InlineData(12, 0)]   // just below the first threshold
    [InlineData(16, 10)]  // exactly on the threshold
    [InlineData(28, 10)]  // between thresholds
    [InlineData(32, 20)]
    public void Threshold_boundaries(int quantity, int expectedPct)
    {
        Assert.Equal((decimal)expectedPct, PriceCalculator.Calculate(quantity, Settings()).DiscountPct);
    }

    [Fact]
    public void Threshold_order_in_the_input_does_not_matter()
    {
        var ascending = Settings(new[] { new DiscountTier(16, 10m), new DiscountTier(32, 20m) });
        var descending = Settings(new[] { new DiscountTier(32, 20m), new DiscountTier(16, 10m) });

        foreach (var quantity in new[] { 4, 16, 28, 32, 48 })
            Assert.Equal(PriceCalculator.Calculate(quantity, ascending), PriceCalculator.Calculate(quantity, descending));
    }

    [Fact]
    public void Highest_reached_threshold_wins_even_if_its_percentage_is_lower()
    {
        var settings = Settings(new[] { new DiscountTier(16, 20m), new DiscountTier(32, 10m) });

        var quote = PriceCalculator.Calculate(32, settings);

        Assert.Equal(10m, quote.DiscountPct);
        Assert.Equal(40320m, quote.Total);
    }

    [Fact]
    public void No_discounts_means_no_discount()
    {
        var quote = PriceCalculator.Calculate(48, Settings(Array.Empty<DiscountTier>()));

        Assert.Equal(0m, quote.DiscountPct);
        Assert.Equal(quote.Subtotal, quote.Total);
    }

    [Fact]
    public void Hundred_percent_discount_gives_zero_total()
    {
        var quote = PriceCalculator.Calculate(4, Settings(new[] { new DiscountTier(4, 100m) }));

        Assert.Equal(0m, quote.Total);
        Assert.Equal(0m, quote.PricePerLesson);
    }

    // --- Rounding: half a ruble rounds up -----------------------------------------------------

    [Fact]
    public void Total_rounds_half_a_ruble_up()
    {
        // 15 RUB with 10% off is 13.50 RUB.
        var quote = PriceCalculator.Calculate(1, Settings(new[] { new DiscountTier(1, 10m) }, min: 1, max: 10, step: 1, price: 15m));

        Assert.Equal(15m, quote.Subtotal);
        Assert.Equal(14m, quote.Total);
        Assert.Equal(14m, quote.PricePerLesson);
    }

    [Fact]
    public void Price_per_lesson_rounds_half_a_ruble_up()
    {
        // 4 lessons at 2.50 RUB: total 10 RUB, 10 / 4 = 2.50 RUB per lesson, rounded to 3.
        var quote = PriceCalculator.Calculate(4, Settings(Array.Empty<DiscountTier>(), min: 4, max: 8, step: 4, price: 2.5m));

        Assert.Equal(10m, quote.Total);
        Assert.Equal(3m, quote.PricePerLesson);
    }

    // --- Invalid quantity ------------------------------------------------------------------

    [Theory]
    [InlineData(0)]   // below the range
    [InlineData(17)]  // inside the range, not on a step
    [InlineData(52)]  // above the range
    [InlineData(-4)]
    public void Invalid_quantity_is_rejected_with_a_clear_message(int quantity)
    {
        var error = Assert.Throws<PricingException>(() => PriceCalculator.Calculate(quantity, Settings()));

        Assert.Equal("quantity", error.Field);
        Assert.Contains(quantity.ToString(), error.Message);
    }

    [Fact]
    public void Step_is_counted_from_min()
    {
        var settings = Settings(Array.Empty<DiscountTier>(), min: 3, max: 15, step: 4); // 3, 7, 11, 15

        Assert.Equal(7, PriceCalculator.Calculate(7, settings).Quantity);
        Assert.Equal("quantity", Assert.Throws<PricingException>(() => PriceCalculator.Calculate(8, settings)).Field);
    }

    // --- Invalid settings ------------------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    public void Zero_or_negative_step_is_rejected(int step)
    {
        var error = Assert.Throws<PricingException>(() => PriceCalculator.Calculate(4, Settings(step: step)));

        Assert.Equal("step", error.Field);
    }

    [Fact]
    public void Negative_price_is_rejected()
    {
        var error = Assert.Throws<PricingException>(() => PriceCalculator.Calculate(4, Settings(price: -1m)));

        Assert.Equal("pricePer", error.Field);
    }

    [Fact]
    public void Repeated_threshold_is_rejected()
    {
        var settings = Settings(new[] { new DiscountTier(16, 10m), new DiscountTier(32, 20m), new DiscountTier(16, 15m) });

        var error = Assert.Throws<PricingException>(() => PriceCalculator.Calculate(4, settings));

        Assert.Equal("discounts[2].from", error.Field);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    [InlineData(150.0)]
    public void Percentage_outside_0_to_100_is_rejected(double pct)
    {
        var settings = Settings(new[] { new DiscountTier(16, 10m), new DiscountTier(32, (decimal)pct) });

        var error = Assert.Throws<PricingException>(() => PriceCalculator.Calculate(4, settings));

        Assert.Equal("discounts[1].pct", error.Field);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void Percentage_on_the_edges_of_the_range_is_accepted(int pct)
    {
        var quote = PriceCalculator.Calculate(4, Settings(new[] { new DiscountTier(4, pct) }));

        Assert.Equal((decimal)pct, quote.DiscountPct);
    }

    [Fact]
    public void Invalid_range_is_rejected()
    {
        Assert.Equal("min", Assert.Throws<PricingException>(() => PriceCalculator.Calculate(1, Settings(min: 0))).Field);
        Assert.Equal("max", Assert.Throws<PricingException>(() => PriceCalculator.Calculate(4, Settings(min: 8, max: 4))).Field);
    }

    [Fact]
    public void Threshold_below_one_is_rejected()
    {
        var error = Assert.Throws<PricingException>(() => PriceCalculator.Calculate(4, Settings(new[] { new DiscountTier(0, 10m) })));

        Assert.Equal("discounts[0].from", error.Field);
    }

    [Fact]
    public void Settings_are_validated_before_quantity()
    {
        // Both are wrong; the broken configuration is reported first.
        var error = Assert.Throws<PricingException>(() => PriceCalculator.Calculate(17, Settings(step: 0)));

        Assert.Equal("step", error.Field);
    }

    [Fact]
    public void Large_representable_total_is_not_rejected()
    {
        const decimal price = 1_000_000_000_000_000_000_000_000_000m;
        var settings = Settings(new[] { new DiscountTier(1, 10m) }, min: 1, max: 1, step: 1, price: price);

        Assert.Equal(900_000_000_000_000_000_000_000_000m, PriceCalculator.Calculate(1, settings).Total);
    }

    [Fact]
    public void Overflowing_total_is_reported_as_an_error_not_a_crash()
    {
        var error = Assert.Throws<PricingException>(() =>
            PriceCalculator.Calculate(48, Settings(price: decimal.MaxValue)));

        Assert.Equal("pricePer", error.Field);
    }
}

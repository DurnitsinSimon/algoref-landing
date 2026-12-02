namespace Landing.Api.Pricing;

/// <summary>Pure price calculation for a package of lessons: no I/O, no clock, every input is passed explicitly.</summary>
public static class PriceCalculator
{
    public const string Currency = "RUB";

    /// <exception cref="PricingException">The settings or the quantity are invalid.</exception>
    public static PriceQuote Calculate(int quantity, PriceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ValidateSettings(settings);
        ValidateQuantity(quantity, settings);

        // The highest threshold reached wins, whatever its percentage and wherever it stands in the list.
        var reached = (settings.Discounts ?? Array.Empty<DiscountTier>())
            .Where(tier => tier.From <= quantity)
            .OrderByDescending(tier => tier.From)
            .FirstOrDefault();
        var pct = reached?.Pct ?? 0m;

        decimal subtotal, total;
        try
        {
            subtotal = quantity * settings.PricePer;
            total = Round(subtotal * ((100m - pct) / 100m));
        }
        catch (OverflowException)
        {
            throw new PricingException("pricePer", "pricePer is too large to calculate a total.");
        }

        return new PriceQuote(quantity, subtotal, pct, total, Round(total / quantity), Currency);
    }

    // Half a ruble rounds up.
    private static decimal Round(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);

    private static void ValidateSettings(PriceSettings settings)
    {
        if (settings.Min < 1) throw new PricingException("min", "min must be at least 1.");
        if (settings.Max < settings.Min) throw new PricingException("max", "max must not be less than min.");
        if (settings.Step < 1) throw new PricingException("step", "step must be a positive integer.");
        if (settings.PricePer < 0) throw new PricingException("pricePer", "pricePer must not be negative.");

        IReadOnlyList<DiscountTier> tiers = settings.Discounts ?? Array.Empty<DiscountTier>();
        var seen = new HashSet<int>();
        for (var i = 0; i < tiers.Count; i++)
        {
            var tier = tiers[i] ?? throw new PricingException($"discounts[{i}]", $"discounts[{i}] must not be null.");
            if (tier.From < 1)
                throw new PricingException($"discounts[{i}].from", $"discounts[{i}].from must be at least 1.");
            if (tier.Pct is < 0m or > 100m)
                throw new PricingException($"discounts[{i}].pct", $"discounts[{i}].pct must be between 0 and 100.");
            if (!seen.Add(tier.From))
                throw new PricingException($"discounts[{i}].from", $"discounts[{i}].from repeats another threshold ({tier.From}).");
        }
    }

    private static void ValidateQuantity(int quantity, PriceSettings settings)
    {
        if (quantity < settings.Min || quantity > settings.Max)
            throw new PricingException("quantity", $"quantity must be between {settings.Min} and {settings.Max}, got {quantity}.");
        if ((quantity - settings.Min) % settings.Step != 0)
            throw new PricingException("quantity",
                $"quantity must be {settings.Min} plus a multiple of {settings.Step}, got {quantity}.");
    }
}

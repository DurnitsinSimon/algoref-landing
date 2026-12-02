namespace Landing.Api.Pricing;

/// <summary>Discount that starts at <paramref name="From"/> lessons. JSON names in the prototype: from, pct.</summary>
public sealed record DiscountTier(int From, decimal Pct);

/// <summary>
/// Calculator settings configured by the partner. JSON names in the prototype: min, max, step, pricePer, discounts.
/// The prototype's "default" is only the initial selection in the UI and does not take part in the calculation.
/// </summary>
public sealed record PriceSettings(int Min, int Max, int Step, decimal PricePer, IReadOnlyList<DiscountTier> Discounts);

/// <summary>Result of a calculation. All money values are whole rubles except <see cref="Subtotal"/>, which is not rounded.</summary>
public sealed record PriceQuote(
    int Quantity,
    decimal Subtotal,
    decimal DiscountPct,
    decimal Total,
    decimal PricePerLesson,
    string Currency);

/// <summary>
/// Invalid input. <see cref="Field"/> uses the JSON field name (for example "quantity", "step", "discounts[1].pct"),
/// so the API adapter can report the field in a 400 response.
/// </summary>
public sealed class PricingException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

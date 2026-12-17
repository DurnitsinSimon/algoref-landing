using System.Text.Json;
using System.Text.Json.Serialization;
using Landing.Api.Pricing;

namespace Landing.Api.Landings;

// OpenAPI contract. Run validates the raw JSON to return field-specific errors.
internal sealed record CalculateRequest([property: JsonNumberHandling(JsonNumberHandling.Strict)] int Quantity);

internal enum CalculationStatus { Ok, NotFound, Invalid }

internal sealed record CalculationResult(CalculationStatus Status, PriceQuote? Quote = null, DocumentError? Error = null);

/// <summary>
/// Price calculation for a visitor of a published page. The document is the active snapshot; the settings are read
/// from it with <see cref="CalculatorBlock"/>, so the request body can only choose the quantity.
/// </summary>
internal static class PublicCalculation
{
    /// <param name="document">The active publication, already validated.</param>
    /// <param name="blockId">The block ID from the route.</param>
    /// <param name="segment">The visitor segment from authorization, not from the request.</param>
    /// <param name="body">The request body: <c>{ "quantity": 16 }</c>. Other fields are ignored.</param>
    public static CalculationResult Run(JsonElement document, string blockId, string segment, JsonElement body)
    {
        var notFound = new CalculationResult(CalculationStatus.NotFound);
        if (!DocumentRules.IsEditor(document)) return notFound;

        // The block is looked up before the body is read: a missing block is 404 whatever the quantity is.
        if (FindCalculator(document, blockId, segment) is not { } block) return notFound;
        var (settings, _) = CalculatorBlock.Read(block, "block");
        if (settings is null) return notFound;

        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("quantity", out var raw) ||
            raw.ValueKind != JsonValueKind.Number || !raw.TryGetInt32(out var quantity))
            return Invalid("Must be an integer.");

        try
        {
            return new CalculationResult(CalculationStatus.Ok, PriceCalculator.Calculate(quantity, settings.Price));
        }
        catch (PricingException e) when (e.Field == "quantity")
        {
            // The settings were validated with the block, so only the quantity can be wrong here.
            return Invalid(e.Message);
        }
    }

    // Same visibility rules as the public page: hidden blocks and blocks of another segment do not exist for the visitor.
    private static JsonElement? FindCalculator(JsonElement document, string blockId, string segment)
    {
        foreach (var block in document.GetProperty("blocks").EnumerateArray())
        {
            if (block.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.ValueEquals(blockId) &&
                block.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String &&
                type.ValueEquals(CalculatorBlock.Type) && DocumentRules.Visible(block, segment))
                return block;
        }
        return null;
    }

    private static CalculationResult Invalid(string message) =>
        new(CalculationStatus.Invalid, Error: new DocumentError("quantity", message));
}

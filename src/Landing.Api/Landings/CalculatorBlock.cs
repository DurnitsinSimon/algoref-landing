using System.Globalization;
using System.Text.Json;
using Landing.Api.Pricing;

namespace Landing.Api.Landings;

/// <summary>Settings of one calculator block, ready for <see cref="PriceCalculator"/>.</summary>
internal sealed record CalculatorSettings(PriceSettings Price, int Default);

/// <summary>
/// The single place that reads a calculator block of an lp-editor v2 document:
/// <c>{ "id", "type": "calculator", "min", "max", "step", "default", "pricePer", "discounts": [{ "from", "pct" }] }</c>.
/// Numbers may arrive as JSON numbers or as numeric strings. The stored JSON is never rewritten.
/// Saving a draft validates through <see cref="Read"/>; the public calculation (BE-05) reads the same way.
/// </summary>
internal static class CalculatorBlock
{
    public const string Type = "calculator";

    private sealed class Problem(DocumentError error) : Exception(error.Message)
    {
        public DocumentError Error { get; } = error;
    }

    /// <param name="block">A block object whose type is calculator.</param>
    /// <param name="path">Path of the block in error messages, for example <c>content.blocks[0]</c>.</param>
    /// <returns>The settings, or the first problem with the exact field path.</returns>
    public static (CalculatorSettings? Settings, DocumentError? Error) Read(JsonElement block, string path)
    {
        try
        {
            var price = new PriceSettings(
                Int(block, "min", path), Int(block, "max", path), Int(block, "step", path),
                Money(block, "pricePer", path), Discounts(block, path));
            var settings = new CalculatorSettings(price, Int(block, "default", path));

            // The rules of range, step, price and discounts live in PriceCalculator and are not repeated here.
            // The default quantity is checked like any quantity. Calculate validates the settings first, so after
            // this call the step is positive. The largest orderable quantity also guards against overflow.
            Check(settings.Default, price, path, "default");
            Check(price.Min + (price.Max - price.Min) / price.Step * price.Step, price, path, "default");
            return (settings, null);
        }
        catch (Problem problem)
        {
            return (null, problem.Error);
        }
    }

    private static void Check(int quantity, PriceSettings price, string path, string quantityField)
    {
        try
        {
            PriceCalculator.Calculate(quantity, price);
        }
        catch (PricingException e)
        {
            // A rejected quantity is reported against the block field that supplied it.
            var field = e.Field == "quantity" ? quantityField : e.Field;
            var message = e.Field == "quantity" ? e.Message.Replace("quantity", quantityField, StringComparison.Ordinal) : e.Message;
            throw Fail($"{path}.{field}", message);
        }
    }

    private static JsonElement Required(JsonElement obj, string key, string path) =>
        obj.TryGetProperty(key, out var value) && value.ValueKind != JsonValueKind.Null
            ? value
            : throw Fail($"{path}.{key}", "Is required.");

    private static int Int(JsonElement obj, string key, string path)
    {
        var value = Required(obj, key, path);
        var ok = false;
        var result = 0;
        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                ok = value.TryGetInt32(out result);
                break;
            case JsonValueKind.String:
                ok = int.TryParse(value.GetString()!.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result);
                break;
        }
        return ok ? result : throw Fail($"{path}.{key}", "Must be an integer or a numeric string.");
    }

    private static decimal Money(JsonElement obj, string key, string path)
    {
        var value = Required(obj, key, path);
        var ok = false;
        var result = 0m;
        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                ok = value.TryGetDecimal(out result);
                break;
            case JsonValueKind.String:
                ok = decimal.TryParse(value.GetString()!.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out result);
                break;
        }
        return ok ? result : throw Fail($"{path}.{key}", "Must be a number or a numeric string.");
    }

    private static DiscountTier[] Discounts(JsonElement block, string path)
    {
        if (!block.TryGetProperty("discounts", out var list) || list.ValueKind == JsonValueKind.Null) return [];
        if (list.ValueKind != JsonValueKind.Array) throw Fail($"{path}.discounts", "Must be an array.");

        var tiers = new List<DiscountTier>();
        foreach (var item in list.EnumerateArray())
        {
            var itemPath = $"{path}.discounts[{tiers.Count}]";
            if (item.ValueKind != JsonValueKind.Object) throw Fail(itemPath, "Must be an object.");
            tiers.Add(new DiscountTier(Int(item, "from", itemPath), Money(item, "pct", itemPath)));
        }
        return tiers.ToArray();
    }

    private static Problem Fail(string path, string message) => new(new DocumentError(path, message));
}

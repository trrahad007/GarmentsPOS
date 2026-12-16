using GarmentsPOS.Application.Common.Results;

namespace GarmentsPOS.Application.Features.Sales;

/// <summary>
/// The one place sale money is worked out (POS-02; docs/BUSINESS_WORKFLOWS.md §2, checkout step 3). The POS preview and
/// checkout both call it with prices loaded on the server, so the client's totals are only ever a preview.
/// <para>
/// Rules, in order. All amounts are taka with 2 decimals, rounded half away from zero:
/// </para>
/// <list type="number">
/// <item>Gross = quantity × unit price. A line discount is an amount (at most the gross) or a percentage of the gross.</item>
/// <item>The invoice discount is an amount (at most the total after line discounts) or a percentage of it. It is shared
/// across the lines in proportion to each line's amount after its own discount; the paisa left over by rounding go to
/// the largest line (the first of equals), so the shares always add up to the invoice discount exactly.</item>
/// <item>Line total = gross − line discount − invoice share. Grand total = Σ line totals, so nothing is lost or invented.</item>
/// <item>Prices include VAT. VAT on the grand total = total × rate / (100 + rate); each line's VAT is worked out the same
/// way and the rounding difference again goes to the largest line, so line VAT adds up to the total VAT.</item>
/// <item>A discount above the policy's limit (per line, or for the invoice) is allowed but flagged: checkout must get a
/// manager's approval for it. The limit is compared in taka (limit × amount, rounded to the paisa), never with rounded
/// percentages.</item>
/// </list>
/// </summary>
public static class PricingCalculator
{
    public const int MaxQuantityPerLine = 100_000;
    public const int MaxLines = 500;

    public static Result<PricedSale> Calculate(IReadOnlyList<PricingLine> lines, Discount? invoiceDiscount, PricingPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.VatRatePercent is < 0m or > 100m)
        {
            throw new ArgumentOutOfRangeException(nameof(policy), policy.VatRatePercent, "The VAT rate must be between 0 and 100.");
        }

        if (lines.Count == 0)
        {
            return Fail("pricing.empty", "Add at least one item.");
        }

        if (lines.Count > MaxLines)
        {
            return Fail("pricing.too_many", $"A sale can have at most {MaxLines} lines.");
        }

        // 1. Lines and their own discounts.
        var gross = new decimal[lines.Count];
        var lineDiscounts = new decimal[lines.Count];
        var afterLine = new decimal[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Quantity is <= 0 or > MaxQuantityPerLine)
            {
                return Fail("pricing.quantity", $"Line {i + 1}: the quantity must be between 1 and {MaxQuantityPerLine:N0}.");
            }

            if (line.UnitPrice < 0m || decimal.Round(line.UnitPrice, 2) != line.UnitPrice)
            {
                return Fail("pricing.price", $"Line {i + 1}: the price must be zero or more, in taka and paisa.");
            }

            gross[i] = line.Quantity * line.UnitPrice;
            if (DiscountError(line.LineDiscount, gross[i], $"Line {i + 1}: ") is { } lineError)
            {
                return Result<PricedSale>.Fail(lineError);
            }

            lineDiscounts[i] = Apply(line.LineDiscount, gross[i]);
            afterLine[i] = gross[i] - lineDiscounts[i];
        }

        var afterLineTotal = afterLine.Sum();

        // 2. The invoice discount, shared out in proportion to what each line still costs.
        if (DiscountError(invoiceDiscount, afterLineTotal, "Invoice discount: ") is { } invoiceError)
        {
            return Result<PricedSale>.Fail(invoiceError);
        }

        var invoiceAmount = Apply(invoiceDiscount, afterLineTotal);
        var shares = Share(invoiceAmount, afterLine);

        // 3. Line totals, then 4. VAT contained in them.
        var totals = new decimal[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            totals[i] = afterLine[i] - shares[i];
        }

        var grandTotal = totals.Sum();
        var taxTotal = VatIn(grandTotal, policy.VatRatePercent);
        var taxes = totals.Select(t => VatIn(t, policy.VatRatePercent)).ToArray();
        AbsorbDifference(taxes, taxTotal - taxes.Sum(), totals);

        // 5. Discount limits.
        var linePercents = gross.Select((g, i) => Percent(lineDiscounts[i], g)).ToArray();
        var invoicePercent = Percent(invoiceAmount, afterLineTotal);
        // Compared in taka, not in rounded percentages: the most a cashier may give is the limit applied to the amount,
        // rounded to the paisa. So "10% off ৳999.99" (৳100.00) is within a 10% limit, and ৳100.01 off ৳1,000 is not.
        var needsOverride = lineDiscounts.Where((d, i) => d > MaxAllowed(gross[i], policy)).Any() || invoiceAmount > MaxAllowed(afterLineTotal, policy);

        var priced = lines.Select((line, i) => new PricedLine(
            i, line.VariantId, line.Quantity, line.UnitPrice, gross[i], lineDiscounts[i], shares[i], totals[i], taxes[i],
            decimal.Round(totals[i] / line.Quantity, 4, MidpointRounding.AwayFromZero), linePercents[i])).ToList();

        return Result<PricedSale>.Success(new PricedSale(
            priced, gross.Sum(), lineDiscounts.Sum(), invoiceAmount, invoicePercent, taxTotal, grandTotal, needsOverride));
    }

    /// <summary>Rounds to the paisa, half away from zero (0.005 → 0.01).</summary>
    public static decimal Round(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>The VAT contained in a VAT-inclusive amount.</summary>
    public static decimal VatIn(decimal inclusiveAmount, decimal ratePercent) =>
        ratePercent == 0m ? 0m : Round(inclusiveAmount * ratePercent / (100m + ratePercent));

    private static Error? DiscountError(Discount? discount, decimal applyTo, string prefix)
    {
        if (discount is null || discount.IsNone)
        {
            return null;
        }

        if (discount.Value < 0m)
        {
            return new Error("pricing.discount", $"{prefix}a discount can't be negative.");
        }

        return discount.Kind switch
        {
            DiscountKind.Percent when discount.Value > 100m => new Error("pricing.discount", $"{prefix}a discount can't be more than 100%."),
            DiscountKind.Amount when decimal.Round(discount.Value, 2) != discount.Value => new Error("pricing.discount", $"{prefix}enter the discount in taka and paisa."),
            DiscountKind.Amount when discount.Value > applyTo => new Error("pricing.discount", $"{prefix}the discount (৳{discount.Value:N2}) is more than the amount (৳{applyTo:N2})."),
            _ => null,
        };
    }

    private static decimal Apply(Discount? discount, decimal applyTo) => discount switch
    {
        null => 0m,
        { Kind: DiscountKind.Percent } => Round(applyTo * discount.Value / 100m),
        _ => discount.Value,
    };

    /// <summary>Splits <paramref name="amount"/> across lines in proportion to <paramref name="weights"/>; the shares add up exactly.</summary>
    private static decimal[] Share(decimal amount, decimal[] weights)
    {
        var shares = new decimal[weights.Length];
        var total = weights.Sum();
        if (amount == 0m || total == 0m)
        {
            return shares;
        }

        for (var i = 0; i < weights.Length; i++)
        {
            shares[i] = Round(amount * weights[i] / total);
        }

        AbsorbDifference(shares, amount - shares.Sum(), weights);
        return shares;
    }

    /// <summary>Adds a rounding difference (a few paisa) to the value of the largest line; the first of equals wins.</summary>
    private static void AbsorbDifference(decimal[] values, decimal difference, decimal[] sizes)
    {
        if (difference == 0m)
        {
            return;
        }

        var largest = 0;
        for (var i = 1; i < sizes.Length; i++)
        {
            if (sizes[i] > sizes[largest])
            {
                largest = i;
            }
        }

        values[largest] += difference;
    }

    private static decimal MaxAllowed(decimal applyTo, PricingPolicy policy) => Round(applyTo * policy.MaxDiscountPercent / 100m);

    private static decimal Percent(decimal part, decimal of) => of == 0m ? 0m : decimal.Round(part * 100m / of, 2, MidpointRounding.AwayFromZero);

    private static Result<PricedSale> Fail(string code, string message) => Result<PricedSale>.Fail(code, message);
}

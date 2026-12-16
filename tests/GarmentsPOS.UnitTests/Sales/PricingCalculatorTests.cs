using GarmentsPOS.Application.Features.Sales;

namespace GarmentsPOS.UnitTests.Sales;

/// <summary>Sale money rules (POS-02). Expected figures are worked out by hand in the comments.</summary>
public sealed class PricingCalculatorTests
{
    private static readonly PricingPolicy NoVat = new(VatRatePercent: 0m, MaxDiscountPercent: 10m);
    private static readonly PricingPolicy Vat15 = new(VatRatePercent: 15m, MaxDiscountPercent: 10m);

    private static PricedSale Price(PricingPolicy policy, Discount? invoice, params PricingLine[] lines)
    {
        var result = PricingCalculator.Calculate(lines, invoice, policy);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        return result.Value;
    }

    private static string Refused(PricingPolicy policy, Discount? invoice, params PricingLine[] lines)
    {
        var result = PricingCalculator.Calculate(lines, invoice, policy);
        Assert.True(result.IsFailure);
        return result.Errors[0].Code;
    }

    [Fact]
    public void Without_discounts_or_VAT_the_total_is_quantity_times_price()
    {
        // 2 × 500 + 1 × 300 = 1,300
        var sale = Price(NoVat, null, new PricingLine(1, 2, 500m), new PricingLine(2, 1, 300m));

        Assert.Equal((1300m, 0m, 0m, 0m, 1300m, 3), (sale.Subtotal, sale.LineDiscountTotal, sale.InvoiceDiscount, sale.TaxTotal, sale.GrandTotal, sale.Units));
        Assert.Equal([1000m, 300m], sale.Lines.Select(l => l.LineTotal));
        Assert.False(sale.RequiresDiscountOverride);
    }

    [Fact]
    public void A_percentage_line_discount_rounds_to_the_paisa_half_away_from_zero()
    {
        // 3 × 333.33 = 999.99; 10% = 99.999 → 100.00; line total 899.99; 100 / 999.99 = 10.0001% → shown as 10.00%, within the limit.
        var sale = Price(NoVat, null, new PricingLine(1, 3, 333.33m, Discount.Percent(10m)));

        var line = Assert.Single(sale.Lines);
        Assert.Equal((999.99m, 100.00m, 899.99m, 10.00m), (line.GrossAmount, line.LineDiscount, line.LineTotal, line.LineDiscountPercent));
        Assert.False(sale.RequiresDiscountOverride);
        Assert.Equal(899.99m, sale.GrandTotal);
    }

    [Fact]
    public void An_amount_line_discount_is_taken_off_that_line_only()
    {
        var sale = Price(NoVat, null, new PricingLine(1, 1, 1000m, Discount.Amount(50m)), new PricingLine(2, 1, 400m));

        Assert.Equal([950m, 400m], sale.Lines.Select(l => l.LineTotal));
        Assert.Equal((1400m, 50m, 1350m), (sale.Subtotal, sale.LineDiscountTotal, sale.GrandTotal));
    }

    [Fact]
    public void The_invoice_discount_is_shared_in_proportion_to_each_line()
    {
        // After line discounts: 100, 200, 300 (total 600). ৳100 off → 16.67, 33.33, 50.00 (adds up to 100.00).
        var sale = Price(NoVat, Discount.Amount(100m),
            new PricingLine(1, 1, 100m), new PricingLine(2, 1, 200m), new PricingLine(3, 1, 300m));

        Assert.Equal([16.67m, 33.33m, 50.00m], sale.Lines.Select(l => l.InvoiceDiscountShare));
        Assert.Equal([83.33m, 166.67m, 250.00m], sale.Lines.Select(l => l.LineTotal));
        Assert.Equal((100m, 500m), (sale.InvoiceDiscount, sale.GrandTotal));
    }

    [Fact]
    public void The_paisa_left_by_rounding_go_to_the_largest_line_then_the_first_of_equals()
    {
        // ৳100 over three ৳100 lines: 33.33 × 3 = 99.99; the missing 0.01 goes to the first line.
        var equal = Price(NoVat, Discount.Amount(100m), new PricingLine(1, 1, 100m), new PricingLine(2, 1, 100m), new PricingLine(3, 1, 100m));
        Assert.Equal([33.34m, 33.33m, 33.33m], equal.Lines.Select(l => l.InvoiceDiscountShare));

        // ৳10 over 50, 25, 25: 5.00, 2.50, 2.50 exactly; ৳1 over 1, 1, 2 → 0.25, 0.25, 0.50; ৳0.10 over 1, 1, 1 → largest-first rule.
        var uneven = Price(NoVat, Discount.Amount(0.10m), new PricingLine(1, 1, 1m), new PricingLine(2, 1, 1m), new PricingLine(3, 1, 1m));
        Assert.Equal([0.04m, 0.03m, 0.03m], uneven.Lines.Select(l => l.InvoiceDiscountShare));

        // When a later line is largest, it takes the difference: ৳0.10 over 1, 1, 2 → 0.03, 0.03, 0.05 → 0.11; the largest gives back 0.01 → 0.04.
        var largestLast = Price(NoVat, Discount.Amount(0.10m), new PricingLine(1, 1, 1m), new PricingLine(2, 1, 1m), new PricingLine(3, 1, 2m));
        Assert.Equal([0.03m, 0.03m, 0.04m], largestLast.Lines.Select(l => l.InvoiceDiscountShare));
        Assert.Equal(0.10m, largestLast.Lines.Sum(l => l.InvoiceDiscountShare));
    }

    [Fact]
    public void A_percentage_invoice_discount_applies_to_the_total_after_line_discounts()
    {
        // (1000 − 100) + 400 = 1,300; 5% = 65.
        var sale = Price(NoVat, Discount.Percent(5m), new PricingLine(1, 1, 1000m, Discount.Amount(100m)), new PricingLine(2, 1, 400m));

        Assert.Equal((65m, 5.00m, 1235m), (sale.InvoiceDiscount, sale.InvoiceDiscountPercent, sale.GrandTotal));
        Assert.Equal(165m, sale.DiscountTotal);
    }

    [Fact]
    public void VAT_is_contained_in_the_price()
    {
        // 15% inclusive: 1,150 contains 150 VAT; each 575 line contains 75.
        var sale = Price(Vat15, null, new PricingLine(1, 1, 575m), new PricingLine(2, 1, 575m));

        Assert.Equal((1150m, 150m, 1000m), (sale.GrandTotal, sale.TaxTotal, sale.NetOfTax));
        Assert.Equal([75m, 75m], sale.Lines.Select(l => l.TaxAmount));
    }

    [Fact]
    public void Line_VAT_adds_up_to_the_VAT_on_the_total()
    {
        // 300 × 15/115 = 39.13; per ৳100 line 13.04 × 3 = 39.12, so the first (equal) line takes 13.05.
        var sale = Price(Vat15, null, new PricingLine(1, 1, 100m), new PricingLine(2, 1, 100m), new PricingLine(3, 1, 100m));

        Assert.Equal(39.13m, sale.TaxTotal);
        Assert.Equal([13.05m, 13.04m, 13.04m], sale.Lines.Select(l => l.TaxAmount));
    }

    [Fact]
    public void VAT_is_worked_out_after_the_discounts()
    {
        // 1,000 less 10% invoice discount = 900; VAT 15% inclusive = 117.39.
        var sale = Price(Vat15, Discount.Percent(10m), new PricingLine(1, 2, 500m));

        Assert.Equal((900m, 117.39m), (sale.GrandTotal, sale.TaxTotal));
    }

    [Fact]
    public void The_net_unit_price_is_the_line_total_per_unit_to_four_decimals()
    {
        // ৳100 for 3 units → 33.3333 per unit (refund basis).
        var sale = Price(NoVat, Discount.Amount(50m), new PricingLine(1, 3, 50m));

        Assert.Equal((100m, 33.3333m), (sale.Lines[0].LineTotal, sale.Lines[0].NetUnitPrice));
    }

    [Fact]
    public void A_free_sale_is_possible_and_never_negative()
    {
        var sale = Price(Vat15, Discount.Percent(100m), new PricingLine(1, 2, 499.99m), new PricingLine(2, 1, 0.01m));

        Assert.Equal((0m, 0m), (sale.GrandTotal, sale.TaxTotal));
        Assert.All(sale.Lines, l => Assert.Equal(0m, l.LineTotal));
        Assert.True(sale.RequiresDiscountOverride);
    }

    [Theory]
    [InlineData(10, false)]
    [InlineData(10.01, true)]
    [InlineData(25, true)]
    public void A_line_discount_above_the_limit_needs_a_manager(double percent, bool needsManager)
    {
        var sale = Price(NoVat, null, new PricingLine(1, 1, 1000m, Discount.Percent((decimal)percent)));

        Assert.Equal(needsManager, sale.RequiresDiscountOverride);
    }

    [Fact]
    public void An_invoice_discount_above_the_limit_needs_a_manager_and_the_limit_comes_from_the_policy()
    {
        var line = new PricingLine(1, 1, 1000m);

        Assert.False(Price(NoVat, Discount.Amount(100m), line).RequiresDiscountOverride); // exactly 10%
        Assert.True(Price(NoVat, Discount.Amount(100.01m), line).RequiresDiscountOverride);
        Assert.False(Price(NoVat with { MaxDiscountPercent = 20m }, Discount.Amount(150m), line).RequiresDiscountOverride);
        Assert.True(Price(NoVat with { MaxDiscountPercent = 0m }, Discount.Amount(0.01m), line).RequiresDiscountOverride);
    }

    [Fact]
    public void The_limit_is_checked_in_taka_so_rounding_neither_hides_nor_invents_an_excess()
    {
        // 10% of ৳999.99 rounds to ৳100.00, which is exactly the most allowed: no manager needed.
        Assert.False(Price(NoVat, Discount.Percent(10m), new PricingLine(1, 3, 333.33m)).RequiresDiscountOverride);
        // ৳100.01 off ৳1,000 shows as 10.00% but is a paisa over the ৳100.00 allowed.
        var sale = Price(NoVat, null, new PricingLine(1, 1, 1000m, Discount.Amount(100.01m)));
        Assert.Equal(10.00m, sale.Lines[0].LineDiscountPercent);
        Assert.True(sale.RequiresDiscountOverride);
    }

    [Fact]
    public void Impossible_carts_are_refused()
    {
        Assert.Equal("pricing.empty", Refused(NoVat, null));
        Assert.Equal("pricing.quantity", Refused(NoVat, null, new PricingLine(1, 0, 100m)));
        Assert.Equal("pricing.quantity", Refused(NoVat, null, new PricingLine(1, -2, 100m)));
        Assert.Equal("pricing.quantity", Refused(NoVat, null, new PricingLine(1, PricingCalculator.MaxQuantityPerLine + 1, 1m)));
        Assert.Equal("pricing.price", Refused(NoVat, null, new PricingLine(1, 1, -1m)));
        Assert.Equal("pricing.price", Refused(NoVat, null, new PricingLine(1, 1, 10.005m)));
        Assert.Equal("pricing.too_many", Refused(NoVat, null, Enumerable.Range(1, PricingCalculator.MaxLines + 1).Select(i => new PricingLine(i, 1, 1m)).ToArray()));
    }

    [Fact]
    public void Impossible_discounts_are_refused()
    {
        var line = new PricingLine(1, 2, 100m);

        Assert.Equal("pricing.discount", Refused(NoVat, null, line with { LineDiscount = Discount.Amount(200.01m) }));
        Assert.Equal("pricing.discount", Refused(NoVat, null, line with { LineDiscount = Discount.Percent(100.5m) }));
        Assert.Equal("pricing.discount", Refused(NoVat, null, line with { LineDiscount = Discount.Amount(-5m) }));
        Assert.Equal("pricing.discount", Refused(NoVat, null, line with { LineDiscount = Discount.Amount(1.234m) }));
        Assert.Equal("pricing.discount", Refused(NoVat, Discount.Amount(150.01m), line with { LineDiscount = Discount.Amount(50m) })); // only 150 left
        Assert.Equal("pricing.discount", Refused(NoVat, Discount.Percent(-1m), line));
    }

    [Fact]
    public void A_whole_line_discount_leaves_nothing_of_the_invoice_discount_on_that_line()
    {
        var sale = Price(NoVat, Discount.Amount(10m), new PricingLine(1, 1, 50m, Discount.Percent(100m)), new PricingLine(2, 1, 100m));

        Assert.Equal([0m, 10m], sale.Lines.Select(l => l.InvoiceDiscountShare));
        Assert.Equal([0m, 90m], sale.Lines.Select(l => l.LineTotal));
    }

    [Fact]
    public void Out_of_range_VAT_rates_are_a_programming_error()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PricingCalculator.Calculate([new PricingLine(1, 1, 1m)], null, new PricingPolicy(VatRatePercent: -1m)));
    }

    /// <summary>Whatever the cart, the money always adds up (seeded, so failures are repeatable).</summary>
    [Fact]
    public void Totals_always_add_up_for_random_carts()
    {
        var random = new Random(20261216);
        for (var run = 0; run < 3000; run++)
        {
            var lines = Enumerable.Range(0, random.Next(1, 12)).Select(i =>
            {
                var price = random.Next(0, 500_000) / 100m;
                var quantity = random.Next(1, 25);
                var gross = price * quantity;
                Discount? discount = random.Next(4) switch
                {
                    0 => Discount.Percent(random.Next(0, 10_001) / 100m),
                    1 => Discount.Amount(Math.Round(gross * (decimal)random.NextDouble(), 2, MidpointRounding.ToZero)),
                    _ => null,
                };
                return new PricingLine(i + 1, quantity, price, discount);
            }).ToArray();
            var policy = new PricingPolicy(random.Next(4) == 0 ? 0m : random.Next(0, 2501) / 100m, 10m);
            var afterLines = lines.Sum(l => l.Quantity * l.UnitPrice) - lines.Sum(l => l.LineDiscount is { Kind: DiscountKind.Percent } d
                ? PricingCalculator.Round(l.Quantity * l.UnitPrice * d.Value / 100m) : l.LineDiscount?.Value ?? 0m);
            Discount? invoice = random.Next(3) switch
            {
                0 => Discount.Percent(random.Next(0, 10_001) / 100m),
                1 => Discount.Amount(Math.Round(afterLines * (decimal)random.NextDouble(), 2, MidpointRounding.ToZero)),
                _ => null,
            };

            var sale = Price(policy, invoice, lines);

            Assert.Equal(sale.Subtotal - sale.LineDiscountTotal - sale.InvoiceDiscount, sale.GrandTotal);
            Assert.Equal(sale.GrandTotal, sale.Lines.Sum(l => l.LineTotal));
            Assert.Equal(sale.InvoiceDiscount, sale.Lines.Sum(l => l.InvoiceDiscountShare));
            Assert.Equal(sale.TaxTotal, sale.Lines.Sum(l => l.TaxAmount));
            Assert.Equal(PricingCalculator.VatIn(sale.GrandTotal, policy.VatRatePercent), sale.TaxTotal);
            Assert.All(sale.Lines, l =>
            {
                Assert.True(l.LineTotal >= 0m, $"run {run}: negative line total");
                Assert.True(l.InvoiceDiscountShare >= 0m && l.InvoiceDiscountShare <= l.GrossAmount - l.LineDiscount, $"run {run}: share out of range");
                Assert.True(l.TaxAmount >= 0m && l.TaxAmount <= l.LineTotal, $"run {run}: tax out of range");
                Assert.Equal(decimal.Round(l.LineTotal, 2), l.LineTotal);
            });
        }
    }
}

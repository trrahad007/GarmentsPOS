using GarmentsPOS.Web.Formatting;

namespace GarmentsPOS.UnitTests.Web;

public sealed class MoneyFormatTests
{
    [Theory]
    [InlineData(1250.5, "৳1,250.50")]
    [InlineData(0, "৳0.00")]
    [InlineData(-280, "−৳280.00")]
    [InlineData(-0.01, "−৳0.01")]
    public void Amounts_are_shown_in_taka_with_the_minus_before_the_sign(double amount, string expected) =>
        Assert.Equal(expected, Money.Format((decimal)amount));
}

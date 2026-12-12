using GarmentsPOS.Domain.Catalog;

namespace GarmentsPOS.UnitTests.Catalog;

public sealed class ProductCodesTests
{
    [Theory]
    [InlineData("Navy", "NVY")]
    [InlineData("Black", "BLC")]
    [InlineData("Grey", "GRY")]
    [InlineData("Green", "GRN")]
    [InlineData("Olive", "OLV")]
    [InlineData("Sky Blue", "SKY")]
    [InlineData("Off-White", "OFF")]
    [InlineData("Aqua", "AQU")]
    [InlineData("Ox", "OXX")]
    [InlineData("123", "CLR")]
    public void Colour_codes_are_three_letters(string name, string expected) => Assert.Equal(expected, ProductCodes.ColorCode(name));

    [Theory]
    [InlineData("M", "M")]
    [InlineData("XXL", "XXL")]
    [InlineData("32", "32")]
    [InlineData("Free Size", "FREESIZE")]
    [InlineData("2-3 Y", "23Y")]
    public void Size_codes_keep_letters_and_digits(string name, string expected) => Assert.Equal(expected, ProductCodes.SizeCode(name));

    [Fact]
    public void Skus_follow_the_documented_format() => Assert.Equal("TSH-0012-NVY-M", ProductCodes.Sku("TSH-0012", "Navy", "M"));

    [Theory]
    [InlineData("TSH-0012", true)]
    [InlineData("OXF1", true)]
    [InlineData("A", false)]
    [InlineData("tsh-1", false)]
    [InlineData("-TSH", false)]
    [InlineData("TSH-", false)]
    [InlineData("TS--1", false)]
    [InlineData("TS 1", false)]
    public void Style_codes_are_validated(string code, bool valid) => Assert.Equal(valid, ProductCodes.IsValidStyleCode(code));

    [Fact]
    public void Internal_barcodes_are_valid_ean13_in_the_in_store_range()
    {
        var code = ProductCodes.InternalEan13(42);

        Assert.Equal("2000000000428", code);
        Assert.True(ProductCodes.IsValidEan13(code));
        Assert.True(ProductCodes.IsValidEan13("4006381333931"));
        Assert.False(ProductCodes.IsValidEan13("4006381333932"));
        Assert.NotEqual(ProductCodes.InternalEan13(1), ProductCodes.InternalEan13(2));
    }

    [Theory]
    [InlineData("4006381333931", true)]
    [InlineData("ABC-123", true)]
    [InlineData("abc", false)]
    [InlineData("12 34", false)]
    public void Barcodes_are_validated(string barcode, bool valid) => Assert.Equal(valid, ProductCodes.IsValidBarcode(barcode));
}

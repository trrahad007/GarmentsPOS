using System.Text;

namespace GarmentsPOS.Domain.Catalog;

/// <summary>Rules for style codes, SKUs and barcodes (docs/DATABASE_DESIGN.md §3.2).</summary>
public static class ProductCodes
{
    public const int StyleCodeLength = 30;
    public const int SkuLength = 50;
    public const int BarcodeLength = 50;
    public const decimal MaxPrice = 9_999_999.99m;

    /// <summary>Upper-case letters, digits and single hyphens, 2–30 characters (e.g. TSH-0012).</summary>
    public static bool IsValidStyleCode(string? code) =>
        code is { Length: >= 2 and <= StyleCodeLength }
        && code.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-')
        && code[0] != '-' && code[^1] != '-' && !code.Contains("--", StringComparison.Ordinal);

    public static string NormalizeStyleCode(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant().Replace(' ', '-');

    /// <summary>Letters, digits and hyphens, 4–50 characters.</summary>
    public static bool IsValidBarcode(string? barcode) =>
        barcode is { Length: >= 4 and <= BarcodeLength } && barcode.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>A three-letter colour code: first letter, then consonants, then remaining letters (Grey → GRY, Green → GRN).</summary>
    public static string ColorCode(string colorName)
    {
        ArgumentNullException.ThrowIfNull(colorName);
        var letters = colorName.Where(char.IsAsciiLetter).Select(char.ToUpperInvariant).ToList();
        if (letters.Count == 0)
        {
            return "CLR";
        }

        var code = new StringBuilder().Append(letters[0]);
        var rest = letters.Skip(1).ToList();
        foreach (var c in rest.Where(c => !"AEIOU".Contains(c, StringComparison.Ordinal)))
        {
            if (code.Length == 3) { break; }
            code.Append(c);
        }

        foreach (var c in rest.Where(c => "AEIOU".Contains(c, StringComparison.Ordinal)))
        {
            if (code.Length == 3) { break; }
            code.Append(c);
        }

        return code.ToString().PadRight(3, 'X');
    }

    /// <summary>Size part of a SKU: letters and digits only, upper case, at most 8 characters ("Free Size" → FREESIZE).</summary>
    public static string SizeCode(string sizeName)
    {
        ArgumentNullException.ThrowIfNull(sizeName);
        var code = new string(sizeName.Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        return code.Length == 0 ? "OS" : code[..Math.Min(code.Length, 8)];
    }

    /// <summary>{StyleCode}-{ColourCode}-{SizeCode}, e.g. TSH-0012-NVY-M.</summary>
    public static string Sku(string styleCode, string colorName, string sizeName) =>
        $"{styleCode}-{ColorCode(colorName)}-{SizeCode(sizeName)}";

    /// <summary>
    /// An in-store EAN-13: prefix 200 (GS1 range for internal use) + the variant id in 9 digits + check digit.
    /// Unique per variant by construction.
    /// </summary>
    public static string InternalEan13(int variantId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(variantId);
        var body = "200" + variantId.ToString("D9", System.Globalization.CultureInfo.InvariantCulture);
        return body + Ean13CheckDigit(body);
    }

    /// <summary>True for a 13-digit code whose last digit is the correct EAN-13 check digit.</summary>
    public static bool IsValidEan13(string? code) =>
        code is { Length: 13 } && code.All(char.IsAsciiDigit) && Ean13CheckDigit(code[..12]) == code[12];

    private static char Ean13CheckDigit(string twelveDigits)
    {
        var sum = 0;
        for (var i = 0; i < 12; i++)
        {
            var digit = twelveDigits[i] - '0';
            sum += i % 2 == 0 ? digit : digit * 3;
        }

        return (char)('0' + ((10 - (sum % 10)) % 10));
    }
}

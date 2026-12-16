using System.Net.Mail;

namespace GarmentsPOS.Application.Common.Validation;

/// <summary>Phone and email rules shared by suppliers, customers and employees.</summary>
public static class ContactFormat
{
    public const int PhoneLength = 20;
    public const int EmailLength = 256;

    /// <summary>Digits with optional leading + and separators (space, hyphen, brackets); 6–15 digits.</summary>
    public static bool IsValidPhone(string phone)
    {
        ArgumentNullException.ThrowIfNull(phone);
        var digits = phone.Count(char.IsAsciiDigit);
        return phone.Length <= PhoneLength
            && digits is >= 6 and <= 15
            && phone.Select((c, i) => char.IsAsciiDigit(c) || c is ' ' or '-' or '(' or ')' || (c == '+' && i == 0)).All(ok => ok);
    }

    /// <summary>Trims and collapses repeated spaces; null when empty.</summary>
    public static string? CleanPhone(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : string.Join(' ', value.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// The digits that identify a phone number, for uniqueness and look-ups: separators dropped, and Bangladesh's
    /// country code written the local way, so "+880 1712-345678", "8801712345678" and "01712 345678" are one number.
    /// </summary>
    public static string? PhoneKey(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            return null;
        }

        var digits = new string(phone.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length == 0)
        {
            return null;
        }

        return digits.StartsWith("880", StringComparison.Ordinal) && digits.Length == 13 ? "0" + digits[3..] : digits;
    }

    public static bool IsValidEmail(string email)
    {
        ArgumentNullException.ThrowIfNull(email);
        return email.Length <= EmailLength
            && MailAddress.TryCreate(email, out var parsed)
            && string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase)
            && parsed.Host.Contains('.', StringComparison.Ordinal);
    }
}

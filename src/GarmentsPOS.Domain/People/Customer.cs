using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.Domain.People;

/// <summary>
/// A registered customer. Walk-in sales have no customer and can never leave a due; a registered customer may owe
/// up to their <see cref="CreditLimit"/> (checked at checkout, POS-04).
/// </summary>
public sealed class Customer : AuditableEntity, ISoftDeletable
{
    public required string CustomerCode { get; set; }

    public required string FullName { get; set; }

    /// <summary>The phone number as entered (display).</summary>
    public string? Phone { get; set; }

    /// <summary>The phone's identifying digits (<c>ContactFormat.PhoneKey</c>): unique among current customers, used for look-ups.</summary>
    public string? PhoneKey { get; set; }

    public string? Email { get; set; }

    public string? Address { get; set; }

    /// <summary>Most this customer may owe in total. 0 = cash only.</summary>
    public decimal CreditLimit { get; set; }

    public bool IsActive { get; set; } = true;

    public bool IsDeleted { get; set; }

    public DateTime? DeletedAt { get; set; }

    public string? DeletedById { get; set; }
}

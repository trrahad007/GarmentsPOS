using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.UnitTests.Support;

/// <summary>Stand-in for master data (e.g. a product): audited and soft-deletable.</summary>
internal sealed class TestProduct : AuditableEntity, ISoftDeletable
{
    public required string Name { get; set; }

    public decimal Price { get; set; }

    public TestStatus Status { get; set; }

    public DateTime? AvailableFrom { get; set; }

    public bool IsDeleted { get; set; }

    public DateTime? DeletedAt { get; set; }

    public string? DeletedById { get; set; }
}

/// <summary>Stand-in for a financial record (e.g. a payment): must never be deleted.</summary>
internal sealed class TestPayment : AuditableEntity, IFinancialRecord
{
    public decimal Amount { get; set; }
}

/// <summary>Stand-in for an unaudited entity, to prove that only <see cref="IAuditable"/> types are logged.</summary>
internal sealed class TestNote
{
    public int Id { get; set; }

    public string Text { get; set; } = string.Empty;
}

internal enum TestStatus
{
    Draft,
    Active,
}

using GarmentsPOS.Domain.Finance;

namespace GarmentsPOS.Application.Features.Finance;

/// <summary>What a payment can settle. Sales returns and purchase returns join when they exist.</summary>
public enum AllocationTarget
{
    GoodsReceipt,
    Sale,
}

public sealed record AllocationRequest(AllocationTarget Target, int TargetId, decimal Amount);

/// <summary>
/// A payment to post. The allocations must add up to the amount: every taka paid settles a document (an advance
/// without a document isn't supported yet).
/// </summary>
public sealed record PaymentRequest(
    PaymentDirection Direction,
    int PaymentMethodId,
    decimal Amount,
    IReadOnlyList<AllocationRequest> Allocations,
    string? TransactionReference = null,
    int? CustomerId = null,
    int? SupplierId = null,
    int? CashRegisterSessionId = null,
    string? Notes = null);

public sealed record PostedPayment(int Id, string PaymentNumber);

public sealed record PaymentAllocationView(AllocationTarget Target, int TargetId, string TargetNumber, decimal Amount);

public sealed record PaymentDetails(
    int Id,
    string PaymentNumber,
    PaymentDirection Direction,
    string MethodName,
    bool IsCash,
    decimal Amount,
    DateTime PaidAtLocal,
    string? TransactionReference,
    string? PartyName,
    int? CashRegisterSessionId,
    string? Notes,
    PaymentStatus Status,
    string? ReceivedOrPaidBy,
    DateTime? VoidedAtLocal,
    string? VoidedBy,
    string? VoidReason,
    Guid Version,
    IReadOnlyList<PaymentAllocationView> Allocations);

/// <summary>A document whose cached paid amount doesn't match its posted allocations (should never happen).</summary>
public sealed record PaidAmountMismatch(AllocationTarget Target, int DocumentId, decimal Cached, decimal FromAllocations)
{
    public int GoodsReceiptId => DocumentId;
}

public static class PaymentLimits
{
    public const decimal MaxAmount = 100_000_000m;
    public const int MaxAllocations = 200;
}

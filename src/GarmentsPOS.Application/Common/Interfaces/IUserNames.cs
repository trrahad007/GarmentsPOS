namespace GarmentsPOS.Application.Common.Interfaces;

/// <summary>Display names for user ids recorded on documents and ledger rows (Identity lives in Infrastructure).</summary>
public interface IUserNames
{
    Task<IReadOnlyDictionary<string, string>> GetAsync(IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default);
}

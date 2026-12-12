namespace GarmentsPOS.Domain.Common;

/// <summary>
/// Entities protected against lost updates: <see cref="Version"/> changes on every save, and a save based on an
/// older version fails with a concurrency conflict (shown to the user as "changed by someone else").
/// A Guid token is used instead of SQL Server <c>rowversion</c> so the same model works on every provider.
/// </summary>
public interface IConcurrencyVersioned
{
    Guid Version { get; set; }
}

namespace GarmentsPOS.Domain.Common;

/// <summary>
/// Ledger rows that are written once and never changed or deleted (e.g. stock transactions).
/// The save interceptor refuses updates and deletes; corrections are new, reversing rows.
/// </summary>
public interface IAppendOnly
{
}

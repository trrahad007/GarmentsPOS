using System.Data.Common;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Infrastructure.Numbering;

/// <summary>
/// Concurrency-safe numbering. The counter row is incremented with a single atomic UPDATE, which holds the
/// row lock until the surrounding transaction ends; the value is then read back inside the same transaction.
/// Two tills therefore can never receive the same number. If the caller has no transaction, one is opened.
/// </summary>
public sealed class DocumentNumberGenerator(AppDbContext db, IBusinessCalendar calendar) : IDocumentNumberGenerator
{
    public async Task<string> NextAsync(DocumentType type, CancellationToken cancellationToken = default)
    {
        var year = calendar.Today.Year;

        if (db.Database.CurrentTransaction is not null)
        {
            return DocumentNumberFormat.Format(type, year, await TakeAsync(type, year, cancellationToken).ConfigureAwait(false));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var number = await TakeAsync(type, year, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return DocumentNumberFormat.Format(type, year, number);
    }

    private async Task<long> TakeAsync(DocumentType type, int year, CancellationToken cancellationToken)
    {
        if (await IncrementAsync(type, year, cancellationToken).ConfigureAwait(false) == 0)
        {
            await EnsureRowAsync(type, year, cancellationToken).ConfigureAwait(false);
            if (await IncrementAsync(type, year, cancellationToken).ConfigureAwait(false) == 0)
            {
                throw new InvalidOperationException($"Could not reserve a {type} number for {year}.");
            }
        }

        var next = await db.DocumentSequences
            .Where(s => s.DocumentType == type && s.Year == year)
            .Select(s => s.NextNumber)
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
        return next - 1;
    }

    private Task<int> IncrementAsync(DocumentType type, int year, CancellationToken cancellationToken) =>
        db.DocumentSequences
            .Where(s => s.DocumentType == type && s.Year == year)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextNumber, x => x.NextNumber + 1), cancellationToken);

    /// <summary>
    /// Creates the year's counter row without touching the change tracker (so the caller's pending changes are
    /// not saved early). A concurrent creator may win the race; its unique-index violation is harmless.
    /// </summary>
    private async Task EnsureRowAsync(DocumentType type, int year, CancellationToken cancellationToken)
    {
        var typeName = type.ToString();
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO DocumentSequences (DocumentType, Year, NextNumber) SELECT {typeName}, {year}, 1 WHERE NOT EXISTS (SELECT 1 FROM DocumentSequences WHERE DocumentType = {typeName} AND Year = {year})",
                cancellationToken).ConfigureAwait(false);
        }
        catch (DbException)
        {
            // A concurrent transaction may have created the row first; anything else is a real error.
            if (!await RowExistsAsync(type, year, cancellationToken).ConfigureAwait(false))
            {
                throw;
            }
        }
    }

    private Task<bool> RowExistsAsync(DocumentType type, int year, CancellationToken cancellationToken) =>
        db.DocumentSequences.AnyAsync(s => s.DocumentType == type && s.Year == year, cancellationToken);
}

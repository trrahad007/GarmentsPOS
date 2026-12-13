using System.Text.RegularExpressions;

namespace GarmentsPOS.UnitTests.Architecture;

/// <summary>CLAUDE.md: StockService is the only code that writes StockBalances or StockTransactions.</summary>
public sealed partial class StockWriterTests
{
    [Fact]
    public void Only_the_stock_service_writes_stock()
    {
        var src = Path.Combine(RepositoryRoot(), "src");
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            Path.Combine("GarmentsPOS.Application", "Features", "Inventory", "StockService.cs"),
            Path.Combine("GarmentsPOS.Infrastructure", "Inventory", "StockBalanceRows.cs"),
        };

        var offenders = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => !allowed.Contains(Path.GetRelativePath(src, f)))
            .Where(f => WritesStock(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(src, f))
            .ToList();

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("db.StockBalances.Add(balance);", true)]
    [InlineData("await db.StockBalances\n    .Where(b => b.Id == 1)\n    .ExecuteUpdateAsync(s => s.SetProperty(b => b.QuantityOnHand, 0));", true)]
    [InlineData("INSERT INTO StockTransactions (VariantId) VALUES (1)", true)]
    [InlineData("await db.StockBalances.AnyAsync(b => b.QuantityOnHand > 0);", false)]
    public void The_check_recognises_writes(string code, bool writes) => Assert.Equal(writes, WritesStock(code));

    /// <summary>A direct write through the sets, raw SQL naming the tables, or a bulk update in a file that uses them.</summary>
    private static bool WritesStock(string code) =>
        StockWrite().IsMatch(code) || (StockSet().IsMatch(code) && BulkWrite().IsMatch(code));

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GarmentsPOS.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    // A write through the sets (Add/Update/Remove/Execute*) or raw SQL naming the tables.
    [GeneratedRegex(@"(StockBalances|StockTransactions)\s*\.\s*(Add|AddRange|Update|UpdateRange|Remove|RemoveRange|Attach|ExecuteUpdate|ExecuteDelete)\w*\s*\(|(INSERT\s+INTO|UPDATE|DELETE\s+FROM)\s+\[?Stock(Balances|Transactions)", RegexOptions.IgnoreCase)]
    private static partial Regex StockWrite();

    [GeneratedRegex(@"\.\s*Stock(Balances|Transactions)\b")]
    private static partial Regex StockSet();

    [GeneratedRegex(@"\bExecute(Update|Delete)\w*\s*\(")]
    private static partial Regex BulkWrite();
}

using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GarmentsPOS.UnitTests.Persistence;

/// <summary>
/// Inspects the real SQL Server model (no database connection needed) so mapping mistakes are caught
/// as soon as an entity is added: money precision, string lengths, UTC timestamps, string enums,
/// and migrations that are out of date with the model.
/// </summary>
public sealed class SqlServerModelTests
{
    /// <summary>Columns intentionally stored as nvarchar(max).</summary>
    private static readonly HashSet<string> UnboundedStrings =
    [
        "AuditLog.OldValues",
        "AuditLog.NewValues",
    ];

    [Fact]
    public void Migrations_are_up_to_date_with_the_model()
    {
        using var context = CreateContext();

        Assert.False(
            context.Database.HasPendingModelChanges(),
            "The model has changes that are not in a migration. Run `dotnet ef migrations add <Name>`.");
    }

    [Fact]
    public void Every_decimal_has_explicit_precision()
    {
        var offenders = Properties(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?))
            .Where(p => p.GetPrecision() is null || p.GetScale() is null)
            .Select(Name);

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_string_has_a_maximum_length_unless_explicitly_allowed()
    {
        var offenders = Properties(p => p.ClrType == typeof(string))
            .Where(p => p.GetMaxLength() is null && !UnboundedStrings.Contains(Name(p)) && !IsIdentityFrameworkProperty(p))
            .Select(Name);

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_DateTime_is_datetime2_with_millisecond_precision()
    {
        var offenders = Properties(p => p.ClrType == typeof(DateTime) || p.ClrType == typeof(DateTime?))
            .Where(p => p.GetColumnType() != "datetime2(3)")
            .Select(Name);

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_enum_is_stored_as_a_string()
    {
        var offenders = Properties(p => (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType).IsEnum)
            .Where(p => p.GetProviderClrType() != typeof(string))
            .Select(Name);

        Assert.Empty(offenders);
    }

    private static AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer().Options);

    private static IEnumerable<IProperty> Properties(Func<IProperty, bool> predicate)
    {
        using var context = CreateContext();
        var model = context.GetService<IDesignTimeModel>().Model;
        return model.GetEntityTypes().SelectMany(t => t.GetProperties()).Where(predicate).ToList();
    }

    /// <summary>Columns defined by ASP.NET Core Identity itself (password hash, stamps, claims …) keep Identity's mapping.</summary>
    private static bool IsIdentityFrameworkProperty(IProperty property) =>
        property.PropertyInfo?.DeclaringType?.Namespace?.StartsWith("Microsoft.AspNetCore.Identity", StringComparison.Ordinal) == true;

    private static string Name(IProperty property) => $"{property.DeclaringType.ClrType.Name}.{property.Name}";
}

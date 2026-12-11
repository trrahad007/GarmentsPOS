namespace GarmentsPOS.Infrastructure.Seeding;

/// <summary>Configuration section <c>DevelopmentSeed</c>. Only honoured in the Development environment.</summary>
public sealed class DevelopmentSeedOptions
{
    public const string SectionName = "DevelopmentSeed";

    public bool Enabled { get; set; }

    /// <summary>Shared password for the demo accounts. Development only; documented in the README.</summary>
    public string? Password { get; set; }
}

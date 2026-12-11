using System.Reflection;
using GarmentsPOS.Application;
using GarmentsPOS.Domain;

namespace GarmentsPOS.UnitTests.Architecture;

/// <summary>Checks the compiled assemblies, catching any dependency that slips in through a package or transitive reference.</summary>
public sealed class AssemblyDependencyTests
{
    [Fact]
    public void Domain_assembly_does_not_reference_other_solution_assemblies()
    {
        var references = SolutionReferences(typeof(DomainAssembly).Assembly);

        Assert.Empty(references);
    }

    [Fact]
    public void Application_assembly_does_not_reference_Infrastructure_or_Web()
    {
        var references = SolutionReferences(typeof(DependencyInjection).Assembly);

        Assert.DoesNotContain("GarmentsPOS.Infrastructure", references);
        Assert.DoesNotContain("GarmentsPOS.Web", references);
    }

    private static string[] SolutionReferences(Assembly assembly) =>
        assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(n => n.StartsWith("GarmentsPOS.", StringComparison.Ordinal))
            .ToArray();
}

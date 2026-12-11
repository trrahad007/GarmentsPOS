using System.Xml.Linq;

namespace GarmentsPOS.UnitTests.Architecture;

/// <summary>
/// Enforces the layering rule from docs/PROJECT_ARCHITECTURE.md:
/// Web → Infrastructure → Application → Domain, and Domain depends on nothing.
/// Reads the .csproj files so a forbidden reference fails the build even before any code uses it.
/// </summary>
public sealed class ProjectDependencyTests
{
    private static readonly string SourceRoot = Path.Combine(FindRepositoryRoot(), "src");

    [Fact]
    public void Domain_has_no_project_or_package_references()
    {
        var project = LoadProject("GarmentsPOS.Domain");

        Assert.Empty(ProjectReferences(project));
        Assert.Empty(PackageReferences(project));
    }

    [Fact]
    public void Application_references_only_Domain()
    {
        var project = LoadProject("GarmentsPOS.Application");

        Assert.Equal(["GarmentsPOS.Domain"], ProjectReferences(project));
    }

    [Fact]
    public void Application_does_not_depend_on_AspNetCore()
    {
        var project = LoadProject("GarmentsPOS.Application");

        var frameworkReferences = project.Descendants("FrameworkReference")
            .Select(e => (string?)e.Attribute("Include"));

        Assert.DoesNotContain("Microsoft.AspNetCore.App", frameworkReferences);
    }

    [Fact]
    public void Infrastructure_references_only_Application()
    {
        var project = LoadProject("GarmentsPOS.Infrastructure");

        Assert.Equal(["GarmentsPOS.Application"], ProjectReferences(project));
    }

    [Fact]
    public void Web_references_Application_and_Infrastructure_only()
    {
        var project = LoadProject("GarmentsPOS.Web");

        Assert.Equal(["GarmentsPOS.Application", "GarmentsPOS.Infrastructure"], ProjectReferences(project));
    }

    private static XDocument LoadProject(string name) =>
        XDocument.Load(Path.Combine(SourceRoot, name, $"{name}.csproj"));

    private static string[] ProjectReferences(XDocument project) =>
        project.Descendants("ProjectReference")
            .Select(e => Path.GetFileNameWithoutExtension(
                ((string?)e.Attribute("Include") ?? string.Empty).Replace('\\', '/')))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static string[] PackageReferences(XDocument project) =>
        project.Descendants("PackageReference")
            .Select(e => (string?)e.Attribute("Include") ?? string.Empty)
            .ToArray();

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GarmentsPOS.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new InvalidOperationException("Could not locate GarmentsPOS.slnx above the test output folder.");
    }
}

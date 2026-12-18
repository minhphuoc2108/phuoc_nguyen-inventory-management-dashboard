using System.Xml.Linq;
using System.Reflection;
using InventoryDashboard.Api.Controllers;
using InventoryDashboard.Application.Actions;
using InventoryDashboard.Application.Dashboard;
using InventoryDashboard.Application.Inventory;
using Microsoft.Extensions.Logging;

namespace InventoryDashboard.ArchitectureTests;

public sealed class LayerDependencyTests
{
    private static readonly string BackendDirectory = FindBackendDirectory();

    [Fact]
    public void Projects_reference_only_the_allowed_layers()
    {
        AssertProjectReferences("InventoryDashboard.Domain", []);
        AssertProjectReferences("InventoryDashboard.Application", ["InventoryDashboard.Domain"]);
        AssertProjectReferences(
            "InventoryDashboard.Infrastructure",
            ["InventoryDashboard.Application", "InventoryDashboard.Domain"]);
        AssertProjectReferences(
            "InventoryDashboard.Api",
            ["InventoryDashboard.Application", "InventoryDashboard.Infrastructure"]);
    }

    [Fact]
    public void Domain_and_application_do_not_reference_framework_or_adapter_dependencies()
    {
        AssertNoForbiddenDependencies("InventoryDashboard.Domain");
        AssertNoForbiddenDependencies("InventoryDashboard.Application");
        AssertNoForbiddenProjectReference("InventoryDashboard.Infrastructure", "InventoryDashboard.Api");
    }

    [Fact]
    public void Assembly_references_follow_the_inward_dependency_contract()
    {
        AssertAssemblyReferences("InventoryDashboard.Domain", []);
        AssertAssemblyReferences("InventoryDashboard.Application", ["InventoryDashboard.Domain"]);
        AssertAssemblyReferences(
            "InventoryDashboard.Infrastructure",
            ["InventoryDashboard.Application", "InventoryDashboard.Domain"]);
        AssertAssemblyReferences(
            "InventoryDashboard.Api",
            ["InventoryDashboard.Application", "InventoryDashboard.Infrastructure"]);

        AssertNoAssemblyReference("InventoryDashboard.Domain", "Microsoft.AspNetCore");
        AssertNoAssemblyReference("InventoryDashboard.Domain", "Microsoft.EntityFrameworkCore");
        AssertNoAssemblyReference("InventoryDashboard.Application", "Microsoft.AspNetCore");
        AssertNoAssemblyReference("InventoryDashboard.Application", "Microsoft.EntityFrameworkCore");
        AssertNoAssemblyReference("InventoryDashboard.Application", "Microsoft.Data.Sqlite");
        AssertNoAssemblyReference("InventoryDashboard.Application", "CsvHelper");
        AssertNoAssemblyReference("InventoryDashboard.Infrastructure", "InventoryDashboard.Api");
    }

    [Fact]
    public void Controllers_depend_on_application_services_and_no_cqrs_handler_stack_is_registered()
    {
        var applicationAssembly = typeof(InventoryService).Assembly;
        AssertControllerUsesApplicationServices(typeof(VehiclesController), applicationAssembly);
        AssertControllerUsesApplicationServices(typeof(ActionsController), applicationAssembly);
        AssertControllerUsesApplicationServices(typeof(DashboardController), applicationAssembly);
        Assert.All(
            Assembly.Load("InventoryDashboard.Infrastructure").GetTypes(),
            type => Assert.False(
                type.Name.EndsWith("CommandHandler", StringComparison.Ordinal) ||
                type.Name.EndsWith("QueryHandler", StringComparison.Ordinal),
                $"CQRS handler stack was found in Infrastructure type {type.FullName}."));

        foreach (var projectName in new[]
                 {
                     "InventoryDashboard.Domain",
                     "InventoryDashboard.Application",
                     "InventoryDashboard.Infrastructure",
                     "InventoryDashboard.Api"
                 })
        {
            var project = LoadProject(projectName);
            Assert.DoesNotContain(
                project.Descendants("PackageReference"),
                package => string.Equals(
                    (string?)package.Attribute("Include"),
                    "MediatR",
                    StringComparison.OrdinalIgnoreCase));
        }
    }

    private static void AssertProjectReferences(string projectName, string[] expectedReferences)
    {
        var project = LoadProject(projectName);
        var actualReferences = project
            .Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension((string?)reference.Attribute("Include")))
            .Order()
            .ToArray();

        Assert.Equal(expectedReferences.Order(), actualReferences);
    }

    private static void AssertNoForbiddenDependencies(string projectName)
    {
        var project = LoadProject(projectName);
        var forbiddenPackages = new[]
        {
            "Microsoft.AspNetCore",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.Data.Sqlite",
            "CsvHelper"
        };

        foreach (var package in project.Descendants("PackageReference"))
        {
            var packageName = (string?)package.Attribute("Include") ?? string.Empty;
            Assert.DoesNotContain(forbiddenPackages, forbidden =>
                packageName.StartsWith(forbidden, StringComparison.OrdinalIgnoreCase));
        }

        AssertNoForbiddenProjectReference(projectName, "InventoryDashboard.Api");
        AssertNoForbiddenProjectReference(projectName, "InventoryDashboard.Infrastructure");
    }

    private static void AssertNoForbiddenProjectReference(string projectName, string forbiddenReference)
    {
        var project = LoadProject(projectName);
        var references = project
            .Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension((string?)reference.Attribute("Include")));

        Assert.DoesNotContain(forbiddenReference, references);
    }

    private static void AssertAssemblyReferences(string projectName, string[] expectedReferences)
    {
        var referencedProjects = Assembly.Load(projectName)
            .GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .Where(name => name is not null && name.StartsWith("InventoryDashboard.", StringComparison.Ordinal))
            .Order()
            .ToArray();

        Assert.Equal(expectedReferences.Order(), referencedProjects);
    }

    private static void AssertNoAssemblyReference(string projectName, string forbiddenPrefix)
    {
        var references = Assembly.Load(projectName).GetReferencedAssemblies();
        Assert.DoesNotContain(references, reference =>
            reference.Name?.StartsWith(forbiddenPrefix, StringComparison.OrdinalIgnoreCase) == true);
    }

    private static void AssertControllerUsesApplicationServices(Type controller, Assembly applicationAssembly)
    {
        var constructor = Assert.Single(controller.GetConstructors());
        foreach (var parameter in constructor.GetParameters())
        {
            if (parameter.ParameterType.IsGenericType &&
                parameter.ParameterType.GetGenericTypeDefinition() == typeof(ILogger<>))
            {
                Assert.Same(controller, parameter.ParameterType.GenericTypeArguments[0]);
                continue;
            }

            Assert.Same(applicationAssembly, parameter.ParameterType.Assembly);
        }
    }

    private static XElement LoadProject(string projectName)
    {
        var path = Path.Combine(
            BackendDirectory,
            "src",
            projectName,
            $"{projectName}.csproj");

        return XElement.Load(path);
    }

    private static string FindBackendDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "InventoryDashboard.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate backend/InventoryDashboard.sln.");
    }
}

using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Api.Controllers;
using Domain.SeedWork;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using NetArchTest.Rules;
using SharedKernel.Results;
using Xunit;

namespace Api.IntegrationTests;

public sealed class ArchitectureTests
{
    private static readonly string[] ForbiddenApplicationDependencies =
    {
        "EntityFramework", "Microsoft.EntityFrameworkCore",
        "Microsoft.AspNet", "Microsoft.AspNetCore", "Microsoft.Extensions.Identity",
        "StackExchange.Redis", "Microsoft.Extensions.Caching.StackExchangeRedis", "ServiceStack.Redis", "NRedisStack",
        "Microsoft.IdentityModel", "System.IdentityModel", "Mapster", "MapsterMapper"
    };

    [Theory]
    [InlineData("SharedKernel")]
    [InlineData("Domain", "SharedKernel")]
    [InlineData("Application", "Domain")]
    public void Inner_projects_reference_only_their_allowed_projects(string project, params string[] allowed)
    {
        var root = FindSourceRoot();
        var projectFile = Path.Combine(root, project, project + ".csproj");
        var xml = XDocument.Load(projectFile);
        var references = xml.Descendants("ProjectReference")
            .Select(reference => Path.GetFullPath(reference.Attribute("Include")!.Value.Replace('\\', '/'),
                Path.GetDirectoryName(projectFile)!))
            .OrderBy(path => path, StringComparer.Ordinal);
        var expected = allowed.Select(name => Path.Combine(root, name, name + ".csproj"))
            .OrderBy(path => path, StringComparer.Ordinal);

        Assert.Equal(expected, references);
        if (project is "SharedKernel" or "Domain")
        {
            Assert.Empty(xml.Descendants("PackageReference"));
            Assert.Empty(xml.Descendants("FrameworkReference"));
            Assert.Empty(xml.Descendants("Reference"));
        }
    }

    [Fact]
    public void Domain_and_SharedKernel_use_only_inner_and_base_class_library_assemblies()
    {
        AssertOnlyBaseClassLibraryReferences(typeof(FluentResult).Assembly);
        AssertOnlyBaseClassLibraryReferences(typeof(IDomainEvent).Assembly, "SharedKernel");
    }

    [Fact]
    public void Application_does_not_reference_outer_assemblies()
    {
        var references = typeof(Application.DependencyInjection).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(references, reference => reference.Name is "Api" or "Infrastructure");
    }

    [Fact]
    public void Production_assemblies_and_package_declarations_do_not_reference_MediatR()
    {
        Assembly[] assemblies =
        [
            typeof(BaseController).Assembly, typeof(ApplicationDbContext).Assembly,
            typeof(Application.DependencyInjection).Assembly, typeof(IDomainEvent).Assembly, typeof(FluentResult).Assembly
        ];
        Assert.DoesNotContain(assemblies.SelectMany(assembly => assembly.GetReferencedAssemblies()),
            reference => IsMediatR(reference.Name));

        var root = FindSourceRoot();
        var projects = Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Append(Path.Combine(root, "..", "Directory.Packages.props"));
        foreach (var project in projects)
        {
            var dependencies = XDocument.Load(project).Descendants()
                .Where(item => item.Name.LocalName is "PackageReference" or "PackageVersion" or "Reference")
                .SelectMany(item => item.Attributes().Where(attribute => attribute.Name.LocalName is "Include" or "Update"));
            Assert.DoesNotContain(dependencies, attribute => IsMediatR(attribute.Value));
        }
    }

    private static bool IsMediatR(string? name) =>
        name?.Split(',', 2)[0].Trim() is { } reference &&
        (reference.Equals("MediatR", StringComparison.OrdinalIgnoreCase) ||
         reference.StartsWith("MediatR.", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Controllers_do_not_depend_on_Entity_Framework_or_the_application_DbContext()
    {
        var result = Types.InAssembly(typeof(BaseController).Assembly).That()
            .ResideInNamespaceStartingWith("Api.Controllers").Or().Inherit(typeof(ControllerBase)).ShouldNot()
            .HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Infrastructure.Persistence.ApplicationDbContext")
            .GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>()));
    }

    [Fact]
    public void Application_does_not_reference_persistence_web_or_token_implementations()
    {
        var assembly = typeof(Application.DependencyInjection).Assembly;
        var references = assembly.GetReferencedAssemblies().Select(reference => reference.Name!);
        Assert.All(references, AssertAllowedApplicationDependency);
    }

    [Fact]
    public void Application_does_not_declare_persistence_web_or_token_implementation_references()
    {
        var project = XDocument.Load(Path.Combine(FindSourceRoot(), "Application", "Application.csproj"));
        var references = project.Descendants()
            .Where(item => item.Name.LocalName is "PackageReference" or "FrameworkReference" or "Reference")
            .Select(item => item.Attribute("Include")?.Value)
            .OfType<string>();
        Assert.All(references, AssertAllowedApplicationDependency);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Controllers_and_filters_do_not_depend_on_Infrastructure(bool controllers)
    {
        var api = Types.InAssembly(typeof(BaseController).Assembly).That();
        var types = controllers
            ? api.ResideInNamespaceStartingWith("Api.Controllers").Or().Inherit(typeof(ControllerBase))
            : api.ResideInNamespaceStartingWith("Api.Filters").Or().ImplementInterface(typeof(IFilterMetadata));
        var result = types.ShouldNot().HaveDependencyOn("Infrastructure").GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>()));
    }

    [Fact]
    public void Production_source_does_not_use_handwritten_sql_queries()
    {
        var root = FindSourceRoot();
        var queryApis = new Regex(
            @"\b(?:FromSql(?:Raw|Interpolated)?|SqlQuery(?:Raw)?|ExecuteSql(?:Raw|Interpolated)?(?:Async)?|GetDbConnection|CreateCommand|SqlConnection|SqlCommand|Dapper)\b");
        var sqlStatements = new Regex(
            """"(?i)"{1,}\s*(?:SELECT\s+\S|INSERT\s+INTO\b|UPDATE\s+\S+\s+SET\b|DELETE\s+FROM\b|MERGE\s+INTO\b)"""");
        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var path = Path.GetRelativePath(root, file);
            if (path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or "Migrations"))
                continue;

            var source = File.ReadAllText(file);
            if (queryApis.IsMatch(source) || sqlStatements.IsMatch(source))
                violations.Add(path);
        }

        Assert.Empty(violations);
    }

    private static void AssertAllowedApplicationDependency(string reference)
    {
        var name = reference.Split(',', 2)[0].Trim();
        Assert.False(ForbiddenApplicationDependencies.Any(prefix =>
                name.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase)),
            $"Application references {reference}.");
    }

    private static void AssertOnlyBaseClassLibraryReferences(Assembly assembly, params string[] allowed)
    {
        Assert.All(assembly.GetReferencedAssemblies(), reference =>
        {
            var name = reference.Name!;
            Assert.True(name is "System" or "netstandard" || name.StartsWith("System.", StringComparison.Ordinal) ||
                        allowed.Contains(name), $"{assembly.GetName().Name} references {name}.");
        });
    }

    private static string FindSourceRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null;
             directory = directory.Parent)
        {
            var source = Path.Combine(directory.FullName, "src");
            if (File.Exists(Path.Combine(source, "Domain", "Domain.csproj")))
                return source;
        }

        throw new DirectoryNotFoundException("Could not locate the solution source directory.");
    }
}

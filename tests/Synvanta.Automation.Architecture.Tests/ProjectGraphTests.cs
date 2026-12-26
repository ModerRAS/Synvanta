using System.Xml.Linq;
using Synvanta.Automation.TestSupport;

namespace Synvanta.Automation.Architecture.Tests;

public sealed class ProjectGraphTests
{
    private static readonly string[] ProductionProjects =
    [
        "Synvanta.Automation.Contracts",
        "Synvanta.Automation.Core",
        "Synvanta.Automation.FakeAdapter",
        "Synvanta.Automation.Host",
        "Synvanta.Automation.Persistence.Sqlite",
        "Synvanta.Automation.Runtime",
        "Synvanta.Automation.Simulation",
    ];

    private static readonly Dictionary<string, string[]> ExpectedProductionReferences = new(StringComparer.Ordinal)
    {
        ["Synvanta.Automation.Contracts"] = [],
        ["Synvanta.Automation.Core"] = ["Synvanta.Automation.Contracts"],
        ["Synvanta.Automation.Runtime"] = ["Synvanta.Automation.Contracts", "Synvanta.Automation.Core"],
        ["Synvanta.Automation.Persistence.Sqlite"] = ["Synvanta.Automation.Contracts"],
        ["Synvanta.Automation.FakeAdapter"] = ["Synvanta.Automation.Contracts"],
        ["Synvanta.Automation.Simulation"] = ["Synvanta.Automation.Contracts"],
        ["Synvanta.Automation.Host"] =
        [
            "Synvanta.Automation.Contracts",
            "Synvanta.Automation.Core",
            "Synvanta.Automation.Runtime",
            "Synvanta.Automation.Persistence.Sqlite",
            "Synvanta.Automation.FakeAdapter",
            "Synvanta.Automation.Simulation",
        ],
    };

    private static readonly Dictionary<string, string[]> ExpectedPackages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Synvanta.Automation.Contracts"] = [],
        ["Synvanta.Automation.Core"] = [],
        ["Synvanta.Automation.Runtime"] =
        [
            "Microsoft.Extensions.Hosting.Abstractions",
            "Microsoft.Extensions.DependencyInjection.Abstractions",
            "Microsoft.Extensions.Logging.Abstractions",
            "Microsoft.Extensions.Options",
        ],
        ["Synvanta.Automation.Persistence.Sqlite"] = ["Microsoft.Data.Sqlite"],
        ["Synvanta.Automation.FakeAdapter"] = [],
        ["Synvanta.Automation.Simulation"] = [],
        ["Synvanta.Automation.Host"] =
        [
            "Microsoft.Extensions.Hosting",
            "Microsoft.Extensions.Configuration.Binder",
            "Microsoft.Extensions.Configuration.Json",
            "Microsoft.Extensions.Configuration.EnvironmentVariables",
            "Microsoft.Extensions.Configuration.CommandLine",
            "Microsoft.Extensions.Options.ConfigurationExtensions",
            "Microsoft.Extensions.Logging.Console",
            "Microsoft.Extensions.Logging.Configuration",
        ],
        ["Synvanta.Automation.Architecture.Tests"] =
        [
            "xunit.v3",
        ],
        ["Synvanta.Automation.Integration.Tests"] =
        [
            "xunit.v3",
            "FsCheck",
            "FsCheck.Xunit.v3",
        ],
        ["Synvanta.Automation.Core.Tests"] =
        [
            "xunit.v3",
            "FsCheck",
            "FsCheck.Xunit.v3",
        ],
        ["Synvanta.Automation.Persistence.Tests"] =
        [
            "xunit.v3",
        ],
        ["CrashTestHost"] = [],
    };

    [Fact]
    public void Solution_and_folders_contain_the_expected_projects()
    {
        var root = RepositoryRoot.Find();
        var projects = EnumerateProjectFiles(root)
            .Select(file => Normalize(Path.GetRelativePath(root, file)))
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] testProjects =
        [
            "Synvanta.Automation.Architecture.Tests",
            "Synvanta.Automation.Core.Tests",
            "Synvanta.Automation.Integration.Tests",
            "Synvanta.Automation.Persistence.Tests",
        ];
        var expected = ProductionProjects.Concat(testProjects)
            .Select(name => $"{(ProductionProjects.Contains(name) ? "src" : "tests")}/{name}/{name}.csproj")
            .Concat(["tests/Tools/CrashTestHost/CrashTestHost.csproj"])
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(expected.SequenceEqual(projects), $"Unexpected project inventory. Expected [{string.Join(", ", expected)}], actual [{string.Join(", ", projects)}].");

        var solution = File.ReadAllText(Path.Combine(root, "Synvanta.Automation.slnx")).Replace('\\', '/');
        foreach (var project in expected)
        {
            Assert.True(solution.Contains(project, StringComparison.Ordinal), $"Solution is missing project '{project}'.");
        }
    }

    [Fact]
    public void Production_project_references_match_the_approved_graph()
    {
        var root = RepositoryRoot.Find();
        var actualProjects = EnumerateProjectFiles(Path.Combine(root, "src"))
            .Select(Path.GetFileNameWithoutExtension)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.True(ProductionProjects.Order(StringComparer.Ordinal).SequenceEqual(actualProjects),
            $"Unexpected production projects. Expected [{string.Join(", ", ProductionProjects)}], actual [{string.Join(", ", actualProjects)}].");

        foreach (var (project, expectedReferences) in ExpectedProductionReferences)
        {
            var projectFile = EnumerateProjectFiles(Path.Combine(root, "src")).Single(file => Path.GetFileNameWithoutExtension(file) == project);
            var actualReferences = ReadProjectReferences(projectFile);
            Assert.True(expectedReferences.Order(StringComparer.Ordinal).SequenceEqual(actualReferences),
                $"{project} has an illegal ProjectReference set. Expected [{string.Join(", ", expectedReferences)}], actual [{string.Join(", ", actualReferences)}].");
        }
    }

    [Fact]
    public void Host_is_the_only_executable_production_project()
    {
        var root = RepositoryRoot.Find();
        foreach (var project in ProductionProjects)
        {
            var projectFile = EnumerateProjectFiles(Path.Combine(root, "src")).Single(file => Path.GetFileNameWithoutExtension(file) == project);
            var outputType = XDocument.Load(projectFile).Descendants().FirstOrDefault(element => element.Name.LocalName == "OutputType")?.Value ?? "Library";
            var isHost = project == "Synvanta.Automation.Host";
            Assert.True(isHost ? outputType == "Exe" : outputType == "Library",
                $"{project} has OutputType '{outputType}' but was expected to be {(isHost ? "Exe" : "Library")}.");
        }
    }

    [Fact]
    public void Package_references_are_explicit_and_limited_to_the_approved_stack()
    {
        var root = RepositoryRoot.Find();
        var allProjects = EnumerateProjectFiles(root).ToDictionary(file => Path.GetFileNameWithoutExtension(file)!, StringComparer.Ordinal);
        foreach (var (project, expectedPackages) in ExpectedPackages)
        {
            Assert.True(allProjects.TryGetValue(project, out var projectFile), $"Project '{project}' was not found.");
            var actualPackages = ReadPackageReferences(projectFile!);
            Assert.True(expectedPackages.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(actualPackages, StringComparer.OrdinalIgnoreCase),
                $"{project} has an unexpected PackageReference set. Expected [{string.Join(", ", expectedPackages)}], actual [{string.Join(", ", actualPackages)}].");
        }
    }

    private static IEnumerable<string> EnumerateProjectFiles(string root)
    {
        return Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(file));
    }

    private static bool IsBuildOutput(string path)
    {
        var parts = path.Replace('\\', '/').Split('/');
        return parts.Contains("bin", StringComparer.OrdinalIgnoreCase) || parts.Contains("obj", StringComparer.OrdinalIgnoreCase);
    }

    private static string Normalize(string value) => value.Replace('\\', '/');

    private static string[] ReadProjectReferences(string projectFile)
    {
        return XDocument.Load(projectFile)
            .Descendants()
            .Where(element => element.Name.LocalName == "ProjectReference")
            .Select(element => (string?)element.Attribute("Include"))
            .Where(include => !string.IsNullOrWhiteSpace(include))
            .Select(include => Path.GetFileNameWithoutExtension(include!.Replace('\\', Path.DirectorySeparatorChar)))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static string[] ReadPackageReferences(string projectFile)
    {
        return XDocument.Load(projectFile)
            .Descendants()
            .Where(element => element.Name.LocalName == "PackageReference")
            .Select(element => (string?)element.Attribute("Include"))
            .Where(include => !string.IsNullOrWhiteSpace(include))
            .Select(include => include!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}

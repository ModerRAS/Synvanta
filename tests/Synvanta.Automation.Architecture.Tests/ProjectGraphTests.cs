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
        var expectedEngine = ProductionProjects.Concat(testProjects)
            .Select(name => $"{(ProductionProjects.Contains(name) ? "src" : "tests")}/{name}/{name}.csproj")
            .Concat(["tests/Tools/CrashTestHost/CrashTestHost.csproj"])
            .Order(StringComparer.Ordinal)
            .ToArray();
        var gameProjects = projects.Where(IsGameProject).ToArray();
        foreach (var gameProject in gameProjects)
        {
            Assert.True(IsValidGameProjectPath(gameProject),
                $"Game project '{gameProject}' must match game/<game-id>/<src|tests>/<project>/<project>.csproj.");
        }

        var expected = expectedEngine.Concat(gameProjects).Order(StringComparer.Ordinal).ToArray();
        Assert.True(expected.SequenceEqual(projects), $"Unexpected project inventory. Expected [{string.Join(", ", expected)}], actual [{string.Join(", ", projects)}].");

        var solution = File.ReadAllText(Path.Combine(root, "Synvanta.Automation.slnx")).Replace('\\', '/');
        foreach (var project in expectedEngine)
        {
            Assert.True(solution.Contains(project, StringComparison.Ordinal), $"Solution is missing project '{project}'.");
        }

        foreach (var project in gameProjects)
        {
            Assert.False(solution.Contains(project, StringComparison.Ordinal),
                $"Game project '{project}' must stay out of the engine solution; use its game-specific solution.");
        }

        foreach (var gameId in gameProjects.Select(GameIdOf).Distinct(StringComparer.Ordinal))
        {
            var gameDirectory = Path.Combine(root, "game", gameId);
            var gameSolutions = Directory.EnumerateFiles(gameDirectory, "*.slnx", SearchOption.AllDirectories)
                .Where(file => !IsBuildOutput(file))
                .ToArray();
            Assert.NotEmpty(gameSolutions);
            foreach (var project in gameProjects.Where(project => GameIdOf(project) == gameId))
            {
                var projectRelativeToGame = project[($"game/{gameId}/").Length..];
                Assert.Contains(gameSolutions, file =>
                    File.ReadAllText(file).Replace('\\', '/').Contains(projectRelativeToGame, StringComparison.Ordinal));
            }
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

    [Fact]
    public void Game_projects_reference_only_contracts_host_and_same_game_projects()
    {
        var root = RepositoryRoot.Find();
        var projects = EnumerateProjectFiles(root)
            .Select(file => Normalize(Path.GetRelativePath(root, file)))
            .ToArray();
        var gameProjects = projects.Where(IsGameProject).ToArray();
        var gameProjectNames = gameProjects.Select(path => Path.GetFileNameWithoutExtension(path)!).ToHashSet(StringComparer.Ordinal);

        foreach (var gameProject in gameProjects)
        {
            var gameId = GameIdOf(gameProject);
            var siblingNames = gameProjects
                .Where(project => GameIdOf(project) == gameId)
                .Select(path => Path.GetFileNameWithoutExtension(path)!)
                .ToHashSet(StringComparer.Ordinal);
            var references = ReadProjectReferences(Path.Combine(root, gameProject));
            foreach (var reference in references)
            {
                var allowed = (reference is "Synvanta.Automation.Contracts" or "Synvanta.Automation.Host")
                    || siblingNames.Contains(reference);
                Assert.True(allowed, $"{gameProject} has a disallowed ProjectReference '{reference}'.");
            }
        }

        foreach (var project in projects.Except(gameProjects, StringComparer.Ordinal))
        {
            var references = ReadProjectReferences(Path.Combine(root, project));
            foreach (var reference in references)
            {
                Assert.False(gameProjectNames.Contains(reference),
                    $"Engine/Fake/test project '{project}' must not reference game project '{reference}'.");
            }
        }
    }

    [Fact]
    public void Game_projects_have_an_explicit_limited_package_set()
    {
        var root = RepositoryRoot.Find();
        var gameProjects = EnumerateProjectFiles(root)
            .Select(file => Normalize(Path.GetRelativePath(root, file)))
            .Where(IsGameProject)
            .ToArray();
        foreach (var gameProject in gameProjects)
        {
            Assert.True(IsValidGameProjectPath(gameProject));
            var parts = gameProject.Split('/');
            // MyGardenWorld.Host is the only game project allowed a package: it uses the
            // System.Security.Cryptography.ProtectedData package for DPAPI (CurrentUser)
            // credential files. Direct crypt32 P/Invoke fails in this environment, so the
            // package is required; every other game project stays package-free.
            string[] expected = parts[2] == "tests"
                ? ["xunit.v3"]
                : gameProject.EndsWith("src/MyGardenWorld.Host/MyGardenWorld.Host.csproj", StringComparison.Ordinal)
                    ? ["System.Security.Cryptography.ProtectedData"]
                    : [];
            var actual = ReadPackageReferences(Path.Combine(root, gameProject));
            Assert.True(expected.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(actual, StringComparer.OrdinalIgnoreCase),
                $"{gameProject} has an unexpected PackageReference set. Expected [{string.Join(", ", expected)}], actual [{string.Join(", ", actual)}].");
        }
    }

    private static bool IsGameProject(string normalizedRelativePath) =>
        normalizedRelativePath.StartsWith("game/", StringComparison.Ordinal);

    private static bool IsValidGameProjectPath(string normalizedRelativePath)
    {
        var parts = normalizedRelativePath.Split('/');
        return parts.Length == 5
            && parts[0] == "game"
            && !string.IsNullOrWhiteSpace(parts[1])
            && parts[2] is "src" or "tests"
            && !string.IsNullOrWhiteSpace(parts[3])
            && string.Equals(parts[3], Path.GetFileNameWithoutExtension(parts[4]), StringComparison.Ordinal);
    }

    private static string GameIdOf(string normalizedRelativePath) => normalizedRelativePath.Split('/')[1];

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

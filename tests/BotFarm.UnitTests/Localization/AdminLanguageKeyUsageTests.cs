using BotFarm.TestKit;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BotFarm.UnitTests.Localization;

/// <summary>
/// Reads the repository's sources and checks that every admin UI text they ask a localizer for by a literal key is
/// defined in the English file of the translation set that localizer reads.
/// </summary>
/// <remarks>
/// A localizer reads the set named after the project of its type argument. A component's markup and code-behind are
/// read together, so a localizer injected in one covers the keys read in the other. Keys built at run time are not
/// checked.
/// </remarks>
[TestFixture]
public partial class AdminLanguageKeyUsageTests
{
    private const string DefaultCulture = "en-US";

    private static readonly string[] SourceExtensions = [".cs", ".razor", ".cshtml"];

    [Test]
    public void EveryLiteralKeyReadInTheSources_IsDefinedInItsSet()
    {
        var root = RepositoryRoot.Find();
        var projects = Directory.GetDirectories(root)
            .Where(folder => File.Exists(Path.Combine(folder, Path.GetFileName(folder) + ".csproj")))
            .ToDictionary(folder => Path.GetFileName(folder), SourceFiles);
        var typeProjects = projects
            .SelectMany(project => project.Value.SelectMany(DeclaredTypes).Select(type => (Type: type, Project: project.Key)))
            .ToLookup(pair => pair.Type, pair => pair.Project);
        var sets = projects.Keys.ToDictionary(project => project, project => ReadKeys(root, project));
        var checkedKeys = 0;
        var problems = new List<string>();

        foreach (var unit in projects.Values.SelectMany(files => files).GroupBy(UnitOf))
        {
            var texts = unit.ToDictionary(file => file, File.ReadAllText);
            var localizers = texts.Values
                .SelectMany(text => LocalizerDeclaration().Matches(text))
                .GroupBy(match => match.Groups["name"].Value)
                .ToDictionary(group => group.Key, group => group.Select(match => match.Groups["type"].Value).Distinct().ToList());

            foreach (var (file, text) in texts)
            {
                foreach (Match read in LiteralKeyRead().Matches(text))
                {
                    if (!localizers.TryGetValue(read.Groups["name"].Value, out var types))
                    {
                        continue;
                    }

                    var key = read.Groups["key"].Value;
                    var where = $"{Path.GetRelativePath(root, file)}: '{key}'";
                    var owners = types.SelectMany(type => typeProjects[type]).Distinct().ToList();
                    checkedKeys++;
                    if (owners.Count != 1)
                    {
                        problems.Add($"{where} is read through {string.Join("/", types)}, declared in {owners.Count} projects.");
                    }
                    else if (!sets[owners[0]].Contains(key))
                    {
                        problems.Add($"{where} is not in the {owners[0]} set.");
                    }
                }
            }
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(checkedKeys, Is.GreaterThan(0), "No localizer reads were found in the sources.");
            Assert.That(problems, Is.Empty, string.Join(Environment.NewLine, problems));
        }
    }

    /// <summary>
    /// The source files of the project in <paramref name="projectFolder"/>, without its build output.
    /// </summary>
    private static List<string> SourceFiles(string projectFolder) =>
        Directory.EnumerateFiles(projectFolder, "*", SearchOption.AllDirectories)
            .Where(file => SourceExtensions.Contains(Path.GetExtension(file)))
            .Where(file => !Path.GetRelativePath(projectFolder, file).Split(Path.DirectorySeparatorChar)
                .Any(part => part is "bin" or "obj"))
            .ToList();

    /// <summary>
    /// The names of the types <paramref name="file"/> declares: a component is named after its file.
    /// </summary>
    private static IEnumerable<string> DeclaredTypes(string file) =>
        Path.GetExtension(file) == ".razor"
            ? [Path.GetFileNameWithoutExtension(file)]
            : TypeDeclaration().Matches(File.ReadAllText(file)).Select(match => match.Groups["type"].Value);

    /// <summary>
    /// The markup file and its code-behind share a unit: the file's path up to the first dot of its name.
    /// </summary>
    private static string UnitOf(string file) =>
        Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileName(file).Split('.')[0]);

    /// <summary>
    /// The keys of the English file of the admin translation set of <paramref name="project"/>, or none when the
    /// project has no such set.
    /// </summary>
    private static HashSet<string> ReadKeys(string root, string project)
    {
        var file = Path.Combine(root, project, "AdminLanguages", project, $"{DefaultCulture}.json");
        if (!File.Exists(file))
        {
            return [];
        }

        // StreamReader detects and skips a UTF-8 BOM.
        using var reader = new StreamReader(file);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd())!.Keys.ToHashSet();
    }

    [GeneratedRegex(@"IStringLocalizer<(?:\w+\.)*(?<type>\w+)>\s+(?<name>\w+)")]
    private static partial Regex LocalizerDeclaration();

    [GeneratedRegex(@"\b(?<name>\w+)\[\s*""(?<key>[^""]+)""")]
    private static partial Regex LiteralKeyRead();

    [GeneratedRegex(@"\b(?:class|record|struct|interface)\s+(?<type>\w+)")]
    private static partial Regex TypeDeclaration();
}

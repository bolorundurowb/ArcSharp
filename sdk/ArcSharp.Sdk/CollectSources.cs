using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Exceptions;
using Microsoft.Build.Framework;

namespace ArcSharp.Sdk;

public sealed class CollectSources : Microsoft.Build.Utilities.Task
{
    [Required] public string Application { get; set; } = "";
    [Required] public string Configuration { get; set; } = "";
    public string TargetFramework { get; set; } = "";
    public ITaskItem[] PackageReferences { get; set; } = [];
    public string AssetsFile { get; set; } = "";
    public ITaskItem[] Sources { get; set; } = [];
    public ITaskItem[] References { get; set; } = [];
    [Output] public string[] Files { get; private set; } = [];
    [Output] public string[] Projects { get; private set; } = [];
    [Output] public string[] Arguments { get; private set; } = [];

    private static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly HashSet<string> _visiting = new(Paths);
    private readonly HashSet<string> _visited = new(Paths);
    private readonly List<(string Project, string[] Sources)> _libraries = [];

    public override bool Execute()
    {
        if (References.Length > 0)
        {
            var properties = new Dictionary<string, string>(BuildEngine6.GetGlobalProperties(), StringComparer.OrdinalIgnoreCase)
            {
                ["Configuration"] = Configuration
            };
            using var projects = new ProjectCollection(properties);
            _visiting.Add(Application);
            try
            {
                foreach (var path in References.Select(r => r.GetMetadata("FullPath")).Order(StringComparer.Ordinal))
                {
                    if (!Visit(projects, path))
                    {
                        return false;
                    }
                }
            }
            catch (InvalidProjectFileException ex)
            {
                Log.LogErrorFromException(ex);
                return false;
            }
        }

        var applicationSources = new List<string>();
        var packageSources = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var packageLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Sources)
        {
            var fullPath = item.GetMetadata("FullPath");
            var packageId = item.GetMetadata("NuGetPackageId");
            if (string.IsNullOrEmpty(packageId))
            {
                applicationSources.Add(fullPath);
                continue;
            }

            var packageVersion = item.GetMetadata("NuGetPackageVersion");
            var label = string.IsNullOrEmpty(packageVersion) ? packageId : $"{packageId}/{packageVersion}";
            if (!packageSources.TryGetValue(packageId, out var list))
            {
                list = [];
                packageSources[packageId] = list;
                packageLabels[packageId] = label;
            }

            list.Add(fullPath);
        }

        if (!CollectPackages(packageSources, packageLabels, out var orderedPackages))
        {
            return false;
        }

        var files = new List<string>();
        var seen = new HashSet<string>(Paths);
        var arguments = new List<string>();
        var libraryFiles = _libraries.SelectMany(group => group.Sources).ToHashSet(Paths);
        // A library below the application would otherwise contribute excluded files
        // and generated obj sources through the application's recursive glob.
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var root = Path.GetDirectoryName(Application) + Path.DirectorySeparatorChar;
        var nested = _libraries.Select(group => Path.GetDirectoryName(group.Project) + Path.DirectorySeparatorChar)
            .Where(dir => dir.Length > root.Length && dir.StartsWith(root, comparison)).ToArray();
        foreach (var path in applicationSources.Order(StringComparer.Ordinal))
        {
            if (!libraryFiles.Contains(path) && !nested.Any(dir => path.StartsWith(dir, comparison)) && seen.Add(path))
            {
                files.Add(path);
                arguments.Add(path);
            }
        }

        foreach (var (label, sources) in orderedPackages)
        {
            arguments.Add("--origin");
            arguments.Add(label);
            foreach (var path in sources)
            {
                if (seen.Add(path))
                {
                    files.Add(path);
                    arguments.Add(path);
                }
            }
        }

        foreach (var (project, sources) in _libraries)
        {
            var name = Path.GetFileNameWithoutExtension(project);
            arguments.Add("--origin");
            arguments.Add(name);
            foreach (var path in sources)
            {
                if (seen.Add(path))
                {
                    files.Add(path);
                    arguments.Add(path);
                }
            }
        }

        Files = files.ToArray();
        Projects = _libraries.Select(group => group.Project).ToArray();
        Arguments = arguments.ToArray();
        return true;
    }

    private bool CollectPackages(
        Dictionary<string, List<string>> packageSources,
        Dictionary<string, string> packageLabels,
        out List<(string Label, string[] Sources)> orderedPackages)
    {
        orderedPackages = [];
        var assetsPath = string.IsNullOrWhiteSpace(AssetsFile) ? "" : Path.GetFullPath(AssetsFile);
        if (string.IsNullOrEmpty(assetsPath) || !File.Exists(assetsPath))
        {
            if (PackageReferences.Length > 0 || packageSources.Count > 0)
            {
                Log.LogError($"NuGet assets file '{AssetsFile}' was not found; run dotnet restore before building.");
                return false;
            }

            return true;
        }

        using var stream = File.OpenRead(assetsPath);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;

        var packageFolders = new List<string>();
        if (root.TryGetProperty("packageFolders", out var foldersElement) && foldersElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var folder in foldersElement.EnumerateObject())
            {
                packageFolders.Add(folder.Name);
            }
        }

        var libraries = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("libraries", out var librariesElement) && librariesElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in librariesElement.EnumerateObject())
            {
                libraries[entry.Name] = entry.Value;
            }
        }

        if (!root.TryGetProperty("targets", out var targetsElement) || targetsElement.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        JsonElement targetElement = default;
        var foundTarget = false;
        foreach (var candidate in targetsElement.EnumerateObject())
        {
            if (!foundTarget)
            {
                targetElement = candidate.Value;
                foundTarget = true;
            }

            if (string.Equals(candidate.Name, TargetFramework, StringComparison.OrdinalIgnoreCase))
            {
                targetElement = candidate.Value;
                break;
            }
        }

        if (!foundTarget || targetElement.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        var resolvedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dependencies = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var sourcePackageIds = new List<string>();

        foreach (var entry in targetElement.EnumerateObject())
        {
            if (!libraries.TryGetValue(entry.Name, out var library) ||
                !library.TryGetProperty("type", out var typeElement) ||
                !string.Equals(typeElement.GetString(), "package", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var slash = entry.Name.IndexOf('/');
            var id = slash >= 0 ? entry.Name[..slash] : entry.Name;
            var label = entry.Name;
            resolvedIds.Add(id);

            var hasAssemblyAssets = HasAssemblyAssets(entry.Value, "compile") || HasAssemblyAssets(entry.Value, "runtime");
            var hasCompileContent = packageSources.ContainsKey(id) || HasCsCompileContent(entry.Value);

            if (hasCompileContent)
            {
                if (!HasSourcePackageTag(library, packageFolders))
                {
                    Log.LogError($"Package '{label}' supplies C# compile content without the 'arcsharp-source' package tag.");
                    return false;
                }

                if (packageSources.ContainsKey(id))
                {
                    packageLabels[id] = label;
                    sourcePackageIds.Add(id);
                }
            }
            else if (hasAssemblyAssets)
            {
                Log.LogError($"Package '{label}' provides compiled assembly assets and no ArcSharp source files.");
                return false;
            }

            if (entry.Value.TryGetProperty("dependencies", out var depsElement) && depsElement.ValueKind == JsonValueKind.Object)
            {
                var deps = new List<string>();
                foreach (var dep in depsElement.EnumerateObject())
                {
                    deps.Add(dep.Name);
                }

                dependencies[id] = deps;
            }
        }

        foreach (var id in packageSources.Keys.Order(StringComparer.Ordinal))
        {
            if (!resolvedIds.Contains(id))
            {
                Log.LogError($"Package '{packageLabels[id]}' was not found in '{AssetsFile}'.");
                return false;
            }
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = orderedPackages;

        void VisitPackage(string id)
        {
            if (!visited.Add(id))
            {
                return;
            }

            if (dependencies.TryGetValue(id, out var deps))
            {
                foreach (var dep in deps.Order(StringComparer.Ordinal))
                {
                    if (resolvedIds.Contains(dep))
                    {
                        VisitPackage(dep);
                    }
                }
            }

            // Metapackages connect source packages without supplying any files themselves.
            if (packageSources.TryGetValue(id, out var sources))
            {
                result.Add((packageLabels[id], sources.Order(StringComparer.Ordinal).ToArray()));
            }
        }

        foreach (var id in sourcePackageIds.Order(StringComparer.Ordinal))
        {
            VisitPackage(id);
        }

        return true;
    }

    private static bool HasAssemblyAssets(JsonElement targetEntry, string section)
    {
        if (!targetEntry.TryGetProperty(section, out var element) || element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var item in element.EnumerateObject())
        {
            if (!item.Name.EndsWith("/_._", StringComparison.Ordinal) &&
                !string.Equals(item.Name, "_._", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasCsCompileContent(JsonElement targetEntry)
    {
        if (!targetEntry.TryGetProperty("contentFiles", out var element) || element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var item in element.EnumerateObject())
        {
            if (item.Name.EndsWith("/_._", StringComparison.Ordinal) ||
                string.Equals(item.Name, "_._", StringComparison.Ordinal))
            {
                continue;
            }

            if (item.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var buildAction = item.Value.TryGetProperty("buildAction", out var ba) ? ba.GetString() : null;
            var codeLanguage = item.Value.TryGetProperty("codeLanguage", out var lang) ? lang.GetString() : null;
            if (string.Equals(buildAction, "Compile", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(codeLanguage, "cs", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasSourcePackageTag(JsonElement library, List<string> packageFolders)
    {
        if (!library.TryGetProperty("path", out var pathElement))
        {
            return false;
        }

        var relativePath = pathElement.GetString();
        if (string.IsNullOrEmpty(relativePath))
        {
            return false;
        }

        string? nuspecRelative = null;
        if (library.TryGetProperty("files", out var filesElement) && filesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var file in filesElement.EnumerateArray())
            {
                var name = file.GetString();
                if (name is not null && name.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase))
                {
                    nuspecRelative = name;
                    break;
                }
            }
        }

        if (nuspecRelative is null)
        {
            return false;
        }

        foreach (var folder in packageFolders)
        {
            var nuspecPath = Path.Combine(folder, relativePath, nuspecRelative);
            if (!File.Exists(nuspecPath))
            {
                continue;
            }

            var doc = XDocument.Load(nuspecPath);
            var tagsElement = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "tags");
            if (tagsElement is null)
            {
                return false;
            }

            var tags = tagsElement.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            return tags.Any(tag => string.Equals(tag, "arcsharp-source", StringComparison.OrdinalIgnoreCase));
        }

        return false;
    }

    private bool Visit(ProjectCollection projects, string path)
    {
        if (_visited.Contains(path))
        {
            return true;
        }

        if (!_visiting.Add(path))
        {
            Log.LogError($"Circular ArcSharp project reference to '{path}'.");
            return false;
        }

        var project = projects.LoadProject(path);
        if (!string.Equals(project.GetPropertyValue("ArcSharpLibrary"), "true", StringComparison.OrdinalIgnoreCase))
        {
            Log.LogError($"Project '{path}' must set ArcSharpLibrary to true to supply source files.");
            return false;
        }

        foreach (var dependency in PathsFor("ProjectReference"))
        {
            if (!Visit(projects, dependency))
            {
                return false;
            }
        }

        _visiting.Remove(path);
        _visited.Add(path);
        _libraries.Add((path, PathsFor("Compile").ToArray()));
        return true;

        IEnumerable<string> PathsFor(string itemType) => project.GetItems(itemType)
            .Select(item => item.GetMetadataValue("FullPath")).Order(StringComparer.Ordinal);
    }
}

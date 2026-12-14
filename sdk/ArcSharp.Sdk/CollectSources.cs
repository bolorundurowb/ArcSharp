using Microsoft.Build.Evaluation;
using Microsoft.Build.Exceptions;
using Microsoft.Build.Framework;

namespace ArcSharp.Sdk;

public sealed class CollectSources : Microsoft.Build.Utilities.Task
{
    [Required] public string Application { get; set; } = "";
    [Required] public string Configuration { get; set; } = "";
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
        foreach (var path in Sources.Select(s => s.GetMetadata("FullPath")).Order(StringComparer.Ordinal))
        {
            if (!libraryFiles.Contains(path) && !nested.Any(dir => path.StartsWith(dir, comparison)) && seen.Add(path))
            {
                files.Add(path);
                arguments.Add(path);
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

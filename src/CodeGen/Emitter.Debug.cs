using ArcSharp.Binding;

namespace ArcSharp.CodeGen;

public sealed partial class Emitter
{
    private readonly List<string> _debugNodes = [];
    private readonly Dictionary<string, int> _debugFiles = [];
    private readonly Dictionary<(string File, int Scope), int> _debugFileScopes = [];
    private readonly Dictionary<(int Scope, int Line, int Column), string> _debugLocations = [];
    private int? _debugUnit;
    private int _debugSignature;
    private int _debugScope;
    private string _debugFile = "";
    private string _debugLocation = "";

    private int DebugNode(string text)
    {
        var id = _debugNodes.Count;
        _debugNodes.Add($"!{id} = {text}");
        return id;
    }

    private static string DebugString(string text) => $"\"{LlvmBytes(text, out _)}\"";

    private int DebugFile(string path)
    {
        if (!_debugFiles.TryGetValue(path, out var file))
        {
            var fullPath = Path.GetFullPath(path);
            file = DebugNode($"!DIFile(filename: {DebugString(Path.GetFileName(fullPath))}, " +
                $"directory: {DebugString(Path.GetDirectoryName(fullPath) ?? "")})");
            _debugFiles.Add(path, file);
        }

        return file;
    }

    private string BeginMethodDebug(BoundMethodBody body)
    {
        _debugLocation = "";
        _debugFile = body.Source?.File ?? "";
        if (_debugFile.Length == 0 || body.Source is not { } source)
        {
            return "";
        }

        var file = DebugFile(_debugFile);
        if (_debugUnit == null)
        {
            _debugUnit = DebugNode($"distinct !DICompileUnit(language: DW_LANG_C_sharp, file: !{file}, " +
                "producer: \"ArcSharp\", isOptimized: false, runtimeVersion: 0, emissionKind: LineTablesOnly)");
            var types = DebugNode("!{null}");
            _debugSignature = DebugNode($"!DISubroutineType(types: !{types})");
        }

        var method = body.Method;
        var name = DebugString($"{method.Owner.Name}.{method.Name}");
        _debugScope = DebugNode($"distinct !DISubprogram(name: {name}, linkageName: {DebugString(method.MangledName)}, " +
            $"scope: !{file}, file: !{file}, line: {source.Line}, scopeLine: {source.Line}, type: !{_debugSignature}, " +
            $"spFlags: DISPFlagDefinition, unit: !{_debugUnit})");
        _debugLocation = DebugLocation(_debugScope, 0, 0);
        return $" !dbg !{_debugScope}";
    }

    private string DebugStatementLocation(SourcePosition source)
    {
        var scope = _debugScope;
        if (_debugFile != source.File && source.File.Length > 0)
        {
            var key = (source.File, _debugScope);
            if (!_debugFileScopes.TryGetValue(key, out scope))
            {
                scope = DebugNode($"!DILexicalBlockFile(scope: !{_debugScope}, file: !{DebugFile(source.File)}, discriminator: 0)");
                _debugFileScopes.Add(key, scope);
            }
        }

        return DebugLocation(scope, source.Line, source.Column);
    }

    private string DebugLocation(int scope, int line, int column)
    {
        var key = (scope, line, column);
        if (!_debugLocations.TryGetValue(key, out var attachment))
        {
            var id = DebugNode($"!DILocation(line: {line}, column: {column}, scope: !{scope})");
            attachment = $", !dbg !{id}";
            _debugLocations.Add(key, attachment);
        }

        return attachment;
    }

    private void EmitDebugMetadata()
    {
        if (_debugUnit is not { } unit)
        {
            return;
        }

        var version = DebugNode("!{i32 2, !\"Debug Info Version\", i32 3}");
        var format = _triple == "x86_64-pc-windows-msvc"
            ? DebugNode("!{i32 2, !\"CodeView\", i32 1}")
            : DebugNode("!{i32 2, !\"Dwarf Version\", i32 4}");
        _mod.AppendLine($"!llvm.dbg.cu = !{{!{unit}}}");
        _mod.AppendLine($"!llvm.module.flags = !{{!{version}, !{format}}}");
        foreach (var node in _debugNodes)
        {
            _mod.AppendLine(node);
        }
    }
}

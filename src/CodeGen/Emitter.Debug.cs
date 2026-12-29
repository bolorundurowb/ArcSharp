using ArcSharp.Binding;
using LLVMSharp.Interop;

namespace ArcSharp.CodeGen;

public sealed partial class Emitter
{
    private LLVMDIBuilderRef _debugBuilder;
    private LLVMMetadataRef _debugSignature;
    private LLVMMetadataRef _debugScope;
    private string _debugFile = "";
    private readonly Dictionary<string, LLVMMetadataRef> _debugFiles = [];
    private readonly Dictionary<string, LLVMMetadataRef> _debugFileScopes = [];

    private void BeginMethodDebug(BoundMethodBody body)
    {
        _debugFile = body.Source?.File ?? "";
        _debugFileScopes.Clear();
        if (body.Source is not { File.Length: > 0 } source)
        {
            return;
        }

        if (_debugBuilder.Handle == IntPtr.Zero)
        {
            _debugBuilder = _module.CreateDIBuilder();
            var unitFile = DebugFile(source.File);
            _debugBuilder.CreateCompileUnit(LLVMDWARFSourceLanguage.LLVMDWARFSourceLanguageC_sharp, unitFile,
                "ArcSharp", 0, "", 0, "", LLVMDWARFEmissionKind.LLVMDWARFEmissionLineTablesOnly,
                0, 0, 0, "", "");
            _debugSignature = _debugBuilder.CreateSubroutineType(unitFile, [default], LLVMDIFlags.LLVMDIFlagZero);
            _module.AddModuleFlag("Debug Info Version", LLVMModuleFlagBehavior.LLVMModuleFlagBehaviorWarning, 3);
            if (_triple.Contains("windows", StringComparison.Ordinal))
            {
                _module.AddModuleFlag("CodeView", LLVMModuleFlagBehavior.LLVMModuleFlagBehaviorWarning, 1);
            }
            else
            {
                _module.AddModuleFlag("Dwarf Version", LLVMModuleFlagBehavior.LLVMModuleFlagBehaviorWarning, 4);
            }
        }

        var method = body.Method;
        var file = DebugFile(source.File);
        _debugScope = _debugBuilder.CreateFunction(file, $"{method.Owner.Name}.{method.Name}", method.MangledName,
            file, (uint)source.Line, _debugSignature, 0, 1, (uint)source.Line, LLVMDIFlags.LLVMDIFlagZero, 0);
        _function.Subprogram = _debugScope;
        _builder.CurrentDebugLocation2 = DebugStatementLocation(new SourcePosition(_debugFile, 0, 0));
    }

    private LLVMMetadataRef DebugFile(string path)
    {
        if (!_debugFiles.TryGetValue(path, out var file))
        {
            var fullPath = Path.GetFullPath(path);
            file = _debugBuilder.CreateFile(Path.GetFileName(fullPath), Path.GetDirectoryName(fullPath) ?? "");
            _debugFiles.Add(path, file);
        }

        return file;
    }

    private LLVMMetadataRef DebugStatementLocation(SourcePosition source)
    {
        var scope = _debugScope;
        if (source.File.Length > 0 && source.File != _debugFile &&
            !_debugFileScopes.TryGetValue(source.File, out scope))
        {
            scope = _debugBuilder.CreateLexicalBlockFile(_debugScope, DebugFile(source.File), 0);
            _debugFileScopes.Add(source.File, scope);
        }

        return _context.CreateDebugLocation((uint)source.Line, (uint)source.Column, scope, default);
    }
}

using ArcSharp.Binding;
using LLVMSharp.Interop;

namespace ArcSharp.CodeGen;

public sealed partial class Emitter
{
    private const string SourceMarker = "arcsharp.source";
    private readonly List<(MethodSymbol Method, SourcePosition Source)> _debugMethods = [];
    private readonly Dictionary<SourcePosition, int> _debugPositionIndices = [];
    private readonly List<SourcePosition> _debugPositions = [];
    private string _debugFile = "";
    private string _debugLocation = "";

    private void BeginMethodDebug(BoundMethodBody body)
    {
        _debugLocation = "";
        _debugFile = body.Source?.File ?? "";
        if (body.Source is { File.Length: > 0 } source)
        {
            _debugMethods.Add((body.Method, source));
            _debugLocation = DebugStatementLocation(new SourcePosition(_debugFile, 0, 0));
        }
    }

    private string DebugStatementLocation(SourcePosition source)
    {
        if (!_debugPositionIndices.TryGetValue(source, out var index))
        {
            index = _debugPositions.Count;
            _debugPositions.Add(source);
            _debugPositionIndices.Add(source, index);
        }

        // Preserve the source position through the text parser. The marker is
        // removed from each instruction when its LLVM debug location is attached.
        return $", !{SourceMarker} !{{i32 {index}}}";
    }

    private void EmitDebugMetadata(LLVMContextRef context, LLVMModuleRef module)
    {
        if (_debugMethods.Count == 0)
        {
            return;
        }

        using var builder = module.CreateDIBuilder();
        var files = new Dictionary<string, LLVMMetadataRef>();
        LLVMMetadataRef GetFile(string path)
        {
            if (!files.TryGetValue(path, out var file))
            {
                var fullPath = Path.GetFullPath(path);
                file = builder.CreateFile(Path.GetFileName(fullPath), Path.GetDirectoryName(fullPath) ?? "");
                files.Add(path, file);
            }

            return file;
        }

        var unitFile = GetFile(_debugMethods[0].Source.File);
        builder.CreateCompileUnit(LLVMDWARFSourceLanguage.LLVMDWARFSourceLanguageC_sharp, unitFile,
            "ArcSharp", 0, "", 0, "", LLVMDWARFEmissionKind.LLVMDWARFEmissionLineTablesOnly,
            0, 0, 0, "", "");
        var signature = builder.CreateSubroutineType(unitFile, [default], LLVMDIFlags.LLVMDIFlagZero);
        var sourceKind = context.GetMDKindID(SourceMarker);
        var debugKind = context.GetMDKindID("dbg");
        var sourceMarkers = new Dictionary<LLVMValueRef, SourcePosition>();
        for (var index = 0; index < _debugPositions.Count; index++)
        {
            var id = LLVMValueRef.CreateConstInt(context.Int32Type, (ulong)index).AsMetadata();
            var marker = context.MetadataAsValue(context.CreateMDNode([id]));
            sourceMarkers.Add(marker, _debugPositions[index]);
        }

        foreach (var body in _debugMethods)
        {
            var method = body.Method;
            var source = body.Source;
            var file = GetFile(source.File);
            var function = module.GetNamedFunction(method.MangledName);
            var scope = builder.CreateFunction(file, $"{method.Owner.Name}.{method.Name}", method.MangledName,
                file, (uint)source.Line, signature, 0, 1, (uint)source.Line, LLVMDIFlags.LLVMDIFlagZero, 0);
            function.Subprogram = scope;
            var fileScopes = new Dictionary<string, LLVMMetadataRef>();

            foreach (var instruction in function.GetInstructions())
            {
                var marker = instruction.GetMetadata(sourceKind);
                if (marker.Handle == IntPtr.Zero)
                {
                    continue;
                }

                var position = sourceMarkers[marker];
                var instructionScope = scope;
                if (position.File.Length > 0 && position.File != source.File &&
                    !fileScopes.TryGetValue(position.File, out instructionScope))
                {
                    instructionScope = builder.CreateLexicalBlockFile(scope, GetFile(position.File), 0);
                    fileScopes.Add(position.File, instructionScope);
                }

                var location = context.CreateDebugLocation((uint)position.Line, (uint)position.Column,
                    instructionScope, default);
                instruction.SetMetadata(sourceKind, default);
                instruction.SetMetadata(debugKind, context.MetadataAsValue(location));
            }
        }

        builder.DIBuilderFinalize();
        module.AddModuleFlag("Debug Info Version", LLVMModuleFlagBehavior.LLVMModuleFlagBehaviorWarning, 3);
        if (_triple == "x86_64-pc-windows-msvc")
        {
            module.AddModuleFlag("CodeView", LLVMModuleFlagBehavior.LLVMModuleFlagBehaviorWarning, 1);
        }
        else
        {
            module.AddModuleFlag("Dwarf Version", LLVMModuleFlagBehavior.LLVMModuleFlagBehaviorWarning, 4);
        }
    }
}

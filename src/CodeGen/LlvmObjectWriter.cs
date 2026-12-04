using System.Text;
using LLVMSharp.Interop;

namespace ArcSharp.CodeGen;

// Writes an object file through the LLVM C API, so the driver does not pass the
// .ll file to llc or clang for that step. The module still arrives as the text
// the emitter builds. Only the x86 backend is initialised, because x86-64 is the
// only supported architecture.
public static class LlvmObjectWriter
{
    private static bool _targetsInitialised;

    public static bool TryWriteObject(string irText, string triple, string objectPath, out string error)
    {
        InitialiseTargets();

        using var context = LLVMContextRef.Create();

        // The parser takes ownership of the buffer and frees it, so it must not be disposed here.
        var input = LLVMMemoryBufferRef.CreateWithMemoryRangeCopy(Encoding.UTF8.GetBytes(irText), "arcsharp.ll");
        if (!context.TryParseIR(input, out var module, out error))
        {
            return false;
        }

        try
        {
            return TryEmit(module, triple, objectPath, out error);
        }
        finally
        {
            module.Dispose();
        }
    }

    private static bool TryEmit(LLVMModuleRef module, string triple, string objectPath, out string error)
    {
        if (!module.TryVerify(LLVMVerifierFailureAction.LLVMReturnStatusAction, out error))
        {
            return false;
        }

        if (!LLVMTargetRef.TryGetTargetFromTriple(triple, out var target, out error))
        {
            return false;
        }

        // The optimisation level and the CPU follow clang's defaults for an .ll input
        // without -O. LLVMSharp does not wrap LLVMDisposeTargetMachine. The compiler
        // writes one object per process, so the machine lives until the process exits.
        var machine = target.CreateTargetMachine(
            triple,
            "x86-64",
            string.Empty,
            LLVMCodeGenOptLevel.LLVMCodeGenLevelNone,
            LLVMRelocMode.LLVMRelocDefault,
            LLVMCodeModel.LLVMCodeModelDefault);

        // The IR text has no data layout line, and codegen needs the layout the target uses.
        module.DataLayoutObject = machine.CreateTargetDataLayout();
        return machine.TryEmitToFile(module, objectPath, LLVMCodeGenFileType.LLVMObjectFile, out error);
    }

    private static void InitialiseTargets()
    {
        if (_targetsInitialised)
        {
            return;
        }

        LLVM.InitializeX86TargetInfo();
        LLVM.InitializeX86Target();
        LLVM.InitializeX86TargetMC();
        LLVM.InitializeX86AsmPrinter();
        _targetsInitialised = true;
    }
}

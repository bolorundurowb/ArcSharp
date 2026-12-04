using System.Text;
using LLVMSharp.Interop;

namespace ArcSharp.CodeGen;

// Writes an object file through the LLVM C API, so the driver does not pass the
// .ll file to llc or clang for that step. The module still arrives as the text
// the emitter builds.
public static class LlvmObjectWriter
{
    private static bool _x86Initialised;
    private static bool _arm64Initialised;

    public static bool TryWriteObject(string irText, string triple, string objectPath, out string error)
    {
        var arm64 = triple.StartsWith("aarch64-", StringComparison.Ordinal)
            || triple.StartsWith("arm64-", StringComparison.Ordinal);
        if (arm64)
        {
            if (!_arm64Initialised)
            {
                LLVM.InitializeAArch64TargetInfo();
                LLVM.InitializeAArch64Target();
                LLVM.InitializeAArch64TargetMC();
                LLVM.InitializeAArch64AsmPrinter();
                _arm64Initialised = true;
            }
        }
        else if (!_x86Initialised)
        {
            LLVM.InitializeX86TargetInfo();
            LLVM.InitializeX86Target();
            LLVM.InitializeX86TargetMC();
            LLVM.InitializeX86AsmPrinter();
            _x86Initialised = true;
        }

        using var context = LLVMContextRef.Create();

        // The parser takes ownership of the buffer and frees it, so it must not be disposed here.
        var input = LLVMMemoryBufferRef.CreateWithMemoryRangeCopy(Encoding.UTF8.GetBytes(irText), "arcsharp.ll");
        if (!context.TryParseIR(input, out var module, out error))
        {
            return false;
        }

        try
        {
            return TryEmit(module, triple, arm64, objectPath, out error);
        }
        finally
        {
            module.Dispose();
        }
    }

    private static bool TryEmit(LLVMModuleRef module, string triple, bool arm64, string objectPath, out string error)
    {
        if (!module.TryVerify(LLVMVerifierFailureAction.LLVMReturnStatusAction, out error))
        {
            return false;
        }

        if (!LLVMTargetRef.TryGetTargetFromTriple(triple, out var target, out error))
        {
            return false;
        }

        // Use the baseline CPU for the target architecture and emit without optimisation.
        // LLVMSharp does not wrap LLVMDisposeTargetMachine. The compiler
        // writes one object per process, so the machine lives until the process exits.
        var machine = target.CreateTargetMachine(
            triple,
            arm64 ? "generic" : "x86-64",
            string.Empty,
            LLVMCodeGenOptLevel.LLVMCodeGenLevelNone,
            LLVMRelocMode.LLVMRelocPIC,
            LLVMCodeModel.LLVMCodeModelDefault);

        // The IR text has no data layout line, and codegen needs the layout the target uses.
        module.DataLayoutObject = machine.CreateTargetDataLayout();
        return machine.TryEmitToFile(module, objectPath, LLVMCodeGenFileType.LLVMObjectFile, out error);
    }

}
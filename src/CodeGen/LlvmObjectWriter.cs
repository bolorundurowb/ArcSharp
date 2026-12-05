using System.Runtime.InteropServices;
using System.Text;
using LLVMSharp.Interop;

namespace ArcSharp.CodeGen;

// The LLVM C API parses the emitter’s IR text and writes the object file.
public static class LlvmObjectWriter
{
    private static bool _x86Initialised;
    private static bool _arm64Initialised;

    static LlvmObjectWriter()
    {
        if (OperatingSystem.IsMacOS() &&
            Environment.GetEnvironmentVariable("ARCSHARP_LLVM_LIBRARY") is { Length: > 0 } libraryPath)
        {
            // The packaged macOS dylib can depend on Homebrew paths that differ on this host.
            var library = new Lazy<nint>(() => NativeLibrary.Load(libraryPath));
            LLVM.ResolveLibrary += (name, _, _) => name == "libLLVM" ? library.Value : IntPtr.Zero;
        }
    }

    public static bool TryWriteObject(string irText, string triple, string objectPath, int optLevel, out string error)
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
            return TryEmit(module, triple, arm64, objectPath, optLevel, out error);
        }
        finally
        {
            module.Dispose();
        }
    }

    private static bool TryEmit(LLVMModuleRef module, string triple, bool arm64, string objectPath, int optLevel, out string error)
    {
        if (!module.TryVerify(LLVMVerifierFailureAction.LLVMReturnStatusAction, out error))
        {
            return false;
        }

        if (!LLVMTargetRef.TryGetTargetFromTriple(triple, out var target, out error))
        {
            return false;
        }

        // Use the baseline CPU for the target architecture. LLVMSharp does not wrap
        // LLVMDisposeTargetMachine. The compiler writes one object per process,
        // so the machine lives until the process exits.
        var codeGenLevel = optLevel switch
        {
            1 => LLVMCodeGenOptLevel.LLVMCodeGenLevelLess,
            2 => LLVMCodeGenOptLevel.LLVMCodeGenLevelDefault,
            3 => LLVMCodeGenOptLevel.LLVMCodeGenLevelAggressive,
            _ => LLVMCodeGenOptLevel.LLVMCodeGenLevelNone,
        };
        var machine = target.CreateTargetMachine(
            triple,
            arm64 ? "generic" : "x86-64",
            string.Empty,
            codeGenLevel,
            LLVMRelocMode.LLVMRelocPIC,
            LLVMCodeModel.LLVMCodeModelDefault);

        // The IR text has no data layout line, and codegen needs the layout the target uses.
        module.DataLayoutObject = machine.CreateTargetDataLayout();

        if (optLevel > 0)
        {
            // The ARC runtime functions are plain `declare`s with no attributes, so the
            // optimiser must treat every retain and release as a call with unknown side
            // effects. It cannot delete one or hoist one past another, which is what
            // keeps a finaliser on its proved release.
            using var options = LLVMPassBuilderOptionsRef.Create();
            if (!module.TryRunPasses($"default<O{optLevel}>", machine, options, out error))
            {
                return false;
            }

            if (!module.TryVerify(LLVMVerifierFailureAction.LLVMReturnStatusAction, out error))
            {
                return false;
            }
        }

        return machine.TryEmitToFile(module, objectPath, LLVMCodeGenFileType.LLVMObjectFile, out error);
    }

}

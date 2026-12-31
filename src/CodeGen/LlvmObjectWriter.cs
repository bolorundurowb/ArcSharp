using System.Runtime.InteropServices;
using LLVMSharp.Interop;

namespace ArcSharp.CodeGen;

// The LLVM C API optimises the module and writes the object file.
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

    public static LLVMContextRef CreateContext() => LLVMContextRef.Create();

    public static bool TryWriteObject(LLVMModuleRef module, string triple, string objectPath, int optLevel, out string error)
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

        return TryEmit(module, triple, arm64, objectPath, optLevel, out error);
    }

    private static unsafe bool TryEmit(LLVMModuleRef module, string triple, bool arm64, string objectPath, int optLevel, out string error)
    {
        if (!LLVMTargetRef.TryGetTargetFromTriple(triple, out var target, out error))
        {
            return false;
        }

        // Use the baseline CPU for the target architecture. The target machine
        // belongs to this object emission, even in a long-running server.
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

        if (machine.Handle == IntPtr.Zero)
        {
            error = "could not create LLVM target machine";
            return false;
        }

        try
        {
            // Setting the module layout copies it. Dispose only the layout created
            // by the target machine, never the module's borrowed layout handle.
            var layout = machine.CreateTargetDataLayout();
            try
            {
                module.DataLayoutObject = layout;
            }
            finally
            {
                LLVM.DisposeTargetData(layout);
            }

            if (optLevel > 0)
            {
                // The ARC runtime functions declare no memory or side-effect attributes, so the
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
        finally
        {
            LLVM.DisposeTargetMachine(machine);
        }
    }

}

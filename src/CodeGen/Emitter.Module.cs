using ArcSharp.Binding;
using LLVMSharp.Interop;

namespace ArcSharp.CodeGen;

public sealed partial class Emitter
{
    public bool TryEmitModule(LLVMContextRef context, out LLVMModuleRef module, out string error)
    {
        module = context.CreateModuleWithName("arcsharp");
        module.Target = _triple;
        _context = context;
        _module = module;
        _pointerType = context.CreatePointerType(0);
        _globals.Clear();
        _functions.Clear();
        _builder = context.CreateBuilder();
        _entryBuilder = context.CreateBuilder();
        var success = false;
        try
        {
            EmitProgram();
            if (_debugBuilder.Handle != IntPtr.Zero)
            {
                _debugBuilder.DIBuilderFinalize();
            }

            InternaliseSymbols(module);
            if (_library)
            {
                EmitNativeExports(context, module);
            }
            else
            {
                EmitMain(context, module);
            }
            success = module.TryVerify(LLVMVerifierFailureAction.LLVMReturnStatusAction, out error);
            return success;
        }
        catch (InvalidOperationException exception)
        {
            error = exception.Message;
            return false;
        }
        finally
        {
            if (_debugBuilder.Handle != IntPtr.Zero)
            {
                _debugBuilder.Dispose();
            }

            _entryBuilder.Dispose();
            _builder.Dispose();
            if (!success)
            {
                module.Dispose();
                module = default;
            }
        }
    }

    private LLVMValueRef EmitExceptionTypeTable(LLVMContextRef context, LLVMModuleRef module)
    {
        var pointer = context.CreatePointerType(0);
        var entries = RuntimeExceptionTypes
            .Select(name => module.GetNamedGlobal($"{name}__ti"))
            .Select(value => value.Handle == IntPtr.Zero ? LLVMValueRef.CreateConstNull(pointer) : value)
            .ToArray();
        return AddPointerTable(module, pointer, "arc_exception_types", entries);
    }

    private LLVMValueRef EmitStaticRoots(LLVMContextRef context, LLVMModuleRef module, out int count,
        bool weak = false, bool includeTypeFailures = false)
    {
        var roots = new List<LLVMValueRef>();
        foreach (var type in _program.Types)
        {
            if (includeTypeFailures && type.HasExplicitStaticConstructor && type.StaticFieldInitialiser is { } initialiser)
            {
                roots.Add(module.GetNamedGlobal(TypeFailureSlot(initialiser)[1..]));
            }

            foreach (var field in type.StaticFields)
            {
                var address = module.GetNamedGlobal(field.MangledStatic[1..]);
                if (field.Type.IsReferenceType && field.IsWeak == weak)
                {
                    roots.Add(address);
                }
                else if (field.Type.Kind == TypeKind.Struct)
                {
                    AddStructRoots(context, roots, field.Type, address, 0, weak);
                }
            }
        }

        count = roots.Count;
        var pointer = context.CreatePointerType(0);
        return count == 0 ? LLVMValueRef.CreateConstNull(pointer)
            : AddPointerTable(module, pointer, weak ? "arc_static_weak_roots" : "arc_static_roots", roots.ToArray());
    }

    private static void AddStructRoots(LLVMContextRef context, List<LLVMValueRef> roots, TypeSymbol type,
        LLVMValueRef address, int offset, bool weak)
    {
        foreach (var field in type.InstanceFields)
        {
            var fieldOffset = offset + field.ByteOffset;
            if (field.Type.IsReferenceType && field.IsWeak == weak)
            {
                var index = LLVMValueRef.CreateConstInt(context.Int64Type, (ulong)fieldOffset);
                roots.Add(LLVMValueRef.CreateConstGEP2(context.Int8Type, address, [index]));
            }
            else if (field.Type.Kind == TypeKind.Struct)
            {
                AddStructRoots(context, roots, field.Type, address, fieldOffset, weak);
            }
        }
    }

    private static LLVMValueRef AddPointerTable(LLVMModuleRef module, LLVMTypeRef pointer, string name, LLVMValueRef[] entries)
    {
        var initializer = LLVMValueRef.CreateConstArray(pointer, entries);
        var global = module.AddGlobal(initializer.TypeOf, name);
        global.Linkage = LLVMLinkage.LLVMPrivateLinkage;
        global.IsGlobalConstant = true;
        global.Initializer = initializer;
        return global;
    }

    private void EmitMain(LLVMContextRef context, LLVMModuleRef module)
    {
        var intType = context.Int32Type;
        var longType = context.Int64Type;
        var zero = LLVMValueRef.CreateConstInt(intType, 0);
        var argsElement = _program.Entry?.Parameters.SingleOrDefault()?.Type.ElementType;
        var hasArgs = argsElement != null;
        var windows = _triple.Contains("windows", StringComparison.Ordinal);
        var main = module.AddFunction(hasArgs && windows ? "wmain" : "main",
            LLVMTypeRef.CreateFunction(intType, hasArgs ? [intType, context.CreatePointerType(0)] : []));
        using var builder = context.CreateBuilder();
        builder.PositionAtEnd(context.AppendBasicBlock(main, "entry"));

        LLVMValueRef Call(string name, params LLVMValueRef[] args)
        {
            var function = LookupFunction(name);
            return builder.BuildCall2(function.Type, function.Value, args);
        }

        // With opaque pointers the array address also denotes its first element.
        var roots = EmitStaticRoots(context, module, out var rootCount);
        if (rootCount > 0)
        {
            Call("arc_set_roots", roots,
                LLVMValueRef.CreateConstInt(longType, (ulong)rootCount));
        }

        if (_program.Entry is not { } entry)
        {
            builder.BuildRet(zero);
            return;
        }

        Call("arc_set_exception_types", EmitExceptionTypeTable(context, module),
            LLVMValueRef.CreateConstInt(longType, (ulong)RuntimeExceptionTypes.Length));
        LLVMValueRef result;
        if (argsElement != null)
        {
            var identity = module.GetNamedGlobal(ArrayElementIdentity(argsElement)[1..]);
            var args = Call("arc_process_args", main.GetParam(0), main.GetParam(1), identity);
            result = Call(entry.MangledName, args);
            Call("arc_release", args);
        }
        else
        {
            result = Call(entry.MangledName);
        }

        Call("arc_worker_shutdown");

        var pointerType = LLVMTypeRef.CreatePointer(context.Int8Type, 0);
        var nullPointer = LLVMValueRef.CreateConstNull(pointerType);
        if (_program.ClearAsyncScheduler is { } clearAsyncScheduler)
        {
            var restore = context.AppendBasicBlock(main, "main.restore");
            var cleaned = context.AppendBasicBlock(main, "main.cleaned");
            var entryException = Call("arc_get_exception");
            Call("arc_set_exception", nullPointer);
            Call(clearAsyncScheduler.MangledName);
            var failed = builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, entryException, nullPointer, "entry.failed");
            builder.BuildCondBr(failed, restore, cleaned);
            builder.PositionAtEnd(restore);
            Call("arc_set_exception", entryException);
            builder.BuildBr(cleaned);
            builder.PositionAtEnd(cleaned);
        }

        foreach (var type in _program.Types)
        {
            if (type.HasExplicitStaticConstructor && type.StaticFieldInitialiser is { } initialiser)
            {
                var failure = module.GetNamedGlobal(TypeFailureSlot(initialiser)[1..]);
                Call("arc_assign_take", failure, nullPointer);
            }
        }

        var unhandled = context.AppendBasicBlock(main, "main.unhandled");
        var done = context.AppendBasicBlock(main, "main.done");
        var pending = Call("arc_get_exception");
        var failedMain = builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, pending, nullPointer, "unhandled");
        builder.BuildCondBr(failedMain, unhandled, done);
        builder.PositionAtEnd(unhandled);
        Call("arc_unhandled");
        builder.BuildUnreachable();

        builder.PositionAtEnd(done);
        if (_program.Reflection != null)
        {
            Call("arc_reflect_clear");
        }

        Call("arc_report");
        if (entry.ReturnType.Kind == TypeKind.Void)
        {
            result = zero;
        }
        else if (result.TypeOf != intType)
        {
            result = builder.BuildTrunc(result, intType, "rc");
        }

        builder.BuildRet(result);
    }

    // The entry point and the native exports are added afterwards and stay
    // external. LLVM can then drop a definition that nothing refers to.
    private static void InternaliseSymbols(LLVMModuleRef module)
    {
        for (var fn = module.FirstFunction; fn.Handle != IntPtr.Zero; fn = fn.NextFunction)
        {
            if (!fn.IsDeclaration && fn.Linkage == LLVMLinkage.LLVMExternalLinkage)
            {
                fn.Linkage = LLVMLinkage.LLVMInternalLinkage;
            }
        }

        for (var g = module.FirstGlobal; g.Handle != IntPtr.Zero; g = g.NextGlobal)
        {
            if (!g.IsDeclaration && g.Linkage == LLVMLinkage.LLVMExternalLinkage)
            {
                g.Linkage = LLVMLinkage.LLVMInternalLinkage;
            }
        }
    }

    private void EmitNativeExports(LLVMContextRef context, LLVMModuleRef module)
    {
        if (_program.Exports.Count == 0)
        {
            return;
        }

        using var builder = context.CreateBuilder();
        var intType = context.Int32Type;
        var pointer = context.CreatePointerType(0);
        var zero = Int(0);

        LLVMValueRef Int(int value) =>
            LLVMValueRef.CreateConstInt(intType, unchecked((uint)value));

        LLVMValueRef Count(int value) =>
            LLVMValueRef.CreateConstInt(context.Int64Type, (ulong)value);

        LLVMValueRef Call(string name, params LLVMValueRef[] args)
        {
            var function = LookupFunction(name);
            return builder.BuildCall2(function.Type, function.Value, args);
        }

        LLVMValueRef BeginExport(string name, LLVMTypeRef[] paramTypes, int expectedState)
        {
            var wrapper = module.AddFunction(name, LLVMTypeRef.CreateFunction(intType, paramTypes));
            wrapper.FunctionCallConv = (uint)LLVMCallConv.LLVMCCallConv;
            wrapper.Visibility = LLVMVisibility.LLVMDefaultVisibility;
            if (_triple.Contains("windows", StringComparison.Ordinal))
            {
                wrapper.DLLStorageClass = LLVMDLLStorageClass.LLVMDLLExportStorageClass;
            }

            builder.PositionAtEnd(context.AppendBasicBlock(wrapper, "entry"));
            var status = Call("arc_library_begin", Int(expectedState));
            var accepted = context.AppendBasicBlock(wrapper, "accepted");
            var rejected = context.AppendBasicBlock(wrapper, "rejected");
            var success = builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, status, zero, "entered");
            builder.BuildCondBr(success, accepted, rejected);
            builder.PositionAtEnd(rejected);
            builder.BuildRet(status);
            builder.PositionAtEnd(accepted);
            return wrapper;
        }

        var roots = EmitStaticRoots(context, module, out var rootCount, includeTypeFailures: true);
        var weakRoots = EmitStaticRoots(context, module, out var weakCount, weak: true);
        BeginExport("arc_library_init", [], 0);
        Call("arc_set_exception_types", EmitExceptionTypeTable(context, module), Count(RuntimeExceptionTypes.Length));
        Call("arc_set_roots", roots, Count(rootCount));
        builder.BuildRet(Call("arc_library_end", Int(1)));

        BeginExport("arc_library_shutdown", [], 1);
        if (_program.ClearAsyncScheduler is { } clearAsyncScheduler)
        {
            Call(clearAsyncScheduler.MangledName);
        }

        Call("arc_library_clear", roots, Count(rootCount), weakRoots, Count(weakCount));
        builder.BuildRet(Call("arc_library_end", Int(2)));

        foreach (var export in _program.Exports)
        {
            var hasResult = export.Method.ReturnType.Kind != TypeKind.Void;
            var paramTypes = export.Method.Parameters.Select(p => Type(p.Type.LlvmType)).ToArray();
            var wrapper = BeginExport(export.EntryPoint, hasResult ? [.. paramTypes, pointer] : paramTypes, 1);
            var resultSlot = hasResult ? wrapper.GetParam((uint)paramTypes.Length) : default;
            if (hasResult)
            {
                var valid = context.AppendBasicBlock(wrapper, "result.valid");
                var invalid = context.AppendBasicBlock(wrapper, "result.invalid");
                var nonNull = builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, resultSlot,
                    LLVMValueRef.CreateConstNull(pointer), "has.result");
                builder.BuildCondBr(nonNull, valid, invalid);
                builder.PositionAtEnd(invalid);
                Call("arc_library_end", Int(-1));
                builder.BuildRet(Int(5));
                builder.PositionAtEnd(valid);
            }

            var args = new LLVMValueRef[paramTypes.Length];
            for (var i = 0; i < args.Length; i++)
            {
                args[i] = wrapper.GetParam((uint)i);
            }

            var result = Call(export.Method.MangledName, args);
            var status = Call("arc_library_end", Int(-1));
            if (hasResult)
            {
                var store = context.AppendBasicBlock(wrapper, "result.store");
                var done = context.AppendBasicBlock(wrapper, "done");
                var success = builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, status, zero, "returned");
                builder.BuildCondBr(success, store, done);
                builder.PositionAtEnd(store);
                builder.BuildStore(result, resultSlot);
                builder.BuildBr(done);
                builder.PositionAtEnd(done);
            }

            builder.BuildRet(status);
        }
    }
}

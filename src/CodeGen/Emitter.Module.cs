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

            if (!_library)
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

    private LLVMValueRef EmitStaticRoots(LLVMContextRef context, LLVMModuleRef module, out int count)
    {
        var roots = new List<LLVMValueRef>();
        foreach (var type in _program.Types)
        {
            foreach (var field in type.StaticFields)
            {
                if (field.IsWeak)
                {
                    continue;
                }

                var address = module.GetNamedGlobal(field.MangledStatic[1..]);
                if (field.Type.IsReferenceType)
                {
                    roots.Add(address);
                }
                else if (field.Type.Kind == TypeKind.Struct)
                {
                    AddStructRoots(context, roots, field.Type, address, 0);
                }
            }
        }

        count = roots.Count;
        return count == 0 ? default : AddPointerTable(module, context.CreatePointerType(0), "arc_static_roots", roots.ToArray());
    }

    private static void AddStructRoots(LLVMContextRef context, List<LLVMValueRef> roots, TypeSymbol type, LLVMValueRef address, int offset)
    {
        foreach (var field in type.InstanceFields)
        {
            if (field.IsWeak)
            {
                continue;
            }

            var fieldOffset = offset + field.ByteOffset;
            if (field.Type.IsReferenceType)
            {
                var index = LLVMValueRef.CreateConstInt(context.Int64Type, (ulong)fieldOffset);
                roots.Add(LLVMValueRef.CreateConstGEP2(context.Int8Type, address, [index]));
            }
            else if (field.Type.Kind == TypeKind.Struct)
            {
                AddStructRoots(context, roots, field.Type, address, fieldOffset);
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
        var main = module.AddFunction("main", LLVMTypeRef.CreateFunction(intType, []));
        using var builder = context.CreateBuilder();
        builder.PositionAtEnd(context.AppendBasicBlock(main, "entry"));

        LLVMValueRef Call(string name, params LLVMValueRef[] args)
        {
            var function = module.GetNamedFunction(name);
            return builder.BuildCall2(function.GlobalValueType, function, args);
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
        var result = Call(entry.MangledName);

        var exception = module.GetNamedGlobal("arc_exception");
        var pointerType = exception.GlobalValueType;
        var nullPointer = LLVMValueRef.CreateConstNull(pointerType);
        if (_program.ClearAsyncScheduler is { } clearAsyncScheduler)
        {
            var restore = context.AppendBasicBlock(main, "main.restore");
            var cleaned = context.AppendBasicBlock(main, "main.cleaned");
            var entryException = builder.BuildLoad2(pointerType, exception, "entry.exception");
            builder.BuildStore(nullPointer, exception);
            Call(clearAsyncScheduler.MangledName);
            var failed = builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, entryException, nullPointer, "entry.failed");
            builder.BuildCondBr(failed, restore, cleaned);
            builder.PositionAtEnd(restore);
            Call("arc_assign_take", exception, entryException);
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
        var pending = builder.BuildLoad2(pointerType, exception, "pending");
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
}

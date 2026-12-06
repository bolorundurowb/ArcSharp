using System.Text;
using ArcSharp.Binding;
using LLVMSharp.Interop;

namespace ArcSharp.CodeGen;

public sealed partial class Emitter
{
    public bool TryEmitModule(LLVMContextRef context, out LLVMModuleRef module, out string error)
    {
        // LLVMParseIRInContext takes ownership of the buffer.
        var input = LLVMMemoryBufferRef.CreateWithMemoryRangeCopy(Encoding.UTF8.GetBytes(EmitText()), "arcsharp.ll");
        if (!context.TryParseIR(input, out module, out error))
        {
            return false;
        }

        try
        {
            EmitMain(context, module);
            return true;
        }
        catch
        {
            module.Dispose();
            throw;
        }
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
        if (_staticRootCount > 0)
        {
            Call("arc_set_roots", module.GetNamedGlobal("arc_static_roots"),
                LLVMValueRef.CreateConstInt(longType, (ulong)_staticRootCount));
        }

        if (_program.Entry is not { } entry)
        {
            builder.BuildRet(zero);
            return;
        }

        Call("arc_set_exception_types", module.GetNamedGlobal("arc_exception_types"),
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

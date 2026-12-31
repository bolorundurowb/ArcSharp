using System.Globalization;
using System.Text;
using LLVMSharp.Interop;

namespace ArcSharp.CodeGen;

public sealed partial class Emitter
{
    private readonly record struct Argument(string Type, string Value)
    {
        public Argument(string type, int value) : this(type, value.ToString(CultureInfo.InvariantCulture)) { }
        public Argument(string type, long value) : this(type, value.ToString(CultureInfo.InvariantCulture)) { }
    }

    private LLVMContextRef _context;
    private LLVMModuleRef _module;
    private LLVMBuilderRef _builder;
    private LLVMBuilderRef _entryBuilder;
    private LLVMValueRef _function;
    private readonly Dictionary<string, LLVMTypeRef> _types = [];
    private readonly Dictionary<string, LLVMValueRef> _globals = [];
    private readonly Dictionary<string, (LLVMValueRef Value, LLVMTypeRef Type)> _functions = [];
    private LLVMTypeRef _pointerType;
    private readonly Dictionary<string, LLVMValueRef> _values = [];
    private readonly Dictionary<string, LLVMBasicBlockRef> _blocks = [];

    private LLVMTypeRef Type(string type)
    {
        if (type == "ptr" || type == "i8*")
        {
            return _pointerType;
        }

        if (!_types.TryGetValue(type, out var result))
        {
            result = type switch
            {
                "void" => _context.VoidType,
                "float" => _context.FloatType,
                "double" => _context.DoubleType,
                _ when type.StartsWith('i') => _context.GetIntType(uint.Parse(type.AsSpan(1), CultureInfo.InvariantCulture)),
                _ when type.StartsWith('[') => LLVMTypeRef.CreateArray(_context.Int64Type,
                    uint.Parse(type.AsSpan(1, type.IndexOf(' ') - 1), CultureInfo.InvariantCulture)),
                _ => throw new InvalidOperationException($"Unknown backend type '{type}'.")
            };
            _types.Add(type, result);
        }

        return result;
    }

    private void DefineStruct(string name, params string[] fields)
    {
        var type = _context.CreateNamedStruct(name[1..]);
        type.StructSetBody(fields.Select(Type).ToArray(), false);
        _types.Add(name, type);
    }

    private LLVMValueRef Value(string type, string operand)
    {
        if (_values.TryGetValue(operand, out var value))
        {
            return value;
        }

        if (operand.StartsWith('@'))
        {
            if (_globals.TryGetValue(operand, out var global))
            {
                return global;
            }

            var symbol = operand[1..];
            if (_functions.TryGetValue(symbol, out var declared))
            {
                return declared.Value;
            }

            global = _module.GetNamedGlobal(symbol);
            if (global.Handle != IntPtr.Zero)
            {
                _globals.Add(operand, global);
                return global;
            }

            var function = LookupFunction(symbol).Value;
            if (function.Handle != IntPtr.Zero)
            {
                return function;
            }
        }

        var llvmType = Type(type);
        return operand switch
        {
            "null" or "zeroinitializer" => LLVMValueRef.CreateConstNull(llvmType),
            "true" => LLVMValueRef.CreateConstInt(llvmType, 1),
            "false" => LLVMValueRef.CreateConstInt(llvmType, 0),
            _ when operand.StartsWith("0x", StringComparison.Ordinal) =>
                LLVMValueRef.CreateConstReal(llvmType,
                    BitConverter.Int64BitsToDouble(long.Parse(operand.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture))),
            _ when type is "float" or "double" =>
                LLVMValueRef.CreateConstReal(llvmType, double.Parse(operand, CultureInfo.InvariantCulture)),
            _ when operand.Length > 0 && (char.IsAsciiDigit(operand[0]) || operand[0] == '-') =>
                LLVMValueRef.CreateConstIntOfString(llvmType, operand, 10),
            _ => throw new InvalidOperationException($"Unknown operand '{operand}' in '{_function.Name}'.")
        };
    }

    private LLVMValueRef Value(Argument argument) => Value(argument.Type, argument.Value);

    private LLVMValueRef Global(string name, LLVMTypeRef type)
    {
        if (!_globals.TryGetValue(name, out var global))
        {
            var symbol = name[1..];
            global = _module.GetNamedGlobal(symbol);
            if (global.Handle == IntPtr.Zero)
            {
                global = _module.AddGlobal(type, symbol);
            }

            _globals.Add(name, global);
        }

        return global;
    }

    private void DefineGlobal(string name, LLVMTypeRef type, LLVMValueRef initializer,
        bool isPrivate = false, bool isConstant = false)
    {
        var global = Global(name, type);
        if (isPrivate)
        {
            global.Linkage = LLVMLinkage.LLVMPrivateLinkage;
        }

        global.IsGlobalConstant = isConstant;
        global.Initializer = initializer;
    }

    private LLVMValueRef RecordConstant(string name, params string[] operands)
    {
        var type = Type(name);
        var fields = type.GetStructElementTypes();
        var values = operands.Select((operand, index) => ValueForField(fields[index], operand)).ToArray();
        return LLVMValueRef.CreateConstNamedStruct(type, values);
    }

    private LLVMValueRef ValueForField(LLVMTypeRef type, string operand) => type.Kind == LLVMTypeKind.LLVMPointerTypeKind
        ? Value("ptr", operand)
        : LLVMValueRef.CreateConstIntOfString(type, operand, 10);

    private void DefineRecord(string name, string type, bool isPrivate, bool isConstant, params string[] operands) =>
        DefineGlobal(name, Type(type), RecordConstant(type, operands), isPrivate, isConstant);

    private string DefineUtf8(string name, string text)
    {
        var data = CreateDataArray(_context.Int8Type, Encoding.UTF8.GetBytes(text + '\0'));
        DefineGlobal(name, data.TypeOf, data, isPrivate: true, isConstant: true);
        return name;
    }

    private static unsafe LLVMValueRef CreateDataArray(LLVMTypeRef type, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return LLVMValueRef.CreateConstArray(type, Array.Empty<LLVMValueRef>());
        }

        // LLVM infers the element count from the raw byte length in host endianness.
        fixed (byte* data = bytes)
        {
            return LLVM.ConstDataArray(type, (sbyte*)data, (nuint)bytes.Length);
        }
    }

    private string EmitConstantTable(string name, string elementType, IReadOnlyList<LLVMValueRef> elements)
    {
        if (elements.Count == 0)
        {
            return "null";
        }

        var initializer = LLVMValueRef.CreateConstArray(Type(elementType), elements.ToArray());
        DefineGlobal(name, initializer.TypeOf, initializer, isPrivate: true, isConstant: true);
        return name;
    }

    private LLVMTypeRef FunctionType(string result, IEnumerable<string> parameters) =>
        LLVMTypeRef.CreateFunction(Type(result), parameters.Select(Type).ToArray());

    private void Declare(string name, string result, params string[] parameters)
    {
        var type = FunctionType(result, parameters);
        var function = _module.AddFunction(name, type);
        _functions.TryAdd(name, (function, type));
    }

    // These helpers run only when a check has failed. `cold` moves the call out
    // of the hot path. It makes no claim about side effects, because raising an
    // exception allocates and can release the previous one.
    private void DeclareFailureHelper(string name, params string[] parameters)
    {
        Declare(name, "void", parameters);
        _functions[name].Value.AddAttributeAtIndex(LLVMAttributeIndex.LLVMAttributeFunctionIndex,
            _context.CreateEnumAttribute("cold", 0));
    }

    private (LLVMValueRef Value, LLVMTypeRef Type) LookupFunction(string name)
    {
        if (_functions.TryGetValue(name, out var function))
        {
            return function;
        }

        var value = _module.GetNamedFunction(name);
        if (value.Handle == IntPtr.Zero)
        {
            return default;
        }

        function = (value, value.GlobalValueType);
        _functions.Add(name, function);
        return function;
    }

    private void BeginFunction(string name, Argument[] parameters, bool prologue = false)
    {
        _function = LookupFunction(name).Value;
        _values.Clear();
        _blocks.Clear();
        _tmp = _lbl = 0;
        _builder.CurrentDebugLocation2 = default;
        _entryBuilder.CurrentDebugLocation2 = default;

        for (var index = 0; index < parameters.Length; index++)
        {
            var parameter = _function.GetParam((uint)index);
            parameter.Name = parameters[index].Value[1..];
            Name(parameters[index].Value, parameter);
        }

        if (prologue)
        {
            // Temporaries found while lowering still need storage that dominates every exit.
            _entryBuilder.PositionAtEnd(_context.AppendBasicBlock(_function, "prologue"));
        }

        Label("entry");
    }

    private void EndFunction()
    {
        if (_entryBuilder.InsertBlock.Handle != IntPtr.Zero)
        {
            _entryBuilder.CurrentDebugLocation2 = default;
            _entryBuilder.BuildBr(Block("entry"));
            _entryBuilder.ClearInsertionPosition();
        }

        _builder.CurrentDebugLocation2 = default;
    }

    private LLVMBasicBlockRef Block(string name)
    {
        if (!_blocks.TryGetValue(name, out var block))
        {
            block = _context.AppendBasicBlock(_function, name);
            _blocks.Add(name, block);
        }

        return block;
    }

    private void Label(string name)
    {
        _block = name;
        _builder.PositionAtEnd(Block(name));
        _terminated = false;
    }

    private void Name(string name, LLVMValueRef value) => _values.Add(name, value);
    private void Name(string name, string value) => Name(name, _values[value]);

    private string Record(LLVMValueRef value)
    {
        var name = T();
        Name(name, value);
        return name;
    }

    private LLVMBuilderRef Builder
    {
        get
        {
            EnsureBlock();
            return _builder;
        }
    }

    private LLVMValueRef Allocate(LLVMBuilderRef builder, string type, string? count) =>
        count == null ? builder.BuildAlloca(Type(type)) : builder.BuildArrayAlloca(Type(type), Value("i64", count));

    private string EntryAlloca(string type, string? count = null) => Record(Allocate(_entryBuilder, type, count));

    private string Alloca(string type, string? count = null, uint alignment = 0)
    {
        var slot = Allocate(Builder, type, count);
        if (alignment > 0)
        {
            slot.Alignment = alignment;
        }

        return Record(slot);
    }

    private string Load(string type, string address) => Record(Builder.BuildLoad2(Type(type), Value("ptr", address)));
    private void Store(string type, string operand, string address) =>
        Builder.BuildStore(Value(type, operand), Value("ptr", address));
    private void EntryStore(string type, string operand, string address) =>
        _entryBuilder.BuildStore(Value(type, operand), Value("ptr", address));

    private string Gep(string type, string address, Argument[] indices) =>
        Record(Builder.BuildGEP2(Type(type), Value("ptr", address), indices.Select(Value).ToArray()));

    private string Call(string name, Argument[] arguments) => Record(EmitCall(Builder, name, arguments));

    private void EntryCall(string name, Argument[] arguments)
    {
        _entryBuilder.CurrentDebugLocation2 = _builder.CurrentDebugLocation2;
        EmitCall(_entryBuilder, name, arguments);
        _entryBuilder.CurrentDebugLocation2 = default;
    }

    private LLVMValueRef EmitCall(LLVMBuilderRef builder, string name, Argument[] arguments)
    {
        var function = LookupFunction(name);
        if (function.Value.Handle == IntPtr.Zero)
        {
            throw new InvalidOperationException($"Unknown function '{name}'.");
        }

        return BuildCall(builder, function.Type, function.Value, arguments);
    }

    private LLVMValueRef BuildCall(LLVMBuilderRef builder, LLVMTypeRef type, LLVMValueRef function, Argument[] arguments)
    {
        Span<LLVMValueRef> values = arguments.Length <= 16
            ? stackalloc LLVMValueRef[arguments.Length]
            : new LLVMValueRef[arguments.Length];
        for (var i = 0; i < arguments.Length; i++)
        {
            values[i] = Value(arguments[i]);
        }

        return builder.BuildCall2(type, function, values, ReadOnlySpan<char>.Empty);
    }

    private string IndirectCall(string result, string target, Argument[] arguments) =>
        Record(BuildCall(Builder, FunctionType(result, arguments.Select(argument => argument.Type)), Value("ptr", target), arguments));

    private string Binary(LLVMOpcode opcode, string type, string left, string right) =>
        Record(Builder.BuildBinOp(opcode, Value(type, left), Value(type, right)));

    private string FloatNegate(string type, string operand) => Record(Builder.BuildFNeg(Value(type, operand)));

    private string Cast(LLVMOpcode opcode, string type, string operand, string resultType) =>
        Record(Builder.BuildCast(opcode, Value(type, operand), Type(resultType)));

    private string Compare(LLVMIntPredicate predicate, string type, string left, string right) =>
        Record(Builder.BuildICmp(predicate, Value(type, left), Value(type, right)));

    private string FloatCompare(LLVMRealPredicate predicate, string type, string left, string right) =>
        Record(Builder.BuildFCmp(predicate, Value(type, left), Value(type, right)));

    private string Select(string condition, string type, string whenTrue, string whenFalse) =>
        Record(Builder.BuildSelect(Value("i1", condition), Value(type, whenTrue), Value(type, whenFalse)));

    private string Insert(string type, string aggregate, Argument operand, uint index) =>
        Record(Builder.BuildInsertValue(Value(type, aggregate), Value(operand), index));

    private string Extract(string type, string aggregate, uint index) =>
        Record(Builder.BuildExtractValue(Value(type, aggregate), index));

    private string Phi(string type, (string Value, string Label)[] incoming)
    {
        var phi = Builder.BuildPhi(Type(type));
        phi.AddIncoming(incoming.Select(arm => Value(type, arm.Value)).ToArray(),
            incoming.Select(arm => Block(arm.Label)).ToArray(), (uint)incoming.Length);
        return Record(phi);
    }

    private void Jump(string target)
    {
        Builder.BuildBr(Block(target));
        _terminated = true;
    }

    private void Branch(string condition, string whenTrue, string whenFalse)
    {
        Builder.BuildCondBr(Value("i1", condition), Block(whenTrue), Block(whenFalse));
        _terminated = true;
    }

    private void Return()
    {
        Builder.BuildRetVoid();
        _terminated = true;
    }

    private void Return(string type, string value)
    {
        Builder.BuildRet(Value(type, value));
        _terminated = true;
    }

    private void Unreachable()
    {
        Builder.BuildUnreachable();
        _terminated = true;
    }
}

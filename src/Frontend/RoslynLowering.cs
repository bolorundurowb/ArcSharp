using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using ArcSharp.Binding;
using ArcSharp.Diagnostics;
using ArcSharp.Syntax;
using BoundKind = ArcSharp.Binding.TypeKind;
using Diagnostic = ArcSharp.Diagnostics.Diagnostic;
using DiagnosticSeverity = ArcSharp.Diagnostics.DiagnosticSeverity;
using RefKind = ArcSharp.Syntax.RefKind;
using RoslynKind = Microsoft.CodeAnalysis.TypeKind;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ArcSharp.Frontend;

// Lowers a Roslyn compilation into the bound tree the emitter already consumes.
// Layout, vtables, and interface selectors stay on that tree. Open generic
// definitions are not emitted; each closed use becomes its own type.
sealed partial class RoslynLowering
{
    private readonly IReadOnlyDictionary<SyntaxTree, string> _origins;
    private readonly Dictionary<TypeSymbol, Location?> _typeLocations = [];
    private readonly CSharpCompilation _compilation;
    private readonly List<(string file, Diagnostic d)> _diags;
    private readonly bool _lowerAll;
    private readonly HashSet<(SyntaxTree? tree, int line, int column, string id)> _seen = [];
    private readonly Dictionary<ITypeSymbol, TypeSymbol> _substitution = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<INamedTypeSymbol, TypeSymbol> _named = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<string, TypeSymbol> _generic = [];
    private readonly Dictionary<MemberKey, FieldSymbol> _fields = [];
    private readonly Dictionary<TypeSymbol, List<(FieldSymbol Field, EqualsValueClauseSyntax Syntax)>> _fieldInitialisers = [];
    private readonly Dictionary<MemberKey, MethodSymbol> _methods = [];
    private readonly Dictionary<MethodSymbol, int> _selectors = [];
    private readonly Dictionary<TypeSymbol, INamedTypeSymbol> _sources = [];
    private readonly Dictionary<MethodSymbol, MethodSymbol> _dispatchRoots = [];
    private readonly List<(MethodSymbol Root, IMethodSymbol Definition)> _genericRoots = [];
    private readonly HashSet<(MethodSymbol Root, TypeSymbol Type)> _resolvedRoots = [];
    private readonly Dictionary<string, TypeSymbol> _arrays = [];
    private readonly Dictionary<string, TypeSymbol> _weakRefs = [];
    private readonly Dictionary<TypeSymbol, FieldSymbol> _structBoxes = [];
    private readonly Dictionary<TypeSymbol, TypeSymbol> _nullableTypes = [];
    private readonly Dictionary<TypeSymbol, INamedTypeSymbol> _variantInterfaces = [];
    private readonly HashSet<TypeSymbol> _filled = [];
    private readonly HashSet<MethodSymbol> _queued = [];
    private readonly Queue<PendingBody> _bodies = [];
    private readonly HashSet<ISymbol> _reported = new(SymbolEqualityComparer.Default);

    private readonly TypeSymbol _int, _long, _bool, _char, _float, _double;
    private readonly TypeSymbol _byte, _sbyte, _short, _ushort, _uint, _ulong;
    private readonly TypeSymbol _void, _string, _null, _error, _object, _disposable;
    private int _depth;
    private int _count;
    private int _localId;
    private int _usingId;
    private TypeSymbol _currentType = null!;
    private MethodSymbol _currentMethod = null!;
    private List<LocalSymbol> _methodLocals = [];
    private readonly Stack<BoundExpr> _initialiserTargets = [];
    private readonly Dictionary<ILocalSymbol, LocalSymbol> _locals = new(SymbolEqualityComparer.Default);

    internal RoslynLowering(CSharpCompilation compilation, List<(string file, Diagnostic d)> diags,
        IReadOnlyDictionary<SyntaxTree, string> origins, bool lowerAll = false)
    {
        _compilation = compilation;
        _diags = diags;
        _origins = origins;
        _lowerAll = lowerAll;
        _int = Prim("int");
        _long = Prim("long");
        _bool = Prim("bool");
        _char = Prim("char");
        _float = Prim("float");
        _double = Prim("double");
        _byte = Prim("byte");
        _sbyte = Prim("sbyte");
        _short = Prim("short");
        _ushort = Prim("ushort");
        _uint = Prim("uint");
        _ulong = Prim("ulong");
        _void = new TypeSymbol { Name = "void", Kind = BoundKind.Void };
        _string = new TypeSymbol { Name = "string", ReflectionName = "String", Kind = BoundKind.String };
        _null = new TypeSymbol { Name = "<null>", Kind = BoundKind.Class };
        _error = new TypeSymbol { Name = "<error>", Kind = BoundKind.Error };
        _object = new TypeSymbol { Name = "object", ReflectionName = "Object", Kind = BoundKind.Class, HeapSize = 24, LayoutDone = true };
        _disposable = new TypeSymbol { Name = "IDisposable", Kind = BoundKind.Interface };
        var dispose = compilation.GetTypeByMetadataName("System.IDisposable")
            ?.GetMembers("Dispose").OfType<IMethodSymbol>().FirstOrDefault();
        if (dispose != null)
        {
            var method = new MethodSymbol
            {
                Name = "Dispose",
                Owner = _disposable,
                ReturnType = _void,
                IsAbstract = true,
                IsPublic = true
            };
            _disposable.Methods.Add(method);
            _methods[new MemberKey(dispose, _disposable)] = method;
            _selectors[method] = _selectors.Count;
        }

        static TypeSymbol Prim(string name) => new() { Name = name, Kind = BoundKind.Primitive };
    }

    public void Lower(BoundProgram program)
    {
        if (HasRoslynError())
        {
            return;
        }

        program.Types.Add(_disposable);
        foreach (var tree in _compilation.SyntaxTrees)
        {
            var model = _compilation.GetSemanticModel(tree);
            var coreLibrary = tree.FilePath.StartsWith("corelib/", StringComparison.Ordinal);
            foreach (var declaration in SyntaxInventory.For(tree).Types)
            {
                if (model.GetDeclaredSymbol(declaration) is not INamedTypeSymbol symbol)
                {
                    continue;
                }

                if (symbol.ContainingType?.IsGenericType == true)
                {
                    Report(declaration, "types nested in generic types are not supported", DiagnosticCatalog.UnsupportedConstructId);
                    continue;
                }

                if (symbol.IsGenericType)
                {
                    continue;
                }

                // User types stay in the program even when unused, so cycle and
                // definite-assignment checks still see them. Core library types
                // are filled when a reachable body or the runtime needs them.
                if (_lowerAll || !coreLibrary)
                {
                    EnsureFilled(symbol);
                }
            }
        }

        foreach (var name in RequiredRuntimeTypes)
        {
            if (_compilation.GetTypeByMetadataName(name) is { } runtimeType)
            {
                EnsureFilled(runtimeType);
            }
        }

        var roslynEntry = _compilation.GetEntryPoint(default);
        if (roslynEntry != null && MapMethod(roslynEntry, roslynEntry.Locations.FirstOrDefault()) is { } entry)
        {
            program.Entry = roslynEntry.ReturnType is INamedTypeSymbol entryReturn
                && entryReturn.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks"
                && entryReturn.Name == "Task"
                ? WrapAsyncEntry(entry)
                : entry;
        }

        DrainBodies();

        // Discover scheduler use through transitive bodies and implementations
        // before rooting its cleanup, which itself can queue more bodies.
        var scheduler = _compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.AsyncScheduler");
        if (scheduler != null && _named.ContainsKey(scheduler)
            && scheduler.GetMembers("Clear").OfType<IMethodSymbol>().FirstOrDefault() is { } clear)
        {
            program.ClearAsyncScheduler = MapMethod(clear);
            DrainBodies();
        }

        program.Types.AddRange(_named.Values.Where(t => t.Kind is BoundKind.Class or BoundKind.Struct or BoundKind.Interface));
        program.Types.AddRange(_generic.Values);
        program.Types.AddRange(_structBoxes.Values.Select(field => field.Owner));
        program.Types.AddRange(_nullableTypes.Values);
        program.Types.AddRange(_lambdaTypes);
        if (_jsonPlans != null)
        {
            program.Types.Add(_jsonPlans);
        }
        if (_usesReflection)
        {
            _fieldInfo.BaseType = _memberInfo;
            _methodInfo.BaseType = _memberInfo;
            _reflectionBases["Enum"].BaseType = _reflectionBases["ValueType"];
            _reflectionBases["MulticastDelegate"].BaseType = _reflectionBases["Delegate"];
            program.Reflection = new ReflectionTypes(_reflectionType, _fieldInfo, _methodInfo, _string, _object, _reflectionBases);
            program.Types.AddRange([_reflectionType, _memberInfo, _fieldInfo, _methodInfo]);
        }

        if (_usesReflection || _usesObjectAllocation)
        {
            program.Types.Add(_object);
        }
        if (_decimal != null)
        {
            program.Types.Add(_decimal);
        }

        MapVariantInterfaces(program.Types);
        program.InterfaceSelectorCount = AssignInterfaceTestSlots(program.Types);
        program.MethodBodies.AddRange(_readyBodies);

        DefiniteAssignment.Analyze(program, (method, msg) => Report(MethodLocation(method), msg, "ARC2100", DiagnosticSeverity.Warning));
        CycleAnalysis.Analyze(program, (type, msg) =>
            Report(_typeLocations.GetValueOrDefault(type), msg, DiagnosticCatalog.PossibleStrongCycleId, DiagnosticSeverity.Warning));
        CollectNativeExports(program);

        if (_compilation.Options.OutputKind == OutputKind.DynamicallyLinkedLibrary)
        {
            return;
        }

        if (program.Entry == null)
        {
            Report(Location.None, "no supported static 'Main' entry point found", "ARC2050");
        }
    }

    private void DrainBodies()
    {
        // Lowering a body can reach a new generic instantiation, and resolving
        // an implementation queues a body, so the two repeat until neither adds work.
        bool resolved;
        do
        {
            while (_bodies.Count > 0)
            {
                LowerBody(_bodies.Dequeue());
            }

            resolved = ResolveGenericDispatch();
        }
        while (resolved || _bodies.Count > 0);
    }

    private void CollectNativeExports(BoundProgram program)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tree in _compilation.SyntaxTrees)
        {
            var inventory = SyntaxInventory.For(tree);
            var candidates = _lowerAll ? inventory.Methods : inventory.ExportCandidates;
            if (candidates.Count == 0)
            {
                continue;
            }

            var model = _compilation.GetSemanticModel(tree);
            foreach (var declaration in candidates)
            {
                if (model.GetDeclaredSymbol(declaration) is not IMethodSymbol method)
                {
                    continue;
                }

                var attr = method.GetAttributes().FirstOrDefault(a =>
                    a.AttributeClass?.Name == "UnmanagedCallersOnlyAttribute"
                    && a.AttributeClass.ContainingNamespace.ToDisplayString() == "System.Runtime.InteropServices");
                if (attr == null)
                {
                    continue;
                }

                var location = declaration.Identifier.GetLocation();
                if (!method.IsStatic)
                {
                    Report(location, "native export method must be static", "ARC2019");
                    continue;
                }

                if (method.IsGenericMethod || method.ContainingType.IsGenericType)
                {
                    Report(location, "native export method cannot be generic or declared in a generic type", "ARC2019");
                    continue;
                }

                string? entryPoint = null;
                var hasCallConvs = false;
                foreach (var arg in attr.NamedArguments)
                {
                    if (arg.Key == "EntryPoint")
                    {
                        entryPoint = arg.Value.Value as string;
                    }
                    else if (arg.Key == "CallConvs" && !arg.Value.IsNull)
                    {
                        hasCallConvs = true;
                    }
                }

                if (hasCallConvs)
                {
                    Report(location, "native export 'CallConvs' is not supported; exports use the platform C calling convention", "ARC2019");
                    continue;
                }

                if (string.IsNullOrEmpty(entryPoint) || !IsValidCIdentifier(entryPoint))
                {
                    Report(location, "native export requires a valid C identifier in 'EntryPoint'", "ARC2019");
                    continue;
                }

                if (entryPoint.StartsWith("arc_", StringComparison.Ordinal)
                    || entryPoint.StartsWith("ARCSHARP_", StringComparison.Ordinal))
                {
                    Report(location, $"native export name '{entryPoint}' uses a reserved prefix ('arc_' or 'ARCSHARP_')", "ARC2019");
                    continue;
                }

                if (!seen.Add(entryPoint))
                {
                    Report(location, $"duplicate native export name '{entryPoint}'", "ARC2020");
                    continue;
                }

                var invalidSignature = false;
                if (!IsSupportedExportReturnType(method.ReturnType))
                {
                    Report(location, $"native export '{entryPoint}' has unsupported return type '{method.ReturnType.ToDisplayString()}'", "ARC2019");
                    invalidSignature = true;
                }

                foreach (var param in method.Parameters)
                {
                    if (param.RefKind != Microsoft.CodeAnalysis.RefKind.None || param.IsParams)
                    {
                        Report(location, $"native export '{entryPoint}' parameter '{param.Name}' cannot use ref, out, in or params", "ARC2019");
                        invalidSignature = true;
                    }
                    else if (!IsSupportedExportParamType(param.Type))
                    {
                        Report(location, $"native export '{entryPoint}' has unsupported parameter type '{param.Type.ToDisplayString()}'", "ARC2019");
                        invalidSignature = true;
                    }
                }

                if (invalidSignature)
                {
                    continue;
                }

                if (MapMethod(method, location) is { } mapped)
                {
                    program.Exports.Add(new NativeExport(entryPoint, mapped));
                }
            }
        }
    }

    private static bool IsValidCIdentifier(string name)
    {
        if (name.Length == 0 || !(char.IsAsciiLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        for (var i = 1; i < name.Length; i++)
        {
            if (!(char.IsAsciiLetterOrDigit(name[i]) || name[i] == '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSupportedExportParamType(ITypeSymbol type) => type.SpecialType is
        SpecialType.System_SByte or
        SpecialType.System_Byte or
        SpecialType.System_Int16 or
        SpecialType.System_UInt16 or
        SpecialType.System_Int32 or
        SpecialType.System_UInt32 or
        SpecialType.System_Int64 or
        SpecialType.System_UInt64 or
        SpecialType.System_Single or
        SpecialType.System_Double;

    private static bool IsSupportedExportReturnType(ITypeSymbol type) =>
        type.SpecialType == SpecialType.System_Void || IsSupportedExportParamType(type);

    // The runtime builds these exceptions, and a failed static constructor
    // wraps its cause in TypeInitializationException, even when user code
    // never names the types.
    private static readonly string[] RequiredRuntimeTypes =
    [
        "System.Exception",
        "System.NullReferenceException",
        "System.IndexOutOfRangeException",
        "System.InvalidCastException",
        "System.DivideByZeroException",
        "System.OverflowException",
        "System.ArrayTypeMismatchException",
        "System.ArgumentNullException",
        "System.ArgumentOutOfRangeException",
        "System.FormatException",
        "System.ArgumentException",
        "System.TypeInitializationException"
    ];

    private readonly List<BoundMethodBody> _readyBodies = [];

    private bool HasRoslynError() =>
        _diags.Exists(d => d.d.Severity == DiagnosticSeverity.Error && d.d.Id.StartsWith("CS", StringComparison.Ordinal));

    private TypeSymbol EnsureFilled(INamedTypeSymbol symbol)
    {
        var mapped = MapNamed(symbol, symbol.Locations.FirstOrDefault());
        return mapped;
    }

    private TypeSymbol MapType(ITypeSymbol? type, Location? location = null)
    {
        if (type == null || type.TypeKind == RoslynKind.Error)
        {
            return _error;
        }

        location ??= type.Locations.FirstOrDefault();
        if (type is ITypeParameterSymbol parameter)
        {
            if (_substitution.TryGetValue(parameter, out var substituted))
            {
                return substituted;
            }

            if (parameter.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.LocalFunction }
                && _localTypeArguments.TryGetValue(LocalTypeParameterKey(parameter), out var localArgument))
            {
                return localArgument;
            }

            Report(location, $"type parameter '{parameter.Name}' is not instantiated", "ARC2013");
            return _error;
        }

        if (type is IArrayTypeSymbol array)
        {
            if (array.Rank != 1 || array.ElementType is IArrayTypeSymbol)
            {
                Report(location, "jagged and multidimensional arrays are not supported", DiagnosticCatalog.UnsupportedConstructId);
                return _error;
            }

            var element = MapType(array.ElementType, location);
            var key = element.Name + "[]";
            if (!_arrays.TryGetValue(key, out var arrayType))
            {
                arrayType = new TypeSymbol { Name = key, Kind = BoundKind.Array, ElementType = element };
                _arrays[key] = arrayType;
            }

            return arrayType;
        }

        // A dynamic value is held as an object. RoslynDynamic.cs binds each
        // member access on it against the classes of the program.
        if (type is IDynamicTypeSymbol)
        {
            return _object;
        }

        if (type is IPointerTypeSymbol or IFunctionPointerTypeSymbol)
        {
            Report(location, $"type '{type.ToDisplayString()}' is not supported", DiagnosticCatalog.UnsupportedConstructId);
            return _error;
        }

        if (type is not INamedTypeSymbol named)
        {
            Report(location, $"type '{type.ToDisplayString()}' is not supported", DiagnosticCatalog.UnsupportedConstructId);
            return _error;
        }

        return MapNamed(named, location);
    }

    private TypeSymbol MapNamed(INamedTypeSymbol named, Location? location)
    {
        var primitive = Primitive(named);
        if (primitive != null)
        {
            primitive.ReflectionName = named.MetadataName;
            return primitive;
        }

        if (named.TypeKind == RoslynKind.Error)
        {
            return _error;
        }

        if (named.SpecialType == SpecialType.System_Decimal)
        {
            var decimalType = GetDecimalType();
            decimalType.ReflectionName = named.MetadataName;
            return decimalType;
        }

        if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            var element = MapType(named.TypeArguments[0], location);
            return element == _error ? _error : GetNullableType(element);
        }

        if (IsWeakReference(named))
        {
            var argument = named.TypeArguments.Length == 1 ? MapType(named.TypeArguments[0], location) : _error;
            var key = "WeakReference<" + argument.Name + ">";
            if (!_weakRefs.TryGetValue(key, out var weak))
            {
                weak = new TypeSymbol { Name = key, Kind = BoundKind.WeakRef, ElementType = argument, ReflectionName = named.MetadataName };
                _weakRefs[key] = weak;
            }

            return weak;
        }

        if (IsDisposable(named))
        {
            return _disposable;
        }

        if (named.SpecialType == SpecialType.System_Object)
        {
            return _object;
        }

        if (ReflectionLibraryType(named) is { } reflectionType)
        {
            _usesReflection = true;
            return reflectionType;
        }

        if (named.ToDisplayString() is "System.StringComparison" or "System.StringSplitOptions")
        {
            return _int;
        }

        // Roslyn recognises these interfaces by their core assembly identity.
        if (named.OriginalDefinition.SpecialType is not (
                SpecialType.System_Collections_IEnumerable or SpecialType.System_Collections_IEnumerator
                or SpecialType.System_Collections_Generic_IEnumerable_T or SpecialType.System_Collections_Generic_IEnumerator_T)
            && !SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, _compilation.Assembly))
        {
            Report(location, $"library type '{named.ToDisplayString()}' is not supported", DiagnosticCatalog.UnsupportedConstructId);
            return _error;
        }

        if (named.TypeKind == RoslynKind.Enum && named.ContainingType?.IsGenericType == true)
        {
            Report(location, "types nested in generic types are not supported", DiagnosticCatalog.UnsupportedConstructId);
            return _error;
        }

        if (named.IsAnonymousType && MentionsTypeParameter(named, location))
        {
            return _error;
        }

        if (named.IsGenericType)
        {
            var arguments = named.TypeArguments.Select(argument => MapType(argument, location)).ToList();
            if (arguments.Any(argument => argument == _error || argument == _void))
            {
                Report(location, "generic arguments must be valid non-void types", "ARC2013");
                return _error;
            }

            return Instantiate(named.OriginalDefinition, arguments, location);
        }

        if (_named.TryGetValue(named, out var existing))
        {
            return existing;
        }

        var created = CreateShell(named);
        _named.Add(named, created);
        if (named.EnumUnderlyingType is { } underlying)
        {
            created.EnumUnderlyingType = MapType(underlying, location);
        }
        else
        {
            Fill(created, named);
        }

        return created;
    }

    private TypeSymbol Instantiate(INamedTypeSymbol definition, List<TypeSymbol> arguments, Location? location)
    {
        var key = definition.ToDisplayString() + "<" + string.Join(",", arguments.Select(argument => argument.ToString())) + ">";
        if (_generic.TryGetValue(key, out var existing))
        {
            return existing;
        }

        if (_depth >= 64 || _count >= 1024)
        {
            Report(location, "generic specialisation limit exceeded (64 nested or 1024 total instantiations)", "ARC2013");
            return _error;
        }

        _depth++;
        _count++;
        var saved = new Dictionary<ITypeSymbol, TypeSymbol>(_substitution, SymbolEqualityComparer.Default);
        try
        {
            var created = CreateShell(definition);
            created.Name = SpecialisedName(created.Name, arguments);
            created.GenericDefinition = definition.Name;
            created.TypeArguments = arguments;
            _generic.Add(key, created);
            if (definition.TypeKind == RoslynKind.Interface
                && definition.TypeParameters.Any(parameter => parameter.Variance != VarianceKind.None))
            {
                _variantInterfaces.Add(created, definition);
            }

            _substitution.Clear();
            for (var i = 0; i < definition.TypeParameters.Length && i < arguments.Count; i++)
            {
                _substitution[definition.TypeParameters[i]] = arguments[i];
            }

            Fill(created, definition);
            return created;
        }
        finally
        {
            _substitution.Clear();
            foreach (var pair in saved)
            {
                _substitution[pair.Key] = pair.Value;
            }

            _depth--;
        }
    }

    private int _anonymousCount;

    private TypeSymbol CreateShell(INamedTypeSymbol symbol)
    {
        var kind = symbol.TypeKind switch
        {
            RoslynKind.Struct => BoundKind.Struct,
            RoslynKind.Enum => BoundKind.Enum,
            RoslynKind.Interface => BoundKind.Interface,
            _ => BoundKind.Class
        };
        var location = symbol.Locations.FirstOrDefault(item => item.IsInSource);
        var line = location == null ? 0 : location.GetLineSpan().StartLinePosition.Line + 1;
        var file = location?.SourceTree == null ? "" : Path.GetFileName(location.SourceTree.FilePath);
        var shell = new TypeSymbol
        {
            // Roslyn gives an anonymous type an empty name.
            Name = symbol.IsAnonymousType ? "$anonymous$" + _anonymousCount++ : QualifiedTypeName(symbol),
            ReflectionName = symbol.MetadataName,
            Kind = kind,
            IsAbstract = symbol.IsAbstract,
            DeclarationLine = line,
            SourceFile = file
        };
        _sources[shell] = symbol;
        _typeLocations[shell] = location;
        return shell;
    }

    private static string QualifiedTypeName(INamedTypeSymbol symbol)
    {
        if (symbol.ContainingType != null)
        {
            return QualifiedTypeName(symbol.ContainingType) + "." + symbol.Name;
        }

        return symbol.ContainingNamespace is { IsGlobalNamespace: false } ns
            ? ns.ToDisplayString() + "." + symbol.Name
            : symbol.Name;
    }

    private int _fillDepth;
    private readonly List<(TypeSymbol type, List<FieldSymbol> fields, List<MethodSymbol> methods)> _deferredLayouts = [];

    private void Fill(TypeSymbol type, INamedTypeSymbol symbol)
    {
        if (!_filled.Add(type))
        {
            return;
        }

        _fillDepth++;
        try
        {
            FillMembers(type, symbol);
        }
        finally
        {
            _fillDepth--;
            if (_fillDepth == 0)
            {
                DrainLayouts();
            }
        }
    }

    private void FillMembers(TypeSymbol type, INamedTypeSymbol symbol)
    {
        if (symbol.TypeKind == RoslynKind.Delegate)
        {
            FillDelegate(type, symbol);
            return;
        }

        if (symbol.BaseType != null
            && symbol.BaseType.SpecialType != SpecialType.System_Object
            && symbol.BaseType.SpecialType != SpecialType.System_ValueType
            && symbol.BaseType.SpecialType != SpecialType.System_Enum)
        {
            var baseType = MapType(symbol.BaseType, symbol.Locations.FirstOrDefault());
            if (baseType.Kind == BoundKind.Class)
            {
                type.BaseType = baseType;
            }
        }

        foreach (var iface in symbol.Interfaces)
        {
            // A record lists IEquatable<R>, which only its generated Equals satisfies.
            if (iface.SpecialType == SpecialType.System_Object
                || (symbol.IsRecord && iface.OriginalDefinition is { Name: "IEquatable", ContainingNamespace.Name: "System" }))
            {
                continue;
            }

            var mapped = MapType(iface, symbol.Locations.FirstOrDefault());
            if (mapped.Kind == BoundKind.Interface && !type.Interfaces.Contains(mapped))
            {
                type.Interfaces.Add(mapped);
            }
        }

        var declaredFields = new List<FieldSymbol>();
        var declaredMethods = new List<MethodSymbol>();
        foreach (var member in symbol.GetMembers())
        {
            switch (member)
            {
                case IFieldSymbol field when !field.IsImplicitlyDeclared && !field.IsConst:
                    declaredFields.Add(CreateField(type, field));
                    break;
                case IPropertySymbol { IsImplicitlyDeclared: true, Name: "EqualityContract" } when symbol.IsRecord:
                    break;
                case IPropertySymbol property:
                    CreateProperty(type, property, declaredFields, declaredMethods);
                    break;
                case IMethodSymbol method when method.MethodKind is MethodKind.Ordinary or MethodKind.Constructor
                    or MethodKind.ExplicitInterfaceImplementation or MethodKind.UserDefinedOperator or MethodKind.Conversion:
                    CreateMethod(type, method, declaredMethods);
                    break;
                case IMethodSymbol method when method.MethodKind is MethodKind.Destructor:
                    CreateFinaliser(type, method, declaredMethods);
                    break;
                case IMethodSymbol { MethodKind: MethodKind.StaticConstructor } method:
                    var initialiser = new MethodSymbol
                    {
                        Name = "<field_init>",
                        Owner = type,
                        IsStatic = true,
                        ReturnType = _void
                    };
                    type.StaticFieldInitialiser = initialiser;
                    type.HasExplicitStaticConstructor = !method.IsImplicitlyDeclared;
                    Queue(initialiser, method);
                    break;
                case IEventSymbol @event:
                    CreateEvent(type, @event, declaredFields, declaredMethods);
                    break;
            }
        }

        if (symbol.IsAnonymousType)
        {
            AddAnonymousMembers(type, symbol, declaredFields, declaredMethods);
        }

        if (LayoutDependenciesPending(type, declaredFields))
        {
            _deferredLayouts.Add((type, declaredFields, declaredMethods));
        }
        else
        {
            FinishLayout(type, declaredFields, declaredMethods);
        }
    }

    private static bool LayoutDependenciesPending(TypeSymbol type, List<FieldSymbol> fields) =>
        type.BaseType is { LayoutDone: false } ||
        fields.Exists(field => !field.IsManagedReference && field.Type.Kind == BoundKind.Struct
            && !field.Type.LayoutDone
            && !ReferenceEquals(field.Type, type));

    private void FinishLayout(TypeSymbol type, List<FieldSymbol> fields, List<MethodSymbol> methods)
    {
        Layout(type, fields, methods);
        MapInterfaces(type);
    }

    private void DrainLayouts()
    {
        var guard = 0;
        while (_deferredLayouts.Count > 0 && guard++ < 64)
        {
            var progressed = false;
            for (var i = 0; i < _deferredLayouts.Count;)
            {
                var pending = _deferredLayouts[i];
                if (LayoutDependenciesPending(pending.type, pending.fields))
                {
                    i++;
                    continue;
                }

                _deferredLayouts.RemoveAt(i);
                FinishLayout(pending.type, pending.fields, pending.methods);
                progressed = true;
            }

            if (!progressed)
            {
                break;
            }
        }

        foreach (var pending in _deferredLayouts)
        {
            FinishLayout(pending.type, pending.fields, pending.methods);
        }

        _deferredLayouts.Clear();
    }

    private static bool HasAccessorBody(IMethodSymbol? accessor)
    {
        if (accessor == null)
        {
            return false;
        }

        foreach (var reference in accessor.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is AccessorDeclarationSyntax { Body: not null }
                or AccessorDeclarationSyntax { ExpressionBody: not null }
                or PropertyDeclarationSyntax { ExpressionBody: not null }
                or IndexerDeclarationSyntax { ExpressionBody: not null }
                or ArrowExpressionClauseSyntax)
            {
                return true;
            }
        }

        return false;
    }

    private FieldSymbol CreateField(TypeSymbol owner, IFieldSymbol field)
    {
        var mapped = MapType(field.Type, field.Locations.FirstOrDefault());
        var created = new FieldSymbol
        {
            Name = field.Name,
            Type = mapped,
            Owner = owner,
            IsStatic = field.IsStatic,
            IsPublic = field.DeclaredAccessibility == Accessibility.Public,
            IsManagedReference = field.RefKind != Microsoft.CodeAnalysis.RefKind.None,
            IsReadOnlyManagedReference = field.RefKind == Microsoft.CodeAnalysis.RefKind.RefReadOnly
        };
        _fields[new MemberKey(field.OriginalDefinition, owner)] = created;
        if (field.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is VariableDeclaratorSyntax { Initializer: { } syntax })
        {
            RegisterInitialiser(created, syntax);
        }

        return created;
    }

    private void RegisterInitialiser(FieldSymbol field, EqualsValueClauseSyntax syntax)
    {
        if (!_fieldInitialisers.TryGetValue(field.Owner, out var initialisers))
        {
            initialisers = [];
            _fieldInitialisers.Add(field.Owner, initialisers);
        }

        initialisers.Add((field, syntax));
    }

    private void CreateProperty(TypeSymbol owner, IPropertySymbol property, List<FieldSymbol> fields, List<MethodSymbol> methods)
    {
        if ((property.ReturnsByRef || property.ReturnsByRefReadonly)
            && (property.GetMethod == null || !CanReturnManagedReference(property.GetMethod)))
        {
            ReportOnce(property, "ref-returning properties and indexers are not supported");
            return;
        }

        var location = property.Locations.FirstOrDefault();
        var hasBody = HasAccessorBody(property.GetMethod) || HasAccessorBody(property.SetMethod);
        if (owner.Kind == BoundKind.Interface && hasBody)
        {
            ReportOnce(property, "default interface accessors are not supported");
            return;
        }

        var mapped = MapType(property.Type, location);
        FieldSymbol? backing = null;
        if (!hasBody && !property.IsAbstract && !property.IsIndexer && owner.Kind != BoundKind.Interface)
        {
            backing = new FieldSymbol
            {
                Name = $"<{property.Name}>k__BackingField",
                Type = mapped,
                Owner = owner,
                IsStatic = property.IsStatic
            };
            fields.Add(backing);
            if (property.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is PropertyDeclarationSyntax { Initializer: { } initialiser })
            {
                RegisterInitialiser(backing, initialiser);
            }
        }
        var prop = new PropertySymbol
        {
            Name = property.Name,
            Type = mapped,
            Owner = owner,
            IsStatic = property.IsStatic,
            BackingField = backing
        };
        owner.Properties.Add(prop);
        if (backing == null)
        {
            if (property.GetMethod is { } declaredGetter)
            {
                CreateMethod(owner, declaredGetter, methods);
                prop.Getter = _methods.GetValueOrDefault(new MemberKey(declaredGetter.OriginalDefinition, owner));
            }

            if (property.SetMethod is { } declaredSetter)
            {
                CreateMethod(owner, declaredSetter, methods);
                prop.Setter = _methods.GetValueOrDefault(new MemberKey(declaredSetter.OriginalDefinition, owner));
            }

            return;
        }

        if (property.GetMethod != null)
        {
            var getter = Accessor(owner, property.GetMethod, "get_" + property.Name, mapped, []);
            prop.Getter = getter;
            methods.Add(getter);
            _readyBodies.Add(GetterBody(owner, getter, backing));
        }

        if (property.SetMethod != null)
        {
            var value = new ParamSymbol { Name = "value", Type = mapped, Index = 0 };
            var setter = Accessor(owner, property.SetMethod, "set_" + property.Name, _void, [value]);
            prop.Setter = setter;
            methods.Add(setter);
            _readyBodies.Add(SetterBody(owner, setter, backing, value));
        }
    }

    private MethodSymbol Accessor(TypeSymbol owner, IMethodSymbol roslyn, string name, TypeSymbol returnType, List<ParamSymbol> parameters)
    {
        var method = new MethodSymbol
        {
            Name = name,
            Owner = owner,
            ReturnType = returnType,
            IsPublic = roslyn.DeclaredAccessibility == Accessibility.Public,
            IsStatic = roslyn.IsStatic,
            IsVirtual = roslyn.IsVirtual,
            IsOverride = roslyn.IsOverride,
            DeclarationLine = Line(roslyn),
            Parameters = parameters
        };
        _methods[new MemberKey(roslyn.OriginalDefinition, owner)] = method;
        RecordExplicitTargets(method, roslyn);
        return method;
    }

    private static BoundMethodBody GetterBody(TypeSymbol owner, MethodSymbol getter, FieldSymbol field)
    {
        var read = new BoundFieldAccess
        {
            Receiver = getter.IsStatic ? null : new BoundThis { Type = owner },
            Field = field,
            Type = field.Type
        };
        return new BoundMethodBody
        {
            Method = getter,
            Body = new BoundBlock { Statements = [new BoundReturn { Value = read }] }
        };
    }

    private static BoundMethodBody SetterBody(TypeSymbol owner, MethodSymbol setter, FieldSymbol field, ParamSymbol value)
    {
        var assign = new BoundAssign
        {
            Target = new BoundFieldAccess
            {
                Receiver = setter.IsStatic ? null : new BoundThis { Type = owner },
                Field = field,
                Type = field.Type
            },
            Value = new BoundParam { Symbol = value, Type = value.Type },
            Type = field.Type
        };
        return new BoundMethodBody
        {
            Method = setter,
            Body = new BoundBlock { Statements = [new BoundExprStmt { Expression = assign }] }
        };
    }

    private void CreateMethod(TypeSymbol owner, IMethodSymbol method, List<MethodSymbol> methods)
    {
        var recordMember = ClassifyRecordMember(method);
        if (recordMember == RecordMember.Skip)
        {
            return;
        }

        if (method.IsImplicitlyDeclared && recordMember == RecordMember.None
            && (method.MethodKind != MethodKind.Constructor || owner.Kind != BoundKind.Class)
            && !HasAccessorBody(method))
        {
            return;
        }

        if (method.IsGenericMethod)
        {
            // Each closed instantiation is created at its first use.
            return;
        }

        var returnType = method.MethodKind == MethodKind.Constructor
            ? _void
            : MapType(method.ReturnType, method.Locations.FirstOrDefault());
        var created = new MethodSymbol
        {
            Name = method.MethodKind switch
            {
                MethodKind.Constructor => "<ctor>",
                MethodKind.Conversion => method.Name + "$" + returnType.Name,
                _ => method.Name
            },
            ReflectionName = method.MetadataName,
            Owner = owner,
            ReturnType = returnType,
            IsPublic = method.DeclaredAccessibility == Accessibility.Public,
            IsStatic = method.IsStatic,
            IsVirtual = owner.Kind != BoundKind.Struct && !method.IsStatic && (method.IsVirtual || method.IsAbstract),
            IsOverride = owner.Kind != BoundKind.Struct && method.IsOverride,
            IsAbstract = method.IsAbstract,
            IsConstructor = method.MethodKind == MethodKind.Constructor,
            ReturnsManagedReference = CanReturnManagedReference(method),
            ReturnsReadOnlyReference = method.ReturnsByRefReadonly,
            DeclarationLine = Line(method)
        };
        var index = 0;
        foreach (var parameter in method.Parameters)
        {
            var parameterType = MapType(parameter.Type, parameter.Locations.FirstOrDefault());
            var refKind = MapRef(parameter.RefKind);
            created.Parameters.Add(new ParamSymbol
            {
                Name = parameter.Name,
                Type = parameterType,
                RefKind = refKind,
                Index = index++
            });
        }

        methods.Add(created);
        if (owner.Kind == BoundKind.Struct && method.IsOverride && method.Name == "ToString"
            && created.ReturnType == _string && created.Parameters.Count == 0)
        {
            owner.ToStringOverride = created;
        }

        _methods[new MemberKey(method.OriginalDefinition, owner)] = created;
        RecordExplicitTargets(created, method);
        // A static interface member is never dispatched through the itable.
        // A call on a type parameter binds to the concrete type's member.
        if (owner.Kind == BoundKind.Interface && !method.IsStatic)
        {
            _selectors[created] = _selectors.Count;
            return;
        }

        if (!method.IsAbstract && (method.IsImplicitlyDeclared || HasBody(method) || IsPrimaryConstructor(method)))
        {
            Queue(created, method);
        }
    }

    private FieldSymbol StructBox(TypeSymbol valueType)
    {
        if (_structBoxes.TryGetValue(valueType, out var existing))
        {
            return existing;
        }

        var box = new TypeSymbol
        {
            Name = valueType.Name + ".$box",
            BoxedType = valueType,
            Kind = BoundKind.Class,
            HeapSize = 24 + valueType.HeapSize,
            LayoutDone = true,
            DeclarationLine = valueType.DeclarationLine,
            SourceFile = valueType.SourceFile
        };
        var field = new FieldSymbol { Name = "value", Owner = box, Type = valueType, ByteOffset = 24 };
        box.InstanceFields.Add(field);
        box.Interfaces.AddRange(valueType.Interfaces);
        _structBoxes.Add(valueType, field);

        BoundFieldAccess Receiver() => new() { Receiver = new BoundThis { Type = box }, Field = field, Type = valueType };
        var parameter = new ParamSymbol { Name = "value", Type = valueType };
        var constructor = new MethodSymbol
        {
            Name = "<ctor>", Owner = box, IsConstructor = true, Parameters = [parameter], ReturnType = _void
        };
        box.Methods.Add(constructor);
        _readyBodies.Add(new BoundMethodBody
        {
            Method = constructor,
            Body = new BoundBlock
            {
                Statements = [new BoundExprStmt
                {
                    Expression = new BoundAssign
                    {
                        Target = Receiver(), Type = valueType,
                        Value = new BoundParam { Symbol = parameter, Type = valueType }
                    }
                }]
            }
        });

        foreach (var (selector, implementation) in valueType.InterfaceImpl)
        {
            var bridge = new MethodSymbol
            {
                Name = "$interface_" + selector,
                Owner = box,
                ReturnType = implementation.ReturnType,
                ReturnsManagedReference = implementation.ReturnsManagedReference,
                ReturnsReadOnlyReference = implementation.ReturnsReadOnlyReference,
                Parameters = implementation.Parameters
            };
            var arguments = new List<BoundExpr>();
            foreach (var argument in bridge.Parameters)
            {
                var parameterValue = new BoundParam
                {
                    Symbol = argument, Type = argument.Type, ByRef = argument.RefKind != RefKind.None
                };
                arguments.Add(parameterValue.ByRef
                    ? new BoundByRefArg { Lvalue = parameterValue, Kind = argument.RefKind, Type = argument.Type }
                    : parameterValue);
            }

            var call = new BoundCall
            {
                Method = implementation, Type = implementation.ReturnType, Receiver = Receiver(), Arguments = arguments
            };
            box.Methods.Add(bridge);
            box.InterfaceImpl[selector] = bridge;
            _readyBodies.Add(new BoundMethodBody
            {
                Method = bridge,
                Body = new BoundBlock
                {
                    Statements = [bridge.ReturnType == _void
                        ? new BoundExprStmt { Expression = call }
                        : new BoundReturn { Value = call }]
                }
            });
        }

        return field;
    }

    private void RecordExplicitTargets(MethodSymbol method, IMethodSymbol declaration)
    {
        foreach (var target in declaration.ExplicitInterfaceImplementations)
        {
            if (MapMethod(target, declaration.Locations.FirstOrDefault()) is { } mapped)
            {
                method.ExplicitInterfaceTargets.Add(mapped);
            }
        }
    }

    // The generated teardown runs the body, so nothing dispatches through it:
    // it is neither virtual nor part of the vtable.
    private void CreateFinaliser(TypeSymbol owner, IMethodSymbol method, List<MethodSymbol> methods)
    {
        var created = new MethodSymbol
        {
            Name = "<finaliser>",
            Owner = owner,
            ReturnType = _void,
            IsFinaliser = true,
            DeclarationLine = Line(method)
        };
        owner.Finaliser = created;
        methods.Add(created);
        if (owner.Kind == BoundKind.Struct && method.IsOverride && method.Name == "ToString"
            && created.ReturnType == _string && created.Parameters.Count == 0)
        {
            owner.ToStringOverride = created;
        }

        _methods[new MemberKey(method.OriginalDefinition, owner)] = created;
        Queue(created, method);
    }

    private void Queue(MethodSymbol method, IMethodSymbol roslyn)
    {
        if (_queued.Add(method))
        {
            _bodies.Enqueue(new PendingBody(method, roslyn));
        }
    }

    private static bool HasBody(IMethodSymbol method)
    {
        if (method.MethodKind is MethodKind.PropertyGet or MethodKind.PropertySet)
        {
            return HasAccessorBody(method);
        }

        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            switch (reference.GetSyntax())
            {
                case MethodDeclarationSyntax { Body: not null }:
                case MethodDeclarationSyntax { ExpressionBody: not null }:
                case ConstructorDeclarationSyntax { Body: not null }:
                case ConstructorDeclarationSyntax { ExpressionBody: not null }:
                case OperatorDeclarationSyntax { Body: not null }:
                case OperatorDeclarationSyntax { ExpressionBody: not null }:
                case ConversionOperatorDeclarationSyntax { Body: not null }:
                case ConversionOperatorDeclarationSyntax { ExpressionBody: not null }:
                    return true;
            }
        }

        return false;
    }

    private void Layout(TypeSymbol type, List<FieldSymbol> fields, List<MethodSymbol> methods)
    {
        if (type.LayoutDone)
        {
            return;
        }

        if (type.LayoutInProgress)
        {
            Report(_typeLocations.GetValueOrDefault(type), $"struct '{type.Name}' contains itself", DiagnosticCatalog.UnsupportedConstructId);
            return;
        }

        type.LayoutInProgress = true;
        if (type.BaseType != null)
        {
            if (!type.BaseType.LayoutDone)
            {
                // The base shell was filled, including its layout, before this
                // type listed it. A cycle here is a struct that contains itself.
                Report(_typeLocations.GetValueOrDefault(type), $"struct '{type.Name}' contains itself", DiagnosticCatalog.UnsupportedConstructId);
            }

            type.InstanceFields.AddRange(type.BaseType.InstanceFields);
            type.Vtable.AddRange(type.BaseType.Vtable);
        }

        foreach (var field in fields)
        {
            if (!field.IsManagedReference && field.Type.Kind == BoundKind.Struct && !field.Type.LayoutDone)
            {
                Report(_typeLocations.GetValueOrDefault(type), $"struct '{type.Name}' contains itself", DiagnosticCatalog.UnsupportedConstructId);
            }
        }

        var offset = type.BaseType != null ? type.BaseType.HeapSize : type.Kind == BoundKind.Struct ? 0 : 24;
        foreach (var field in fields)
        {
            if (field.IsStatic)
            {
                type.StaticFields.Add(field);
                continue;
            }

            field.Index = type.InstanceFields.Count;
            field.ByteOffset = offset;
            offset += field.IsManagedReference ? 16 : field.Type.SlotSize;
            type.InstanceFields.Add(field);
        }

        type.HeapSize = offset;
        foreach (var method in methods)
        {
            type.Methods.Add(method);
            if (method.IsOverride)
            {
                var found = FindVirtual(type.BaseType, method);
                if (found != null)
                {
                    method.VtableSlot = found.VtableSlot;
                    if (method.VtableSlot >= 0 && method.VtableSlot < type.Vtable.Count)
                    {
                        type.Vtable[method.VtableSlot] = method;
                    }
                }
                else
                {
                    method.VtableSlot = type.Vtable.Count;
                    type.Vtable.Add(method);
                }
            }
            else if (method.IsVirtual)
            {
                method.VtableSlot = type.Vtable.Count;
                type.Vtable.Add(method);
            }
        }

        type.LayoutInProgress = false;
        type.LayoutDone = true;
    }

    private void MapInterfaces(TypeSymbol type)
    {
        if (type.BaseType != null)
        {
            foreach (var pair in type.BaseType.InterfaceImpl)
            {
                var implementation = pair.Value;
                type.InterfaceImpl[pair.Key] = implementation.IsVirtual || implementation.IsOverride
                    ? FindVirtual(type, implementation) ?? implementation
                    : implementation;
            }
        }

        foreach (var iface in DeclaredInterfaceClosure(type))
        {
            foreach (var method in iface.Methods)
            {
                // A closed generic method is bound to its implementation later,
                // once every instantiation is known.
                if (method.TypeArguments.Count > 0 || !_selectors.TryGetValue(method, out var selector))
                {
                    continue;
                }

                var implementation = FindInterfaceImplementation(type, method);
                if (implementation != null)
                {
                    type.InterfaceImpl[selector] = implementation;
                }
                else if (type.Kind == BoundKind.Class && !type.IsAbstract)
                {
                    Report(_typeLocations.GetValueOrDefault(type), $"'{type.Name}' does not implement '{iface.Name}.{method.Name}'", "ARC2001");
                }
            }
        }
    }

    private static IEnumerable<TypeSymbol> DeclaredInterfaceClosure(TypeSymbol type)
    {
        var seen = new HashSet<TypeSymbol>();
        var pending = new Queue<TypeSymbol>(type.Interfaces);
        while (pending.TryDequeue(out var iface))
        {
            if (!seen.Add(iface))
            {
                continue;
            }

            yield return iface;
            foreach (var parent in iface.Interfaces)
            {
                pending.Enqueue(parent);
            }
        }
    }

    private static MethodSymbol? FindVirtual(TypeSymbol? type, MethodSymbol method)
    {
        while (type != null)
        {
            foreach (var candidate in type.Methods)
            {
                if (candidate.Name == method.Name && SameSignature(candidate, method)
                    && (candidate.IsVirtual || candidate.IsOverride))
                {
                    return candidate;
                }
            }

            type = type.BaseType;
        }

        return null;
    }

    private static MethodSymbol? FindInterfaceImplementation(TypeSymbol? type, MethodSymbol method)
    {
        while (type != null)
        {
            var explicitImplementation = type.Methods.Find(candidate => candidate.ExplicitInterfaceTargets.Contains(method));
            if (explicitImplementation != null)
            {
                return explicitImplementation;
            }

            var implicitImplementation = type.Methods.Find(candidate => candidate.IsPublic && !candidate.IsStatic
                && !candidate.IsConstructor && candidate.Name == method.Name && SameSignature(candidate, method));
            if (implicitImplementation != null)
            {
                return implicitImplementation;
            }

            type = type.BaseType;
        }

        return null;
    }

    private MethodSymbol? FindMethod(TypeSymbol? type, string name, int arity)
    {
        while (type != null)
        {
            foreach (var method in type.Methods)
            {
                if (!method.IsConstructor && method.Name == name && method.Parameters.Count == arity)
                {
                    return method;
                }
            }

            type = type.BaseType;
        }

        return null;
    }

    private static bool SameSignature(MethodSymbol left, MethodSymbol right)
    {
        if (left.Parameters.Count != right.Parameters.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Parameters.Count; i++)
        {
            if (left.Parameters[i].Type != right.Parameters[i].Type
                || left.Parameters[i].RefKind != right.Parameters[i].RefKind)
            {
                return false;
            }
        }

        return true;
    }

    private MethodSymbol? MapMethod(IMethodSymbol method, Location? location = null, ITypeSymbol? constrainedTo = null)
    {
        if (constrainedTo != null && method is { IsStatic: true, ContainingType.TypeKind: RoslynKind.Interface }
            && (method.IsAbstract || method.IsVirtual))
        {
            return MapConstrainedStatic(method, constrainedTo, location);
        }

        if (method.ContainingType.SpecialType == SpecialType.System_Decimal)
        {
            return GetDecimalType().Methods.Find(candidate => !candidate.IsConstructor && candidate.Name == method.Name
                && candidate.Parameters.Count == method.Parameters.Length);
        }

        if (method.ContainingType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            var type = MapType(method.ContainingType, location);
            var name = method.MethodKind == MethodKind.Constructor ? "<ctor>" : method.Name;
            return type.Methods.Find(candidate => candidate.Name == name && candidate.Parameters.Count == method.Parameters.Length);
        }

        if (method.MethodKind is MethodKind.PropertyGet or MethodKind.PropertySet)
        {
            var owner = MapType(method.ContainingType, location);
            if (owner == _error)
            {
                return null;
            }

            return _methods.GetValueOrDefault(new MemberKey(method.OriginalDefinition, owner));
        }

        if (method.ContainingType.TypeKind == RoslynKind.TypeParameter || method.IsGenericMethod)
        {
            var owner = MapType(method.ContainingType, location);
            if (owner == _error)
            {
                return null;
            }

            if (!method.OriginalDefinition.IsGenericMethod)
            {
                return _methods.GetValueOrDefault(new MemberKey(method.OriginalDefinition, owner));
            }

            var arguments = method.TypeArguments.Select(argument => MapType(argument, location)).ToList();
            var specialised = Specialise(owner, method.OriginalDefinition, arguments, location);
            if (specialised != null)
            {
                RegisterDispatch(specialised, method, location);
            }

            return specialised;
        }

        var mappedOwner = MapType(method.ContainingType, location);
        if (mappedOwner == _error)
        {
            return null;
        }

        return _methods.GetValueOrDefault(new MemberKey(method.OriginalDefinition, mappedOwner));
    }

    // `T.Member` for a `static abstract` or `static virtual` interface member.
    // Every closed instantiation knows the concrete type, so the call binds
    // straight to that type's member and needs no dispatch table.
    private MethodSymbol? MapConstrainedStatic(IMethodSymbol method, ITypeSymbol constrainedTo, Location? location)
    {
        var concrete = MapType(constrainedTo, location);
        var iface = MapType(method.ContainingType, location);
        if (method.IsGenericMethod || concrete.Kind is not (BoundKind.Class or BoundKind.Struct)
            || iface == _error || !_sources.TryGetValue(concrete, out var source))
        {
            return null;
        }

        var saved = new Dictionary<ITypeSymbol, TypeSymbol>(_substitution, SymbolEqualityComparer.Default);
        try
        {
            _substitution.Clear();
            for (var i = 0; i < source.TypeParameters.Length && i < concrete.TypeArguments.Count; i++)
            {
                _substitution[source.TypeParameters[i]] = concrete.TypeArguments[i];
            }

            foreach (var candidate in source.AllInterfaces)
            {
                if (!SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, method.ContainingType.OriginalDefinition)
                    || MapType(candidate, location) != iface)
                {
                    continue;
                }

                var member = candidate.GetMembers(method.Name).OfType<IMethodSymbol>().FirstOrDefault(item =>
                    SymbolEqualityComparer.Default.Equals(item.OriginalDefinition, method.OriginalDefinition));
                return member != null && source.FindImplementationForInterfaceMember(member) is IMethodSymbol implementation
                    ? MapMethod(implementation, location)
                    : null;
            }
        }
        finally
        {
            _substitution.Clear();
            foreach (var pair in saved)
            {
                _substitution[pair.Key] = pair.Value;
            }
        }

        return null;
    }

    private readonly List<(TypeSymbol Owner, IMethodSymbol Definition, List<TypeSymbol> Arguments, MethodSymbol Method)> _specialisations = [];

    private MethodSymbol? Specialise(TypeSymbol owner, IMethodSymbol definition, List<TypeSymbol> arguments, Location? location)
    {
        var cached = _specialisations.FirstOrDefault(item =>
            ReferenceEquals(item.Owner, owner)
            && SymbolEqualityComparer.Default.Equals(item.Definition, definition)
            && item.Arguments.SequenceEqual(arguments)).Method;
        if (cached != null)
        {
            return cached;
        }

        if (_depth >= 64 || _count >= 1024)
        {
            Report(location, "generic specialisation limit exceeded (64 nested or 1024 total instantiations)", "ARC2013");
            return null;
        }

        var saved = new Dictionary<ITypeSymbol, TypeSymbol>(_substitution, SymbolEqualityComparer.Default);
        _substitution.Clear();
        var typeDefinition = definition.ContainingType.OriginalDefinition;
        for (var i = 0; i < typeDefinition.TypeParameters.Length && i < owner.TypeArguments.Count; i++)
        {
            _substitution[typeDefinition.TypeParameters[i]] = owner.TypeArguments[i];
        }

        for (var i = 0; i < definition.TypeParameters.Length && i < arguments.Count; i++)
        {
            _substitution[definition.TypeParameters[i]] = arguments[i];
        }

        var created = new MethodSymbol
        {
            // A closed generic method must not share an LLVM name with a
            // non-generic overload of the same parameter types.
            Name = SpecialisedName(definition.ToDisplayString(), arguments),
            ReflectionName = definition.MetadataName,
            Owner = owner,
            ReturnType = MapType(definition.ReturnType, location),
            IsPublic = definition.DeclaredAccessibility == Accessibility.Public,
            IsStatic = definition.IsStatic,
            IsAbstract = definition.IsAbstract,
            ReturnsManagedReference = CanReturnManagedReference(definition),
            ReturnsReadOnlyReference = definition.ReturnsByRefReadonly,
            DeclarationLine = Line(definition),
            TypeArguments = arguments
        };
        var index = 0;
        foreach (var parameter in definition.Parameters)
        {
            var parameterType = MapType(parameter.Type, location);
            var refKind = MapRef(parameter.RefKind);
            created.Parameters.Add(new ParamSymbol
            {
                Name = parameter.Name,
                Type = parameterType,
                RefKind = refKind,
                Index = index++
            });
        }

        owner.Methods.Add(created);
        _specialisations.Add((owner, definition, arguments, created));
        _substitution.Clear();
        foreach (var pair in saved)
        {
            _substitution[pair.Key] = pair.Value;
        }

        if (HasBody(definition))
        {
            Queue(created, definition);
        }

        return created;
    }

    // A call to a virtual, abstract or interface generic method goes through
    // the itable. Each closed instantiation of the method that was first
    // declared gets one selector, shared by every override and implementation.
    private void RegisterDispatch(MethodSymbol specialised, IMethodSymbol call, Location? location)
    {
        if (_dispatchRoots.ContainsKey(specialised)
            || !(call.IsVirtual || call.IsOverride || call.IsAbstract || call.ContainingType.TypeKind == RoslynKind.Interface))
        {
            return;
        }

        var root = call;
        while (root.OverriddenMethod is { } overridden)
        {
            root = overridden;
        }

        var rootSpecialised = specialised;
        if (!SymbolEqualityComparer.Default.Equals(root, call))
        {
            var rootOwner = MapType(root.ContainingType, location);
            var rootArguments = root.TypeArguments.Select(argument => MapType(argument, location)).ToList();
            if (rootOwner == _error || Specialise(rootOwner, root.OriginalDefinition, rootArguments, location) is not { } found)
            {
                return;
            }

            rootSpecialised = found;
        }

        if (!_selectors.ContainsKey(rootSpecialised))
        {
            _selectors[rootSpecialised] = _selectors.Count;
            _genericRoots.Add((rootSpecialised, root.OriginalDefinition));
        }

        _dispatchRoots[specialised] = rootSpecialised;
    }

    // Binds each generic root to the method that implements it in every class
    // and struct that inherits or implements the root's declaring type.
    private bool ResolveGenericDispatch()
    {
        var changed = false;
        var types = _named.Values.Concat(_generic.Values)
            .Where(type => type.Kind is BoundKind.Class or BoundKind.Struct)
            .ToList();
        for (var i = 0; i < _genericRoots.Count; i++)
        {
            var (root, definition) = _genericRoots[i];
            foreach (var type in types)
            {
                if (_resolvedRoots.Contains((root, type)))
                {
                    continue;
                }

                var isInterface = root.Owner.Kind == BoundKind.Interface;
                var applies = isInterface
                    ? ImplementsInterface(type, root.Owner)
                    : type == root.Owner || type.IsSubclassOf(root.Owner);
                if (!applies)
                {
                    continue;
                }

                _resolvedRoots.Add((root, type));
                changed = true;
                if (isInterface && type.Kind == BoundKind.Struct)
                {
                    ReportOnce(_sources[type], $"'{type.Name}' implements the generic interface method '{definition.Name}'; generic interface methods are not supported on structs");
                    continue;
                }

                var implementation = isInterface
                    ? FindGenericImplementation(type, root, definition)
                    : FindGenericOverride(type, root, definition);
                if (implementation != null)
                {
                    type.InterfaceImpl[_selectors[root]] = implementation;
                }
            }
        }

        return changed;
    }

    private static bool ImplementsInterface(TypeSymbol type, TypeSymbol iface)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            if (DeclaredInterfaceClosure(current).Contains(iface))
            {
                return true;
            }
        }

        return false;
    }

    private static IMethodSymbol RootOf(IMethodSymbol method)
    {
        while (method.OverriddenMethod is { } overridden)
        {
            method = overridden;
        }

        return method.OriginalDefinition;
    }

    private MethodSymbol? FindGenericOverride(TypeSymbol type, MethodSymbol root, IMethodSymbol definition)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            if (!_sources.TryGetValue(current, out var source))
            {
                break;
            }

            foreach (var member in source.GetMembers(definition.Name).OfType<IMethodSymbol>())
            {
                if (member.IsGenericMethod && SymbolEqualityComparer.Default.Equals(RootOf(member), definition))
                {
                    return Specialise(current, member.OriginalDefinition, root.TypeArguments, member.Locations.FirstOrDefault());
                }
            }
        }

        return null;
    }

    private MethodSymbol? FindGenericImplementation(TypeSymbol type, MethodSymbol root, IMethodSymbol definition)
    {
        if (!_sources.TryGetValue(type, out var source))
        {
            return null;
        }

        var saved = new Dictionary<ITypeSymbol, TypeSymbol>(_substitution, SymbolEqualityComparer.Default);
        try
        {
            _substitution.Clear();
            for (var i = 0; i < source.TypeParameters.Length && i < type.TypeArguments.Count; i++)
            {
                _substitution[source.TypeParameters[i]] = type.TypeArguments[i];
            }

            foreach (var iface in source.AllInterfaces)
            {
                if (!SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, definition.ContainingType)
                    || MapType(iface) != root.Owner)
                {
                    continue;
                }

                var member = iface.GetMembers(definition.Name).OfType<IMethodSymbol>()
                    .First(candidate => SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, definition));
                if (source.FindImplementationForInterfaceMember(member) is not IMethodSymbol { IsGenericMethod: true } implementation)
                {
                    return null;
                }

                var owner = MapType(implementation.ContainingType);
                return owner == _error
                    ? null
                    : Specialise(owner, implementation.OriginalDefinition, root.TypeArguments, implementation.Locations.FirstOrDefault());
            }
        }
        finally
        {
            _substitution.Clear();
            foreach (var pair in saved)
            {
                _substitution[pair.Key] = pair.Value;
            }
        }

        return null;
    }

    private FieldSymbol? MapField(IFieldSymbol field, Location? location = null)
    {
        var owner = MapType(field.ContainingType, location);
        if (owner == _error)
        {
            return null;
        }

        return _fields.GetValueOrDefault(new MemberKey(field.OriginalDefinition, owner));
    }

    private TypeSymbol? Primitive(INamedTypeSymbol named) => named.SpecialType switch
    {
        SpecialType.System_Int32 => _int,
        SpecialType.System_Int64 => _long,
        SpecialType.System_Boolean => _bool,
        SpecialType.System_Char => _char,
        SpecialType.System_Single => _float,
        SpecialType.System_Double => _double,
        SpecialType.System_Byte => _byte,
        SpecialType.System_SByte => _sbyte,
        SpecialType.System_Int16 => _short,
        SpecialType.System_UInt16 => _ushort,
        SpecialType.System_UInt32 => _uint,
        SpecialType.System_UInt64 => _ulong,
        SpecialType.System_String => _string,
        SpecialType.System_Void => _void,
        _ => null
    };

    private static bool IsWeakReference(INamedTypeSymbol named) =>
        named.Name == "WeakReference" && named.ContainingNamespace?.ToDisplayString() == "System";

    private static bool IsDisposable(INamedTypeSymbol named) =>
        named.SpecialType == SpecialType.System_IDisposable
        || (named.Name == "IDisposable" && named.ContainingNamespace?.ToDisplayString() == "System");

    private static RefKind MapRef(Microsoft.CodeAnalysis.RefKind kind) => kind switch
    {
        Microsoft.CodeAnalysis.RefKind.Ref => RefKind.Ref,
        Microsoft.CodeAnalysis.RefKind.Out => RefKind.Out,
        Microsoft.CodeAnalysis.RefKind.In or Microsoft.CodeAnalysis.RefKind.RefReadOnlyParameter => RefKind.In,
        _ => RefKind.None
    };

    private static string SpecialisedName(string name, IEnumerable<TypeSymbol> arguments) =>
        "$g$" + Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(
            name + "<" + string.Join(",", arguments.Select(argument => argument.ToString())) + ">"));

    private static int Line(ISymbol symbol)
    {
        var location = symbol.Locations.FirstOrDefault(item => item.IsInSource);
        return location == null ? 0 : location.GetLineSpan().StartLinePosition.Line + 1;
    }

    private MethodSymbol? WrapAsyncEntry(MethodSymbol entry)
    {
        var getAwaiter = FindMethod(entry.ReturnType, "GetAwaiter", 0);
        var getResult = FindMethod(getAwaiter?.ReturnType, "GetResult", 0);
        if (getAwaiter == null || getResult == null || (getResult.ReturnType != _void && getResult.ReturnType != _int))
        {
            Report(MethodLocation(entry), "an async entry point must return Task or Task<int>", "ARC2001");
            return null;
        }

        var wrapper = new MethodSymbol
        {
            Name = "$asyncMain", Owner = entry.Owner, ReturnType = getResult.ReturnType, IsStatic = true,
            DeclarationLine = entry.DeclarationLine
        };
        wrapper.Parameters.AddRange(entry.Parameters);
        var task = new BoundCall
        {
            Method = entry, Type = entry.ReturnType,
            Arguments = entry.Parameters.Select(parameter => (BoundExpr)new BoundParam
                { Symbol = parameter, Type = parameter.Type }).ToList()
        };
        var awaiter = new BoundCall { Method = getAwaiter, Receiver = task, Type = getAwaiter.ReturnType };
        var result = new BoundCall { Method = getResult, Receiver = awaiter, Type = getResult.ReturnType };
        BoundStmt statement = getResult.ReturnType == _void
            ? new BoundExprStmt { Expression = result }
            : new BoundReturn { Value = result };
        _readyBodies.Add(new BoundMethodBody { Method = wrapper, Body = new BoundBlock { Statements = [statement] } });
        return wrapper;
    }

    private void ReportOnce(ISymbol symbol, string message)
    {
        if (!_reported.Add(symbol))
        {
            return;
        }

        Report(symbol.Locations.FirstOrDefault(), message, DiagnosticCatalog.UnsupportedConstructId);
    }

    private void Report(SyntaxNode node, string message, string id, DiagnosticSeverity severity = DiagnosticSeverity.Error) =>
        Report(node.GetLocation(), message, id, severity);

    private Location? MethodLocation(MethodSymbol method)
    {
        var symbol = _methods.FirstOrDefault(pair => pair.Value == method).Key.Symbol;
        return symbol?.Locations.FirstOrDefault(l => l.IsInSource) ?? _typeLocations.GetValueOrDefault(method.Owner);
    }

    private void Report(Location? location, string message, string id, DiagnosticSeverity severity = DiagnosticSeverity.Error)
    {
        var line = 0;
        var column = 0;
        var file = "";
        if (location != null && location.IsInSource)
        {
            var span = location.GetLineSpan();
            line = span.StartLinePosition.Line + 1;
            column = span.StartLinePosition.Character + 1;
            file = span.Path;
            if (location.SourceTree is { } tree && _origins.TryGetValue(tree, out var origin))
            {
                message += $" [from {origin}]";
            }
        }

        if (!_seen.Add((location?.SourceTree, line, column, id)))
        {
            return;
        }

        _diags.Add((file, new Diagnostic
        {
            Line = line,
            Column = column,
            Id = id,
            Message = message,
            Severity = severity
        }));
    }

    private readonly record struct MemberKey(ISymbol Symbol, TypeSymbol Owner)
    {
        // Every `new { ... }` expression has its own symbols, even when the
        // anonymous types are the same one, so a member is told apart by its name.
        public bool Equals(MemberKey other)
        {
            if (!ReferenceEquals(Owner, other.Owner))
            {
                return false;
            }

            return IsAnonymousMember(Symbol) && IsAnonymousMember(other.Symbol)
                ? Symbol.Kind == other.Symbol.Kind && Symbol.Name == other.Symbol.Name
                : SymbolEqualityComparer.Default.Equals(Symbol, other.Symbol);
        }

        public override int GetHashCode() => HashCode.Combine(
            IsAnonymousMember(Symbol) ? Symbol.Name.GetHashCode() : SymbolEqualityComparer.Default.GetHashCode(Symbol),
            RuntimeHelpers.GetHashCode(Owner));

        private static bool IsAnonymousMember(ISymbol symbol) => symbol.ContainingType is { IsAnonymousType: true };
    }

    private readonly record struct PendingBody(MethodSymbol Method, IMethodSymbol Roslyn);
}

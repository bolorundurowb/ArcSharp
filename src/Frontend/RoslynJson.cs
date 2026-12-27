using ArcSharp.Binding;
using ArcSharp.Diagnostics;
using ArcSharp.Syntax;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using BoundKind = ArcSharp.Binding.TypeKind;

namespace ArcSharp.Frontend;

sealed partial class RoslynLowering
{
    private TypeSymbol? _jsonPlans;
    private readonly Dictionary<TypeSymbol, MethodSymbol> _jsonWriters = [];
    private readonly Dictionary<TypeSymbol, MethodSymbol> _jsonReaders = [];

    private BoundExpr? LowerJsonSerializerCall(IInvocationOperation call)
    {
        var target = call.TargetMethod;
        if (target.ContainingType.ToDisplayString() != "System.Text.Json.JsonSerializer"
            || target.Name is not ("Serialize" or "Deserialize")
            || target.TypeArguments.Length != 1)
        {
            return null;
        }

        var valueType = MapType(target.TypeArguments[0], call.Syntax.GetLocation());
        if (!JsonSupported(valueType, []))
        {
            Report(call.Syntax, $"JsonSerializer does not support '{target.TypeArguments[0].ToDisplayString()}'",
                DiagnosticCatalog.UnsupportedConstructId);
            return ErrorExpr();
        }

        var arguments = new List<BoundExpr>();
        foreach (var argument in call.Arguments)
        {
            arguments.Add(LowerExpr(argument.Value));
        }

        if (arguments.Count == 1)
        {
            arguments.Add(new BoundLiteral { Type = JsonOptionsType(), LitKind = LiteralKind.Null });
        }

        var method = target.Name == "Serialize" ? EnsureJsonSerialize(valueType) : EnsureJsonDeserialize(valueType);
        return BindMemberCall(null, method, arguments);
    }

    private bool JsonSupported(TypeSymbol type, HashSet<TypeSymbol> visiting)
    {
        if (type == _error || type == _void)
        {
            return false;
        }

        if (type == _string || type == _bool || type.IsInteger || type.IsFloat || type.Name == "char")
        {
            return true;
        }

        if (type.NullableElementType is { } nullable)
        {
            return JsonSupported(nullable, visiting);
        }

        if (type.Kind == BoundKind.Array && type.ElementType is { } element)
        {
            return JsonSupported(element, visiting);
        }

        if (type.GenericDefinition == "List" && type.TypeArguments.Count == 1)
        {
            return JsonSupported(type.TypeArguments[0], visiting);
        }

        if (type.GenericDefinition == "Dictionary" && type.TypeArguments.Count == 2 && type.TypeArguments[0] == _string)
        {
            return JsonSupported(type.TypeArguments[1], visiting);
        }

        if (type.Kind is BoundKind.Class or BoundKind.Struct)
        {
            if (!visiting.Add(type))
            {
                return true;
            }

            foreach (var member in JsonMembers(type))
            {
                if (!JsonSupported(member.Type, visiting))
                {
                    visiting.Remove(type);
                    return false;
                }
            }

            visiting.Remove(type);
            return type.Kind == BoundKind.Struct || JsonConstructor(type) != null;
        }

        return false;
    }

    private MethodSymbol EnsureJsonSerialize(TypeSymbol type)
    {
        var plans = JsonPlans();
        var name = "Serialize$" + JsonTypeKey(type);
        if (FindMethod(plans, name, 2) is { } existing)
        {
            return existing;
        }

        var method = JsonMethod(plans, name, _string, [
            new ParamSymbol { Name = "value", Type = type, Index = 0 },
            new ParamSymbol { Name = "options", Type = JsonOptionsType(), Index = 1 }
        ]);
        GenerateJsonSerialize(method, type);
        return method;
    }

    private MethodSymbol EnsureJsonDeserialize(TypeSymbol type)
    {
        var plans = JsonPlans();
        var name = "Deserialize$" + JsonTypeKey(type);
        if (FindMethod(plans, name, 2) is { } existing)
        {
            return existing;
        }

        var method = JsonMethod(plans, name, type, [
            new ParamSymbol { Name = "json", Type = _string, Index = 0 },
            new ParamSymbol { Name = "options", Type = JsonOptionsType(), Index = 1 }
        ]);
        GenerateJsonDeserialize(method, type);
        return method;
    }

    private MethodSymbol EnsureJsonWriter(TypeSymbol type)
    {
        if (_jsonWriters.TryGetValue(type, out var existing))
        {
            return existing;
        }

        var method = JsonMethod(JsonPlans(), "Write$" + JsonTypeKey(type), _void, [
            new ParamSymbol { Name = "writer", Type = JsonWriterType(), Index = 0 },
            new ParamSymbol { Name = "value", Type = type, Index = 1 },
            new ParamSymbol { Name = "options", Type = JsonOptionsType(), Index = 2 },
            new ParamSymbol { Name = "seen", Type = JsonSeenType(), Index = 3 }
        ]);
        _jsonWriters[type] = method;
        GenerateJsonWriter(method, type);
        return method;
    }

    private MethodSymbol EnsureJsonReader(TypeSymbol type)
    {
        if (_jsonReaders.TryGetValue(type, out var existing))
        {
            return existing;
        }

        var method = JsonMethod(JsonPlans(), "Read$" + JsonTypeKey(type), type, [
            new ParamSymbol { Name = "element", Type = JsonElementType(), Index = 0 },
            new ParamSymbol { Name = "options", Type = JsonOptionsType(), Index = 1 }
        ]);
        _jsonReaders[type] = method;
        GenerateJsonReader(method, type);
        return method;
    }

    private void GenerateJsonSerialize(MethodSymbol method, TypeSymbol type)
    {
        JsonBegin(method);
        var streamType = JsonMap("System.IO.MemoryStream");
        var writerType = JsonWriterType();
        var stream = JsonLocal("stream", streamType);
        var writer = JsonLocal("writer", writerType);
        var seen = JsonLocal("seen", JsonSeenType());
        var body = new BoundBlock();
        body.Statements.Add(new BoundLocalDecl
        {
            Symbol = stream,
            Initializer = new BoundNewObject { Type = streamType, Ctor = JsonCtor(streamType, 0) }
        });
        var writerOptions = JsonLocal("writerOptions", JsonMap("System.Text.Json.JsonWriterOptions"));
        body.Statements.Add(new BoundLocalDecl { Symbol = writerOptions });
        body.Statements.Add(new BoundIf
        {
            Condition = JsonNotNull(JsonParam(method, 1)),
            Then = new BoundExprStmt
            {
                Expression = JsonSetOptionIndented(JsonRead(writerOptions), JsonParam(method, 1))
            }
        });
        body.Statements.Add(new BoundLocalDecl
        {
            Symbol = writer,
            Initializer = new BoundNewObject
            {
                Type = writerType,
                Ctor = JsonCtor(writerType, 2),
                Arguments = [JsonRead(stream), JsonRead(writerOptions)]
            }
        });
        body.Statements.Add(new BoundLocalDecl
        {
            Symbol = seen,
            Initializer = new BoundNewObject { Type = JsonSeenType(), Ctor = JsonCtor(JsonSeenType(), 0) }
        });
        body.Statements.Add(new BoundExprStmt
        {
            Expression = BindMemberCall(null, EnsureJsonWriter(type),
                [JsonRead(writer), JsonParam(method, 0), JsonParam(method, 1), JsonRead(seen)])
        });
        body.Statements.Add(new BoundExprStmt
        {
            Expression = BindMemberCall(JsonRead(writer), FindMethod(writerType, "Dispose", 0)!, [])
        });
        var bytes = BindMemberCall(JsonRead(stream), FindMethod(streamType, "ToArray", 0)!, []);
        var utf8 = BindMemberCall(null, FindMethod(JsonMap("System.Text.Encoding"), "get_UTF8", 0)!, []);
        body.Statements.Add(new BoundReturn
        {
            Value = BindMemberCall(utf8, FindMethod(JsonMap("System.Text.Encoding"), "GetString", 1)!, [bytes])
        });
        JsonEnd(method, body);
    }

    private void GenerateJsonDeserialize(MethodSymbol method, TypeSymbol type)
    {
        JsonBegin(method);
        var documentType = JsonMap("System.Text.Json.JsonDocument");
        var document = JsonLocal("document", documentType);
        var body = new BoundBlock();
        body.Statements.Add(new BoundLocalDecl
        {
            Symbol = document,
            Initializer = BindMemberCall(null, FindMethod(documentType, "Parse", 1)!, [JsonParam(method, 0)])
        });
        var attempt = new BoundBlock();
        attempt.Statements.Add(new BoundReturn
        {
            Value = BindMemberCall(null, EnsureJsonReader(type),
            [
                BindMemberCall(JsonRead(document), FindMethod(documentType, "get_RootElement", 0)!, []),
                JsonParam(method, 1)
            ])
        });
        body.Statements.Add(new BoundTry
        {
            Body = attempt,
            Finally = new BoundBlock
            {
                Statements =
                [
                    new BoundExprStmt
                    {
                        Expression = BindMemberCall(JsonRead(document), FindMethod(documentType, "Dispose", 0)!, [])
                    }
                ]
            }
        });
        JsonEnd(method, body);
    }

    private void GenerateJsonWriter(MethodSymbol method, TypeSymbol type)
    {
        JsonBegin(method);
        var body = new BoundBlock();
        var writer = JsonParam(method, 0);
        var value = JsonParam(method, 1);
        var options = JsonParam(method, 2);
        var seen = JsonParam(method, 3);
        if (type == _string)
        {
            body.Statements.Add(JsonWriteCall(writer, "WriteStringValue", 1, [value]));
        }
        else if (type == _bool)
        {
            body.Statements.Add(JsonWriteCall(writer, "WriteBooleanValue", 1, [value]));
        }
        else if (type.Name == "char")
        {
            body.Statements.Add(JsonWriteCall(writer, "WriteStringValue", 1,
                [BindMemberCall(null, FindMethod(JsonMap("System.Text.Json.JsonNaming"), "FromChar", 1)!, [value])]));
        }
        else if (type == _int || type.Name is "byte" or "sbyte" or "short" or "ushort")
        {
            body.Statements.Add(JsonWriteCall(writer, "WriteNumberValue", 1,
                [type == _int ? value : new BoundConversion { Operand = value, Type = _int }]));
        }
        else if (type == _long || type.Name is "uint" or "ulong")
        {
            body.Statements.Add(JsonWriteCall(writer, "WriteNumberValue", 1,
                [type == _long ? value : new BoundConversion { Operand = value, Type = _long }]));
        }
        else if (type.IsFloat)
        {
            body.Statements.Add(JsonWriteCall(writer, "WriteNumberValue", 1,
                [type == _double ? value : new BoundConversion { Operand = value, Type = _double }]));
        }
        else if (type.NullableElementType is { } nullable)
        {
            var hasValue = BindMemberCall(value, FindMethod(type, "get_HasValue", 0)!, []);
            var writeNull = new BoundBlock();
            writeNull.Statements.Add(JsonWriteCall(writer, "WriteNullValue", 0, []));
            var writeValue = new BoundBlock();
            writeValue.Statements.Add(new BoundExprStmt
            {
                Expression = BindMemberCall(null, EnsureJsonWriter(nullable),
                [
                    writer, BindMemberCall(value, FindMethod(type, "get_Value", 0)!, []), options, seen
                ])
            });
            body.Statements.Add(new BoundIf { Condition = hasValue, Then = writeValue, Else = writeNull });
        }
        else if (type.Kind == BoundKind.Array && type.ElementType is { } element)
        {
            JsonWriteArray(body, writer, value, options, seen, element, array: true);
        }
        else if (type.GenericDefinition == "List" && type.TypeArguments.Count == 1)
        {
            JsonWriteArray(body, writer, value, options, seen, type.TypeArguments[0], array: false);
        }
        else if (type.GenericDefinition == "Dictionary")
        {
            JsonWriteDictionary(body, writer, value, options, seen, type);
        }
        else
        {
            JsonWriteObject(body, writer, value, options, seen, type);
        }

        if (type.Kind != BoundKind.Class && type.NullableElementType == null && type != _string
            && type.Kind != BoundKind.Array && type.GenericDefinition is not ("List" or "Dictionary"))
        {
            body.Statements.Add(new BoundReturn());
        }
        else if (body.Statements.Count == 0 || body.Statements[^1] is not BoundReturn)
        {
            body.Statements.Add(new BoundReturn());
        }

        JsonEnd(method, body);
    }

    private void GenerateJsonReader(MethodSymbol method, TypeSymbol type)
    {
        JsonBegin(method);
        var body = new BoundBlock();
        var element = JsonParam(method, 0);
        var options = JsonParam(method, 1);
        if (type == _string)
        {
            body.Statements.Add(new BoundReturn
            {
                Value = BindMemberCall(element, FindMethod(JsonElementType(), "GetString", 0)!, [])
            });
        }
        else if (type == _bool)
        {
            body.Statements.Add(new BoundReturn
            {
                Value = BindMemberCall(element, FindMethod(JsonElementType(), "GetBoolean", 0)!, [])
            });
        }
        else if (type == _int || type.Name is "byte" or "sbyte" or "short" or "ushort" or "char")
        {
            var number = BindMemberCall(element, FindMethod(JsonElementType(), "GetInt32", 0)!, []);
            body.Statements.Add(new BoundReturn
            {
                Value = type == _int ? number : new BoundConversion { Operand = number, Type = type }
            });
        }
        else if (type == _long || type.Name is "uint" or "ulong")
        {
            var number = BindMemberCall(element, FindMethod(JsonElementType(), "GetInt64", 0)!, []);
            body.Statements.Add(new BoundReturn
            {
                Value = type == _long ? number : new BoundConversion { Operand = number, Type = type }
            });
        }
        else if (type.IsFloat)
        {
            var number = BindMemberCall(element, FindMethod(JsonElementType(), "GetDouble", 0)!, []);
            body.Statements.Add(new BoundReturn
            {
                Value = type == _double ? number : new BoundConversion { Operand = number, Type = type }
            });
        }
        else if (type.NullableElementType is { } nullable)
        {
            var isNull = JsonKindEquals(element, 7);
            var none = new BoundBlock();
            none.Statements.Add(new BoundReturn { Value = JsonDefault(type) });
            var some = new BoundBlock();
            some.Statements.Add(new BoundReturn
            {
                Value = new BoundNewObject
                {
                    Type = type,
                    Ctor = JsonCtor(type, 1),
                    Arguments = [BindMemberCall(null, EnsureJsonReader(nullable), [element, options])]
                }
            });
            body.Statements.Add(new BoundIf { Condition = isNull, Then = none, Else = some });
        }
        else if (type.Kind == BoundKind.Array && type.ElementType is { } elementType)
        {
            JsonReadArray(body, element, options, type, elementType);
        }
        else if (type.GenericDefinition == "List" && type.TypeArguments.Count == 1)
        {
            JsonReadList(body, element, options, type);
        }
        else if (type.GenericDefinition == "Dictionary")
        {
            JsonReadDictionary(body, element, options, type);
        }
        else
        {
            JsonReadObject(body, element, options, type);
        }

        JsonEnd(method, body);
    }

    private void JsonWriteArray(BoundBlock body, BoundExpr writer, BoundExpr value, BoundExpr options, BoundExpr seen,
        TypeSymbol element, bool array)
    {
        JsonWriteNullGuard(body, value);
        body.Statements.Add(JsonWriteCall(writer, "WriteStartArray", 0, []));
        var index = JsonLocal("index", _int);
        var length = array
            ? (BoundExpr)new BoundLength { Receiver = value, Type = _int }
            : BindMemberCall(value, FindMethod(value.Type, "get_Count", 0)!, []);
        body.Statements.Add(new BoundLocalDecl { Symbol = index, Initializer = JsonInt(0) });
        var loop = new BoundBlock();
        BoundExpr item = array
            ? new BoundIndex { Receiver = value, Index = JsonRead(index), Type = element }
            : BindMemberCall(value, FindMethod(value.Type, "get_Item", 1)!, [JsonRead(index)]);
        loop.Statements.Add(new BoundExprStmt
        {
            Expression = BindMemberCall(null, EnsureJsonWriter(element), [writer, item, options, seen])
        });
        loop.Statements.Add(new BoundExprStmt
        {
            Expression = new BoundAssign
            {
                Target = JsonRead(index),
                Value = new BoundBinary
                {
                    Op = OperatorKind.Plus, Kind = BinKind.IntArith, Left = JsonRead(index), Right = JsonInt(1), Type = _int
                },
                Type = _int
            }
        });
        body.Statements.Add(new BoundWhile
        {
            ConditionIsTop = true,
            Condition = new BoundBinary
            {
                Op = OperatorKind.Less, Kind = BinKind.IntCmp, Left = JsonRead(index), Right = length, Type = _bool
            },
            Body = loop
        });
        body.Statements.Add(JsonWriteCall(writer, "WriteEndArray", 0, []));
    }

    private void JsonWriteDictionary(BoundBlock body, BoundExpr writer, BoundExpr value, BoundExpr options, BoundExpr seen,
        TypeSymbol type)
    {
        JsonWriteNullGuard(body, value);
        body.Statements.Add(JsonWriteCall(writer, "WriteStartObject", 0, []));
        var keys = BindMemberCall(value, FindMethod(type, "get_Keys", 0)!, []);
        var keyArray = JsonLocal("keys", JsonArray(_string));
        body.Statements.Add(new BoundLocalDecl
        {
            Symbol = keyArray,
            Initializer = new BoundNewArray
            {
                ElementType = _string,
                Size = BindMemberCall(value, FindMethod(type, "get_Count", 0)!, []),
                Type = JsonArray(_string)
            }
        });
        body.Statements.Add(new BoundExprStmt
        {
            Expression = BindMemberCall(keys, FindMethod(keys.Type, "CopyTo", 2)!, [JsonRead(keyArray), JsonInt(0)])
        });
        var index = JsonLocal("index", _int);
        body.Statements.Add(new BoundLocalDecl { Symbol = index, Initializer = JsonInt(0) });
        var loop = new BoundBlock();
        var key = new BoundIndex { Receiver = JsonRead(keyArray), Index = JsonRead(index), Type = _string };
        loop.Statements.Add(JsonWriteCall(writer, "WritePropertyName", 1, [key]));
        loop.Statements.Add(new BoundExprStmt
        {
            Expression = BindMemberCall(null, EnsureJsonWriter(type.TypeArguments[1]),
            [
                writer,
                BindMemberCall(value, FindMethod(type, "get_Item", 1)!, [key]),
                options,
                seen
            ])
        });
        loop.Statements.Add(new BoundExprStmt
        {
            Expression = new BoundAssign
            {
                Target = JsonRead(index),
                Value = new BoundBinary
                {
                    Op = OperatorKind.Plus, Kind = BinKind.IntArith, Left = JsonRead(index), Right = JsonInt(1), Type = _int
                },
                Type = _int
            }
        });
        body.Statements.Add(new BoundWhile
        {
            ConditionIsTop = true,
            Condition = new BoundBinary
            {
                Op = OperatorKind.Less,
                Kind = BinKind.IntCmp,
                Left = JsonRead(index),
                Right = new BoundLength { Receiver = JsonRead(keyArray), Type = _int },
                Type = _bool
            },
            Body = loop
        });
        body.Statements.Add(JsonWriteCall(writer, "WriteEndObject", 0, []));
    }

    private void JsonWriteObject(BoundBlock body, BoundExpr writer, BoundExpr value, BoundExpr options, BoundExpr seen,
        TypeSymbol type)
    {
        if (type.Kind == BoundKind.Class)
        {
            JsonWriteNullGuard(body, value);
            body.Statements.Add(new BoundExprStmt
            {
                Expression = BindMemberCall(seen, FindMethod(JsonSeenType(), "Enter", 1)!,
                    [new BoundConversion { Operand = value, Type = _object }])
            });
        }

        body.Statements.Add(JsonWriteCall(writer, "WriteStartObject", 0, []));
        foreach (var member in JsonMembers(type))
        {
            var memberValue = JsonMemberValue(value, member);
            var write = new BoundBlock();
            var name = BindMemberCall(null, FindMethod(JsonMap("System.Text.Json.JsonNaming"), "Convert", 2)!,
                [JsonText(member.Name), options]);
            write.Statements.Add(JsonWriteCall(writer, "WritePropertyName", 1, [name]));
            write.Statements.Add(new BoundExprStmt
            {
                Expression = BindMemberCall(null, EnsureJsonWriter(member.Type), [writer, memberValue, options, seen])
            });
            if (member.Type.IsReferenceType)
            {
                var ignore = JsonIgnoreNull(options);
                var skip = new BoundBinary
                {
                    Op = OperatorKind.AmpAmp,
                    Kind = BinKind.BoolLogic,
                    Left = ignore,
                    Right = new BoundBinary
                    {
                        Op = OperatorKind.EqualsEquals,
                        Kind = BinKind.RefEq,
                        Left = memberValue,
                        Right = new BoundLiteral { Type = _null, LitKind = LiteralKind.Null },
                        Type = _bool
                    },
                    Type = _bool
                };
                body.Statements.Add(new BoundIf
                {
                    Condition = new BoundUnary { Op = OperatorKind.Bang, Operand = skip, Type = _bool },
                    Then = write
                });
            }
            else
            {
                body.Statements.Add(write);
            }
        }

        body.Statements.Add(JsonWriteCall(writer, "WriteEndObject", 0, []));
        if (type.Kind == BoundKind.Class)
        {
            body.Statements.Add(new BoundExprStmt
            {
                Expression = BindMemberCall(seen, FindMethod(JsonSeenType(), "Leave", 0)!, [])
            });
        }
    }

    private void JsonReadArray(BoundBlock body, BoundExpr element, BoundExpr options, TypeSymbol type, TypeSymbol elementType)
    {
        var length = BindMemberCall(element, FindMethod(JsonElementType(), "GetArrayLength", 0)!, []);
        var array = JsonLocal("array", type);
        var index = JsonLocal("index", _int);
        body.Statements.Add(new BoundLocalDecl
        {
            Symbol = array,
            Initializer = new BoundNewArray { ElementType = elementType, Size = length, Type = type }
        });
        body.Statements.Add(new BoundLocalDecl { Symbol = index, Initializer = JsonInt(0) });
        var loop = new BoundBlock();
        loop.Statements.Add(new BoundExprStmt
        {
            Expression = new BoundAssign
            {
                Target = new BoundIndex { Receiver = JsonRead(array), Index = JsonRead(index), Type = elementType },
                Value = BindMemberCall(null, EnsureJsonReader(elementType),
                [
                    BindMemberCall(element, FindMethod(JsonElementType(), "get_Item", 1)!, [JsonRead(index)]),
                    options
                ]),
                Type = elementType
            }
        });
        loop.Statements.Add(new BoundExprStmt
        {
            Expression = new BoundAssign
            {
                Target = JsonRead(index),
                Value = new BoundBinary
                {
                    Op = OperatorKind.Plus, Kind = BinKind.IntArith, Left = JsonRead(index), Right = JsonInt(1), Type = _int
                },
                Type = _int
            }
        });
        body.Statements.Add(new BoundWhile
        {
            ConditionIsTop = true,
            Condition = new BoundBinary
            {
                Op = OperatorKind.Less, Kind = BinKind.IntCmp, Left = JsonRead(index), Right = length, Type = _bool
            },
            Body = loop
        });
        body.Statements.Add(new BoundReturn { Value = JsonRead(array) });
    }

    private void JsonReadList(BoundBlock body, BoundExpr element, BoundExpr options, TypeSymbol type)
    {
        var list = JsonLocal("list", type);
        var index = JsonLocal("index", _int);
        var length = BindMemberCall(element, FindMethod(JsonElementType(), "GetArrayLength", 0)!, []);
        body.Statements.Add(new BoundLocalDecl
        {
            Symbol = list,
            Initializer = new BoundNewObject { Type = type, Ctor = JsonCtor(type, 0) }
        });
        body.Statements.Add(new BoundLocalDecl { Symbol = index, Initializer = JsonInt(0) });
        var loop = new BoundBlock();
        loop.Statements.Add(new BoundExprStmt
        {
            Expression = BindMemberCall(JsonRead(list), FindMethod(type, "Add", 1)!,
            [
                BindMemberCall(null, EnsureJsonReader(type.TypeArguments[0]),
                [
                    BindMemberCall(element, FindMethod(JsonElementType(), "get_Item", 1)!, [JsonRead(index)]),
                    options
                ])
            ])
        });
        loop.Statements.Add(new BoundExprStmt
        {
            Expression = new BoundAssign
            {
                Target = JsonRead(index),
                Value = new BoundBinary
                {
                    Op = OperatorKind.Plus, Kind = BinKind.IntArith, Left = JsonRead(index), Right = JsonInt(1), Type = _int
                },
                Type = _int
            }
        });
        body.Statements.Add(new BoundWhile
        {
            ConditionIsTop = true,
            Condition = new BoundBinary
            {
                Op = OperatorKind.Less, Kind = BinKind.IntCmp, Left = JsonRead(index), Right = length, Type = _bool
            },
            Body = loop
        });
        body.Statements.Add(new BoundReturn { Value = JsonRead(list) });
    }

    private void JsonReadDictionary(BoundBlock body, BoundExpr element, BoundExpr options, TypeSymbol type)
    {
        var dictionary = JsonLocal("dictionary", type);
        body.Statements.Add(new BoundLocalDecl
        {
            Symbol = dictionary,
            Initializer = new BoundNewObject { Type = type, Ctor = JsonCtor(type, 0) }
        });
        var enumeratorType = JsonMap("System.Text.Json.JsonElement").Methods.Count >= 0
            ? FindMethod(JsonElementType(), "EnumerateObject", 0)!.ReturnType
            : JsonElementType();
        var enumerator = JsonLocal("enumerator", enumeratorType);
        body.Statements.Add(new BoundLocalDecl
        {
            Symbol = enumerator,
            Initializer = BindMemberCall(element, FindMethod(JsonElementType(), "EnumerateObject", 0)!, [])
        });
        var loop = new BoundBlock();
        var current = BindMemberCall(JsonRead(enumerator), FindMethod(enumeratorType, "get_Current", 0)!, []);
        var currentLocal = JsonLocal("property", current.Type);
        loop.Statements.Add(new BoundLocalDecl { Symbol = currentLocal, Initializer = current });
        loop.Statements.Add(new BoundExprStmt
        {
            Expression = BindMemberCall(JsonRead(dictionary), FindMethod(type, "set_Item", 2) ?? FindMethod(type, "Add", 2)!,
            [
                BindMemberCall(JsonRead(currentLocal), FindMethod(current.Type, "get_Name", 0)!, []),
                BindMemberCall(null, EnsureJsonReader(type.TypeArguments[1]),
                [
                    BindMemberCall(JsonRead(currentLocal), FindMethod(current.Type, "get_Value", 0)!, []),
                    options
                ])
            ])
        });
        body.Statements.Add(new BoundWhile
        {
            ConditionIsTop = true,
            Condition = BindMemberCall(JsonRead(enumerator), FindMethod(enumeratorType, "MoveNext", 0)!, []),
            Body = loop
        });
        body.Statements.Add(new BoundReturn { Value = JsonRead(dictionary) });
    }

    private void JsonReadObject(BoundBlock body, BoundExpr element, BoundExpr options, TypeSymbol type)
    {
        if (type.Kind == BoundKind.Class)
        {
            var isNull = JsonKindEquals(element, 7);
            var none = new BoundBlock();
            none.Statements.Add(new BoundReturn { Value = new BoundLiteral { Type = _null, LitKind = LiteralKind.Null } });
            body.Statements.Add(new BoundIf { Condition = isNull, Then = none });
        }

        var result = JsonLocal("result", type);
        body.Statements.Add(new BoundLocalDecl
        {
            Symbol = result,
            Initializer = type.Kind == BoundKind.Struct
                ? JsonDefault(type)
                : new BoundNewObject { Type = type, Ctor = JsonConstructor(type) }
        });
        foreach (var member in JsonMembers(type))
        {
            var found = JsonLocal("found" + member.Name, _bool);
            var property = JsonLocal("property" + member.Name, JsonElementType());
            body.Statements.Add(new BoundLocalDecl { Symbol = found, Initializer = JsonBool(false) });
            body.Statements.Add(new BoundLocalDecl { Symbol = property });
            var enumeratorType = FindMethod(JsonElementType(), "EnumerateObject", 0)!.ReturnType;
            var enumerator = JsonLocal("enumerator" + member.Name, enumeratorType);
            body.Statements.Add(new BoundLocalDecl
            {
                Symbol = enumerator,
                Initializer = BindMemberCall(element, FindMethod(JsonElementType(), "EnumerateObject", 0)!, [])
            });
            var loop = new BoundBlock();
            var current = BindMemberCall(JsonRead(enumerator), FindMethod(enumeratorType, "get_Current", 0)!, []);
            var currentLocal = JsonLocal("current" + member.Name, current.Type);
            loop.Statements.Add(new BoundLocalDecl { Symbol = currentLocal, Initializer = current });
            var jsonName = BindMemberCall(JsonRead(currentLocal), FindMethod(current.Type, "get_Name", 0)!, []);
            var expected = BindMemberCall(null, FindMethod(JsonMap("System.Text.Json.JsonNaming"), "Convert", 2)!,
                [JsonText(member.Name), options]);
            var match = BindMemberCall(null, FindMethod(JsonMap("System.Text.Json.JsonNaming"), "NamesEqual", 3)!,
                [jsonName, expected, options]);
            var assign = new BoundBlock();
            assign.Statements.Add(new BoundExprStmt
            {
                Expression = new BoundAssign { Target = JsonRead(found), Value = JsonBool(true), Type = _bool }
            });
            assign.Statements.Add(new BoundExprStmt
            {
                Expression = new BoundAssign
                {
                    Target = JsonRead(property),
                    Value = BindMemberCall(JsonRead(currentLocal), FindMethod(current.Type, "get_Value", 0)!, []),
                    Type = JsonElementType()
                }
            });
            loop.Statements.Add(new BoundIf { Condition = match, Then = assign });
            body.Statements.Add(new BoundWhile
            {
                ConditionIsTop = true,
                Condition = BindMemberCall(JsonRead(enumerator), FindMethod(enumeratorType, "MoveNext", 0)!, []),
                Body = loop
            });
            var set = new BoundBlock();
            set.Statements.Add(JsonSetMember(JsonRead(result), member,
                BindMemberCall(null, EnsureJsonReader(member.Type), [JsonRead(property), options])));
            if (member.Required)
            {
                var missing = new BoundBlock();
                missing.Statements.Add(new BoundThrow
                {
                    Value = new BoundNewObject
                    {
                        Type = JsonMap("System.Text.Json.JsonException"),
                        Ctor = JsonCtor(JsonMap("System.Text.Json.JsonException"), 1),
                        Arguments = [JsonText("Required JSON property '" + member.Name + "' is missing.")]
                    }
                });
                body.Statements.Add(new BoundIf { Condition = JsonRead(found), Then = set, Else = missing });
            }
            else
            {
                body.Statements.Add(new BoundIf { Condition = JsonRead(found), Then = set });
            }
        }

        body.Statements.Add(new BoundReturn { Value = JsonRead(result) });
    }

    private List<JsonMember> JsonMembers(TypeSymbol type)
    {
        var members = new List<JsonMember>();
        for (var current = type; current != null && current != _object; current = current.BaseType)
        {
            foreach (var field in current.InstanceFields)
            {
                if (field.Owner == current && field.IsPublic && !field.IsStatic && field.Name[0] != '<')
                {
                    members.Add(new JsonMember(field.Name, field.Type, field, null, false));
                }
            }

            foreach (var property in current.Properties)
            {
                if (property.IsStatic || property.Getter is not { IsPublic: true })
                {
                    continue;
                }

                members.Add(new JsonMember(property.Name, property.Type, null, property, JsonRequired(type, property.Name)));
            }
        }

        return members;
    }

    private bool JsonRequired(TypeSymbol type, string name)
    {
        if (!_sources.TryGetValue(type, out var symbol))
        {
            return false;
        }

        return symbol.GetMembers(name).OfType<IPropertySymbol>().Any(property => property.IsRequired);
    }

    private MethodSymbol? JsonConstructor(TypeSymbol type) =>
        type.Methods.Find(method => method.IsConstructor && method.Parameters.Count == 0 && method.IsPublic)
        ?? type.Methods.Find(method => method.IsConstructor && method.Parameters.Count == 0);

    private BoundExpr JsonMemberValue(BoundExpr receiver, JsonMember member) =>
        member.Field != null
            ? new BoundFieldAccess { Receiver = receiver, Field = member.Field, Type = member.Type }
            : BindMemberCall(receiver, member.Property!.Getter!, []);

    private BoundStmt JsonSetMember(BoundExpr receiver, JsonMember member, BoundExpr value)
    {
        if (member.Field != null)
        {
            return new BoundExprStmt
            {
                Expression = new BoundAssign
                {
                    Target = new BoundFieldAccess { Receiver = receiver, Field = member.Field, Type = member.Type },
                    Value = value,
                    Type = member.Type
                }
            };
        }

        if (member.Property?.Setter == null)
        {
            return new BoundExprStmt { Expression = value };
        }

        return new BoundExprStmt
        {
            Expression = BindMemberCall(receiver, member.Property.Setter, [value])
        };
    }

    private void JsonWriteNullGuard(BoundBlock body, BoundExpr value)
    {
        var block = new BoundBlock();
        block.Statements.Add(JsonWriteCall(JsonParam(_currentMethod, 0), "WriteNullValue", 0, []));
        block.Statements.Add(new BoundReturn());
        body.Statements.Add(new BoundIf
        {
            Condition = new BoundBinary
            {
                Op = OperatorKind.EqualsEquals,
                Kind = BinKind.RefEq,
                Left = value,
                Right = new BoundLiteral { Type = _null, LitKind = LiteralKind.Null },
                Type = _bool
            },
            Then = block
        });
    }

    private BoundExpr JsonIgnoreNull(BoundExpr options) =>
        new BoundBinary
        {
            Op = OperatorKind.AmpAmp,
            Kind = BinKind.BoolLogic,
            Left = JsonNotNull(options),
            Right = new BoundBinary
            {
                Op = OperatorKind.EqualsEquals,
                Kind = BinKind.IntCmp,
                Left = BindMemberCall(options, FindMethod(JsonOptionsType(), "get_DefaultIgnoreCondition", 0)!, []),
                Right = JsonInt(1),
                Type = _bool
            },
            Type = _bool
        };

    private BoundExpr JsonSetOptionIndented(BoundExpr writerOptions, BoundExpr options) =>
        BindMemberCall(writerOptions, FindMethod(writerOptions.Type, "set_Indented", 1)!,
            [BindMemberCall(options, FindMethod(JsonOptionsType(), "get_WriteIndented", 0)!, [])]);

    private BoundStmt JsonWriteCall(BoundExpr writer, string name, int arity, List<BoundExpr> arguments) =>
        new BoundExprStmt { Expression = BindMemberCall(writer, FindMethod(JsonWriterType(), name, arity)!, arguments) };

    private BoundExpr JsonKindEquals(BoundExpr element, int kind) =>
        new BoundBinary
        {
            Op = OperatorKind.EqualsEquals,
            Kind = BinKind.IntCmp,
            Left = BindMemberCall(element, FindMethod(JsonElementType(), "get_ValueKind", 0)!, []),
            Right = JsonInt(kind),
            Type = _bool
        };

    private TypeSymbol JsonPlans()
    {
        if (_jsonPlans != null)
        {
            return _jsonPlans;
        }

        _jsonPlans = new TypeSymbol
        {
            Name = "JsonSerializerPlans",
            Kind = BoundKind.Class,
            HeapSize = 24,
            LayoutDone = true
        };
        return _jsonPlans;
    }

    private MethodSymbol JsonMethod(TypeSymbol owner, string name, TypeSymbol result, List<ParamSymbol> parameters)
    {
        var method = new MethodSymbol
        {
            Name = name,
            Owner = owner,
            ReturnType = result,
            Parameters = parameters,
            IsStatic = true,
            IsPublic = true
        };
        owner.Methods.Add(method);
        return method;
    }

    private TypeSymbol JsonMap(string metadata) =>
        MapNamed(_compilation.GetTypeByMetadataName(metadata)!, null);

    private TypeSymbol JsonOptionsType() => JsonMap("System.Text.Json.JsonSerializerOptions");
    private TypeSymbol JsonWriterType() => JsonMap("System.Text.Json.Utf8JsonWriter");
    private TypeSymbol JsonSeenType() => JsonMap("System.Text.Json.JsonSeen");
    private TypeSymbol JsonElementType() => JsonMap("System.Text.Json.JsonElement");

    private TypeSymbol JsonArray(TypeSymbol element)
    {
        var key = element.Name + "[]";
        if (!_arrays.TryGetValue(key, out var array))
        {
            array = new TypeSymbol { Name = key, Kind = BoundKind.Array, ElementType = element };
            _arrays[key] = array;
        }

        return array;
    }

    private MethodSymbol JsonCtor(TypeSymbol type, int arity) =>
        type.Methods.First(method => method.IsConstructor && method.Parameters.Count == arity);

    private void JsonBegin(MethodSymbol method)
    {
        _jsonSaved.Push((_currentType, _currentMethod, _methodLocals, _localId));
        _currentType = method.Owner;
        _currentMethod = method;
        _methodLocals = [];
        _localId = 0;
    }

    private void JsonEnd(MethodSymbol method, BoundBlock body)
    {
        _readyBodies.Add(new BoundMethodBody
        {
            Method = method,
            Body = body,
            AllLocals = _methodLocals,
            SkipDefiniteAssignment = true
        });
        (_currentType, _currentMethod, _methodLocals, _localId) = _jsonSaved.Pop();
    }

    private LocalSymbol JsonLocal(string name, TypeSymbol type)
    {
        var local = new LocalSymbol { Name = name, Type = type, Id = _localId++ };
        _methodLocals.Add(local);
        return local;
    }

    private static BoundExpr JsonParam(MethodSymbol method, int index) =>
        new BoundParam { Symbol = method.Parameters[index], Type = method.Parameters[index].Type };

    private static BoundExpr JsonRead(LocalSymbol local) => new BoundLocal { Symbol = local, Type = local.Type };

    private BoundExpr JsonNotNull(BoundExpr value) =>
        new BoundBinary
        {
            Op = OperatorKind.BangEquals,
            Kind = BinKind.RefEq,
            Left = value,
            Right = new BoundLiteral { Type = _null, LitKind = LiteralKind.Null },
            Type = _bool
        };

    private BoundExpr JsonDefault(TypeSymbol type) => type.IsReferenceType || type == _string
        ? new BoundLiteral { Type = type, LitKind = LiteralKind.Null }
        : new BoundLiteral { Type = type, LitKind = type == _bool ? LiteralKind.Bool : LiteralKind.Int };

    private BoundLiteral JsonInt(int value) => new() { Type = _int, LitKind = LiteralKind.Int, IntValue = value };

    private BoundLiteral JsonBool(bool value) => new() { Type = _bool, LitKind = LiteralKind.Bool, BoolValue = value };

    private BoundLiteral JsonText(string value) => new() { Type = _string, LitKind = LiteralKind.String, StringValue = value };

    private static string JsonTypeKey(TypeSymbol type) => type.Name.Replace('<', '_').Replace('>', '_').Replace(',', '_').Replace('[', '_').Replace(']', '_');

    private readonly Stack<(TypeSymbol Type, MethodSymbol Method, List<LocalSymbol> Locals, int Id)> _jsonSaved = [];

    private readonly record struct JsonMember(string Name, TypeSymbol Type, FieldSymbol? Field, PropertySymbol? Property, bool Required);
}

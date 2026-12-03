# Limited reflection

`typeof(T)` returns the metadata for a supported type, including closed
generic types. `value.GetType()` returns the actual runtime type of a
reference or a supported boxed struct. A null receiver raises
`NullReferenceException`. Boxing restrictions also apply to `GetType()`.

| API | Result |
|---|---|
| `Type.Name` | The simple metadata name, including the arity suffix on generic types |
| `Type.BaseType` | The immediate base type, or null for `object` and interfaces |
| `Type.GetFields()` | A fresh array of public emitted fields |
| `Type.GetMethods()` | A fresh array of public emitted methods |
| `MemberInfo.Name`, `MemberInfo.DeclaringType` | The member's metadata name and the type that declares it |
| `FieldInfo.FieldType`, `FieldInfo.IsStatic` | The field's type and whether it is static |
| `MethodInfo.ReturnType`, `MethodInfo.IsStatic` | The method's return type and whether it is static |

The arrays include inherited public instance members through the class base
chain. An override replaces the base slot in the method list. Overloads can
share a name. Constructors, finalisers, constants folded by Roslyn, and
members without lowered metadata are outside these lists. Member order is
unspecified. A generic method appears for each emitted specialisation.
For managed-reference fields and returns, the member reports the referred-to
type.

The surface covers metadata inspection. Open generic definitions, loading or
finding types by name, binding flags, member invocation and field-value
access are outside the supported APIs.

The emitter uses the bound type and member tables to write metadata for
programs that use reflection. Runtime class descriptors point to that
metadata. Box descriptors point to their value type's metadata, and an
array's existing identity slot preserves the exact allocation type through
covariant references. Each metadata descriptor lazily caches one ARC-owned
`Type` object, so `typeof(T)` and `GetType()` can compare by reference.
The cache releases its references at program shutdown. Member wrappers,
arrays and name strings use ordinary ARC ownership.

The [reflection sample](../../samples/reflection.cs) checks runtime type
identity, base types, public members, overloads, covariance, boxing and
null handling. The verification harness also checks rejection of open
generic definitions and name-based type lookup.

---
title: Spans, pointers and dynamic
description: Managed references, Span<T>, Memory<T>, stackalloc, scoped unsafe pointers and fixed, limited reflection, and limited dynamic in ArcSharp.
---

# Spans, pointers and dynamic

When you need zero-copy slices, stack buffers, pinned numeric pointers, runtime type metadata, or compile-time dynamic dispatch, ArcSharp provides bounded surfaces that preserve ARC ownership and deterministic destruction.

## Managed references (`ref`, `out`, `in`)

ArcSharp supports `ref`, `out`, and `in` parameters, `ref` locals, `ref` returns, and `ref` fields in `ref struct` types:

- **Owner pinning:** when a `ref`, `out`, or `in` argument points inside a heap object (a class field, an inline struct field inside a class, or an array element), the caller retains the heap owner for the duration of the call. Even if the callee overwrites every external reference to that object, the storage stays alive until the call returns.
- **`ref` locals, returns, and fields:** preserve the heap owner for the lifetime Roslyn's ref-safety rules allow.
- **`in` parameters are read-only:** attempting to assign an `in` parameter, pass it as `ref`/`out`, or call an instance method on an `in` struct reports [`ARC2015`](/diagnostics#arc2015).

## `Span<T>`, `ReadOnlySpan<T>`, `stackalloc`, and `Memory<T>`

`Span<T>` and `ReadOnlySpan<T>` provide bounds-checked views over arrays or stack buffers:

- **Supported members:** array constructors, `ref` indexers, `Length`, `IsEmpty`, `Slice`, `ToArray`, `CopyTo`, `TryCopyTo`, `SequenceEqual` and `IndexOf`, plus `Fill` and `Clear` on mutable `Span<T>`.
- **Heap ownership:** an array-backed span holds a strong reference to its backing array. Dropping the span releases that reference at block or method exit.
- **Stack allocation:** `Span<int> buf = stackalloc int[8];` allocates a native zero-initialised stack buffer that does not touch the ARC heap. Roslyn's ref-safety rules prevent stack spans from escaping the current frame (`CS8352` / `ARC3001`).
- **Compiler scratch storage:** built-in short-circuit expressions join values with LLVM `phi` instructions. Integer and native numeric parsing scratch slots are allocated once in the method prologue, so repeated expressions do not grow the stack.
- **Covariance:** writable `Span<T>` and `Memory<T>` require the exact array element type; `ReadOnlySpan<T>` can safely read a covariant reference array.
- **`Memory<T>`:** an ordinary struct that holds a strong reference to its backing array, supports slicing, conversion to `ReadOnlyMemory<T>`, copying, and exposes `.Span`.

```csharp Stack and array spans
using System;

class Program
{
    static int Sum(ReadOnlySpan<int> values)
    {
        int total = 0;
        for (int i = 0; i < values.Length; i++)
        {
            total += values[i];
        }
        return total;
    }

    static void Main()
    {
        Span<int> stackBuf = stackalloc int[3];
        stackBuf[0] = 10;
        stackBuf[1] = 20;
        stackBuf[2] = 12;
        Console.WriteLine(Sum(stackBuf)); // 42
    }
}
```

## Scoped `unsafe` pointers and `fixed`

ArcSharp accepts `unsafe` pointer operations whose target and lifetime can be proved within one synchronous method.

### Supported pointer forms

- A block local pointer holding the address of a definitely assigned numeric local or by-value parameter (`int* p = &x;`), read or written via `*p`.
- A `fixed` statement pinning a numeric field or a single array element (`fixed (int* p = &obj.Value)`), accessed via `*p`.
- A `fixed` statement over a one-dimensional numeric array (`fixed (int* p = arr)`), supporting `*p`, `p[i]`, `*(p + i)`, and `*(p - i)` with `int` offsets.

Supported element types: `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `float`, and `double`.

### Ownership and bounds safety

- A `fixed` statement retains a strong reference to the pinned heap object or array until control leaves the `fixed` body (on normal exit, `return`, `break`/`continue`, or exception unwinding). Reassigning the original array variable inside the body does not affect the pin.
- Array pointer accesses **always** check bounds, even when compiled with `--no-bounds`, raising `NullReferenceException` on a null array and `IndexOutOfRangeException` on an empty array or out-of-range offset.

### Rejected pointer forms (`ARC3001`)

Pointer copies or reassignment, pointer casts and comparisons, pointer parameters/returns/fields/arrays, capturing a pointer in a closure, `stackalloc` to a pointer, string pinning, fixed-size buffers, function pointers, and `unsafe` pointers inside `async` or iterator methods.

## Limited reflection

ArcSharp emits runtime metadata for programs that use `typeof(T)` (on closed types) and `value.GetType()`.

| API | Behaviour |
|---|---|
| `typeof(T)` | Returns the cached `Type` object for any closed supported type (including closed generics such as `typeof(List<int>)`) |
| `value.GetType()` | Returns the runtime `Type` of a reference or boxed struct (throws `NullReferenceException` on `null`) |
| `Type.Name` | Simple metadata name (including generic arity suffix) |
| `Type.BaseType` | Immediate base `Type`, or `null` for `object` and interfaces |
| `Type.GetFields()` | Fresh array of public emitted fields (`FieldInfo`: `Name`, `DeclaringType`, `FieldType`, `IsStatic`) |
| `Type.GetMethods()` | Fresh array of public emitted methods (`MethodInfo`: `Name`, `DeclaringType`, `ReturnType`, `IsStatic`) |

Open generic definitions (`typeof(List<>)`), name-based lookup (`Type.GetType(string)`), `BindingFlags`, dynamic member invocation, and reflection field access are not supported.

## Limited `dynamic`

`dynamic` is bound **at compile time** against the concrete, non-generic classes declared in your own program. The compiler lowers each dynamic member access into an ordered chain of runtime type checks (most derived class first) that dispatches to ordinary methods, fields, or properties and throws `RuntimeBinderException` if the receiver does not match any candidate (or is `null`).

```csharp Compile-time bound dynamic dispatch
using System;

class Cat { public string Speak() => "Meow"; }
class Dog { public string Speak() => "Woof"; }

class Program
{
    static string Hear(dynamic animal)
    {
        string sound = animal.Speak();
        return sound;
    }

    static void Main()
    {
        Console.WriteLine(Hear(new Cat())); // Meow
        Console.WriteLine(Hear(new Dog())); // Woof
    }
}
```

### Supported `dynamic` uses

- Calling non-generic instance methods (no `ref`/`out`/`in`, named, or explicit type arguments).
- Reading and writing accessible fields and properties (writes must be statements).
- Passing a `dynamic` value to a non-overloaded method, converting to `object`, a class, or a struct, `is` type patterns, and statement-form `?.`.

### Rejected `dynamic` uses

- Operators, compound assignment, `await`, indexers, constructors, delegate invocation, `foreach`, boxing primitives into `dynamic`, and conversions to primitives, `string`, or interfaces report `ARC3001`.
- A member that no declared class in the program can satisfy (or an ambiguous overload) reports [`ARC2017`](/diagnostics#arc2017).

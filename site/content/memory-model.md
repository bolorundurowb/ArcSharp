---
title: Memory model
description: When objects die under ArcSharp, deterministic finalisation, why reference cycles leak, breaking cycles with WeakReference<T>, and finding leaks.
---

# Memory model

ArcSharp has no garbage collector. Every heap object carries a count of the strong references pointing to it. When that count reaches zero, the object is destroyed immediately on the releasing thread and its memory is returned.

The lifetime pass elides retain and release pairs whenever it can prove a borrow, a last-use move, or a confined allocation, while preserving exact destruction timing.

## Strong and weak references

- **Heap objects (reference counted):** class instances, record classes, strings, arrays, delegates, boxed structs, and `WeakReference<T>` instances.
- **Value types (inline, not counted):** numeric primitives, `bool`, `char`, `decimal`, enums, and unboxed structs. Copying a struct retains any reference fields inside it; overwriting or dropping a struct releases them.
- **Strong references:** every reference-typed local, parameter, field, static field, array element, and captured variable keeps its target alive.
- **Weak references:** `System.WeakReference<T>` points at an object without contributing to its strong count.

A discarded assignment to an ordinary reference local transfers ownership directly into the slot. The compiler can also borrow stable receivers for scalar field reads in binary expressions and check confined locals in nested blocks.

## When an object dies

A strong reference is released in these situations:

- **A variable, field, or array element is overwritten:** the previous target is released at the assignment statement.
- **A method returns (or unwinds on exception):** all reference-typed locals are released at method exit (not at inner block exit).
- **An owner is destroyed:** destroying a class instance releases all of its strong reference fields; destroying an array releases all of its elements.
- **A temporary finishes:** an unstored object created inside an expression (such as an intermediate string in `"a" + b + "c"`) is released at the end of the statement.
- **A `using` or `await using` scope exits:** `Dispose()` / `DisposeAsync()` runs first, then the resource reference is released (on normal exit, `return`, or exception unwinding).

Reassignment releases the old object immediately:

```csharp Deterministic release on reassignment
using System;

class Node { public int Value; }

class Watcher
{
    public WeakReference<Node> Target;

    public void Report()
    {
        if (Target.TryGetTarget(out Node seen))
        {
            Console.WriteLine("alive: " + seen.Value);
        }
        else
        {
            Console.WriteLine("released");
        }
    }
}

class Program
{
    static void Main()
    {
        var watcher = new Watcher();
        var first = new Node { Value = 1 };
        watcher.Target = new WeakReference<Node>(first);
        watcher.Report();   // alive: 1

        first = new Node { Value = 2 }; // last strong reference to first is gone
        watcher.Report();   // released
    }
}
```

Under .NET, the same program typically prints `alive: 1` twice until a GC occurs. Under ArcSharp, the second line is always `released`.

The compiler omits empty teardown helpers. Inherited reference fields, weak slots, managed owners and nested structs still participate in cleanup. A class with no fields can still run a finaliser inherited from its base.

## Finalisation

Finalisation is deterministic and synchronous:

1. When an object's strong count reaches zero, its finaliser chain (`~T()`) runs immediately on the releasing thread, **derived class before base class**.
2. The finaliser runs **before** the object's strong fields are released, so it can still read its own fields and call methods on `this`.
3. Inside the finaliser, the object is already dead to weak references (`TryGetTarget` returns `false`).
4. After the finaliser chain finishes, the object's fields are released. Any child whose count hits zero is queued onto an **iterative worklist** (avoiding stack overflow even for a 100,000-node linked list) and finalised before the outer release returns.
5. `Dispose()` and `~T()` are separate: `using` does not suppress a finaliser, and a finaliser does not call `Dispose()`.

```csharp Derived-before-base and parent-before-child finalisation
using System;

class Base
{
    ~Base() { Console.WriteLine("Base finaliser"); }
}

class Derived : Base
{
    Base child;
    public Derived() { child = new Base(); }
    ~Derived() { Console.WriteLine("Derived finaliser"); }
}

class Program
{
    static void Main()
    {
        Derived d = new Derived();
        d = null;
        Console.WriteLine("after release");
    }
}
```

```arc-output Output with --verify
Derived finaliser
Base finaliser
Base finaliser
after release
[arc] alloc=6 dead=6 freed=6 live=0
```

### Finalisation rules and `GC` APIs

- **`GC.SuppressFinalize(obj)`:** sets a flag bit in the object header to skip the user finaliser. Field teardown and reclamation still happen at the last strong release.
- **No resurrection:** storing `this` (or a reference derived from `this`) out of a finaliser is rejected at compile time with [`ARC2016`](/diagnostics#arc2016). If a store is hidden behind another method call and the strong count is above zero when the finaliser returns, the runtime aborts with `ResurrectionException` and exit code **70**.
- **Throwing finalisers:** an exception thrown inside `~T()` is reported to stderr (`[arc] exception in finaliser of ...`) and ignored so teardown continues. Any in-flight exception that triggered the release is preserved.
- **`GC.Collect()` and `GC.WaitForPendingFinalizers()`:** accepted as no-ops and reported with info [`ARC3200`](/diagnostics#arc3200).
- **`GC.ReRegisterForFinalize`:** rejected with [`ARC3001`](/diagnostics#arc3001).

## Why cycles leak

Every application that creates a strong cycle through library code leaks
the objects in that cycle. A library boundary does nothing to change
ownership. Break the back-reference in the library with `WeakReference<T>`.
Suppressing `ARC3100` leaves the leak in place.

Pure reference counting cannot reclaim a group of objects that keep each other alive through strong references. None of their counts ever reaches zero, and their finalisers never run.

```csharp Strong cycle (leaks)
class Parent { public Child Child; }
class Child  { public Parent Owner; } // strong back-edge: ARC3100

class Program
{
    static void Link()
    {
        var parent = new Parent();
        var child = new Child();
        parent.Child = child;
        child.Owner = parent;
    }

    static void Main()
    {
        Link();
    }
}
```

```arc-output Accounting shows the leak
[arc] alloc=2 dead=0 freed=0 live=2
```

The compiler warns about visible strong cycles in declared types (including through structs, arrays, static fields, and event/lambda captures) with [`ARC3100`](/diagnostics#arc3100). The program still compiles; ignoring the warning leaves the leak in place.

## Breaking cycles with `WeakReference<T>`

Replace the back-edge (typically child → parent, or observer → publisher) with `System.WeakReference<T>`:

```csharp Breaking the cycle with WeakReference<T>
using System;

class Parent { public Child Child; }
class Child  { public WeakReference<Parent> Owner; }

class Program
{
    static void Link()
    {
        var parent = new Parent();
        var child = new Child();
        parent.Child = child;
        child.Owner = new WeakReference<Parent>(parent);
    }

    static void Main()
    {
        Link();
        Console.WriteLine("linked");
    }
}
```

```arc-output Reclaimed cleanly
linked
[arc] alloc=4 dead=4 freed=4 live=0
```

Read through a weak reference with `TryGetTarget(out T target)`. If the target is still alive, `target` holds a strong reference for the rest of the method so it cannot die while you use it. Use `SetTarget(x)` to retarget an existing `WeakReference<T>`.

`WeakReference<T>` works in fields, locals, and generic type arguments, where `T` is a reference type.

## Finding leaks

Build your program with `--verify` (or Debug mode in `ArcSharp.Sdk`) and run it with `ARC_LEAKS=1`:

```powershell Run with leak reporting
$env:ARC_LEAKS = "1"
.\bin\Debug\app.exe
```

```arc-output Survivor report with allocation stacks and cycle trace
[arc] alloc=3 dead=1 freed=1 live=2
[arc] survivor addr=000001C80194F040 type=Child strong=1 weak=1 site=cycle_strong.cs:11 root=unreachable
[arc] allocation stack: Program__Link__0 <- Program__Main__0
[arc] survivor addr=000001C80194EE00 type=Parent strong=1 weak=1 site=cycle_strong.cs:10 root=unreachable
[arc] allocation stack: Program__Link__0 <- Program__Main__0
[arc] cycle Child -> Parent -> Child
```

- **`root=unreachable`** marks an actual leak. A following `[arc] cycle` line traces the types forming the loop.
- **`root=static`** marks an object intentionally kept alive by a static field at program exit.
- **`site`** names the source file and line of the allocation, and **`allocation stack`** lists the active ArcSharp frames from innermost to outermost.

You can also set `ARC_CHECK=1` (verifies retain/release invariants at run time) or `ARC_STATS=1` (prints `[arc-stats] retain=R release=S`) on any `--verify` build.

## Parallel task contract

ArcSharp supports parallel tasks on a lazy four-worker native pool. Thread-confined objects use non-atomic counts. Before a worker can observe an object, the runtime publishes its reachable graph and switches its counts to synchronised operations for the rest of its lifetime. Shared reference slots coordinate reads, retains and replacement; weak promotion coordinates with finalisation. Applications must still synchronise compound mutations of shared data.

Pending delays and task-composition registrations own their task references until completion or scheduler shutdown. Completed registrations release their roots after unlocking the scheduler. See [Parallel tasks](/delegates-and-async#parallel-tasks) and [Cancellation and task composition](/delegates-and-async#cancellation-and-task-composition).

Pending file operations retain their task, stream, buffer and cancellation
token until the scheduler applies the native result. Workers use native
staging buffers. The scheduler releases completed roots after unlocking.

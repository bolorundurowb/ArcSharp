using ArcSharp.Diagnostics;
using Microsoft.CodeAnalysis;
using OmniAssert;
using Xunit;

namespace ArcSharp.Analyzers.Tests;

public sealed class UnsupportedConstructTests
{
    public static TheoryData<string, string> UnsupportedSources => new()
    {
        { "foreach", "class C { static void Main() { string xs = \"x\"; foreach (char x in xs) { } } }" },
        { "switch list pattern", "class C { public int Length => 1; public int this[int i] => i; static void Test(C value) { switch (value) { case [1]: break; } } }" },
        { "exception filter", "class C { static void Main() { try { } catch (System.Exception e) when (e != null) { } } }" },
        { "throw expression", "class C { static int Main() { int x = 1; return x > 0 ? x : throw new System.Exception(); } }" },
        { "anonymous method", "class C { static void Main() { System.Func<int, int> f = delegate(int x) { return x + 1; }; } }" },
        { "list pattern", "class C { public int Length => 1; public int this[int i] => i; static bool Test(C value) => value is [1]; }" },
        { "list switch expression", "class C { public int Length => 1; public int this[int i] => i; static int Test(C value) => value switch { [1] => 2, _ => 3 }; }" },
        { "conditional access with a value result", "class C { static void Main() { string s = null; int n = s?.Length ?? 0; } }" },
        { "conditional access on a value receiver", "struct S { public string Name; } class C { static void Main() { S? s = null; string n = s?.Name; } }" },
        { "coalescing assignment", "class C { static void Main() { string s = null; s ??= \"x\"; } }" },
        { "target-typed new", "class C { static void Main() { C c = new(); } }" },
        { "struct object initializer", "struct S { public int X; } class C { static void Main() { S s = new S { X = 1 }; } }" },
        { "collection initializer", "class B : System.Collections.IEnumerable { public void Add(int x) { } public System.Collections.IEnumerator GetEnumerator() { return null; } } class C { static void Main() { B b = new B { 1 }; } }" },
        { "attribute", "[System.Obsolete] class C { }" },
        { "delegate to a library method", "delegate void D(string text); class C { static void Main() { D d = System.Console.WriteLine; } }" },
        { "delegate to a struct method", "delegate int D(); struct S { public int Read() { return 1; } } class C { static void Main() { S s = new S(); D d = s.Read; } }" },
        { "lambda with a by-ref parameter", "delegate void R(ref int x); class C { static void Main() { R r = (ref int x) => { }; } }" },
        { "record struct", "record struct R(int X); class C { }" },
        { "generic record", "record R<T>(T X); class C { }" },
        { "expression body", "interface I { int One => 1; }" },
        { "generic static abstract method", "interface I { static abstract T Make<T>(); }" },
        { "generic interface method on a struct", "interface I { T M<T>(T value); } struct S : I { public T M<T>(T value) { return value; } }" },
        { "using var", "class C { static void Main() { using var d = new System.IO.MemoryStream(); } }" },
        { "multi-dimensional array", "class C { static void Main() { int[,] xs = new int[1, 1]; } }" },
        { "open generic typeof", "class C<T> { } class P { static System.Type Read() => typeof(C<>); }" },
        { "sealed class", "sealed class C { }" },
        { "top-level statements", "System.Console.WriteLine(\"x\");" },
        { "tuple", "class C { static void Main() { (int a, int b) t = (1, 2); } }" },
        { "base access", "class B { public int X; } class C : B { public int Get() { return base.X; } }" },
        { "decimal constructor with parts", "class C { static void Main() { decimal d = new decimal(1, 2, 3, false, 0); } }" },
        { "nullable primitive boxing", "class C { static void Main() { int? n = 1; object o = n; } }" },
        { "GC.ReRegisterForFinalize", "class C { static void Main() { System.GC.ReRegisterForFinalize(new C()); } }" },
        { "iterator in a struct", "struct S { public System.Collections.Generic.IEnumerable<int> Numbers() { yield return 1; } }" },
        { "yield in a local function", "class C { static void Main() { System.Collections.Generic.IEnumerable<int> Local() { yield return 1; } Local(); } }" },
        { "async void", "class C { static async void Run() { await System.Threading.Tasks.Task.Yield(); } }" },
        { "async method in a struct", "using System.Threading.Tasks; struct S { public async Task Run() { await Task.Yield(); } }" },
        { "async local function", "using System.Threading.Tasks; class C { static void Run() { async Task Local() { await Task.Yield(); } Local(); } }" },
        { "async lambda", "using System.Threading.Tasks; class C { static void Run() { System.Func<Task> f = async () => { await Task.Yield(); }; } }" },
        { "async iterator", "using System.Collections.Generic; using System.Threading.Tasks; class C { static async IAsyncEnumerable<int> Run() { await Task.Yield(); yield return 1; } }" },
        { "async foreach", "using System.Collections.Generic; using System.Threading.Tasks; class C { static async Task Run(IAsyncEnumerable<int> items) { await foreach (int item in items) { } } }" },
        { "unsupported awaitable", "using System.Threading.Tasks; class C { static async Task Run(Task task) { await task.ConfigureAwait(false); } }" },
        {
            "await after an effectful argument",
            "using System.Threading.Tasks; class C { static int Next() => 1; static void Take(int a, int b) { } " +
            "static async Task Run(Task<int> task) { Take(Next(), await task); } }"
        },
        { "await using with a value resource", "using System.Threading.Tasks; struct R : System.IAsyncDisposable { public ValueTask DisposeAsync() => default; } class C { static async Task Run(R resource) { await using (resource) { } } }" }
    };

    public static TheoryData<string, string> SupportedSources => new()
    {
        { "limited reflection", "class C { static string Read(object value) => value.GetType().Name + typeof(C).Name; }" },
        { "reference-typed ref local", "class C { static void Main() { C n = null; ref C a = ref n; } }" },
        { "ref return", "class C { static ref int Get(ref int x) { return ref x; } }" },
        { "stackalloc span", "class C { static int Read() { System.Span<int> values = stackalloc int[1]; return values[0]; } }" },
        { "ref conditional return", "class C { static ref T Pick<T>(bool x, ref T a, ref T b) => ref (x ? ref a : ref b); }" },
        { "ref-returning local function", "class C { static int x; static void Main() { ref int F() => ref x; F(); } }" },
        { "stack ref local", "class C { static void Main() { int n = 1; ref int a = ref n; } }" },
        { "array element ref local", "class C { static int Read(int[] values) { ref int item = ref values[0]; return item; } }" },
        { "async task method", "using System.Threading.Tasks; class C { static async Task Run(Task task) { await task; await Task.Yield(); } }" },
        { "async task with result", "using System.Threading.Tasks; class C { static async Task<int> Run(Task<int> task) { return await task; } }" },
        { "expression-bodied async method", "using System.Threading.Tasks; class C { static async Task<int> Run(Task<int> task) => await task; }" },
        { "await in an if condition", "using System.Threading.Tasks; class C { static async Task Run(Task<bool> task) { if (await task) { } } }" },
        { "await in loop conditions and updates", "using System.Threading.Tasks; class C { static async Task Run(Task<bool> task, Task<int> next) { while (await task) { } for (int i = 0; await task; i = await next) { } } }" },
        { "await on both sides of a binary expression", "using System.Threading.Tasks; class C { static async Task<int> Run(Task<int> a, Task<int> b) => await a + await b; }" },
        { "await ValueTask", "using System.Threading.Tasks; class C { static async Task Run(ValueTask task) { await task; } }" },
        { "await ValueTask with result", "using System.Threading.Tasks; class C { static async Task<int> Run(ValueTask<int> task) { return await task; } }" },
        { "async ValueTask method", "using System.Threading.Tasks; class C { static async ValueTask Run() { await Task.Yield(); } }" },
        {
            "await in exception handlers",
            "using System.Threading.Tasks; class C { static async Task Run(Task task) { " +
            "try { await task; } catch { await Task.Yield(); } finally { await Task.Yield(); } } }"
        },
        {
            "await using with a reference resource",
            "using System.Threading.Tasks; class R : System.IAsyncDisposable { public ValueTask DisposeAsync() => default; } " +
            "class C { static async Task Run(R resource) { await using (resource) { } } }"
        },
        {
            "await using declaration",
            "using System.Threading.Tasks; class R : System.IAsyncDisposable { public ValueTask DisposeAsync() => default; } " +
            "class C { static async Task Run() { await using var resource = await Task.FromResult(new R()); await Task.Yield(); } }"
        },
        { "iterator method", "class C { static System.Collections.Generic.IEnumerable<int> Count() { yield return 1; yield break; } }" },
        { "iterator getter", "class C { public System.Collections.Generic.IEnumerable<int> Numbers { get { yield return 1; } } }" },
        {
            "query expression",
            "using System.Collections.Generic; using System.Linq; " +
            "class C { static IEnumerable<int> Evens(List<int> xs) { return from x in xs where x % 2 == 0 orderby x descending select x * 2; } }"
        },
        {
            "query with let, join and grouping",
            "using System.Collections.Generic; using System.Linq; " +
            "class C { static void Main() { List<int> xs = new List<int>(); " +
            "var a = from x in xs let y = x + 1 join z in xs on y equals z select y; " +
            "var b = from x in xs group x by x % 2 into g select g.Key; } }"
        },
        { "anonymous type", "class C { static void Main() { var p = new { Name = \"a\", Age = 1 }; System.Console.WriteLine(p.Name); } }" },
        { "lambda capture", "delegate int D(); class C { static int M(int x) { D d = () => ++x; return d(); } }" },
        { "generic delegate", "delegate void D<T>(T value); class C { static void M(D<int> d) { d(1); } }" },
        { "method group delegate", "delegate void D(); class C { static void M() { D d = M; } }" },
        { "framework delegate lambda", "class C { static void M() { System.Func<int> f = () => 1; } }" },
        { "lambda and multicast", "delegate int D(); class C { static int M(int x) { D d = () => x; d += () => x + 1; return d(); } }" },
        { "generic class", "class Box<T> where T : class { public T Value; }" },
        { "generic method", "class C { static T Identity<T>(T value) { return value; } }" },
        { "generic interface and struct", "interface IValue<T> { T Get(); } struct Pair<T> { public T Item; public int Tag; }" },
        { "record class and with", "record R(int X); class C { static R Move(R r) { return r with { X = 2 }; } }" },
        {
            "deconstruction into existing variables",
            "record R(int X, int Y); class C { static void Main() { int a; int b; (a, b) = new R(1, 2); } }"
        },
        { "class object initializer", "class N { public int X; } class C { static void Main() { N n = new N { X = 1 }; } }" },
        { "plain program", "class Program { static void Main() { System.Console.WriteLine(\"hi\"); } }" },
        { "lock", "class C { static void Main() { object o = new object(); lock (o) { } } }" },
        { "interpolated string", "class C { static string Format(int value) => $\"[{value,4:D2}]\"; }" },
        {
            "try, catch, finally and throw",
            "class Program { static void Main() { try { throw new System.InvalidOperationException(\"x\"); } " +
            "catch (System.InvalidOperationException e) { System.Console.WriteLine(e.Message); throw; } " +
            "finally { System.Console.WriteLine(\"done\"); } } }"
        },
        {
            "inheritance and interfaces",
            "interface IShape { int Area(); } " +
            "class Shape { public virtual int Sides() { return 0; } } " +
            "class Square : Shape, IShape { public int Size; public override int Sides() { return 4; } public int Area() { return Size * Size; } } " +
            "class Program { static void Main() { Square s = new Square(); s.Size = 3; System.Console.WriteLine(s.Area()); } }"
        },
        {
            "auto-properties",
            "class Person { public string Name { get; set; } public int Age { get; set; } } " +
            "class Program { static void Main() { Person p = new Person(); p.Name = \"a\"; p.Age = 1; System.Console.WriteLine(p.Name); } }"
        },
        {
            "using statement",
            "class Resource : System.IDisposable { public void Dispose() { } } " +
            "class Program { static void Main() { using (Resource r = new Resource()) { System.Console.WriteLine(\"x\"); } } }"
        },
        {
            "structs with ref and out",
            "struct Point { public int x; public int y; public Point(int a, int b) { x = a; y = b; } public int Sum() { return x + y; } } " +
            "class Program { static void Fill(out Point p) { p = new Point(1, 2); } static void Bump(ref Point p) { p.x = p.x + 1; } " +
            "static void Main() { Point p; Fill(out p); Bump(ref p); System.Console.WriteLine(p.Sum()); } }"
        },
        {
            "WeakReference field",
            "class Node { public int v; } class Holder { public System.WeakReference<Node> w; } " +
            "class Program { static void Main() { Node n = new Node(); Holder h = new Holder(); h.w = new System.WeakReference<Node>(n); " +
            "if (h.w.TryGetTarget(out var got)) { System.Console.WriteLine(got.v); } } }"
        },
        {
            "arrays and loops",
            "class Program { static void Main() { int[] xs = new int[3]; " +
            "for (int i = 0; i < 3; i = i + 1) { xs[i] = i; } int sum = 0; " +
            "for (int i = 0; i < 3; i = i + 1) { sum = sum + xs[i]; } System.Console.WriteLine(sum); } }"
        },
        {
            "static field",
            "class Program { public static int Count; static void Main() { Count = 2; System.Console.WriteLine(Count); } }"
        },
        {
            "static auto-property",
            "class Program { public static int Count { get; set; } static void Main() { Count = 2; System.Console.WriteLine(Count); } }"
        },
        {
            "while and if",
            "class Program { static void Main() { int i = 0; while (i < 2) { i = i + 1; } " +
            "if (i == 2) { System.Console.WriteLine(\"ok\" + i); } else { System.Console.WriteLine(\"no\"); } } }"
        },
        {
            "struct field in class",
            "struct Pair { public int a; public int b; } class Holder { public Pair value; } " +
            "class Program { static void Main() { Holder h = new Holder(); h.value.a = 1; System.Console.WriteLine(h.value.a); } }"
        },
        {
            "nested structs",
            "struct Inner { public int v; } struct Outer { public Inner inner; public int tag; } " +
            "class Program { static void Main() { Outer o; o.inner.v = 1; o.tag = 2; System.Console.WriteLine(o.tag); } }"
        },
        {
            "finalisers and GC.SuppressFinalize",
            "class Base { ~Base() { } } " +
            "class Resource : Base, System.IDisposable { ~Resource() { } public void Dispose() { System.GC.SuppressFinalize(this); } } " +
            "class Program { static void Main() { } }"
        },
        {
            "virtual and interface generic methods on classes",
            "interface I { T M<T>(T value); } class A : I { public virtual T M<T>(T value) { return value; } } " +
            "class B : A { public override T M<T>(T value) { return value; } } abstract class C { public abstract T N<T>(T value); }"
        },
        {
            "static abstract members",
            "interface IZero<T> where T : IZero<T> { static abstract T Zero(); static abstract T operator +(T a, T b); " +
            "static abstract int Id { get; } static virtual int Weight() { return 1; } }"
        },
        {
            "partial classes and extension methods",
            "partial class Box { public int Value; } partial class Box { public int Twice() { return Value * 2; } } " +
            "static class Extensions { public static int Plus(this Box box, int amount) { return box.Value + amount; } }"
        },
        {
            "updates through accessors",
            "class Counter { private int _count; public int Count { get { return _count; } set { _count = value; } } " +
            "public int this[int index] { get { return _count + index; } set { _count = value; } } " +
            "void Bump() { Count += 2; Count++; this[1] -= 1; this[2]--; } }"
        },
        {
            "decimal arithmetic and updates",
            "class C { static decimal Sum(decimal a, decimal b) { decimal t = a * b + 1.5m; t += a; t++; return -t / 2; } }"
        },
        {
            "lifted nullable updates",
            "class C { static void Main() { int? a = 1; a += 2; a++; decimal? d = 1m; d *= 2m; d--; } }"
        },
        {
            "nullable struct boxing",
            "struct S { public int V; } class C { static void Main() { S? s = new S(); object o = s; S? back = o as S?; } }"
        },
        {
            "delegates, multicast and null-conditional invoke",
            "delegate int D(int x); class T { public int Twice(int x) { return x * 2; } public static int Same(int x) { return x; } } " +
            "class Holder { public D Changed; public string Name; } " +
            "class C { static void Main() { T t = new T(); D d = t.Twice; d += T.Same; d -= T.Same; Holder h = new Holder(); " +
            "h.Changed += t.Twice; h.Changed?.Invoke(1); string n = h?.Name; bool same = d == h.Changed; int r = d(2); } }"
        },
        {
            "byref primitives",
            "class Program { static void Inc(ref int x) { x = x + 1; } static void Set(out int x) { x = 4; } " +
            "static void Main() { int a = 1; Inc(ref a); int b; Set(out b); System.Console.WriteLine(a + b); } }"
        }
    };

    [Theory]
    [InlineData("class C { public event System.Action Changed; }", false)]
    [InlineData("class C { public virtual event System.Action Changed; }", true)]
    [InlineData("interface C { event System.Action Changed; }", true)]
    [InlineData("struct C { public event System.Action Changed; }", true)]
    [InlineData("class C { public event System.Action Changed { add { } remove { } } }", true)]
    public async Task ReportsArc3001OnlyForUnsupportedEventDeclarations(string source, bool unsupported)
    {
        var diagnostics = await AnalyzerTestHost.AnalyzeAsync(new UnsupportedConstructAnalyzer(), source);
        Ensure.Must(diagnostics.Any(d => d.Id == DiagnosticCatalog.UnsupportedConstructId)).Be(unsupported);
    }

    [Theory]
    [InlineData("int value = 1; int* p = &value; *p += 1;", false)]
    [InlineData("int[] values = new int[2]; fixed (int* p = values) { *(p + 1) = 2; }", false)]
    [InlineData("int value = 1; int* p = &value; _ = (long)p;", true)]
    [InlineData("int value = 1; int* p = &value; _ = p[1];", true)]
    [InlineData("int value; int* p = &value; _ = *p;", true)]
    [InlineData("int* p = stackalloc int[1];", true)]
    [InlineData("fixed (char* p = \"hello\") { _ = *p; }", true)]
    public async Task ReportsArc3001OnlyForUnsupportedPointerUses(string body, bool unsupported)
    {
        var source = $"class C {{ static void M() {{ unsafe {{ {body} }} }} }}";
        var diagnostics = await AnalyzerTestHost.AnalyzeAsync(new UnsupportedConstructAnalyzer(), source);
        Ensure.Must(diagnostics.Any(d => d.Id == DiagnosticCatalog.UnsupportedConstructId)).Be(unsupported);
    }

    [Fact]
    public async Task ReportsArc3001AtTheUnsupportedStatementInTheLibraryFile()
    {
        var diagnostics = await AnalyzerTestHost.AnalyzeAsync(
            new UnsupportedConstructAnalyzer(),
            ("Program.cs", "class Program { static void Main() { Library.Run(new object()); } }"),
            ("Library.cs", """
                static class Library
                {
                    public static void Run(object gate)
                    {
                        goto done;
                    done:
                    }
                }
                """));

        Ensure.Must<Diagnostic>(diagnostics).HaveCount(1);
        Ensure.Must(diagnostics[0].Id).Be(DiagnosticCatalog.UnsupportedConstructId);
        var span = diagnostics[0].Location.GetLineSpan();
        Ensure.Must(span.Path).Be("Library.cs");
        Ensure.Must(span.StartLinePosition.Line + 1).Be(5);
        Ensure.Must(span.StartLinePosition.Character + 1).Be(9);
    }

    [Theory]
    [MemberData(nameof(UnsupportedSources))]
    public async Task Reports_arc3001_for_unsupported_construct(string name, string source)
    {
        var diagnostics = await AnalyzerTestHost.AnalyzeAsync(new UnsupportedConstructAnalyzer(), source);

        var reported = diagnostics
            .Where(d => d.Id == DiagnosticCatalog.UnsupportedConstructId)
            .ToList();
        Ensure.Must<Diagnostic>(reported).HaveCountGreaterThan(0, $"{name} reported no ARC3001 diagnostics");
        Ensure.Must(reported[0].Severity).Be(DiagnosticSeverity.Error);
    }

    [Theory]
    [MemberData(nameof(SupportedSources))]
    public async Task Does_not_report_arc3001_for_supported_source(string name, string source)
    {
        var diagnostics = await AnalyzerTestHost.AnalyzeAsync(new UnsupportedConstructAnalyzer(), source);

        var reported = diagnostics
            .Where(d => d.Id == DiagnosticCatalog.UnsupportedConstructId)
            .Select(d => d.GetMessage())
            .ToList();
        Ensure.Must<string>(reported).HaveCount(0, $"{name} reported: {string.Join("; ", reported)}");
    }

    [Theory]
    [InlineData("System.GC.Collect();", DiagnosticCatalog.GcCollectMessage)]
    [InlineData("System.GC.WaitForPendingFinalizers();", DiagnosticCatalog.GcWaitMessage)]
    public async Task Reports_arc3200_for_a_gc_call_that_does_nothing(string call, string message)
    {
        var diagnostics = await AnalyzerTestHost.AnalyzeAsync(
            new UnsupportedConstructAnalyzer(), $"class C {{ static void Main() {{ {call} }} }}");

        var reported = diagnostics.Where(d => d.Id == DiagnosticCatalog.ArcClrDisagreementId).ToList();
        Ensure.Must<Diagnostic>(reported).HaveCount(1);
        Ensure.Must(reported[0].Severity).Be(DiagnosticSeverity.Info);
        Ensure.Must(reported[0].GetMessage()).Be(message);
    }

    [Fact]
    public async Task Does_not_report_arc3200_for_gc_calls_that_ArcSharp_honours()
    {
        var diagnostics = await AnalyzerTestHost.AnalyzeAsync(
            new UnsupportedConstructAnalyzer(),
            "class C { static void Main() { System.GC.SuppressFinalize(new C()); } }");

        Ensure.Must<Diagnostic>(diagnostics).NotContain(d => d.Id == DiagnosticCatalog.ArcClrDisagreementId);
    }
}

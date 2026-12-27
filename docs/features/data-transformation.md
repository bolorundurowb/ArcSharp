# Data transformation closeout

M19 step 7 joins the library surface in one program. It parses records from a
file, sorts them with a custom comparer, sums them on the worker pool, and
writes typed JSON.

`samples/m19_transform.cs` reads `name=value` lines asynchronously, sorts the
records by value and then by name, and moves them through
`ConcurrentQueue<T>` from `System.Collections.Concurrent`. Two workers add the values with `Interlocked` while
holding a `lock`. The sorted records are serialised with `JsonSerializer`,
written asynchronously, and read back. The program prints
`m19 transform PASS sum=50`.

The custom comparer is an `IComparer<T>`. `Array.Sort` still requires the
element type to implement `IComparable<T>`, which matches the earlier
collection contract. The comparer supplied to `Sort` is the order the program
uses.

The sample creates distinct temporary files and deletes them on both the success
path and a failure path.

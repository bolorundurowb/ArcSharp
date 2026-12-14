// Part of the multi-file sample: this type lives in a separate file from Main
// and is resolved by compiling mf_lib.cs and mf_main.cs together.
namespace Sample.Library;

internal class Greeter
{
    internal int Twice(int x)
    {
        return x + x;
    }
}

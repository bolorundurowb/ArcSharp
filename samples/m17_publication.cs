using System;
using System.Threading.Tasks;

#pragma warning disable ARC3100
class Node
{
    public string Label;
    public Node Next;
    public WeakReference<Node> Back;
}
#pragma warning restore ARC3100

struct Holder
{
    public Node Item;

    public Holder(Node item)
    {
        Item = item;
    }
}

class Program
{
    static Node s_sharedRoot;

    static void Check(bool cond, string label)
    {
        if (!cond)
        {
            throw new InvalidOperationException("Failed: " + label);
        }
    }

    static async Task Main()
    {
        // Build a graph with a cycle, an alias, a WeakReference<T>, an array, and a struct field.
        var a = new Node { Label = "A" };
        var b = new Node { Label = "B" };
        a.Next = b;
        b.Next = a; // cycle tested during publication, broken before exit
        b.Back = new WeakReference<Node>(a);
        Node alias = b;

        var array = new Node[2];
        array[0] = a;

        var holderArray = new Holder[1];
        holderArray[0] = new Holder(b);

        s_sharedRoot = new Node { Label = "static-initial" };

        // Publishing via Task.Run transitions static roots and the captured graph to shared mode.
        int len = await Task.Run(() =>
        {
            // Store freshly allocated confined objects into shared containers after publication.
            var lateField = new Node { Label = "late-field" };
            a.Next.Next = lateField;

            var lateElem = new Node { Label = "late-array" };
            array[1] = lateElem;

            var lateStruct = new Node { Label = "late-struct" };
            holderArray[0] = new Holder(lateStruct);

            var lateWeakTarget = new Node { Label = "late-weak" };
            b.Back.SetTarget(lateWeakTarget);

            s_sharedRoot = new Node { Label = "static-late" };

            Check(alias.Next.Label == "late-field", "alias sees late field");
            Check(b.Back.TryGetTarget(out Node target) && target.Label == "late-weak", "weak target updated");
            return array[0].Label.Length + array[1].Label.Length + holderArray[0].Item.Label.Length + s_sharedRoot.Label.Length;
        });

        // Break the static root so ARC accounting reaches live=0.
        s_sharedRoot = null;
        Check(len == 1 + 10 + 11 + 11, "sum lengths");
        Console.WriteLine("m17_publication PASS len=" + len.ToString());
    }
}

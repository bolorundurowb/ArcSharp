using Microsoft.CSharp.RuntimeBinder;

class Animal
{
    public string Name = "animal";

    public virtual string Speak() { return "..."; }

    public int Legs() { return 4; }

    public string Greet(string who) { return Speak() + " " + who; }
}

class Puppy : Animal
{
    public int Age { get; set; }

    public override string Speak() { return "Woof"; }
}

class Cat
{
    public string Name = "cat";

    public string Speak() { return "Meow"; }

    public int Legs() { return 4; }

    public void Rename(string name) { Name = name; }
}

class Robot
{
    public int Legs() { return 2; }
}

class Counter
{
    public int Total;

    public void Add(int amount) { Total += amount; }

    public void Add(long amount) { Total += (int)amount * 10; }

    public Counter Self() { return this; }

    public long Scaled(long factor) { return Total * factor; }
}

class Vault
{
    int secret = 42;

    public int Own()
    {
        return secret;
    }

    public int Peek(dynamic other)
    {
        int seen = other.secret;
        return seen;
    }
}

struct Point
{
    public int X;
    public int Y;
}

static class Program
{
    static int failures;

    static void Expect(bool ok, string label)
    {
        if (!ok)
        {
            failures++;
            Console.WriteLine("FAIL " + label);
        }
    }

    static string Describe(dynamic pet)
    {
        string said = pet.Speak();
        int legs = pet.Legs();
        return said + ":" + legs;
    }

    static string NameOf(Animal animal)
    {
        return animal.Name;
    }

    static dynamic Make(bool puppy)
    {
        if (puppy)
        {
            return new Puppy();
        }

        return new Cat();
    }

    static void Main()
    {
        // The same call reaches unrelated classes, and a base class member.
        Expect(Describe(new Puppy()) == "Woof:4", "puppy");
        Expect(Describe(new Cat()) == "Meow:4", "cat");
        Expect(Describe(new Animal()) == "...:4", "animal");

        bool missing = false;
        try
        {
            string unused = Describe(new Robot());
        }
        catch (RuntimeBinderException)
        {
            missing = true;
        }

        Expect(missing, "robot has no Speak");

        // A member found on a base class still dispatches virtually.
        dynamic puppy = new Puppy();
        string greeting = puppy.Greet("Bob");
        Expect(greeting == "Woof Bob", "virtual dispatch through a base member");

        // Fields and properties, read and written.
        dynamic cat = new Cat();
        cat.Rename("tom");
        string name = cat.Name;
        cat.Name = "felix";
        string renamed = cat.Name;
        cat.Rename(null);
        string cleared = cat.Name;
        puppy.Age = 7;
        int age = puppy.Age;
        Expect(name == "tom" && renamed == "felix" && cleared == null && age == 7, "fields and properties");

        // Overloads are chosen by exact match, and numbers widen to a parameter.
        dynamic counter = new Counter();
        counter.Add(2);
        counter.Add(3L);
        int total = counter.Total;
        long scaled = counter.Scaled(2);
        long widenedField = counter.Total;
        double asDouble = counter.Total;
        Expect(total == 32 && scaled == 64 && widenedField == 32 && asDouble == 32.0, "overloads and widening");

        // A result can be used as a receiver, kept, or discarded.
        int viaChain = counter.Self().Total;
        var kept = counter.Self();
        kept.Add(1);
        counter.Self();
        int after = counter.Total;
        Expect(viaChain == 32 && after == 33, "chains, var and discarded results");

        // A dynamic argument is cast to the parameter of the only method that fits.
        dynamic anyAnimal = puppy;
        string viaArgument = NameOf(anyAnimal);
        bool badArgument = false;
        try
        {
            string unused = NameOf(cat);
        }
        catch (InvalidCastException)
        {
            badArgument = true;
        }

        Expect(viaArgument == "animal" && badArgument, "dynamic argument");

        // A dynamic value converts to the class or struct it holds.
        Animal asAnimal = anyAnimal;
        Puppy asPuppy = (Puppy)anyAnimal;
        bool badCast = false;
        try
        {
            Puppy wrong = cat;
        }
        catch (InvalidCastException)
        {
            badCast = true;
        }

        var point = new Point();
        point.X = 3;
        point.Y = 4;
        dynamic boxed = point;
        Point back = boxed;
        Expect(asAnimal.Name == "animal" && asPuppy.Age == 7 && badCast && back.X == 3 && back.Y == 4, "conversions");

        // Tests and patterns work on the object itself.
        bool isPuppy = anyAnimal is Puppy;
        bool isNull = Make(false) is null;
        bool bound = false;
        if (anyAnimal is Puppy matched)
        {
            bound = matched.Age == 7;
        }

        Expect(isPuppy && !isNull && bound, "type tests");

        // Accessibility follows the calling class.
        Expect(new Vault().Peek(new Vault()) == 42, "private member inside its class");

        // A null receiver and an unmatched member raise RuntimeBinderException.
        bool nullReceiver = false;
        try
        {
            dynamic nothing = null;
            string unused = nothing.Speak();
        }
        catch (RuntimeBinderException e)
        {
            nullReceiver = e.Message.Length > 0;
        }

        bool wrongClass = false;
        try
        {
            dynamic other = new Counter();
            string unused = other.Speak();
        }
        catch (RuntimeBinderException)
        {
            wrongClass = true;
        }

        Expect(nullReceiver && wrongClass, "binder failures");

        // Method results, closures and conditional access.
        dynamic made = Make(true);
        string fromMake = made.Speak();
        System.Func<string> speak = () =>
        {
            string heard = made.Speak();
            return heard;
        };
        dynamic absent = null;
        absent?.Rename("never");
        made?.Greet("x");
        Expect(fromMake == "Woof" && speak() == "Woof", "results and closures");

        if (failures == 0)
        {
            Console.WriteLine("dynamic PASS");
        }
    }
}

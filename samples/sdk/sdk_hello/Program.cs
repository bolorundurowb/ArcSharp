using System;

class Greeter
{
    public string name;

    public Greeter(string name)
    {
        this.name = name;
    }

    public string Greet()
    {
        return "Hello, " + name + "!";
    }
}

class Program
{
    static void Main()
    {
        Greeter greeter = new Greeter("ArcSharp SDK");
        Console.WriteLine(greeter.Greet());
    }
}

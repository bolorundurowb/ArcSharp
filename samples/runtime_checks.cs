using System;

class Item
{
    public int Value;
    public Item Next;

    public Item(int value)
    {
        Value = value;
    }
}

class Program
{
    static int Failures = 0;
    static int Evaluations = 0;

    static void Expect(string name, bool ok)
    {
        if (!ok)
        {
            Failures++;
            Console.WriteLine("FAIL " + name);
        }
    }

    static int Next(int value)
    {
        Evaluations++;
        return value;
    }

    static int ElementAt(int[] values, int index)
    {
        try
        {
            return values[index];
        }
        catch (IndexOutOfRangeException)
        {
            return -1;
        }
        catch (NullReferenceException)
        {
            return -2;
        }
    }

    static int ElementAtLong(int[] values, long index)
    {
        try
        {
            return values[index];
        }
        catch (IndexOutOfRangeException)
        {
            return -1;
        }
    }

    static string Divide(int left, int right, bool remainder)
    {
        try
        {
            return (remainder ? left % right : left / right).ToString();
        }
        catch (DivideByZeroException)
        {
            return "zero";
        }
        catch (OverflowException)
        {
            return "overflow";
        }
    }

    static string DivideLong(long left, long right)
    {
        try
        {
            return (left / right).ToString();
        }
        catch (DivideByZeroException)
        {
            return "zero";
        }
        catch (OverflowException)
        {
            return "overflow";
        }
    }

    static string DivideUnsigned(uint left, uint right)
    {
        try
        {
            return (left / right).ToString();
        }
        catch (DivideByZeroException)
        {
            return "zero";
        }
    }

    static string AddChecked(int left, int right)
    {
        try
        {
            return checked(left + right).ToString();
        }
        catch (OverflowException)
        {
            return "overflow";
        }
    }

    static int LengthOf(string text)
    {
        try
        {
            return text.Length;
        }
        catch (NullReferenceException)
        {
            return -1;
        }
    }

    static void Bounds()
    {
        int[] values = new int[3];
        values[0] = 10;
        values[2] = 30;
        Expect("first", ElementAt(values, 0) == 10);
        Expect("last", ElementAt(values, 2) == 30);
        Expect("length", ElementAt(values, 3) == -1);
        Expect("negative", ElementAt(values, -1) == -1);
        Expect("minimum", ElementAt(values, int.MinValue) == -1);
        Expect("empty", ElementAt(new int[0], 0) == -1);
        Expect("null", ElementAt(null, 0) == -2);
        // The low 32 bits of this index are zero, so a truncated test would accept it.
        Expect("wide", ElementAtLong(values, 4294967296L) == -1);
        Expect("wide negative", ElementAtLong(values, long.MinValue) == -1);
    }

    static void Arithmetic()
    {
        Expect("divide", Divide(7, 2, false) == "3");
        Expect("divide minus one", Divide(7, -1, false) == "-7");
        Expect("divide zero", Divide(7, 0, false) == "zero");
        Expect("divide overflow", Divide(int.MinValue, -1, false) == "overflow");
        Expect("minimum by one", Divide(int.MinValue, 1, false) == "-2147483648");
        Expect("remainder zero", Divide(7, 0, true) == "zero");
        Expect("remainder overflow", Divide(int.MinValue, -1, true) == "overflow");
        Expect("long", DivideLong(int.MinValue, -1) == "2147483648");
        Expect("long zero", DivideLong(1, 0) == "zero");
        Expect("long overflow", DivideLong(long.MinValue, -1) == "overflow");
        Expect("unsigned", DivideUnsigned(2147483648, uint.MaxValue) == "0");
        Expect("unsigned zero", DivideUnsigned(1, 0) == "zero");
        Expect("checked", AddChecked(int.MaxValue, 0) == "2147483647");
        Expect("checked overflow", AddChecked(int.MaxValue, 1) == "overflow");
        Expect("checked underflow", AddChecked(int.MinValue, -1) == "overflow");
    }

    // Each failure happens while the statement still owns new objects. The [arc]
    // line shows whether the failure path released them.
    static void OwnedTemporaries()
    {
        Item[] items = new Item[1];
        items[0] = new Item(1);
        int caught = 0;
        for (int i = 0; i < 3; i++)
        {
            try
            {
                items[1] = new Item(2);
            }
            catch (IndexOutOfRangeException)
            {
                caught++;
            }

            try
            {
                Console.WriteLine("unexpected " + new Item(3).Next.Value);
            }
            catch (NullReferenceException)
            {
                caught++;
            }

            try
            {
                items[0].Next.Next = new Item(4);
            }
            catch (NullReferenceException)
            {
                caught++;
            }
        }

        Expect("owned temporaries", caught == 9);
    }

    static void EvaluationOrder()
    {
        int[] values = new int[1];
        try
        {
            values[Next(5)] = Next(6);
        }
        catch (IndexOutOfRangeException)
        {
            Evaluations += 10;
        }

        Expect("evaluation order", Evaluations == 12);
    }

    static void Main()
    {
        Bounds();
        Arithmetic();
        Expect("string length", LengthOf("four") == 4 && LengthOf("") == 0 && LengthOf(null) == -1);
        OwnedTemporaries();
        EvaluationOrder();
        Console.WriteLine(Failures == 0 ? "runtime checks PASS" : "runtime checks FAIL");
    }
}

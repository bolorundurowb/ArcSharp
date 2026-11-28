using System;
using System.Collections.Generic;
using System.Linq;

class Person
{
    public string Name;
    public int Age;
    public int CityId;
    public Person(string name, int age, int cityId) { Name = name; Age = age; CityId = cityId; }
}

class City
{
    public int Id;
    public string Name;
    public City(int id, string name) { Id = id; Name = name; }
}

class Program
{
    static string Text<T>(IEnumerable<T> items)
    {
        string text = "";
        foreach (T item in items)
        {
            text += (text.Length == 0 ? "" : ",") + item;
        }

        return text;
    }

    static void Main()
    {
        Console.WriteLine(Clauses() && Projections() && Captures() && Joins() && Groups() && AnonymousTypes() && Nesting()
            ? "linq query PASS" : "linq query FAIL");
    }

    static List<int> Numbers(int count)
    {
        var list = new List<int>();
        for (int i = 1; i <= count; i++)
        {
            list.Add(i);
        }

        return list;
    }

    static List<Person> People()
    {
        var people = new List<Person>();
        people.Add(new Person("Ann", 30, 1));
        people.Add(new Person("Bob", 25, 2));
        people.Add(new Person("Cy", 41, 1));
        people.Add(new Person("Di", 19, 3));
        return people;
    }

    static List<City> Cities()
    {
        var cities = new List<City>();
        cities.Add(new City(1, "Lagos"));
        cities.Add(new City(2, "Oslo"));
        cities.Add(new City(4, "Kyiv"));
        return cities;
    }

    static bool Clauses()
    {
        List<int> xs = Numbers(10);
        return Text(from x in xs where x > 7 select x) == "8,9,10"
            && Text(from x in xs where x % 2 == 0 where x > 4 select x * x) == "36,64,100"
            && Text(from x in xs orderby x % 3 descending, x select x) == "2,5,8,1,4,7,10,3,6,9"
            && Text(from x in xs orderby x descending select x) == "10,9,8,7,6,5,4,3,2,1"
            && Text(from x in xs let sq = x * x where sq > 50 select sq) == "64,81,100"
            && Text(from x in xs let a = x + 1 let b = a * 2 where b > 18 select a + ":" + b) == "10:20,11:22"
            && Text(from x in xs from y in xs where x * y == 12 select x + "x" + y) == "2x6,3x4,4x3,6x2"
            && Text(from x in xs select x into y where y > 8 select y) == "9,10"
            && (from x in xs select x).Count() == 10;
    }

    static bool Projections()
    {
        List<Person> people = People();
        return Text(from p in people select p.Name) == "Ann,Bob,Cy,Di"
            && Text(from p in people where p.Age > 20 orderby p.Age select p.Name + p.Age) == "Bob25,Ann30,Cy41"
            && (from p in people select p.Age).Sum() == 115
            && (from p in people orderby p.Age select p.Name).First() == "Di"
            && (from p in people where p.Age > 100 select p).Any() == false;
    }

    static bool Captures()
    {
        List<int> xs = Numbers(6);
        int limit = 3;
        int factor = 10;
        var query = from x in xs where x > limit select x * factor;
        string before = Text(query);
        limit = 5;
        factor = 100;
        // The query runs when it is enumerated, so it sees the new values.
        return before == "40,50,60" && Text(query) == "600" && Text(Offset(xs, 1)) == "2,3,4,5,6,7";
    }

    static IEnumerable<int> Offset(List<int> source, int offset)
    {
        return from x in source select x + offset;
    }

    static bool Joins()
    {
        List<Person> people = People();
        List<City> cities = Cities();
        var inner = from p in people join c in cities on p.CityId equals c.Id select p.Name + "@" + c.Name;
        var grouped = from c in cities
                      join p in people on c.Id equals p.CityId into residents
                      select c.Name + "=" + residents.Count();
        var both = from p in people
                   join c in cities on p.CityId equals c.Id
                   where p.Age > 26
                   orderby c.Name
                   select new { p.Name, City = c.Name };
        return Text(inner) == "Ann@Lagos,Bob@Oslo,Cy@Lagos"
            && Text(grouped) == "Lagos=2,Oslo=1,Kyiv=0"
            && Text(both) == "{ Name = Ann, City = Lagos },{ Name = Cy, City = Lagos }";
    }

    static bool Groups()
    {
        List<Person> people = People();
        var byCity = from p in people group p by p.CityId;
        string text = "";
        foreach (var city in byCity)
        {
            text += city.Key + ":" + Text(from p in city select p.Name) + ";";
        }

        var summary = from p in people
                      group p.Age by p.CityId into g
                      orderby g.Key descending
                      select g.Key + "/" + g.Sum();
        return text == "1:Ann,Cy;2:Bob;3:Di;" && Text(summary) == "3/19,2/25,1/71";
    }

    static bool AnonymousTypes()
    {
        var point = new { X = 3, Y = 4, Label = "p" };
        var same = new { X = 3, Y = 4, Label = "p" };
        var other = new { X = 3, Y = 5, Label = "p" };
        List<int> xs = Numbers(3);
        var shapes = (from x in xs select new { Size = x % 2, Name = "s" }).Distinct();
        var nested = new { Inner = point, Count = 2 };
        string text = "" + nested;
        return point.X == 3 && point.Label == "p"
            && "" + point == "{ X = 3, Y = 4, Label = p }"
            && "" + same == "" + point
            && Text(new List<int>().Select(v => new { v })) == ""
            && shapes.Count() == 2
            && Text(shapes) == "{ Size = 1, Name = s },{ Size = 0, Name = s }"
            && text == "{ Inner = { X = 3, Y = 4, Label = p }, Count = 2 }"
            && other.Y == 5;
    }

    static bool Nesting()
    {
        List<int> xs = Numbers(5);
        var pairs = from x in xs
                    where (from y in xs where y > x select y).Count() == 1
                    select x;
        var sums = from x in xs select (from y in xs where y <= x select y).Sum();
        return Text(pairs) == "4" && Text(sums) == "1,3,6,10,15";
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

class Employee
{
    public string Name;
    public int DeptId;
    public int Pay;
    public Employee(string name, int deptId, int pay) { Name = name; DeptId = deptId; Pay = pay; }
}

class Dept
{
    public int Id;
    public string Title;
    public Dept(int id, string title) { Id = id; Title = title; }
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
        Console.WriteLine(Grouping() && Lookups() && Joins() && Dictionaries() && Keys()
            ? "linq grouping joins PASS" : "linq grouping joins FAIL");
    }

    static List<Employee> Staff()
    {
        var staff = new List<Employee>();
        staff.Add(new Employee("Ann", 1, 50));
        staff.Add(new Employee("Bob", 2, 40));
        staff.Add(new Employee("Cy", 1, 70));
        staff.Add(new Employee("Di", 3, 30));
        staff.Add(new Employee("Ed", 2, 60));
        return staff;
    }

    static List<Dept> Depts()
    {
        var depts = new List<Dept>();
        depts.Add(new Dept(1, "Eng"));
        depts.Add(new Dept(2, "Ops"));
        depts.Add(new Dept(4, "Spare"));
        return depts;
    }

    static bool Grouping()
    {
        List<Employee> staff = Staff();
        var groups = staff.GroupBy(e => e.DeptId);
        string keys = "";
        string sizes = "";
        foreach (IGrouping<int, Employee> group in groups)
        {
            keys += group.Key;
            sizes += group.Count();
        }

        var names = staff.GroupBy(e => e.DeptId, e => e.Name);
        string members = "";
        foreach (var group in names)
        {
            members += group.Key + "=" + Text(group) + ";";
        }

        return keys == "123" && sizes == "221"
            && members == "1=Ann,Cy;2=Bob,Ed;3=Di;"
            && Text(staff.GroupBy(e => e.DeptId, (key, items) => key * 100 + items.Sum(e => e.Pay))) == "220,300,330"
            && Text(staff.GroupBy(e => e.DeptId, e => e.Pay, (key, pays) => key + ":" + pays.Max())) == "1:70,2:60,3:30"
            && Text(staff.GroupBy(e => e.Name.Length).Select(g => g.Key)) == "3,2";
    }

    static bool Lookups()
    {
        List<Employee> staff = Staff();
        ILookup<int, Employee> byDept = staff.ToLookup(e => e.DeptId);
        ILookup<string, int> pays = staff.ToLookup(e => e.DeptId == 1 ? "eng" : "other", e => e.Pay);
        return byDept.Count == 3
            && byDept.Contains(2) && !byDept.Contains(9)
            && byDept[1].Count() == 2 && byDept[3].First().Name == "Di"
            && byDept[9].Count() == 0
            && pays["eng"].Sum() == 120 && pays["other"].Sum() == 130;
    }

    static bool Joins()
    {
        List<Employee> staff = Staff();
        List<Dept> depts = Depts();
        var inner = staff.Join(depts, e => e.DeptId, d => d.Id, (e, d) => e.Name + "@" + d.Title);
        var grouped = depts.GroupJoin(staff, d => d.Id, e => e.DeptId, (d, es) => d.Title + "=" + es.Count());
        return Text(inner) == "Ann@Eng,Bob@Ops,Cy@Eng,Ed@Ops"
            && Text(grouped) == "Eng=2,Ops=2,Spare=0";
    }

    static bool Dictionaries()
    {
        List<Employee> staff = Staff();
        Dictionary<string, Employee> byName = staff.ToDictionary(e => e.Name);
        Dictionary<int, int> pay = staff.Where(e => e.DeptId != 2).ToDictionary(e => e.Pay, e => e.DeptId);
        try
        {
            staff.ToDictionary(e => e.DeptId);
            return false;
        }
        catch (ArgumentException)
        {
            return byName["Cy"].Pay == 70 && pay[30] == 3 && pay.Count == 3;
        }
    }

    static bool Keys()
    {
        List<string> words = new List<string>();
        words.Add("kiwi"); words.Add("fig"); words.Add("plum"); words.Add("pear"); words.Add("fig");
        var byLength = words.GroupBy(w => w.Length);
        string text = "";
        foreach (var group in byLength)
        {
            text += group.Key + ":" + Text(group.Distinct()) + ";";
        }

        List<long> big = new List<long>();
        big.Add(1L << 40); big.Add(1L << 41); big.Add(1L << 40);
        return text == "4:kiwi,plum,pear;3:fig;"
            && big.GroupBy(x => x).Count() == 2
            && words.Distinct().Count() == 4;
    }
}

using System.Threading.Tasks;

static class Program
{
    static async Task Run(dynamic pending)
    {
        await pending;
    }

    static void Main()
    {
    }
}

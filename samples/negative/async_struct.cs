using System.Threading.Tasks;

struct AsyncStruct
{
    public async Task Run()
    {
        await Task.Yield();
    }
}

class AsyncStructProgram
{
    static void Main() { }
}

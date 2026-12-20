// expect: CS9362
// Only SDK builds verify the steps that run in a temporary arena.
using System.Threading.Tasks;

public static class Program
{
    public static void Main()
    {
        _ = new Temporary.AsyncHandler(Handle);
    }

    static async Task<int> Handle(int id)
    {
        await Task.Yield();
        return id;
    }
}

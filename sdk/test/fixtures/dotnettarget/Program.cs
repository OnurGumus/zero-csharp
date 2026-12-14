// One program, built as a zero-mode native program and, with
// -p:ZeroTarget=dotnet, as a .NET one: but for the first line, both must
// print the same (sdk/test/run.sh, dotnet_target).
using System;
using System.IO;
using System.Threading.Tasks;
using System.Threading.Channels;

static class Program
{
    static int s_counter; // no lock: one fiber runs at a time, on .NET too

    static async Task<int> Main()
    {
#if ZERO_DOTNET
        Console.WriteLine("on .NET");
#else
        Console.WriteLine("on zero");
#endif
        // Task.Run starts a fiber: these take turns, and never run at once.
        var tasks = new Task[8];
        for (int i = 0; i < tasks.Length; i++)
            tasks[i] = Task.Run(() =>
            {
                for (int n = 0; n < 1000; n++)
                {
                    s_counter++;
                    if (n % 100 == 0)
                        Fiber.Yield();
                }
            });
        await Task.WhenAll(tasks);
        Console.WriteLine($"counter {s_counter}");

        var channel = Channel.CreateBounded<int>(2);
        Fiber.Spawn(channel, static ch =>
        {
            for (int i = 1; i <= 5; i++)
                ch.Writer.Write(i * i);
            ch.Writer.Complete();
        });
        int sum = 0;
        await foreach (int square in channel.Reader.ReadAllAsync())
            sum += square;
        Console.WriteLine($"sum of squares {sum}");

        // The program's own [ThreadStatic] fields: in zero mode the fibers of
        // a thread share them, and on .NET, where each fiber is a thread, they
        // travel with the turn (Counters isn't partial, Boxes is; the rest
        // are kinds of owner the generated code has to handle).
        var seen = Channel.CreateBounded<int>(1);
        Fiber.Spawn(seen, static ch =>
        {
            Counters.Shared = 41;
            Boxes.Set(7);
            Counters.t_context = 2;
            Marks.Set(3);
            Local.t_x = 4;
            Locked.Touch();
            Counters.Current = 5;
            Boxes.numbers = 6;
            Fiber.Yield();
            ch.Writer.Write(Counters.Shared * 100 + Boxes.Get());
            ch.Writer.Write(Counters.t_context * 1000 + Marks.Get() * 100 + Local.t_x * 10 + Locked.Seen);
            ch.Writer.Write(Counters.Current * 10 + Boxes.numbers);
        });
        Fiber.Spawn(0, static _ =>
        {
            Counters.Shared++;
            Boxes.Add(1);
            Counters.t_context++;
            Marks.Set(Marks.Get() + 1);
            Local.t_x++;
            Locked.Look();
            Counters.Current++;
            Boxes.numbers++;
        });
        int shared = await seen.Reader.ReadAsync();
        int more = await seen.Reader.ReadAsync();
        int last = await seen.Reader.ReadAsync();
        Console.WriteLine($"thread statics the fibers share: {shared} {more} {last}");

        await Task.Delay(20);
        File.WriteAllText("dotnettarget.tmp", "written by lib/'s File\n");
        using (var stream = new FileStream("dotnettarget.tmp", FileMode.Append))
            stream.Write("and its FileStream\n"u8);
        Exception error = Catch.Run(() => new FileStream("no/such/file", FileMode.Open));
        Console.WriteLine(error is IOException ? "missing file: an IOException came back" : "missing file: " + error);
        Console.WriteLine((await File.ReadAllBytesAsync("dotnettarget.tmp")).Length + " bytes");
        File.Delete("dotnettarget.tmp");
        Console.WriteLine($"{1234.5:N1} {Math.PI:F4} {int.Parse("42") + 1}");
        return 0;
    }
}

static class Counters
{
    [ThreadStatic] public static int Shared;
    // Named like one of dotnet/ZeroCompat's own, which each fiber keeps.
    [ThreadStatic] public static int t_context;
    // An auto-property's backing field.
    [field: ThreadStatic] public static int Current { get; set; }
}

// Modifiers that go before `partial` in the generated part.
readonly ref partial struct Marks
{
    [ThreadStatic] static int t_mark;

    public static void Set(int value) => t_mark = value;
    public static int Get() => t_mark;
}

// Parts of a file-local type stay in its file: reached by [UnsafeAccessor].
file partial class Local
{
    [ThreadStatic] public static int t_x;
}

// readonly: only its static constructor may assign it.
partial class Locked
{
    [ThreadStatic] static readonly object t_lock;
    [ThreadStatic] public static int Seen;

    static Locked() => t_lock = new object();

    public static void Touch() => Seen = 0;
    public static void Look() => Seen = t_lock != null ? 1 : 0;
}

partial class Boxes
{
    sealed class Box { public int Value; }

    [ThreadStatic] static Box t_box;
    // Named like a parameter of the generated copying method.
    [ThreadStatic] public static int numbers;

    public static void Set(int value) => t_box = new Box { Value = value };
    public static void Add(int value)
    {
        if (t_box != null)
            t_box.Value += value;
    }
    public static int Get() => t_box?.Value ?? -1;
}

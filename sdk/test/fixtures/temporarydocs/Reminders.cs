using System;
using System.Threading;
using System.Threading.Tasks;

// docs:period
static async Task<int> CountTicks()
{
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10));
    int ticks = 0;
    while (ticks < 3 && await timer.WaitForNextTickAsync())
        ticks++;
    return ticks;
}

static int RunTimer(Arena work)
{
    Arena.ObjectScope scope;
    // SAFETY: the timer is disposed and the task finishes here.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        return CountTicks().Result;
}
// docs:end

// docs:change
static void Remind(Arena work, int count)
{
    Arena.ObjectScope scope;
    // SAFETY: all callbacks finish before we dispose the timer.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        using var timer = new Timer(
            _ => Console.WriteLine("done"), null,
            Timeout.Infinite, Timeout.Infinite);
        for (int i = 0; i < count; i++)
        {
            timer.Change(20, Timeout.Infinite);
            Fiber.Run();
        }
    }
}
// docs:end

// docs:run
static void Run()
{
    Arena work = Arena.Create(16 * 1024);
    try
    {
        Console.WriteLine(RunTimer(work));
        Remind(work, 3);
    }
    finally
    {
        // SAFETY: both timers have stopped and their scopes have closed.
        unsafe { work.Destroy(); }
    }
}

Run();
// docs:end

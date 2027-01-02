// docs:meal
using System;

static void Cook(string name, int milliseconds)
{
    using var scope = Temporary.Open();
    string label = name + " for table 4";
    Console.WriteLine(label + " started");
    Fiber.Sleep(milliseconds);
    Console.WriteLine(label + " ready");
}

static void Meal()
{
    Fiber.Spawn(30, static ms => Cook("tea", ms));
    Fiber.Spawn(10, static ms => Cook("toast", ms));
    Console.WriteLine("both created");
    Fiber.Run();
    Console.WriteLine("all done");
}

Meal();
// docs:end

// docs:stack
static void MakeTea()
{
    Fiber.Spawn(30, static ms => Cook("tea", ms), stackSize: 32 * 1024);
    Fiber.Run();
}
// docs:end

// docs:watchdog
static void Busy(int milliseconds)
{
    long until = Clock.Monotonic + milliseconds * 1_000_000L;
    while (Clock.Monotonic < until) { }
}

static void TestWatchdog()
{
    Fiber.WatchdogMilliseconds = 50;
    Fiber.Spawn(200, Busy);
    Fiber.Spawn(10, static ms => Fiber.Sleep(ms));
    Fiber.Run();
}
// docs:end

// docs:scratch
static void CheckBuffer(scoped ScratchScope scratch, int id)
{
    Span<int> numbers = scratch.AllocSpan<int>(256);
    numbers.Fill(id);
    Fiber.Yield();
    foreach (int value in numbers)
        if (value != id)
        {
            Console.WriteLine("buffer changed");
            return;
        }
    Console.WriteLine(id);
}

static void CheckBuffers()
{
    for (int id = 1; id <= 2; id++)
        Fiber.Spawn(id, static n => Arena.Scratch(n, CheckBuffer));
    Fiber.Run();
}
// docs:end

MakeTea();
CheckBuffers();
if (args.Length > 0 && args[0] == "watchdog") TestWatchdog();

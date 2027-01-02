using System;
using System.Threading.Channels;
using System.Threading.Tasks;

// Sends 1..10 and closes; the reader's await foreach ends there.
static async Task Produce(Channel<int> channel)
{
    for (int i = 1; i <= 10; i++)
        await channel.Writer.WriteAsync(i);
    channel.Writer.Complete();
}

static async Task<int> Consume(Channel<int> channel)
{
    int sum = 0;
    await foreach (int value in channel.Reader.ReadAllAsync())
        sum += value;
    return sum;
}

static int SumNumbers(Arena work)
{
    Arena.ObjectScope scope;
    // SAFETY: both tasks finish here and only their sum leaves.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        var channel = Channel.CreateBounded<int>(2);
        Task writing = Produce(channel);
        Task<int> reading = Consume(channel);
        Task.WhenAll(writing, reading).Wait();
        return reading.Result;
    }
}

static void Run()
{
    Arena work = Arena.Create(16 * 1024);
    try
    {
        for (int i = 0; i < 2; i++)
            Console.WriteLine(SumNumbers(work));
    }
    finally
    {
        // SAFETY: the channel and its tasks are finished.
        unsafe { work.Destroy(); }
    }
}

Run();

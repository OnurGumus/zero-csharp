// Finds code in zerocore, lib/, libs/ and the F# libraries that shares an
// arena, an ArenaList or a Dict between threads without a lock.
//
// Why: none of them may be used by two threads at once. In a Debug build
// Arena.DebugChecks stops the program when it happens ("used by two threads
// at once"), but only if the timing lets it be seen, and only on 64-bit
// targets; this finds it from the code. (Fibers and Task.Run run on the
// thread that started them: they don't count.)
//
// What counts:
//
//   Task.RunOnThread        the lambda's closure holds one (in a field,
//                           or in an F# closure's copy of a local), and the
//                           method that started the thread uses it again,
//                           or gives it to a second thread, before it waits
//                           for the first (Wait, Result, await, WaitAll,
//                           or waiting for WhenAll), not under a lock
//                           when the lambda takes one too
//                           (taken to be the same one)
//   Parallel.For, ForEach,  the body adds to, grows, removes from, or
//   Invoke, or a query's    allocates in one it reaches from its closure or
//   Where or Select         its state, there or in what it calls, or from
//                           a static field of its own assembly in the body
//                           itself ([ThreadStatic] ones aren't shared),
//                           outside a lock (Enter, lock, EnterScope; not a
//                           TryEnter): every thread runs that body at once.
//                           Making a list or Dict in one, or cloning into
//                           one, counts as allocating in it. Reading, and
//                           writing an item in place, is fine.
//
// The check reads IL and follows one method at a time for the first, the
// body and what it calls for the second; a delegate, an interface member or
// an overridable one isn't followed. A report that is fine anyway goes in
// allowed.txt, one line each, with the reason after " # ".
//
// Usage: dotnet run -- <allowed.txt> <assembly.dll> ...
// Exit code 1 if something is reported or allowed.txt has a line that no
// longer matches.

using System.Reflection.Metadata;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: <allowed.txt> <assembly.dll> ...");
    return 2;
}

var allowed = ReadAllowed(args[0]);
if (allowed is null)
    return 2;

var world = new World(args.Skip(1).Select(path => new Module(path)).ToList());
var capture = new Capture(world);
var found = new SortedSet<string>(StringComparer.Ordinal);
foreach (Module m in world.Modules)
    foreach (MethodDefinitionHandle h in m.Reader.MethodDefinitions)
        capture.HandOffs(m, h, found);

int failures = 0;
foreach (string report in found)
{
    if (allowed.ContainsKey(report))
        continue;
    Console.WriteLine(report);
    failures++;
}
foreach (string line in allowed.Keys)
{
    if (!found.Contains(line))
    {
        Console.WriteLine($"allowed.txt lists a report that no longer happens: {line}");
        failures++;
    }
}
if (failures > 0)
{
    Console.WriteLine();
    Console.WriteLine($"{failures} problem(s). Give each thread its own arena or collection, wait for the thread");
    Console.WriteLine("first, or take a lock around it; or, if it is fine, add the line to allowed.txt with the reason.");
    return 1;
}
Console.WriteLine($"ok: no arena or collection shared between threads, but the {found.Count} allowed.txt explains");
return 0;

// Lines `report # why`; null after printing what's wrong if one has no reason.
static Dictionary<string, string> ReadAllowed(string path)
{
    var allowed = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (string raw in File.ReadAllLines(path))
    {
        string line = raw.Trim();
        if (line.Length == 0 || line.StartsWith('#'))
            continue;
        int hash = line.IndexOf(" # ", StringComparison.Ordinal);
        if (hash < 0)
        {
            Console.Error.WriteLine($"{path}: no reason (\" # why\") on: {line}");
            return null;
        }
        allowed[line[..hash].Trim()] = line[(hash + 3)..].Trim();
    }
    return allowed;
}

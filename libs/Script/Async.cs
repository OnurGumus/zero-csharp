#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace ZeroScript;

public sealed partial class ScriptHost
{
    public delegate Task<int> BinaryAsync(int a, int b, CancellationToken cancellationToken);

    internal abstract class AsyncEntry(string name, uint required, int cost, int arity)
        : Entry(name, required, cost, arity, false)
    {
        internal abstract Task<int> Invoke(int a, int b, CancellationToken token);
    }

    sealed class AsyncSource(string name, uint required, int cost, Func<CancellationToken, Task<int>> call)
        : AsyncEntry(name, required, cost, 0)
    {
        internal override Task<int> Invoke(int a, int b, CancellationToken token) => call(token);
    }

    sealed class AsyncUnary(string name, uint required, int cost, Func<int, CancellationToken, Task<int>> call)
        : AsyncEntry(name, required, cost, 1)
    {
        internal override Task<int> Invoke(int a, int b, CancellationToken token) => call(a, token);
    }

    sealed class AsyncBinary(string name, uint required, int cost, BinaryAsync call)
        : AsyncEntry(name, required, cost, 2)
    {
        internal override Task<int> Invoke(int a, int b, CancellationToken token) => call(a, b, token);
    }

    public bool TryAddAsync(string name, uint required, int cost, Func<CancellationToken, Task<int>> call)
    {
        if (call is null || !CanAdd(name, required, cost)) return false;
        _entries[Count++] = new AsyncSource(name, required, cost, call);
        return true;
    }

    public bool TryAddAsync(string name, uint required, int cost, Func<int, CancellationToken, Task<int>> call)
    {
        if (call is null || !CanAdd(name, required, cost)) return false;
        _entries[Count++] = new AsyncUnary(name, required, cost, call);
        return true;
    }

    public bool TryAddAsync(string name, uint required, int cost, BinaryAsync call)
    {
        if (call is null || !CanAdd(name, required, cost)) return false;
        _entries[Count++] = new AsyncBinary(name, required, cost, call);
        return true;
    }
}

public sealed partial class ScriptEngine
{
    readonly struct Completion(ScriptStatus status, int value = 0)
    {
        internal readonly ScriptStatus Status = status;
        internal readonly int Value = value;
    }

    // Observe faults even if cancellation ends the driver's wait first.
    // This continuation holds no VM state, so a late result cannot reach
    // the operand stack of a subsequent execution.
    static async Task<Completion> InvokeAsync(ScriptHost.AsyncEntry fn, int a, int b,
                                               CancellationToken token)
    {
        var task = fn.Invoke(a, b, token);
        if (task == null) return new Completion(ScriptStatus.HostError);
        await ((Task)task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (task.IsFaulted) return new Completion(ScriptStatus.HostError);
        if (task.IsCanceled) return new Completion(ScriptStatus.Canceled);
        return new Completion(ScriptStatus.Running, task.Result);
    }

    static ScriptStatus CheckStop(CancellationToken caller, CancellationToken linked,
                                  long started, int timeout)
    {
        if (caller.IsCancellationRequested) return ScriptStatus.Canceled;
        if (linked.IsCancellationRequested || Environment.TickCount64 - started >= timeout)
            return ScriptStatus.TimedOut;
        return ScriptStatus.Running;
    }

    /// <summary>Drive the current run to completion with at most one outstanding
    /// async call. The timeout covers the entire RunAsync invocation.</summary>
    public async Task<ScriptStatus> RunAsync(CancellationToken cancellationToken = default,
                                              int timeoutMilliseconds = 5000,
                                              int maxAsyncCalls = 16)
    {
        if (Status != ScriptStatus.Running && Status != ScriptStatus.AwaitingHost)
            return Status;
        if (timeoutMilliseconds < 0 || maxAsyncCalls < 0)
            return Status = ScriptStatus.InvalidLimits;
        if (cancellationToken.IsCancellationRequested)
            return Status = ScriptStatus.Canceled;
        if (timeoutMilliseconds == 0)
            return Status = ScriptStatus.TimedOut;

        long started = Environment.TickCount64;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(timeoutMilliseconds);
        var token = stop.Token;
        try
        {
            while (true)
            {
                var reason = CheckStop(cancellationToken, token, started, timeoutMilliseconds);
                if (reason != ScriptStatus.Running) return Status = reason;

                if (Status == ScriptStatus.Running)
                {
                    Step(1024);
                    if (Status == ScriptStatus.Running)
                    {
                        // Unlock only on resumption. A callback or a second
                        // driver cannot replace a suspended execution.
                        Status = ScriptStatus.InHostCall;
                        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                        Status = ScriptStatus.Running;
                    }
                    if (Status is ScriptStatus.Running or ScriptStatus.AwaitingHost) continue;
                    reason = CheckStop(cancellationToken, token, started, timeoutMilliseconds);
                    if (reason != ScriptStatus.Running) Status = reason;
                    return Status;
                }

                if (maxAsyncCalls == 0) return Status = ScriptStatus.AsyncCallLimitExceeded;
                maxAsyncCalls--;
                var fn = (ScriptHost.AsyncEntry)Host![_code[_ip].Arg];
                int first = Bounds.CallResultSlot(_sp, fn.Arity, _stackLimit);
                if (first < 0) return Status = ScriptStatus.StackLimitExceeded;
                int a = fn.Arity > 0 ? _stack[first] : 0;
                int b = fn.Arity > 1 ? _stack[first + 1] : 0;
                Status = ScriptStatus.InHostCall;
                var wait = InvokeAsync(fn, a, b, token).WaitAsync(token);
                await ((Task)wait).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                reason = CheckStop(cancellationToken, token, started, timeoutMilliseconds);
                if (reason != ScriptStatus.Running) return Status = reason;
                if (wait.IsCanceled) return Status = ScriptStatus.Canceled;
                if (wait.IsFaulted) return Status = ScriptStatus.HostError;
                Completion result = wait.Result;
                if (result.Status != ScriptStatus.Running) return Status = result.Status;
                _stack[first] = result.Value;
                _sp = first + 1;
                _ip++;
                Status = ScriptStatus.Running;
            }
        }
        finally
        {
            if (Status == ScriptStatus.InHostCall) Status = ScriptStatus.HostError;
        }
    }
}

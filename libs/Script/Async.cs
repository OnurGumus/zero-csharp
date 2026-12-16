#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace ZeroScript;

public sealed partial class ScriptHost
{
    public delegate Task<int> BinaryAsync(int a, int b, CancellationToken cancellationToken);

    public bool TryAddAsync(string name, uint required, int cost, Func<CancellationToken, Task<int>> call)
        => Register(name, required, cost, 0, call, isAsync: true);

    public bool TryAddAsync(string name, uint required, int cost, Func<int, CancellationToken, Task<int>> call)
        => Register(name, required, cost, 1, call, isAsync: true);

    public bool TryAddAsync(string name, uint required, int cost, BinaryAsync call)
        => Register(name, required, cost, 2, call, isAsync: true);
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
    static async Task<Completion> InvokeAsync(ScriptHost.Entry fn, int a, int b,
                                               CancellationToken token)
    {
        var task = fn.Receiver != null ? fn.Receiver.InvokeAsync(fn, a, b, token) : fn.Arity switch
        {
            0 => ((Func<CancellationToken, Task<int>>)fn.Callback)(token),
            1 => ((Func<int, CancellationToken, Task<int>>)fn.Callback)(a, token),
            _ => ((ScriptHost.BinaryAsync)fn.Callback)(a, b, token)
        };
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
        const int quantum = 1024;
        int remaining = quantum;
        try
        {
            while (true)
            {
                var reason = CheckStop(cancellationToken, token, started, timeoutMilliseconds);
                if (reason != ScriptStatus.Running) return Status = reason;

                // A completed host task can resume inline. Keep counting
                // across calls, including a call paid on the last unit.
                if (remaining == 0)
                {
                    var resume = Status;
                    Status = ScriptStatus.InHostCall;
                    await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                    Status = resume;
                    remaining = quantum;
                    continue;
                }

                if (Status == ScriptStatus.Running)
                {
                    int before = FuelRemaining;
                    Step(remaining);
                    remaining -= before - FuelRemaining;
                    if (Status is ScriptStatus.Running or ScriptStatus.AwaitingHost) continue;
                    reason = CheckStop(cancellationToken, token, started, timeoutMilliseconds);
                    if (reason != ScriptStatus.Running) Status = reason;
                    return Status;
                }

                if (maxAsyncCalls == 0) return Status = ScriptStatus.AsyncCallLimitExceeded;
                maxAsyncCalls--;
                var fn = Host![_code[_ip].Arg];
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

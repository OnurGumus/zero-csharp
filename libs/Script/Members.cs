#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace ZeroScript;

public sealed partial class ScriptHost
{
    /// <summary>Bind one host object. Only explicitly registered operations
    /// are visible to scripts. Keep the binding alive with the host.</summary>
    public Members<T> Bind<T>(string name, T target) => new Members<T>(this, name, target);

    // One typed receiver per object. Registration stores the original delegate
    // without creating a closure in a potentially shorter-lived object scope.
    internal interface IReceiver
    {
        string Name { get; }
        int Invoke(Entry fn, int a, int b);
        Task<int> InvokeAsync(Entry fn, int a, int b, CancellationToken token);
    }

    public sealed class Members<T> : IReceiver
    {
        readonly ScriptHost _host;
        readonly T _target;
        string IReceiver.Name => _name;
        readonly string _name;

        internal Members(ScriptHost host, string name, T target)
        {
            _host = host;
            _name = name;
            _target = target;
        }

        public delegate int Binary(T target, int a, int b);
        public delegate Task<int> UnaryAsync(T target, int a, CancellationToken token);
        public delegate Task<int> BinaryAsync(T target, int a, int b, CancellationToken token);

        bool Add(string member, uint required, int cost, int arity, Delegate call,
                 bool predicate = false, bool isAsync = false)
            => _target is not null && _host.Register(member, required, cost, arity,
                                                     call, predicate, isAsync, this);

        public bool TryAdd(string member, uint required, int cost, Func<T, int> call)
            => Add(member, required, cost, 0, call);

        public bool TryAdd(string member, uint required, int cost, Func<T, int, int> call)
            => Add(member, required, cost, 1, call);

        public bool TryAdd(string member, uint required, int cost, Binary call)
            => Add(member, required, cost, 2, call);

        public bool TryAddPredicate(string member, uint required, int cost, Func<T, int, bool> call)
            => Add(member, required, cost, 1, call, predicate: true);

        public bool TryAddAsync(string member, uint required, int cost,
                                Func<T, CancellationToken, Task<int>> call)
            => Add(member, required, cost, 0, call, isAsync: true);

        public bool TryAddAsync(string member, uint required, int cost, UnaryAsync call)
            => Add(member, required, cost, 1, call, isAsync: true);

        public bool TryAddAsync(string member, uint required, int cost, BinaryAsync call)
            => Add(member, required, cost, 2, call, isAsync: true);

        int IReceiver.Invoke(Entry fn, int a, int b)
        {
            if (fn.Predicate) return ((Func<T, int, bool>)fn.Callback)(_target, a) ? 1 : 0;
            if (fn.Arity == 0) return ((Func<T, int>)fn.Callback)(_target);
            if (fn.Arity == 1) return ((Func<T, int, int>)fn.Callback)(_target, a);
            return ((Binary)fn.Callback)(_target, a, b);
        }

        Task<int> IReceiver.InvokeAsync(Entry fn, int a, int b, CancellationToken token)
            => fn.Arity switch
            {
                0 => ((Func<T, CancellationToken, Task<int>>)fn.Callback)(_target, token),
                1 => ((UnaryAsync)fn.Callback)(_target, a, token),
                _ => ((BinaryAsync)fn.Callback)(_target, a, b, token)
            };
    }
}

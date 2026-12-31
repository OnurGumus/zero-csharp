// IOptions<T> and the like: a settings class, made and filled when it is
// first asked for, by the steps the program registered.
//
//   Configure(...)      each in the order of the calls
//   PostConfigure(...)  after all of those
//   Validate(...)       last: all failures in one exception
//
//   IOptions<T>          one for the program, the default name only
//   IOptionsMonitor<T>   one for the program for each name
//   IOptionsSnapshot<T>  one for each scope and name, in the scope's memory
//
// Settings aren't read again when a file changes, so a monitor's values stay.
using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Extensions.Options
{
    public static class Options
    {
        public static readonly string DefaultName = string.Empty;
        public static IOptions<TOptions> Create<TOptions>(TOptions options) where TOptions : class =>
            new OptionsWrapper<TOptions>(options);
    }

    public interface IOptions<out TOptions> where TOptions : class
    {
        TOptions Value { get; }
    }

    public interface IOptionsSnapshot<out TOptions> : IOptions<TOptions> where TOptions : class
    {
        TOptions Get(string? name);
    }

    public interface IOptionsMonitor<out TOptions> where TOptions : class
    {
        TOptions CurrentValue { get; }
        TOptions Get(string? name);
        /// <summary>Settings are read once, so the listener is never called.</summary>
        [Obsolete(NoChanges.Warning, DiagnosticId = "ZERO043")]
        IDisposable? OnChange(Action<TOptions, string?> listener);
    }

    public static class OptionsMonitorExtensions
    {
        [Obsolete(NoChanges.Warning, DiagnosticId = "ZERO043")]
        public static IDisposable? OnChange<TOptions>(this IOptionsMonitor<TOptions> monitor, Action<TOptions> listener)
            where TOptions : class => monitor.OnChange((options, _) => listener(options));
    }

    public interface IOptionsFactory<TOptions> where TOptions : class
    {
        TOptions Create(string name);
    }

    public interface IConfigureOptions<in TOptions> where TOptions : class
    {
        void Configure(TOptions options);
    }

    public interface IConfigureNamedOptions<in TOptions> : IConfigureOptions<TOptions> where TOptions : class
    {
        void Configure(string? name, TOptions options);
    }

    public interface IPostConfigureOptions<in TOptions> where TOptions : class
    {
        void PostConfigure(string? name, TOptions options);
    }

    public interface IValidateOptions<TOptions> where TOptions : class
    {
        ValidateOptionsResult Validate(string? name, TOptions options);
    }

    public class OptionsWrapper<TOptions>(TOptions options) : IOptions<TOptions> where TOptions : class
    {
        public TOptions Value { get; } = options;
    }

    public class ConfigureOptions<TOptions>(Action<TOptions>? action) : IConfigureOptions<TOptions> where TOptions : class
    {
        public Action<TOptions>? Action { get; } = action;
        public virtual void Configure(TOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            Action?.Invoke(options);
        }
    }

    /// <summary>For the options of one name, or of every name if it is null.</summary>
    public class ConfigureNamedOptions<TOptions>(string? name, Action<TOptions>? action) : IConfigureNamedOptions<TOptions>
        where TOptions : class
    {
        public string? Name { get; } = name;
        public Action<TOptions>? Action { get; } = action;
        public virtual void Configure(string? name, TOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (Name == null || name == Name) Action?.Invoke(options);
        }
        public void Configure(TOptions options) => Configure(Options.DefaultName, options);
    }

    /// <summary>For the options of one name, or of every name if it is null.</summary>
    public class PostConfigureOptions<TOptions>(string? name, Action<TOptions>? action) : IPostConfigureOptions<TOptions>
        where TOptions : class
    {
        public string? Name { get; } = name;
        public Action<TOptions>? Action { get; } = action;
        public virtual void PostConfigure(string? name, TOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (Name == null || name == Name) Action?.Invoke(options);
        }
    }

    public class ValidateOptions<TOptions>(string? name, Func<TOptions, bool> validation, string failureMessage)
        : IValidateOptions<TOptions> where TOptions : class
    {
        public string? Name { get; } = name;
        public Func<TOptions, bool> Validation { get; } = validation;
        public string FailureMessage { get; } = failureMessage;
        public ValidateOptionsResult Validate(string? name, TOptions options) =>
            Name != null && name != Name ? ValidateOptionsResult.Skip
                : Validation(options) ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(FailureMessage);
    }

    public class ValidateOptionsResult
    {
        public static readonly ValidateOptionsResult Skip = new() { Skipped = true };
        public static readonly ValidateOptionsResult Success = new() { Succeeded = true };

        public bool Succeeded { get; protected set; }
        public bool Skipped { get; protected set; }
        public bool Failed { get; protected set; }
        public string? FailureMessage { get; protected set; }
        public IEnumerable<string>? Failures { get; protected set; }

        public static ValidateOptionsResult Fail(string failureMessage) =>
            new() { Failed = true, FailureMessage = failureMessage, Failures = new[] { failureMessage } };
        public static ValidateOptionsResult Fail(IEnumerable<string> failures) =>
            new() { Failed = true, FailureMessage = string.Join("; ", failures), Failures = failures };
    }

    public class OptionsValidationException(string optionsName, Type optionsType, IEnumerable<string>? failureMessages) : Exception
    {
        public string OptionsName { get; } = optionsName;
        public Type OptionsType { get; } = optionsType;
        public IEnumerable<string> Failures { get; } = failureMessages ?? new List<string>();
        public override string Message => string.Join("; ", Failures);
    }

    public class OptionsFactory<TOptions>(IEnumerable<IConfigureOptions<TOptions>> setups,
        IEnumerable<IPostConfigureOptions<TOptions>> postConfigures, IEnumerable<IValidateOptions<TOptions>> validations)
        : IOptionsFactory<TOptions> where TOptions : class
    {
        public TOptions Create(string name)
        {
            TOptions options = CreateInstance(name);
            foreach (IConfigureOptions<TOptions> setup in setups)
                if (setup is IConfigureNamedOptions<TOptions> named) named.Configure(name, options);
                else if (name == Options.DefaultName) setup.Configure(options);
            foreach (IPostConfigureOptions<TOptions> post in postConfigures) post.PostConfigure(name, options);

            List<string>? failures = null;
            foreach (IValidateOptions<TOptions> validation in validations)
                if (validation.Validate(name, options) is { Failed: true } result)
                    (failures ??= new()).AddRange(result.Failures!);
            if (failures is { Count: > 0 }) throw new OptionsValidationException(name, typeof(TOptions), failures);
            return options;
        }

        /// <summary>A new TOptions, by its constructor without parameters.</summary>
        protected virtual TOptions CreateInstance(string name) => Configuration.Binding.NewSettings<TOptions>.Make();
    }

    // The values of each name. They live as long as this does, so they are
    // made where this was, whoever asks first: in a request's scope, for
    // example, by the scope itself, whose memory one thread uses at a time.
    // As on .NET, a value that failed is made again for IOptions<T>, but the
    // others remember the exception (keepsFailure).
    sealed class NamedValues<TOptions>(IOptionsFactory<TOptions> factory, IServiceProvider? provider, bool keepsFailure)
        where TOptions : class
    {
        readonly ServiceScopeState? _scope = provider as ServiceScopeState; // null: made by the program itself
        readonly CollectionHome _home = CollectionHome.Here();
        // In an arena, one thread makes things at a time: the container's lock, or this one.
        readonly Lock _own = new();
        [ScopeSafe("made at home", nameof(Add))] Entry? _last;

        // Each points to the one made before it, and none goes away, so a value
        // that is there is found without a lock, which others may hold for long.
        // On the heap each name has its own lock: making one may need another
        // that another thread makes.
        sealed class Entry(string name, Lock? gate)
        {
            internal readonly string Name = name;
            internal readonly Lock? Gate = gate;
            internal Entry? Next;
            internal bool Making; // under the lock
            [ScopeSafe("made at home, or by the scope", nameof(Get))] internal TOptions? Value;
            [ScopeSafe("made at home, or by the scope", nameof(Get))] internal Exception? Error;
        }

        Entry? Find(string name)
        {
            for (Entry? entry = Volatile.Read(ref _last); entry != null; entry = entry.Next)
                if (entry.Name == name) return entry;
            return null;
        }

        // The caller holds the arena lock or, on the heap, _own. Publish
        // only after the entry and its name are ready for lock-free readers.
        Entry Add(string name)
        {
            using var home = _home.Enter();
            var entry = new Entry(new string(name.AsSpan()), _home.IsHeap ? new Lock() : null) { Next = _last };
            Volatile.Write(ref _last, entry);
            return entry;
        }

        internal TOptions Get(string? name)
        {
            name ??= Options.DefaultName;
            Entry? entry = Find(name);
            if (entry != null && Volatile.Read(ref entry.Value) is { } ready) return ready;
            if (_home.IsHeap && entry == null)
            {
                // Avoid allocating a losing entry. Never run factories under
                // this lock, as one name can wait for a different name.
                lock (_own) entry = Find(name) ?? Add(name);
            }
            Lock gate = entry?.Gate ?? _scope?.LockFor(_own) ?? _own;
            gate.Enter();
            entry ??= Find(name);
            // Another thread may have made it.
            TOptions? value = entry?.Value;
            Exception? error = entry?.Error;
            if (entry is { Making: true })
                // By this thread, which has the lock: .NET's message.
                error = new InvalidOperationException("ValueFactory attempted to access the Value property of this instance.");
            else if (value == null && error == null)
            {
                var step = new Step { Factory = factory, Values = this, Name = name, Entry = entry };
                if (_scope != null) error = _scope.MakeLater(ref step, Step.Make, "IOptions");
                else
                    using (_home.Enter()) error = Catch.Run(ref step, Step.Make);
                if (step.Entry != null) step.Entry.Making = false;
                if (error == null) Volatile.Write(ref step.Entry!.Value, value = step.Made);
                else if (keepsFailure && step.Entry != null) step.Entry.Error = error;
            }
            if (error != null && _scope != null) error = _scope.Leave(error);
            gate.Exit();
            return error == null ? value! : throw error;
        }

        struct Step
        {
            internal IOptionsFactory<TOptions> Factory;
            internal NamedValues<TOptions> Values;
            internal string Name;
            internal Entry? Entry;
            internal TOptions? Made;

            // Also adds the name in an arena, which may be full.
            internal static readonly CatchAction<Step> Make = static (ref Step s) =>
            {
                s.Entry ??= s.Values.Add(s.Name);
                s.Entry.Making = true;
                s.Made = s.Factory.Create(s.Entry.Name);
            };
        }
    }

    /// <summary>IOptions&lt;T&gt;.</summary>
    sealed class UnnamedOptions<TOptions>(IOptionsFactory<TOptions> factory, IServiceProvider provider) : IOptions<TOptions>
        where TOptions : class
    {
        readonly NamedValues<TOptions> _values = new(factory, provider, false);
        public TOptions Value => _values.Get(null);
    }

    /// <summary>IOptionsSnapshot&lt;T&gt;.</summary>
    public class OptionsManager<TOptions> : IOptionsSnapshot<TOptions> where TOptions : class
    {
        readonly NamedValues<TOptions> _values;
        public OptionsManager(IOptionsFactory<TOptions> factory) : this(factory, null) { }
        internal OptionsManager(IOptionsFactory<TOptions> factory, IServiceProvider? provider) => _values = new(factory, provider, true);
        public TOptions Value => _values.Get(null);
        public virtual TOptions Get(string? name) => _values.Get(name);
    }

    public class OptionsMonitor<TOptions> : IOptionsMonitor<TOptions> where TOptions : class
    {
        readonly NamedValues<TOptions> _values;
        public OptionsMonitor(IOptionsFactory<TOptions> factory) : this(factory, null) { }
        internal OptionsMonitor(IOptionsFactory<TOptions> factory, IServiceProvider? provider) => _values = new(factory, provider, true);
        public TOptions CurrentValue => _values.Get(null);
        public virtual TOptions Get(string? name) => _values.Get(name);
        [Obsolete(NoChanges.Warning, DiagnosticId = "ZERO043")]
        public IDisposable? OnChange(Action<TOptions, string?> listener) => NoChanges.Listening;
    }

    /// <summary>Nothing changes, so there is nothing to end. Not null, since code ported from .NET disposes it.</summary>
    sealed class NoChanges : IDisposable
    {
        internal const string Warning = "Settings are read once, so what is given to OnChange never runs. " +
            "A changed file is only used after the program is started again.";
        internal static readonly NoChanges Listening = new();
        static NoChanges() { }
        public void Dispose() { }
    }

    // What the container makes: they know their scope.
    sealed class ScopeOptions<TOptions>(IOptionsFactory<TOptions> factory, IServiceProvider provider)
        : OptionsManager<TOptions>(factory, provider) where TOptions : class;

    sealed class ProviderOptions<TOptions>(IOptionsFactory<TOptions> factory, IServiceProvider provider)
        : OptionsMonitor<TOptions>(factory, provider) where TOptions : class;
}

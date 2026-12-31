#nullable enable annotations
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Microsoft.Extensions.Configuration;

public interface IConfiguration
{
    string? this[string key] { get; set; }
    IConfigurationSection GetSection(string key);
    IEnumerable<IConfigurationSection> GetChildren();
}

public interface IConfigurationRoot : IConfiguration { }

public interface IConfigurationSection : IConfiguration
{
    string Key { get; }
    string Path { get; }
    string? Value { get; set; }
}

public sealed partial class ConfigurationBuilder : IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

    // Use explicit source objects. A lambda capturing a parameter can allocate
    // its closure at method entry, before we switch to the builder's home.
    abstract class Source
    {
        internal abstract void Load(Dictionary<string, string?> values);
    }

    readonly List<Source> _sources = new();

    public ConfigurationBuilder AddInMemoryCollection(
        IEnumerable<KeyValuePair<string, string?>>? initialData = null)
    {
        using var home = _home.Enter();
        if (home.Changed && initialData != null)
        {
            var copy = new List<KeyValuePair<string, string?>>();
            foreach (var item in initialData)
                copy.Add(new KeyValuePair<string, string?>(
                    new string(item.Key.AsSpan()), Copy(item.Value)));
            initialData = copy;
        }
        _sources.Add(new MemorySource(initialData));
        return this;
    }

    static string? Copy(string? text) => text == null ? null : new string(text.AsSpan());

    sealed class MemorySource(IEnumerable<KeyValuePair<string, string?>>? data) : Source
    {
        internal override void Load(Dictionary<string, string?> values)
        {
            if (data == null) return;
            // The result can outlive both the builder and the input collection.
            foreach (var item in data)
                values.Add(new string(item.Key.AsSpan()), Copy(item.Value));
        }
    }

    public IConfigurationRoot Build()
    {
        // Load in registration order, then enumerate highest priority first.
        // Keep source boundaries so a later Server:Name can also determine
        // the spelling of "Server" when an earlier source set server:port.
        var layers = new Dictionary<string, string?>[_sources.Count];
        for (int i = 0; i < layers.Length; i++)
        {
            layers[i] = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            _sources[i].Load(layers[i]);
        }
        return new ConfigurationRoot(layers);
    }
}

sealed class ConfigurationRoot(Dictionary<string, string?>[] layers) :
    IConfigurationRoot, IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

    public string? this[string key]
    {
        get
        {
            TryGetValue(key, out string? value);
            return value;
        }
        set
        {
            if (layers.Length == 0)
                throw new InvalidOperationException("A configuration source is required to set values.");
            var top = layers[layers.Length - 1];
            using var home = _home.Enter();
            if (home.Changed)
            {
                if (!top.ContainsKey(key)) key = new string(key.AsSpan());
                if (value != null) value = new string(value.AsSpan());
            }
            top[key] = value;
        }
    }

    /// <summary>True with null for a name that has no value: "Port": null in JSON.</summary>
    bool TryGetValue(string key, out string? value)
    {
        for (int i = layers.Length - 1; i >= 0; i--)
            if (layers[i].TryGetValue(key, out value)) return true;
        value = null;
        return false;
    }

    public IConfigurationSection GetSection(string key) => new Section(this, key);

    public IEnumerable<IConfigurationSection> GetChildren() => Children("");

    internal IEnumerable<IConfigurationSection> Children(string prefix)
    {
        var children = new List<IConfigurationSection>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = layers.Length - 1; i >= 0; i--)
        foreach (string path in layers[i].Keys)
        {
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            int end = path.IndexOf(':', prefix.Length);
            string key = end < 0 ? path.Substring(prefix.Length)
                : path.Substring(prefix.Length, end - prefix.Length);
            if (seen.Add(key)) children.Add(GetSection(prefix + key));
        }
        children.Sort(new ChildComparer());
        return children;
    }

    sealed class ChildComparer : IComparer<IConfigurationSection>
    {
        public int Compare(IConfigurationSection x, IConfigurationSection y)
        {
            var culture = CultureInfo.InvariantCulture;
            bool a = int.TryParse(x.Key, NumberStyles.Integer, culture, out int left);
            bool b = int.TryParse(y.Key, NumberStyles.Integer, culture, out int right);
            if (a && b) return ConfigurationKeys.CompareNumbers(left, right);
            if (a != b) return a ? -1 : 1;
            return StringComparer.OrdinalIgnoreCase.Compare(x.Key, y.Key);
        }
    }

    internal sealed class Section : IConfigurationSection
    {
        readonly ConfigurationRoot _root;
        public string Key { get; }
        public string Path { get; }

        internal Section(ConfigurationRoot root, string path)
        {
            _root = root;
            Path = path;
            Key = path.Substring(path.LastIndexOf(':') + 1);
        }

        public string? Value
        {
            get => _root[Path];
            set => _root[Path] = value;
        }

        internal bool TryGetValue(out string? value) => _root.TryGetValue(Path, out value);

        public string? this[string key]
        {
            get => _root[Path + ":" + key];
            set => _root[Path + ":" + key] = value;
        }

        public IConfigurationSection GetSection(string key) =>
            _root.GetSection(Path + ":" + key);

        public IEnumerable<IConfigurationSection> GetChildren() =>
            _root.Children(Path + ":");
    }
}

public static class ConfigurationExtensions
{
    public static bool Exists(this IConfigurationSection? section)
    {
        if (section == null) return false;
        if (section.Value != null) return true;
        foreach (var child in section.GetChildren()) return true;
        return false;
    }

    public static IConfigurationSection GetRequiredSection(
        this IConfiguration configuration, string key)
    {
        var section = configuration.GetSection(key);
        if (!section.Exists())
            throw new InvalidOperationException("Section '" + key + "' not found in configuration.");
        return section;
    }
}

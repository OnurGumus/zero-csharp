#nullable enable annotations
// Lists, sets and dictionaries in settings: To:0, To:1, Limits:daily.
//
// What a class starts with stays, and the settings add to it. An array or an
// IEnumerable<T> can't be added to, so a longer one takes its place.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Microsoft.Extensions.Configuration.Binding
{
    /// <summary>T: TItem[], or an interface of a list that can't be changed.</summary>
    public class ArraySettings<T, TItem>(string name) : SettingsType<T>(name) where T : class, IEnumerable<TItem>
    {
        internal override bool FillsReadOnly => false;
        internal override bool FillsGiven => false;
        internal override void BindChildren(ref Place<T> place, IConfiguration config, BinderOptions options)
        {
            if (place.IsReadOnly) return;
            var items = new List<TItem>();
            if (place.Value != null) items.AddRange(place.Value);
            SettingsType<TItem> type = SettingsType<TItem>.Get();
            foreach (IConfigurationSection section in Children(config))
            {
                var item = new Place<TItem>();
                Exception? error = type.BindItem(ref item, section, options);
                if (error != null) Skip(error, options);
                else if (item.IsNew) items.Add(item.Value!);
            }
            place.Set((T)(object)items.ToArray());
        }

        // Of the interfaces, only IEnumerable<T>.
        internal override void SetEmpty(ref Place<T> place, string? value)
        {
            if (value != null && (typeof(T) == typeof(TItem[]) || typeof(T) == typeof(IEnumerable<TItem>)))
                place.Set((T)(object)new TItem[0]);
            else base.SetEmpty(ref place, value);
        }

        internal override T Create(IConfiguration config, BinderOptions options) => throw CannotCreate(
            typeof(T) == typeof(TItem[]) ? "it has no constructor without parameters." : "it is either abstract or an interface.");
    }

    /// <summary>byte[] can also be written as base 64 text.</summary>
    public sealed class BytesSettings() : ArraySettings<byte[], byte>("System.Byte[]")
    {
        internal override bool AddsToText => true;
        internal override bool Convert(ref Place<byte[]> place, string? value, SettingPath path)
        {
            byte[]? read = null;
            if (value != null && Catch.Run(() => System.Convert.FromBase64String(value), out read) is { } error)
                throw CannotConvert(value, path, error);
            if (place.Value is not { Length: > 0 } before) place.Set(read);
            else if (read is { Length: > 0 })
            {
                var both = new byte[before.Length + read.Length];
                before.AsSpan().CopyTo(both);
                read.AsSpan().CopyTo(both.AsSpan(before.Length));
                place.Set(both);
            }
            return true;
        }
    }

    /// <summary>
    /// A class with an Add method, ICollection&lt;T&gt; or IList&lt;T&gt;. Create makes an
    /// empty one: a List&lt;T&gt; for an interface, or null if none can be made, for the reason in why.
    /// </summary>
    public sealed class CollectionSettings<T, TItem>(string name, Func<T>? create, string? why)
        : SettingsType<T>(name) where T : ICollection<TItem>
    {
        internal override bool HasItems => true;
        internal override void BindChildren(ref Place<T> place, IConfiguration config, BinderOptions options)
        {
            if (!place.Has)
            {
                if (place.IsReadOnly) return;
                place.Set(create != null ? create() : throw CannotCreate(why!));
            }
            var step = new AddStep { Type = SettingsType<TItem>.Get(), Items = place.Value!, Options = options };
            foreach (IConfigurationSection section in Children(config))
            {
                step.Section = section;
                Skip(Catch.Run(ref step, static (ref AddStep s) =>
                {
                    var item = new Place<TItem>();
                    s.Type.Bind(ref item, s.Section, s.Options, true);
                    if (item.IsNew) s.Items.Add(item.Value!);
                }), options);
            }
            // The items were added to a copy of a struct.
            if (default(T) is not null) place.Set(step.Items);
        }

        struct AddStep
        {
            internal SettingsType<TItem> Type;
            internal T Items;
            internal IConfigurationSection Section;
            internal BinderOptions Options;
        }

        internal override T Create(IConfiguration config, BinderOptions options) =>
            why == null ? create!() : throw CannotCreate(why);
    }

    /// <summary>ISet&lt;T&gt; and IReadOnlySet&lt;T&gt;. As on .NET, only of strings and enums: others stay as they are.</summary>
    public sealed class SetSettings<T, TItem>(string name) : SettingsType<T>(name) where T : class, IEnumerable<TItem>
    {
        internal override bool FillsGiven => typeof(T) == typeof(ISet<TItem>);
        internal override void BindChildren(ref Place<T> place, IConfiguration config, BinderOptions options)
        {
            if (place.IsReadOnly && !place.Has) return;
            SettingsType<TItem> type = SettingsType<TItem>.Get();
            if (type is not (StringSettings or IEnumSettings)) return;
            var items = typeof(T) == typeof(ISet<TItem>) ? (ISet<TItem>?)place.Value : null;
            if (items == null)
            {
                items = new HashSet<TItem>();
                if (place.Value != null)
                    foreach (TItem item in place.Value) items.Add(item);
            }
            foreach (IConfigurationSection section in Children(config))
            {
                var item = new Place<TItem>();
                Exception? error = type.BindItem(ref item, section, options);
                if (error != null) Skip(error, options);
                else if (item.IsNew) items.Add(item.Value!);
            }
            place.Set((T)items);
        }

        internal override T Create(IConfiguration config, BinderOptions options) =>
            throw CannotCreate("it is either abstract or an interface.");
    }

    /// <summary>Which EnumSettings&lt;T&gt; have in common.</summary>
    interface IEnumSettings;

    /// <summary>
    /// A class that is an IDictionary, that interface or IReadOnlyDictionary. Create makes an
    /// empty one, as for a list. Only for keys that are strings, enums or integers, as on .NET.
    /// </summary>
    public sealed class DictionarySettings<T, TKey, TValue>(string name, Func<T>? create, string? why)
        : SettingsType<T>(name) where T : IEnumerable<KeyValuePair<TKey, TValue>> where TKey : notnull
    {
        internal override bool FillsGiven => typeof(T) != typeof(IReadOnlyDictionary<TKey, TValue>);
        internal override bool HasItems => true;
        internal override void BindChildren(ref Place<T> place, IConfiguration config, BinderOptions options)
        {
            if (place.IsReadOnly && !place.Has) return;
            SettingsType<TKey> keys = SettingsType<TKey>.Get();
            bool known = keys is StringSettings or IEnumSettings || Scalars.IsInteger<TKey>();
            bool isInterface = typeof(T) == typeof(IDictionary<TKey, TValue>) || typeof(T) == typeof(IReadOnlyDictionary<TKey, TValue>);
            if (!known && isInterface) return;
            IDictionary<TKey, TValue> items;
            if (typeof(T) == typeof(IReadOnlyDictionary<TKey, TValue>))
            {
                items = new Dictionary<TKey, TValue>();
                if (place.Value != null)
                    foreach (KeyValuePair<TKey, TValue> item in place.Value) items.Add(item.Key, item.Value);
                place.Set((T)items);
            }
            else
            {
                if (!place.Has) place.Set(create != null ? create() : throw CannotCreate(why!));
                items = (IDictionary<TKey, TValue>)place.Value!;
            }
            if (!known) return;
            var step = new AddStep { Keys = keys, Type = SettingsType<TValue>.Get(), Items = items, Options = options };
            foreach (IConfigurationSection section in Children(config))
            {
                step.Section = section;
                Skip(Catch.Run(ref step, static (ref AddStep s) =>
                {
                    TKey key = s.Key();
                    bool there = s.Items.TryGetValue(key, out TValue? before);
                    var item = there ? Place<TValue>.Holding(before, false) : new Place<TValue>();
                    s.Type.Bind(ref item, s.Section, s.Options, true);
                    if (item.IsNew) s.Items[key] = item.Value!;
                }), options);
            }
            // A struct is in a box here, which the items were added to.
            if (default(T) is not null) place.Set((T)items);
        }

        struct AddStep
        {
            internal SettingsType<TKey> Keys;
            internal SettingsType<TValue> Type;
            internal IDictionary<TKey, TValue> Items;
            internal IConfigurationSection Section;
            internal BinderOptions Options;

            internal readonly TKey Key()
            {
                string text = Section.Key;
                if (Scalars.IsInteger<TKey>())
                    return Scalars.TryReadInteger(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out TKey? number)
                        ? number! : throw new FormatException("The input string '" + text + "' was not in a correct format.");
                var key = new Place<TKey>();
                Keys.Convert(ref key, text, new SettingPath(Section, null));
                return key.Value!;
            }
        }

        internal override T Create(IConfiguration config, BinderOptions options) =>
            why == null ? create!() : throw CannotCreate(why);
    }
}

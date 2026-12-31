#nullable enable annotations
// How settings become a class: config.Get<Mail>().
//
// .NET looks at Mail's properties with reflection. Here the build does
// (zero-bitcode's Settings.cs). It writes down, for each type a program binds,
// a SettingsType<T> that says which kind it is, and for a class its
// constructor and its properties:
//
//   class Mail { public int Port { get; set; } = 25; }
//     ->  new ObjectSettings<Mail>("Mail", _ => new Mail(), [
//             new SettingsProperty<Mail, int>("Port", o => o.Port, (o, v) => o.Port = v)])
//         new ScalarSettings<int>("System.Int32")
//
// All the rules are here, and are those of .NET's ConfigurationBinder:
//
//   - a list or a dictionary in the settings adds to the one that is there
//   - an item that can't be converted is left out, but a property's value that
//     can't be is an error (BinderOptions.ErrorOnUnknownConfiguration: both)
//   - a property without a setter: what it holds is filled, not replaced
//
// Two differences. What a setter or a constructor throws comes out as it is,
// without the TargetInvocationException that reflection puts around it. And
// an object of a class derived from the property's needs that class to be
// bound somewhere, too, or it is an error: only the build knows properties.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Microsoft.Extensions.Configuration
{
    public class BinderOptions
    {
        /// <summary>Also set properties whose getter or setter isn't public.</summary>
        public bool BindNonPublicProperties { get; set; }
        /// <summary>Refuse settings that no property has, and items that can't be converted.</summary>
        public bool ErrorOnUnknownConfiguration { get; set; }
    }

    /// <summary>The name of a property in the settings, if it isn't its own.</summary>
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class ConfigurationKeyNameAttribute(string name) : Attribute
    {
        public string Name { get; } = name;
    }

    /// <summary>A property that settings don't change.</summary>
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class ConfigurationIgnoreAttribute : Attribute;
}

namespace Microsoft.Extensions.Configuration.Binding
{
    /// <summary>Where a value goes: a property, a parameter, an item.</summary>
    struct Place<T>
    {
        internal T? Value;
        internal bool Has;        // Value isn't null, or for a struct: is there
        internal bool IsNew;      // set from the settings
        internal bool IsReadOnly;

        internal static Place<T> Holding(T? value, bool isReadOnly) =>
            new() { Value = value, Has = value is not null, IsReadOnly = isReadOnly };

        /// <summary>null is default(T) for a struct, as reflection sets it.</summary>
        internal void Set(T? value, bool has)
        {
            if (IsReadOnly) return;
            Value = value;
            Has = has;
            IsNew = true;
        }
        internal void Set(T? value) => Set(value, value is not null);
    }

    /// <summary>What .NET binds and this can't, since the build didn't write it down. Never left out silently.</summary>
    sealed class UnknownSettingsException(string message) : NotSupportedException(message);

    /// <summary>What the build knows of a type.</summary>
    public abstract class SettingsType(string name, Type type)
    {
        private protected const string ByTheBuild = "the build calls Add, from a static constructor";
        [ScopeSafe(ByTheBuild, nameof(Add))] static SettingsType? s_first;
        SettingsType? _next;
        internal readonly string Name = name; // zero mode's Type has none
        readonly Type _type = type;

        /// <summary>The SDK calls this from a static constructor, so that it is there for good.</summary>
        public static void Add<T>(SettingsType<T> settings)
        {
            if (SettingsType<T>.Known != null) return;
            settings._next = s_first;
            s_first = settings;
            SettingsType<T>.Known = settings;
        }

        /// <summary>How to make a T without settings, for IOptions&lt;T&gt;. The SDK calls it, as Add.</summary>
        public static void AddNew<T>(Func<T> create) => NewSettings<T>.Create ??= create;

        internal static SettingsType? Find(Type type)
        {
            for (SettingsType? known = s_first; known != null; known = known._next)
                if (known._type == type) return known;
            return null;
        }

        /// <summary>Fills the properties of an object whose class this is.</summary>
        internal virtual void Fill(object value, IConfiguration config, BinderOptions options) { }

        /// <summary>Bind for an object whose class this is, which may also be a list.</summary>
        internal abstract void BindValue(object value, IConfiguration config, BinderOptions options);

        /// <summary>
        /// What a variable of another type has in it, such as an object or an IReadOnlyList.
        /// False if the build doesn't know its class, but the variable's type will do.
        /// </summary>
        internal static bool BindObject(object value, bool fillsGiven, IConfiguration config, BinderOptions options)
        {
            if (Find(value.GetType()) is { } type) type.BindValue(value, config, options);
            // An array seen as an IList is still fixed in size.
            else if (value is Array) return true;
            else if (fillsGiven) return false;
            else if (value.GetType() != typeof(object) && HasChildren(config)) throw NotKnown();
            return true;
        }

        internal static Exception NotKnown() => new UnknownSettingsException("The build didn't write down the properties of the class " +
            "that is in an object. Name that class where Bind is called, or use it in Get somewhere.");

        internal static bool HasChildren(IConfiguration config)
        {
            foreach (IConfigurationSection child in config.GetChildren()) return true;
            return false;
        }

        internal Exception CannotCreate(string why) =>
            new InvalidOperationException("Cannot create instance of type '" + Name + "' because " + why);

        internal Exception CannotConvert(string? value, SettingPath path, Exception? inner) => new InvalidOperationException(
            "Failed to convert configuration value '" + value + "' at '" + path.Text + "' to type '" + Name + "'.", inner);

        /// <summary>
        /// The settings inside these, as an array. While an enumerator is open, a
        /// value of an unknown type can't be passed by reference (ZERO039).
        /// </summary>
        internal static IConfigurationSection[] Children(IConfiguration config) =>
            new List<IConfigurationSection>(config.GetChildren()).ToArray();

        /// <summary>Whether an item that failed is left out. If not, it throws.</summary>
        internal static void Skip(Exception? error, BinderOptions options)
        {
            // Not a wrong value: .NET would have bound it.
            if (error is UnknownSettingsException) throw error;
            if (error != null && options.ErrorOnUnknownConfiguration)
                throw new InvalidOperationException("'" + nameof(options.ErrorOnUnknownConfiguration) +
                    "' was set and binding has failed. The likely cause is an invalid configuration value.", error);
        }
    }

    /// <summary>The text that settings are. It exists with null for "Port": null in JSON.</summary>
    internal readonly struct SettingText
    {
        internal readonly IConfigurationSection? Section;
        internal readonly string? Value;
        internal readonly bool Exists;

        internal SettingText(IConfiguration config)
        {
            Section = config as IConfigurationSection;
            if (Section is ConfigurationRoot.Section own) Exists = own.TryGetValue(out Value);
            else Exists = (Value = Section?.Value) != null;
        }
    }

    /// <summary>Where a text comes from: for messages, so made into text only for one.</summary>
    internal readonly struct SettingPath(IConfiguration? settings, string? key)
    {
        internal string? Text => (key == null ? settings as IConfigurationSection : settings!.GetSection(key))?.Path;
    }

    /// <summary>
    /// new T(), which needs reflection on .NET. The build writes it down for
    /// each T that code calls Make with, also in generic code.
    /// </summary>
    public static class NewSettings<T>
    {
        [ScopeSafe("the build calls AddNew, from a static constructor", nameof(SettingsType.AddNew))] internal static Func<T>? Create;

        public static T Make() => Create != null ? Create() : throw new InvalidOperationException(
            "Cannot dynamically create an instance of this type. Reason: No parameterless constructor defined.");
    }

    public abstract class SettingsType<T>(string name) : SettingsType(name, typeof(T))
    {
        [ScopeSafe(ByTheBuild, nameof(Add))] internal static SettingsType<T>? Known;

        internal static SettingsType<T> Get() => Known ?? throw new UnknownSettingsException(
            "The build didn't see that this program binds settings to this type. " +
            "Name it where Get, Bind or Configure is called. In a project with GPU kernels, only GetValue works.");

        /// <summary>For a type that text can be converted to. False if this isn't one.</summary>
        internal virtual bool Convert(ref Place<T> place, string? value, SettingPath path) => false;

        /// <summary>There are settings below this one: Mail:Port.</summary>
        internal abstract void BindChildren(ref Place<T> place, IConfiguration config, BinderOptions options);

        /// <summary>A new one with nothing in it, for an empty item of a list.</summary>
        internal abstract T Create(IConfiguration config, BinderOptions options);

        /// <summary>The settings have the name, but no value.</summary>
        internal virtual void SetEmpty(ref Place<T> place, string? value) => place.Set(place.Value, place.Has);

        internal void Bind(ref Place<T> place, IConfiguration? config, BinderOptions options, bool isItem)
        {
            if (config == null) return;
            var text = new SettingText(config);
            if (!BindText(ref place, config, text)) BindRest(ref place, config, text, HasChildren(config), options, isItem);
        }

        /// <summary>
        /// Whether what was there before matters for a text, or for settings below
        /// one that can't be set. A property isn't read if not: its getter may throw.
        /// </summary>
        internal virtual bool AddsToText => false;
        internal virtual bool FillsReadOnly => true;

        /// <summary>Whether this type is enough to fill an object that is there. An IReadOnlyList has no Add.</summary>
        internal virtual bool FillsGiven => true;

        /// <summary>A list or a dictionary, which may be a struct.</summary>
        internal virtual bool HasItems => false;

        /// <summary>False if the settings aren't a text that this can be converted from.</summary>
        internal virtual bool BindText(ref Place<T> place, IConfiguration config, in SettingText text) =>
            text.Exists && Convert(ref place, text.Value, new SettingPath(text.Section, null));

        internal void BindRest(ref Place<T> place, IConfiguration config, in SettingText text, bool hasChildren,
            BinderOptions options, bool isItem)
        {
            string? value = text.Value;
            if (hasChildren)
            {
                BindChildren(ref place, config, options);
                return;
            }
            if (!string.IsNullOrEmpty(value))
            {
                if (options.ErrorOnUnknownConfiguration) throw CannotConvert(value, new SettingPath(text.Section, null), null);
            }
            else if (!place.IsReadOnly && !place.Has)
            {
                if (isItem) place.Set(Create(config, options));
                else if (text.Exists) SetEmpty(ref place, value);
            }
        }

        internal override void BindValue(object value, IConfiguration config, BinderOptions options)
        {
            if (default(T) is not null && HasChildren(config))
                throw new UnknownSettingsException("Settings can't fill a struct in an object: " + Name + ".");
            var place = Place<T>.Holding((T)value, true);
            Bind(ref place, config, options, false);
        }

        /// <summary>One item. What it throws is returned.</summary>
        internal Exception? BindItem(ref Place<T> place, IConfigurationSection section, BinderOptions options)
        {
            var step = new ItemStep { Type = this, Place = place, Section = section, Options = options };
            Exception? error = Catch.Run(ref step, static (ref ItemStep s) => s.Type.Bind(ref s.Place, s.Section, s.Options, true));
            place = step.Place;
            return error;
        }

        struct ItemStep
        {
            internal SettingsType<T> Type;
            internal Place<T> Place;
            internal IConfigurationSection Section;
            internal BinderOptions Options;
        }
    }

    /// <summary>A type that text can be converted to, and nothing else.</summary>
    public abstract class TextSettings<T>(string name) : SettingsType<T>(name)
    {
        /// <summary>False if it can't be. Error: why, if that is known.</summary>
        internal abstract bool TryRead(string value, out T? result, ref Exception? error);

        internal override bool Convert(ref Place<T> place, string? value, SettingPath path)
        {
            if (value == null)
            {
                place.Set(default, false);
                return true;
            }
            Exception? error = null;
            if (!TryRead(value, out T? result, ref error)) throw CannotConvert(value, path, error ?? Scalars.NotValid(value, Name));
            // Not "is not null" for a number: without optimization, that boxes it at each call.
            place.Set(result, !RuntimeHelpers.IsReferenceOrContainsReferences<T>() || result is not null);
            return true;
        }

        internal override void BindChildren(ref Place<T> place, IConfiguration config, BinderOptions options)
        {
            if (!place.Has && !place.IsReadOnly) place.Set(Create(config, options));
        }

        internal override T Create(IConfiguration config, BinderOptions options) => default(T) is not null ? default!
            : throw CannotCreate("it has multiple public parameterized constructors.");
    }

    /// <summary>Numbers, dates and the other structs of .NET.</summary>
    public sealed class ScalarSettings<T>(string name) : TextSettings<T>(name) where T : struct
    {
        internal override bool TryRead(string value, out T result, ref Exception? error) => Scalars.TryRead(value, out result);
    }

    public sealed class EnumSettings<T>(string name) : TextSettings<T>(name), IEnumSettings where T : struct, Enum
    {
        internal override bool TryRead(string value, out T result, ref Exception? error)
        {
            // Each part may be a name or a number.
            result = default;
            ReadOnlySpan<char> rest = value;
            for (bool more = true; more;)
            {
                int comma = rest.IndexOf(',');
                more = comma >= 0;
                if (!Enum.TryParse(more ? rest.Slice(0, comma) : rest, true, out T part)) return false;
                if (more) rest = rest.Slice(comma + 1);
                Add(ref result, part);
            }
            return true;
        }

        static void Add(ref T all, T part)
        {
            // SAFETY: an enum is an integer of its size.
            switch (Unsafe.SizeOf<T>())
            {
                case 1: Unsafe.As<T, byte>(ref all) |= Unsafe.As<T, byte>(ref part); break;
                case 2: Unsafe.As<T, ushort>(ref all) |= Unsafe.As<T, ushort>(ref part); break;
                case 4: Unsafe.As<T, uint>(ref all) |= Unsafe.As<T, uint>(ref part); break;
                default: Unsafe.As<T, ulong>(ref all) |= Unsafe.As<T, ulong>(ref part); break;
            }
        }
    }

    public sealed class StringSettings() : TextSettings<string>("System.String")
    {
        internal override bool TryRead(string value, out string? result, ref Exception? error)
        {
            result = value;
            return true;
        }
    }

    public sealed class UriSettings() : TextSettings<Uri>("System.Uri")
    {
        internal override bool TryRead(string value, out Uri? result, ref Exception? error)
        {
            result = null;
            return value.Length == 0 || Uri.TryCreate(value, UriKind.RelativeOrAbsolute, out result);
        }
    }

    public sealed class CultureSettings() : TextSettings<CultureInfo>("System.Globalization.CultureInfo")
    {
        internal override bool TryRead(string value, out CultureInfo? result, ref Exception? error)
        {
            CultureInfo? culture = null;
            error = Catch.Run(() => CultureInfo.GetCultureInfo(value), out culture);
            result = culture;
            return error == null;
        }
    }

    /// <summary>An object property gets the text.</summary>
    public sealed class AnySettings() : SettingsType<object>("System.Object")
    {
        internal override bool FillsGiven => false;
        internal override bool Convert(ref Place<object> place, string? value, SettingPath path)
        {
            place.Set(value);
            return true;
        }
        internal override void BindChildren(ref Place<object> place, IConfiguration config, BinderOptions options)
        {
            if (!place.Has)
            {
                if (!place.IsReadOnly) place.Set(new object());
            }
            // Only its properties, as on .NET, and not the items of a list.
            else if (Find(place.Value!.GetType()) is { } type) type.Fill(place.Value, config, options);
            else if (place.Value is not System.Collections.IEnumerable && place.Value.GetType() != typeof(object)) throw NotKnown();
        }
        internal override object Create(IConfiguration config, BinderOptions options) => new();
    }

    /// <summary>A property that is an IConfigurationSection gets the section.</summary>
    public sealed class SectionSettings() : SettingsType<IConfigurationSection>("Microsoft.Extensions.Configuration.IConfigurationSection")
    {
        // Even if there is nothing in it.
        internal override bool BindText(ref Place<IConfigurationSection> place, IConfiguration config, in SettingText text)
        {
            place.Set(config as IConfigurationSection);
            return true;
        }
        internal override void BindChildren(ref Place<IConfigurationSection> place, IConfiguration config, BinderOptions options) =>
            place.Set(config as IConfigurationSection);
        internal override IConfigurationSection Create(IConfiguration config, BinderOptions options) => (IConfigurationSection)config;
    }

    public sealed class NullableSettings<T>(string name) : SettingsType<T?>(name) where T : struct
    {
        internal override bool Convert(ref Place<T?> place, string? value, SettingPath path)
        {
            if (string.IsNullOrEmpty(value))
            {
                place.Set(null);
                return true;
            }
            var inner = new Place<T>();
            if (!SettingsType<T>.Get().Convert(ref inner, value, path)) return false;
            place.Set(inner.Has ? inner.Value : null, inner.Has);
            return true;
        }

        internal override void BindChildren(ref Place<T?> place, IConfiguration config, BinderOptions options)
        {
            SettingsType<T> type = SettingsType<T>.Get();
            if (type.HasItems)
            {
                // .NET doesn't see that a nullable one has an Add: a new one stays empty.
                if (!place.IsReadOnly && !place.Has) place.Set(type.Create(config, options));
                return;
            }
            var inner = new Place<T> { Value = place.Value.GetValueOrDefault(), Has = place.Has, IsReadOnly = place.IsReadOnly };
            type.BindChildren(ref inner, config, options);
            if (!place.IsReadOnly && inner.Has) place.Set(inner.Value);
        }

        internal override T? Create(IConfiguration config, BinderOptions options) => SettingsType<T>.Get().Create(config, options);
    }
}

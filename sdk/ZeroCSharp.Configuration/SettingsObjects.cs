#nullable enable annotations
// Classes, records and structs in settings: their constructor, then their properties.
using System;
using System.Collections.Generic;

namespace Microsoft.Extensions.Configuration.Binding
{
    public delegate TValue SettingsGetter<TOwner, TValue>(ref TOwner owner);
    public delegate void SettingsSetter<TOwner, TValue>(ref TOwner owner, TValue value);

    /// <summary>
    /// Create calls the constructor. It is null if none can be used, for the
    /// reason in why. The properties are in the order that .NET sets them:
    /// the class's own, then those of its base. Others: the names of those
    /// that can't be set, such as one without a getter.
    /// </summary>
    public sealed class ObjectSettings<T>(string name, Func<SettingsArguments, T>? create, string? why,
        SettingsParameter[] parameters, SettingsProperty<T>[] properties, string[] others) : SettingsType<T>(name)
    {
        internal override void BindChildren(ref Place<T> place, IConfiguration config, BinderOptions options)
        {
            bool made = false;
            if (!place.Has)
            {
                if (place.IsReadOnly) return;
                place.Set(Create(config, options));
                made = parameters.Length > 0;
            }
            if (default(T) is null && place.Value!.GetType() != typeof(T))
            {
                // Such as a Circle in a property that is a Shape.
                (Find(place.Value.GetType()) ?? throw new UnknownSettingsException(
                    "An object bound as " + Name + " is of a derived class, whose properties the build didn't write down. " +
                    "Bind that class by its own name.")).Fill(place.Value, config, options);
                return;
            }
            Fill(ref place.Value!, config, options, made);
            // This filled a copy of a struct, which may come from a dictionary.
            if (default(T) is not null && !place.IsReadOnly) place.IsNew = true;
        }

        internal override void Fill(object value, IConfiguration config, BinderOptions options)
        {
            if (default(T) is not null) throw new UnknownSettingsException("Settings can't fill a struct in an object: " + Name + ".");
            T owner = (T)value;
            Fill(ref owner, config, options, false);
        }

        void Fill(ref T owner, IConfiguration config, BinderOptions options, bool made)
        {
            if (options.ErrorOnUnknownConfiguration) RefuseUnknown(config);
            foreach (SettingsProperty<T> property in properties)
                if (property.IsIgnored) continue;
                else if (made && IsParameter(property.Name)) property.Reset(ref owner, options);
                else property.Bind(ref owner, config, options);
        }

        bool IsParameter(string property)
        {
            foreach (SettingsParameter parameter in parameters)
                if (parameter.Name.Equals(property, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        void RefuseUnknown(IConfiguration config)
        {
            string? unknown = null;
            foreach (IConfigurationSection child in config.GetChildren())
            {
                bool known = false;
                foreach (SettingsProperty<T> property in properties)
                    known |= property.Key.Equals(child.Key, StringComparison.OrdinalIgnoreCase);
                foreach (string other in others) known |= other.Equals(child.Key, StringComparison.OrdinalIgnoreCase);
                if (!known) unknown = (unknown == null ? "'" : unknown + ", '") + child.Key + "'";
            }
            if (unknown != null)
                throw new InvalidOperationException("'" + nameof(BinderOptions.ErrorOnUnknownConfiguration) + "' was set on the provided " +
                    nameof(BinderOptions) + ", but the following properties were not found on the instance of " + Name + ": " + unknown);
        }

        internal override T Create(IConfiguration config, BinderOptions options)
        {
            if (create == null) throw CannotCreate(why!);
            return create(new SettingsArguments(this, parameters, config, options));
        }
    }

    public abstract class SettingsParameter(string name, bool hasDefault)
    {
        public string Name { get; } = name;
        internal readonly bool HasDefault = hasDefault;
    }

    public sealed class SettingsParameter<T>(string name, bool hasDefault, T? value) : SettingsParameter(name, hasDefault)
    {
        internal readonly T? Default = value;
    }

    /// <summary>What a constructor is called with.</summary>
    public readonly struct SettingsArguments
    {
        readonly SettingsType _type;
        readonly SettingsParameter[] _parameters;
        readonly IConfiguration _config;
        readonly BinderOptions _options;

        internal SettingsArguments(SettingsType type, SettingsParameter[] parameters, IConfiguration config, BinderOptions options)
        {
            _type = type;
            _parameters = parameters;
            _config = config;
            _options = options;
        }

        public T? Get<T>(int index)
        {
            var parameter = (SettingsParameter<T>)_parameters[index];
            var place = new Place<T>();
            SettingsType<T>.Get().Bind(ref place, _config.GetSection(parameter.Name), _options, false);
            if (place.Has) return place.Value;
            if (parameter.HasDefault) return parameter.Default;
            if (default(T) is not null)
                throw _type.CannotCreate("parameter '" + parameter.Name + "' has no matching config. Each parameter in the " +
                    "constructor that does not have a default value must have a corresponding config entry.");
            return default;
        }
    }

    public abstract class SettingsProperty<TOwner>(string name, string? key, bool isIgnored)
    {
        internal readonly string Name = name, Key = key ?? name;
        internal readonly bool IsIgnored = isIgnored;
        internal abstract void Bind(ref TOwner owner, IConfiguration config, BinderOptions options);
        /// <summary>Set to what it is, for a setter that does more.</summary>
        internal abstract void Reset(ref TOwner owner, BinderOptions options);
    }

    /// <summary>Hidden: not public. The build leaves those out if no code asks for them.</summary>
    public sealed class SettingsProperty<TOwner, TValue>(string name, string? key, bool isIgnored,
        SettingsGetter<TOwner, TValue> get, bool getHidden, SettingsSetter<TOwner, TValue>? set, bool setHidden)
        : SettingsProperty<TOwner>(name, key, isIgnored)
    {
        internal override void Bind(ref TOwner owner, IConfiguration config, BinderOptions options)
        {
            if (getHidden && !options.BindNonPublicProperties) return;
            IConfigurationSection section = config.GetSection(Key);
            // A class that holds a longer version of itself: the build wrote down the first few.
            if (SettingsType<TValue>.Known == null && !section.Exists()) return;
            SettingsType<TValue> type = SettingsType<TValue>.Get();
            var text = new SettingText(section);
            var place = new Place<TValue> { IsReadOnly = set == null || setHidden && !options.BindNonPublicProperties };
            if (text.Exists && type.AddsToText) place = Place<TValue>.Holding(get(ref owner), place.IsReadOnly);
            if (!type.BindText(ref place, section, text))
            {
                bool hasChildren = SettingsType<TValue>.HasChildren(section);
                if (!place.IsReadOnly || hasChildren && type.FillsReadOnly) place = Place<TValue>.Holding(get(ref owner), place.IsReadOnly);
                type.BindRest(ref place, section, text, hasChildren, options, false);
            }
            // Also if nothing is new: a setter may do more.
            if (!place.IsReadOnly && (place.Has || place.IsNew)) set!(ref owner, place.Value!);
        }

        internal override void Reset(ref TOwner owner, BinderOptions options)
        {
            if (set == null || (getHidden || setHidden) && !options.BindNonPublicProperties) return;
            set(ref owner, get(ref owner));
        }
    }
}

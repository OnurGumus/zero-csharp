#nullable enable annotations
using System;
using Microsoft.Extensions.Configuration.Binding;

namespace Microsoft.Extensions.Configuration;

/// <summary>Settings as values and as classes of the program. The rules are in SettingsType.cs.</summary>
public static class ConfigurationBinder
{
    /// <summary>The section as a T: null, or 0 for an int, if there is nothing in it.</summary>
    public static T? Get<T>(this IConfiguration configuration) => Get<T>(configuration, null);

    public static T? Get<T>(this IConfiguration configuration, Action<BinderOptions>? configureOptions)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var place = new Place<T>();
        SettingsType<T>.Get().Bind(ref place, configuration, Options(configureOptions), false);
        return place.Has ? place.Value : default;
    }

    // .NET's takes an object and asks it for its class.
    /// <summary>Fills the properties of an object that is there.</summary>
    public static void Bind<T>(this IConfiguration configuration, T? instance) where T : class =>
        Bind(configuration, instance, null);

    public static void Bind<T>(this IConfiguration configuration, string key, T? instance) where T : class =>
        Bind(configuration.GetSection(key), instance, null);

    public static void Bind<T>(this IConfiguration configuration, T? instance, Action<BinderOptions>? configureOptions)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (instance == null) return;
        var options = Options(configureOptions);
        if (instance.GetType() != typeof(T) &&
            SettingsType.BindObject(instance, SettingsType<T>.Get().FillsGiven, configuration, options)) return;
        var place = Place<T>.Holding(instance, true);
        SettingsType<T>.Get().Bind(ref place, configuration, options, false);
    }

    static BinderOptions Options(Action<BinderOptions>? configure)
    {
        var options = new BinderOptions();
        configure?.Invoke(options);
        return options;
    }

    public static T? GetValue<T>(this IConfiguration configuration, string key) =>
        GetValue<T>(configuration, key, default!);

    public static T GetValue<T>(this IConfiguration configuration, string key, T defaultValue)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        // Without the section, an object that each call would leave behind.
        string? value = configuration[key];
        if (value == null) return defaultValue;
        if (typeof(T) == typeof(string)) return (T)(object)value;
        if (Scalars.NameOf<T>() is { } name)
            return Scalars.TryRead(value, out T? result) ? result! : throw new InvalidOperationException(
                "Failed to convert configuration value '" + value + "' at '" + configuration.GetSection(key).Path + "' to type '" + name + "'.",
                Scalars.NotValid(value, name));
        // An enum, an int? or a Uri, which the build writes down as for Get<T>.
        var place = new Place<T>();
        return SettingsType<T>.Get().Convert(ref place, value, new SettingPath(configuration, key)) && place.Has ? place.Value! : default!;
    }
}

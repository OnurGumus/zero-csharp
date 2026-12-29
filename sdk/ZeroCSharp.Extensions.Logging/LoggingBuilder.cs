// services.AddLogging(builder => builder.AddConsole()...) and what the
// builder can do. .NET keeps the settings in IOptions. Here one object in the
// service collection has them, and the factory and the console read it when
// the provider makes them, so the order of the calls matters as little.
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

namespace Microsoft.Extensions.Logging
{
    public interface ILoggingBuilder
    {
        IServiceCollection Services { get; }
    }

    sealed class LoggingSettings
    {
        internal readonly LoggerFilterOptions Filters = new() { MinLevel = LogLevel.Information };
        internal readonly List<IConfiguration> Configurations = new();
        internal readonly List<Action<ConsoleSettings>> Console = new();

        internal static LoggingSettings Of(IServiceCollection services)
        {
            for (int i = 0; i < services.Count; i++)
                if (services[i].ImplementationInstance is LoggingSettings settings) return settings;
            throw new InvalidOperationException("Call AddLogging first.");
        }
    }

    sealed class LoggingBuilder(IServiceCollection services) : ILoggingBuilder
    {
        public IServiceCollection Services => services;
    }

    public static class LoggingBuilderExtensions
    {
        static LoggerFilterOptions Filters(ILoggingBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            return LoggingSettings.Of(builder.Services).Filters;
        }

        static ILoggingBuilder Add(ILoggingBuilder builder, LoggerFilterRule rule)
        {
            Filters(builder).Rules.Add(rule);
            return builder;
        }

        /// <summary>The level where no rule says another. It is Information if nothing sets it.</summary>
        public static ILoggingBuilder SetMinimumLevel(this ILoggingBuilder builder, LogLevel level)
        {
            Filters(builder).MinLevel = level;
            return builder;
        }

        public static ILoggingBuilder AddProvider(this ILoggingBuilder builder, ILoggerProvider provider)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Services.AddSingleton<ILoggerProvider>(provider);
            return builder;
        }

        /// <summary>Removes the console and the program's own providers.</summary>
        public static ILoggingBuilder ClearProviders(this ILoggingBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            for (int i = builder.Services.Count - 1; i >= 0; i--)
                if (builder.Services[i].ServiceType == typeof(ILoggerProvider)) builder.Services.RemoveAt(i);
            return builder;
        }

        public static ILoggingBuilder AddFilter(this ILoggingBuilder builder, string? category, LogLevel level) =>
            Add(builder, new LoggerFilterRule(null, category, level, null));

        public static ILoggingBuilder AddFilter(this ILoggingBuilder builder, Func<LogLevel, bool> levelFilter) =>
            Add(builder, new LoggerFilterRule(null, null, null, (_, _, level) => levelFilter(level)));

        public static ILoggingBuilder AddFilter(this ILoggingBuilder builder, Func<string?, LogLevel, bool> categoryLevelFilter) =>
            Add(builder, new LoggerFilterRule(null, null, null, (_, category, level) => categoryLevelFilter(category, level)));

        public static ILoggingBuilder AddFilter(this ILoggingBuilder builder, Func<string?, string?, LogLevel, bool> filter) =>
            Add(builder, new LoggerFilterRule(null, null, null, filter));

        public static ILoggingBuilder AddFilter(this ILoggingBuilder builder, string? category, Func<LogLevel, bool> levelFilter) =>
            Add(builder, new LoggerFilterRule(null, category, null, (_, _, level) => levelFilter(level)));

        /// <summary>For one provider only: AddFilter&lt;ConsoleLoggerProvider&gt;("Shop", LogLevel.Debug).</summary>
        public static ILoggingBuilder AddFilter<T>(this ILoggingBuilder builder, string? category, LogLevel level)
            where T : ILoggerProvider =>
            Add(builder, new LoggerFilterRule(null, category, level, null) { ProviderType = typeof(T) });

        public static ILoggingBuilder AddFilter<T>(this ILoggingBuilder builder, string? category, Func<LogLevel, bool> levelFilter)
            where T : ILoggerProvider =>
            Add(builder, new LoggerFilterRule(null, category, null, (_, _, level) => levelFilter(level)) { ProviderType = typeof(T) });

        /// <summary>
        /// The levels of a section such as config.GetSection("Logging"): its LogLevel, and the
        /// LogLevel and formatter of its Console. It is read once: later changes don't count.
        /// </summary>
        public static ILoggingBuilder AddConfiguration(this ILoggingBuilder builder, IConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configuration);
            LoggingSettings settings = LoggingSettings.Of(builder.Services);
            settings.Configurations.Add(configuration);
            foreach (IConfigurationSection section in configuration.GetChildren())
            {
                if (section.Key.Equals("LogLevel", StringComparison.OrdinalIgnoreCase)) AddLevels(settings, section, null);
                else AddLevels(settings, section.GetSection("LogLevel"), section.Key);
            }
            return builder;
        }

        static void AddLevels(LoggingSettings settings, IConfigurationSection levels, string? provider)
        {
            foreach (IConfigurationSection level in levels.GetChildren())
            {
                if (string.IsNullOrEmpty(level.Value)) continue;
                settings.Filters.Rules.Add(new LoggerFilterRule(provider,
                    level.Key.Equals("Default", StringComparison.OrdinalIgnoreCase) ? null : level.Key, ParseLevel(level.Value), null));
            }
        }

        internal static LogLevel ParseLevel(string text) => Enum.TryParse(text, true, out LogLevel level) ? level
            : throw new InvalidOperationException("Configuration value '" + text + "' is not supported.");
    }

    public static class ConsoleLoggerExtensions
    {
        static ILoggingBuilder Add(ILoggingBuilder builder, Action<ConsoleSettings>? configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            LoggingSettings settings = LoggingSettings.Of(builder.Services);
            if (configure != null) settings.Console.Add(configure);
            for (int i = 0; i < builder.Services.Count; i++)
                if (builder.Services[i] is ConsoleDescriptor) return builder;
            builder.Services.Add(new ConsoleDescriptor(settings));
            return builder;
        }

        // One console, however often it is added.
        sealed class ConsoleDescriptor(LoggingSettings settings) : ServiceDescriptor(typeof(ILoggerProvider),
            _ => new ConsoleLoggerProvider(ConsoleSettings.From(settings)), ServiceLifetime.Singleton);

        /// <summary>Text on standard output: a line with the level and category, then the message.</summary>
        public static ILoggingBuilder AddConsole(this ILoggingBuilder builder) => Add(builder, null);

        public static ILoggingBuilder AddConsole(this ILoggingBuilder builder, Action<ConsoleLoggerOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(configure);
            return Add(builder, all => configure(all.Logger));
        }

        public static ILoggingBuilder AddSimpleConsole(this ILoggingBuilder builder) =>
            Add(builder, all => all.Logger.FormatterName = ConsoleFormatterNames.Simple);

        public static ILoggingBuilder AddSimpleConsole(this ILoggingBuilder builder, Action<SimpleConsoleFormatterOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(configure);
            return Add(builder, all =>
            {
                all.Logger.FormatterName = ConsoleFormatterNames.Simple;
                configure(all.Simple);
            });
        }

        /// <summary>One JSON object a line, for a program that collects logs.</summary>
        public static ILoggingBuilder AddJsonConsole(this ILoggingBuilder builder) =>
            Add(builder, all => all.Logger.FormatterName = ConsoleFormatterNames.Json);

        public static ILoggingBuilder AddJsonConsole(this ILoggingBuilder builder, Action<JsonConsoleFormatterOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(configure);
            return Add(builder, all =>
            {
                all.Logger.FormatterName = ConsoleFormatterNames.Json;
                configure(all.Json);
            });
        }
    }
}

namespace Microsoft.Extensions.DependencyInjection
{
    public static class LoggingServiceCollectionExtensions
    {
        /// <summary>ILoggerFactory and ILogger&lt;T&gt; for every class that asks.</summary>
        public static IServiceCollection AddLogging(this IServiceCollection services) => AddLogging(services, _ => { });

        public static IServiceCollection AddLogging(this IServiceCollection services, Action<ILoggingBuilder> configure)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(configure);
            bool factory = false, loggers = false, settings = false;
            for (int i = 0; i < services.Count; i++)
            {
                factory |= services[i].ServiceType == typeof(ILoggerFactory);
                loggers |= services[i].ServiceType == typeof(ILogger<>);
                settings |= services[i].ImplementationInstance is LoggingSettings;
            }
            if (!settings) services.AddSingleton<LoggingSettings>(new LoggingSettings());
            if (!factory)
                services.AddSingleton<ILoggerFactory>(static provider => new LoggerFactory(
                    provider.GetServices<ILoggerProvider>(), provider.GetRequiredService<LoggingSettings>().Filters));
            if (!loggers) services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
            configure(new LoggingBuilder(services));
            return services;
        }
    }
}

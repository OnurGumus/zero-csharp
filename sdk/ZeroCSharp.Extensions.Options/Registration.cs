// The registration calls: services.Configure<Mail>(...) and AddOptions<Mail>().
using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class OptionsServiceCollectionExtensions
    {
        /// <summary>IOptions&lt;T&gt; and the like for every class that asks. The other calls here do it too.</summary>
        public static IServiceCollection AddOptions(this IServiceCollection services)
        {
            ArgumentNullException.ThrowIfNull(services);
            services.TryAddSingleton(typeof(IOptions<>), typeof(UnnamedOptions<>));
            services.TryAddScoped(typeof(IOptionsSnapshot<>), typeof(ScopeOptions<>));
            services.TryAddSingleton(typeof(IOptionsMonitor<>), typeof(ProviderOptions<>));
            services.TryAddTransient(typeof(IOptionsFactory<>), typeof(OptionsFactory<>));
            return services;
        }

        public static IServiceCollection Configure<TOptions>(this IServiceCollection services, Action<TOptions> configureOptions)
            where TOptions : class => Configure(services, Options.Options.DefaultName, configureOptions);

        /// <summary>For the options of one name, or of every name if it is null.</summary>
        public static IServiceCollection Configure<TOptions>(this IServiceCollection services, string? name,
            Action<TOptions> configureOptions) where TOptions : class
        {
            ArgumentNullException.ThrowIfNull(configureOptions);
            return AddOptions(services).AddSingleton<IConfigureOptions<TOptions>>(
                new ConfigureNamedOptions<TOptions>(name, configureOptions));
        }

        public static IServiceCollection ConfigureAll<TOptions>(this IServiceCollection services, Action<TOptions> configureOptions)
            where TOptions : class => Configure(services, null, configureOptions);

        /// <summary>Runs after every Configure.</summary>
        public static IServiceCollection PostConfigure<TOptions>(this IServiceCollection services, Action<TOptions> configureOptions)
            where TOptions : class => PostConfigure(services, Options.Options.DefaultName, configureOptions);

        public static IServiceCollection PostConfigure<TOptions>(this IServiceCollection services, string? name,
            Action<TOptions> configureOptions) where TOptions : class
        {
            ArgumentNullException.ThrowIfNull(configureOptions);
            return AddOptions(services).AddSingleton<IPostConfigureOptions<TOptions>>(
                new PostConfigureOptions<TOptions>(name, configureOptions));
        }

        public static IServiceCollection PostConfigureAll<TOptions>(this IServiceCollection services, Action<TOptions> configureOptions)
            where TOptions : class => PostConfigure(services, null, configureOptions);

        public static OptionsBuilder<TOptions> AddOptions<TOptions>(this IServiceCollection services) where TOptions : class =>
            AddOptions<TOptions>(services, Options.Options.DefaultName);

        public static OptionsBuilder<TOptions> AddOptions<TOptions>(this IServiceCollection services, string? name)
            where TOptions : class => new(AddOptions(services), name);
    }

    public static class OptionsConfigurationServiceCollectionExtensions
    {
        /// <summary>Fills the options from a section, such as config.GetSection("Mail").</summary>
        public static IServiceCollection Configure<TOptions>(this IServiceCollection services, IConfiguration config)
            where TOptions : class => Configure<TOptions>(services, Options.Options.DefaultName, config);

        public static IServiceCollection Configure<TOptions>(this IServiceCollection services, string? name, IConfiguration config)
            where TOptions : class => Configure<TOptions>(services, name, config, null);

        public static IServiceCollection Configure<TOptions>(this IServiceCollection services, IConfiguration config,
            Action<BinderOptions>? configureBinder) where TOptions : class =>
            Configure<TOptions>(services, Options.Options.DefaultName, config, configureBinder);

        public static IServiceCollection Configure<TOptions>(this IServiceCollection services, string? name, IConfiguration config,
            Action<BinderOptions>? configureBinder) where TOptions : class
        {
            ArgumentNullException.ThrowIfNull(config);
            return services.Configure<TOptions>(name, options => config.Bind(options, configureBinder));
        }
    }

    public static class OptionsBuilderConfigurationExtensions
    {
        public static OptionsBuilder<TOptions> Bind<TOptions>(this OptionsBuilder<TOptions> optionsBuilder, IConfiguration config)
            where TOptions : class => Bind(optionsBuilder, config, null);

        public static OptionsBuilder<TOptions> Bind<TOptions>(this OptionsBuilder<TOptions> optionsBuilder, IConfiguration config,
            Action<BinderOptions>? configureBinder) where TOptions : class
        {
            ArgumentNullException.ThrowIfNull(optionsBuilder);
            optionsBuilder.Services.Configure<TOptions>(optionsBuilder.Name, config, configureBinder);
            return optionsBuilder;
        }

        /// <summary>Fills the options from a section of the IConfiguration in the container.</summary>
        public static OptionsBuilder<TOptions> BindConfiguration<TOptions>(this OptionsBuilder<TOptions> optionsBuilder,
            string configSectionPath, Action<BinderOptions>? configureBinder = null) where TOptions : class
        {
            ArgumentNullException.ThrowIfNull(optionsBuilder);
            ArgumentNullException.ThrowIfNull(configSectionPath);
            return optionsBuilder.Configure<IConfiguration>((options, config) =>
                (configSectionPath.Length == 0 ? config : config.GetSection(configSectionPath)).Bind(options, configureBinder));
        }
    }
}

namespace Microsoft.Extensions.Options
{
    /// <summary>The steps for one options class and name, one call after another.</summary>
    public class OptionsBuilder<TOptions> where TOptions : class
    {
        const string Failure = "A validation error has occurred.";

        public string Name { get; }
        public IServiceCollection Services { get; }

        public OptionsBuilder(IServiceCollection services, string? name)
        {
            ArgumentNullException.ThrowIfNull(services);
            Services = services;
            Name = name ?? Options.DefaultName;
        }

        public virtual OptionsBuilder<TOptions> Configure(Action<TOptions> configureOptions)
        {
            Services.Configure(Name, configureOptions);
            return this;
        }

        public virtual OptionsBuilder<TOptions> PostConfigure(Action<TOptions> configureOptions)
        {
            Services.PostConfigure(Name, configureOptions);
            return this;
        }

        public virtual OptionsBuilder<TOptions> Validate(Func<TOptions, bool> validation) => Validate(validation, Failure);

        public virtual OptionsBuilder<TOptions> Validate(Func<TOptions, bool> validation, string failureMessage)
        {
            ArgumentNullException.ThrowIfNull(validation);
            Services.AddSingleton<IValidateOptions<TOptions>>(new ValidateOptions<TOptions>(Name, validation, failureMessage));
            return this;
        }

        // With services: each step keeps its dependencies for every call.
        // (.NET's are virtual. A generic virtual method can't be compiled here.)

        public OptionsBuilder<TOptions> Configure<TDep>(Action<TOptions, TDep> configureOptions)
            where TDep : class
        {
            ArgumentNullException.ThrowIfNull(configureOptions);
            string name = Name;
            Services.AddTransient<IConfigureOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep>();
                return new ConfigureNamedOptions<TOptions>(name,
                    options => configureOptions(options, dep1));
            });
            return this;
        }

        public OptionsBuilder<TOptions> PostConfigure<TDep>(Action<TOptions, TDep> configureOptions)
            where TDep : class
        {
            ArgumentNullException.ThrowIfNull(configureOptions);
            string name = Name;
            Services.AddTransient<IPostConfigureOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep>();
                return new PostConfigureOptions<TOptions>(name,
                    options => configureOptions(options, dep1));
            });
            return this;
        }

        public OptionsBuilder<TOptions> Validate<TDep>(Func<TOptions, TDep, bool> validation, string failureMessage = Failure)
            where TDep : notnull
        {
            ArgumentNullException.ThrowIfNull(validation);
            string name = Name;
            Services.AddTransient<IValidateOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep>();
                return new ValidateOptions<TOptions>(name,
                    options => validation(options, dep1), failureMessage);
            });
            return this;
        }

        public OptionsBuilder<TOptions> Configure<TDep1, TDep2>(Action<TOptions, TDep1, TDep2> configureOptions)
            where TDep1 : class where TDep2 : class
        {
            ArgumentNullException.ThrowIfNull(configureOptions);
            string name = Name;
            Services.AddTransient<IConfigureOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep1>();
                var dep2 = provider.GetRequiredService<TDep2>();
                return new ConfigureNamedOptions<TOptions>(name,
                    options => configureOptions(options, dep1, dep2));
            });
            return this;
        }

        public OptionsBuilder<TOptions> PostConfigure<TDep1, TDep2>(Action<TOptions, TDep1, TDep2> configureOptions)
            where TDep1 : class where TDep2 : class
        {
            ArgumentNullException.ThrowIfNull(configureOptions);
            string name = Name;
            Services.AddTransient<IPostConfigureOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep1>();
                var dep2 = provider.GetRequiredService<TDep2>();
                return new PostConfigureOptions<TOptions>(name,
                    options => configureOptions(options, dep1, dep2));
            });
            return this;
        }

        public OptionsBuilder<TOptions> Validate<TDep1, TDep2>(Func<TOptions, TDep1, TDep2, bool> validation, string failureMessage = Failure)
            where TDep1 : notnull where TDep2 : notnull
        {
            ArgumentNullException.ThrowIfNull(validation);
            string name = Name;
            Services.AddTransient<IValidateOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep1>();
                var dep2 = provider.GetRequiredService<TDep2>();
                return new ValidateOptions<TOptions>(name,
                    options => validation(options, dep1, dep2), failureMessage);
            });
            return this;
        }

        public OptionsBuilder<TOptions> Configure<TDep1, TDep2, TDep3>(Action<TOptions, TDep1, TDep2, TDep3> configureOptions)
            where TDep1 : class where TDep2 : class where TDep3 : class
        {
            ArgumentNullException.ThrowIfNull(configureOptions);
            string name = Name;
            Services.AddTransient<IConfigureOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep1>();
                var dep2 = provider.GetRequiredService<TDep2>();
                var dep3 = provider.GetRequiredService<TDep3>();
                return new ConfigureNamedOptions<TOptions>(name,
                    options => configureOptions(options, dep1, dep2, dep3));
            });
            return this;
        }

        public OptionsBuilder<TOptions> PostConfigure<TDep1, TDep2, TDep3>(Action<TOptions, TDep1, TDep2, TDep3> configureOptions)
            where TDep1 : class where TDep2 : class where TDep3 : class
        {
            ArgumentNullException.ThrowIfNull(configureOptions);
            string name = Name;
            Services.AddTransient<IPostConfigureOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep1>();
                var dep2 = provider.GetRequiredService<TDep2>();
                var dep3 = provider.GetRequiredService<TDep3>();
                return new PostConfigureOptions<TOptions>(name,
                    options => configureOptions(options, dep1, dep2, dep3));
            });
            return this;
        }

        public OptionsBuilder<TOptions> Validate<TDep1, TDep2, TDep3>(Func<TOptions, TDep1, TDep2, TDep3, bool> validation, string failureMessage = Failure)
            where TDep1 : notnull where TDep2 : notnull where TDep3 : notnull
        {
            ArgumentNullException.ThrowIfNull(validation);
            string name = Name;
            Services.AddTransient<IValidateOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep1>();
                var dep2 = provider.GetRequiredService<TDep2>();
                var dep3 = provider.GetRequiredService<TDep3>();
                return new ValidateOptions<TOptions>(name,
                    options => validation(options, dep1, dep2, dep3), failureMessage);
            });
            return this;
        }

        public OptionsBuilder<TOptions> Configure<TDep1, TDep2, TDep3, TDep4>(Action<TOptions, TDep1, TDep2, TDep3, TDep4> configureOptions)
            where TDep1 : class where TDep2 : class where TDep3 : class where TDep4 : class
        {
            ArgumentNullException.ThrowIfNull(configureOptions);
            string name = Name;
            Services.AddTransient<IConfigureOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep1>();
                var dep2 = provider.GetRequiredService<TDep2>();
                var dep3 = provider.GetRequiredService<TDep3>();
                var dep4 = provider.GetRequiredService<TDep4>();
                return new ConfigureNamedOptions<TOptions>(name,
                    options => configureOptions(options, dep1, dep2, dep3, dep4));
            });
            return this;
        }

        public OptionsBuilder<TOptions> PostConfigure<TDep1, TDep2, TDep3, TDep4>(Action<TOptions, TDep1, TDep2, TDep3, TDep4> configureOptions)
            where TDep1 : class where TDep2 : class where TDep3 : class where TDep4 : class
        {
            ArgumentNullException.ThrowIfNull(configureOptions);
            string name = Name;
            Services.AddTransient<IPostConfigureOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep1>();
                var dep2 = provider.GetRequiredService<TDep2>();
                var dep3 = provider.GetRequiredService<TDep3>();
                var dep4 = provider.GetRequiredService<TDep4>();
                return new PostConfigureOptions<TOptions>(name,
                    options => configureOptions(options, dep1, dep2, dep3, dep4));
            });
            return this;
        }

        public OptionsBuilder<TOptions> Validate<TDep1, TDep2, TDep3, TDep4>(Func<TOptions, TDep1, TDep2, TDep3, TDep4, bool> validation, string failureMessage = Failure)
            where TDep1 : notnull where TDep2 : notnull where TDep3 : notnull where TDep4 : notnull
        {
            ArgumentNullException.ThrowIfNull(validation);
            string name = Name;
            Services.AddTransient<IValidateOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep1>();
                var dep2 = provider.GetRequiredService<TDep2>();
                var dep3 = provider.GetRequiredService<TDep3>();
                var dep4 = provider.GetRequiredService<TDep4>();
                return new ValidateOptions<TOptions>(name,
                    options => validation(options, dep1, dep2, dep3, dep4), failureMessage);
            });
            return this;
        }

        public OptionsBuilder<TOptions> Configure<TDep1, TDep2, TDep3, TDep4, TDep5>(Action<TOptions, TDep1, TDep2, TDep3, TDep4, TDep5> configureOptions)
            where TDep1 : class where TDep2 : class where TDep3 : class where TDep4 : class where TDep5 : class
        {
            ArgumentNullException.ThrowIfNull(configureOptions);
            string name = Name;
            Services.AddTransient<IConfigureOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep1>();
                var dep2 = provider.GetRequiredService<TDep2>();
                var dep3 = provider.GetRequiredService<TDep3>();
                var dep4 = provider.GetRequiredService<TDep4>();
                var dep5 = provider.GetRequiredService<TDep5>();
                return new ConfigureNamedOptions<TOptions>(name,
                    options => configureOptions(options, dep1, dep2, dep3, dep4, dep5));
            });
            return this;
        }

        public OptionsBuilder<TOptions> PostConfigure<TDep1, TDep2, TDep3, TDep4, TDep5>(Action<TOptions, TDep1, TDep2, TDep3, TDep4, TDep5> configureOptions)
            where TDep1 : class where TDep2 : class where TDep3 : class where TDep4 : class where TDep5 : class
        {
            ArgumentNullException.ThrowIfNull(configureOptions);
            string name = Name;
            Services.AddTransient<IPostConfigureOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep1>();
                var dep2 = provider.GetRequiredService<TDep2>();
                var dep3 = provider.GetRequiredService<TDep3>();
                var dep4 = provider.GetRequiredService<TDep4>();
                var dep5 = provider.GetRequiredService<TDep5>();
                return new PostConfigureOptions<TOptions>(name,
                    options => configureOptions(options, dep1, dep2, dep3, dep4, dep5));
            });
            return this;
        }

        public OptionsBuilder<TOptions> Validate<TDep1, TDep2, TDep3, TDep4, TDep5>(Func<TOptions, TDep1, TDep2, TDep3, TDep4, TDep5, bool> validation, string failureMessage = Failure)
            where TDep1 : notnull where TDep2 : notnull where TDep3 : notnull where TDep4 : notnull where TDep5 : notnull
        {
            ArgumentNullException.ThrowIfNull(validation);
            string name = Name;
            Services.AddTransient<IValidateOptions<TOptions>>(provider =>
            {
                var dep1 = provider.GetRequiredService<TDep1>();
                var dep2 = provider.GetRequiredService<TDep2>();
                var dep3 = provider.GetRequiredService<TDep3>();
                var dep4 = provider.GetRequiredService<TDep4>();
                var dep5 = provider.GetRequiredService<TDep5>();
                return new ValidateOptions<TOptions>(name,
                    options => validation(options, dep1, dep2, dep3, dep4, dep5), failureMessage);
            });
            return this;
        }
    }
}

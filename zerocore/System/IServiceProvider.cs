#nullable enable annotations
namespace System
{
    /// <summary>Finds a service by its type (ZeroCSharp.DependencyInjection has one).</summary>
    public interface IServiceProvider
    {
        /// <summary>The service, or null if there is none of that type.</summary>
        object? GetService(Type serviceType);
    }
}

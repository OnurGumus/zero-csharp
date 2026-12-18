using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Microsoft.AspNetCore.Http
{
    public delegate Task RequestDelegate(HttpContext context);

    // Let optional middleware construct its own adapters and metadata in
    // the owner's allocator without exposing zerocore's CollectionHome.
    internal ref struct RegistrationScope
    {
        CollectionHome.Scope _scope;
        internal RegistrationScope(CollectionHome home) => _scope = home.Enter();
        internal bool Changed => _scope.Changed;
        public void Dispose() => _scope.Dispose();
    }

    public sealed class Endpoint : IHasCollectionHome
    {
        CollectionHome _home = CollectionHome.Here();
        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
        EndpointMetadataCollection _metadata;
        internal RegistrationScope EnterHome() => new(_home);
        internal bool RequiresAuthorization;
        internal EndpointMetadataCollection ExistingMetadata => _metadata;
        internal readonly Func<HttpContext, IResult> Handler;
        internal Endpoint(Func<HttpContext, IResult> handler) => Handler = handler;
        public EndpointMetadataCollection Metadata
        {
            get
            {
                if (_metadata != null) return _metadata;
                using var home = _home.Enter();
                return _metadata = new EndpointMetadataCollection();
            }
        }
    }

    public sealed class EndpointMetadataCollection
    {
        readonly List<object> _items = new();
        internal void Add(object item) => _items.Add(item);

        internal List<object> Items => _items;

        public T GetMetadata<T>() where T : class
        {
            for (int i = _items.Count - 1; i >= 0; i--)
                if (_items[i] is T match) return match;
            return null;
        }
    }
}

namespace Microsoft.AspNetCore.Builder
{
    using Microsoft.AspNetCore.Http;

    public sealed class RouteHandlerBuilder
    {
        readonly Endpoint _endpoint;
        readonly Action _configuring;

        internal RouteHandlerBuilder(Endpoint endpoint, Action configuring)
        {
            _endpoint = endpoint;
            _configuring = configuring;
        }

        internal Endpoint Endpoint => _endpoint;

        public RouteHandlerBuilder WithMetadata(params object[] items)
        {
            _configuring();
            ArgumentNullException.ThrowIfNull(items);
            foreach (var item in items) _endpoint.Metadata.Add(item);
            return this;
        }
    }
}

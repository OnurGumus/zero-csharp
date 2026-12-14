using System.Data;
using System.Diagnostics.Contracts;

namespace Microsoft.Data.Sqlite;

internal static class SqliteIsolation
{
    // Default/private cache. Dirty reads require a shared cache and a
    // deferred transaction. This provider offers neither.
    internal static IsolationLevel Effective(IsolationLevel level)
    {
        Contract.Ensures(Contract.Result<IsolationLevel>() ==
            ((level == IsolationLevel.Unspecified || level == IsolationLevel.ReadUncommitted ||
             level == IsolationLevel.ReadCommitted || level == IsolationLevel.RepeatableRead ||
             level == IsolationLevel.Serializable) ? IsolationLevel.Serializable : IsolationLevel.Chaos));
        return level switch
        {
            IsolationLevel.Unspecified or IsolationLevel.ReadUncommitted or
            IsolationLevel.ReadCommitted or IsolationLevel.RepeatableRead or
            IsolationLevel.Serializable => IsolationLevel.Serializable,
            _ => IsolationLevel.Chaos
        };
    }
}

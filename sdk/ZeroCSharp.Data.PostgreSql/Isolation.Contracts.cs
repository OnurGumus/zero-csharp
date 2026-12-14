using System.Data;
using System.Diagnostics.Contracts;

namespace Npgsql;

internal static class PgIsolation
{
    internal static IsolationLevel Effective(IsolationLevel level)
    {
        Contract.Ensures(Contract.Result<IsolationLevel>() ==
            (level == IsolationLevel.Unspecified ? IsolationLevel.ReadCommitted :
            level == IsolationLevel.ReadUncommitted || level == IsolationLevel.ReadCommitted ||
            level == IsolationLevel.RepeatableRead || level == IsolationLevel.Serializable ||
            level == IsolationLevel.Snapshot ? level : IsolationLevel.Chaos));
        return level switch
        {
            IsolationLevel.Unspecified => IsolationLevel.ReadCommitted,
            IsolationLevel.ReadUncommitted or IsolationLevel.ReadCommitted or
            IsolationLevel.RepeatableRead or IsolationLevel.Serializable or
            IsolationLevel.Snapshot => level,
            _ => IsolationLevel.Chaos
        };
    }
}

#nullable enable annotations
using System;
using System.Text;
using System.Threading.Tasks;

namespace System
{
    public sealed class DBNull
    {
        public static readonly DBNull Value = new();
        private DBNull() { }
        public override string ToString() => "";
    }
}

namespace System.Data
{
    public enum ConnectionState { Closed = 0, Open = 1, Connecting = 2 }
}

namespace System.Data.Common
{
    public class DbException : System.Runtime.InteropServices.ExternalException
    {
        public DbException(string message) : base(message) { }
    }

    public abstract class DbConnection : IDisposable
    {
        Catch.Deferred _cleanup;
        bool _busy;
        internal DbTransaction? Active;
        internal DbDataReader? Reader;
        public ConnectionState State { get; private set; }
        public string ConnectionString { get; }

        protected DbConnection(string connectionString)
        {
            ConnectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
        }

        protected abstract void OpenCore();
        protected abstract void CloseCore();
        protected abstract DbCommand CreateDbCommand();
        public DbCommand CreateCommand() => CreateDbCommand();
        protected abstract IsolationLevel Normalize(IsolationLevel requested);
        protected abstract string BeginSql(IsolationLevel level);
        protected virtual bool RequireTransaction => true;

        void StartOpen()
        {
            if (State != ConnectionState.Closed)
                throw new InvalidOperationException("Connection already open.");
            Catch.TryDefer(Close, out _cleanup);
            State = ConnectionState.Connecting;
        }

        void FinishOpen()
        {
            Exception? failure = Catch.Run(OpenCore);
            if (failure != null)
            {
                CloseCore();
                State = ConnectionState.Closed;
                _cleanup.Cancel();
                throw failure;
            }
            State = ConnectionState.Open;
        }

        public void Open()
        {
            StartOpen();
            FinishOpen();
        }

        public Task OpenAsync()
        {
            // The caller owns cleanup even after the worker returns successfully.
            StartOpen();
            return Task.Run(FinishOpen);
        }

        internal void CheckIdle()
        {
            if (State != ConnectionState.Open || _busy || Reader != null)
                throw new InvalidOperationException("An open, idle connection is required.");
        }

        internal void Enter(DbTransaction? transaction)
        {
            CheckIdle();
            if (transaction != Active && (transaction != null || RequireTransaction))
                throw new InvalidOperationException("Command must use the current transaction.");
            _busy = true;
        }

        internal void Leave() => _busy = false;

        // An engine may roll back implicitly (for example SQLite's
        // INSERT OR ROLLBACK or a failed PostgreSQL deferred constraint).
        protected void TransactionEnded() => Active?.Detach();

        protected void BreakConnection()
        {
            _busy = false;
            Close();
        }

        public DbTransaction BeginTransaction() => BeginTransaction(IsolationLevel.Unspecified);

        public DbTransaction BeginTransaction(IsolationLevel isolationLevel)
        {
            var transaction = StartTransaction(isolationLevel);
            return transaction.Begin();
        }

        public ValueTask<DbTransaction> BeginTransactionAsync() =>
            BeginTransactionAsync(IsolationLevel.Unspecified);

        public ValueTask<DbTransaction> BeginTransactionAsync(IsolationLevel isolationLevel)
        {
            var transaction = StartTransaction(isolationLevel);
            return new ValueTask<DbTransaction>(Task.Run(transaction.Begin));
        }

        DbTransaction StartTransaction(IsolationLevel isolationLevel)
        {
            CheckIdle();
            if (Active != null) throw new InvalidOperationException("Transaction already active.");
            IsolationLevel level = Normalize(isolationLevel);
            return new DbTransaction(this, level, BeginSql(level));
        }

        internal void Control(string sql)
        {
            using DbCommand command = CreateCommand();
            command.Transaction = Active;
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        public void Close()
        {
            if (State == ConnectionState.Closed) return;
            if (_busy || State == ConnectionState.Connecting)
                throw new InvalidOperationException("Connection busy.");
            Exception? error = Reader == null ? null : Catch.Run(Reader.Dispose);
            Active?.Detach();
            CloseCore();
            State = ConnectionState.Closed;
            _cleanup.Cancel();
            if (error != null) throw error;
        }

        public void Dispose() => Close();

        // The caller pins the returned buffer for the native call. Text
        // parameters with explicit lengths can opt in to embedded NULs.
        protected internal static byte[] Utf8(string text, bool allowNul = false)
        {
            ArgumentNullException.ThrowIfNull(text);
            if (!allowNul && text.IndexOf('\0') >= 0)
                throw new ArgumentException("Embedded NUL in a native string.");
            int size = DatabaseBounds.BufferSize(Encoding.UTF8.GetByteCount(text));
            if (size < 0) throw new ArgumentOutOfRangeException(nameof(text));
            byte[] buffer = new byte[size];
            Encoding.UTF8.GetBytes(text.AsSpan(), buffer.AsSpan());
            return buffer;
        }
    }

    public sealed class DbTransaction : IDisposable
    {
        Catch.Deferred _cleanup;
        public DbConnection? Connection { get; private set; }
        public IsolationLevel IsolationLevel { get; }

        readonly string _begin;

        internal DbTransaction(DbConnection connection, IsolationLevel level, string begin)
        {
            _begin = begin;
            Connection = connection;
            IsolationLevel = level;
            Catch.TryDefer(Dispose, out _cleanup);
        }

        internal DbTransaction Begin()
        {
            Exception? error = Catch.Run(Start);
            if (error != null)
            {
                _cleanup.Cancel();
                throw error;
            }
            return this;
        }

        void Start()
        {
            if (Connection!.Active != null)
                throw new InvalidOperationException("Transaction already active.");
            Connection.Control(_begin);
            Connection.Active = this;
        }

        internal void Detach()
        {
            _cleanup.Cancel();
            Connection!.Active = null;
            Connection = null;
        }

        void Finish(string sql)
        {
            if (Connection == null || Connection.Active != this)
                throw new InvalidOperationException("Transaction completed.");
            Connection.Control(sql);
            Detach();
        }

        public void Commit() => Finish("COMMIT");
        public void Rollback() => Finish("ROLLBACK");
        public Task CommitAsync() => Task.Run(Commit);
        public Task RollbackAsync() => Task.Run(Rollback);
        public void Dispose()
        {
            if (Connection == null || Connection.Active != this) return;
            var error = Catch.Run(Rollback);
            if (error == null) return;

            // Disposal is the last chance to remove the connection's
            // reference before a recovery scope reclaims this transaction.
            // The provider may already have detached it on an engine error.
            if (Connection is { } db)
            {
                Detach();
                Catch.Run(db.Close);
            }
            throw error;
        }
    }
}

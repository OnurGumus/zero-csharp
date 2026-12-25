using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string DataPackage = "ZeroCSharp.Data";
    const string SqlitePackage = DataPackage + ".Sqlite";
    const string PgPackage = DataPackage + ".PostgreSql";
    const string Sqlite = "Microsoft.Data.Sqlite.Sqlite";
    const string Postgres = "Npgsql.Npgsql";
    const string Command = "System.Data.Common.DbCommand";
    const string Transaction = "System.Data.Common.DbTransaction";
    const string DataReader = "System.Data.Common.DbDataReader";
    const string Parameter = "System.Data.Common.DbParameter";
    const string Parameters = Parameter + "Collection";
    const string DbScalar = $"System.Object {Command}::ExecuteScalar()";

    // These summaries describe the synchronous implementations shipped
    // with this SDK. Bind them to all three staged assemblies at pack time.
    static void DatabaseContracts(string[] files, List<string> signatures)
    {
        foreach (var (file, package, prefix) in new[] {
            (files[0], DataPackage, ""), (files[1], SqlitePackage, Sqlite), (files[2], PgPackage, Postgres) })
        {
            using var module = ModuleDefinition.ReadModule(file);
            if (module.Assembly.Name.Name != package)
                throw new ToolFailure("temporary-contracts", $"Expected {package} in '{file}'.");
            if (prefix != "")
            {
                var connection = module.GetType(prefix + "Connection");
                var factory = connection?.Methods.SingleOrDefault(m => m.Name == "CreateCommand");
                if (connection?.IsSealed != true || module.GetType(prefix + "Command")?.IsSealed != true ||
                    module.GetType(prefix + "DataReader")?.IsSealed != true ||
                    factory?.Body?.Instructions is not [{ OpCode.Code: Code.Ldarg_0 },
                        { OpCode.Code: Code.Newobj, Operand: MethodReference ctor }, { OpCode.Code: Code.Ret }] ||
                    ctor.DeclaringType.FullName != prefix + "Command")
                    throw new ToolFailure("temporary-contracts", $"Cannot verify {prefix}Connection.CreateCommand.");
            }
            CheckDatabaseStores(module, prefix);
            signatures.Add(package + " " + Fingerprint(file));
        }
    }

    // The packed library must detach on the error path while Connection is
    // still set. A provider can also detach during rollback, in which case
    // Dispose goes straight to the throw. Check the actual branch targets.
    static bool ClearsActiveTransaction(ModuleDefinition module)
    {
        const string connection = "System.Data.Common.DbConnection";
        const string active = $"{Transaction} {connection}::Active";
        const string action = "System.Void System.Action::.ctor(System.Object,System.IntPtr)";
        var transaction = module.GetType(Transaction);
        var dispose = transaction?.Methods.SingleOrDefault(m => m.FullName == $"System.Void {Transaction}::Dispose()");
        if (transaction?.IsSealed != true || dispose is not { HasBody: true, Body.HasExceptionHandlers: false } ||
            dispose.Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Call, Operand: MethodDefinition get },
                { OpCode.Code: Code.Brfalse_S or Code.Brfalse, Operand: Op missing },
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Call } readActive,
                { OpCode.Code: Code.Ldfld, Operand: FieldDefinition { FullName: active } },
                { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Beq_S or Code.Beq, Operand: Op attached },
                { OpCode.Code: Code.Ret } inactive,
                { OpCode.Code: Code.Ldarg_0 } rollback,
                { OpCode.Code: Code.Ldftn, Operand: MethodDefinition { FullName: $"System.Void {Transaction}::Rollback()" } },
                { OpCode.Code: Code.Newobj, Operand: MethodReference { FullName: action } },
                { OpCode.Code: Code.Call, Operand: MethodReference { FullName: CatchAction, DeclaringType.Scope.Name: "BflatLib" } },
                { OpCode.Code: Code.Stloc_0 }, { OpCode.Code: Code.Ldloc_0 },
                { OpCode.Code: Code.Brtrue_S or Code.Brtrue, Operand: Op failed },
                { OpCode.Code: Code.Ret },
                { OpCode.Code: Code.Ldarg_0 } onError, { OpCode.Code: Code.Call } reread,
                { OpCode.Code: Code.Stloc_1 }, { OpCode.Code: Code.Ldloc_1 },
                { OpCode.Code: Code.Brfalse_S or Code.Brfalse, Operand: Op detached },
                { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Call, Operand: MethodDefinition detach },
                { OpCode.Code: Code.Ldloc_1 },
                { OpCode.Code: Code.Ldftn, Operand: MethodDefinition { FullName: $"System.Void {connection}::Close()" } },
                { OpCode.Code: Code.Newobj, Operand: MethodReference { FullName: action } },
                { OpCode.Code: Code.Call, Operand: MethodReference { FullName: CatchAction, DeclaringType.Scope.Name: "BflatLib" } },
                { OpCode.Code: Code.Pop }, { OpCode.Code: Code.Ldloc_0 } rethrow, { OpCode.Code: Code.Throw }
            ] || missing != inactive || attached != rollback || failed != onError || detached != rethrow ||
            readActive.Operand != get || reread.Operand != get)
            return false;

        // Detach must clear Active on the same connection tested above before
        // it drops its own link. No early return or alternate receiver.
        return get.FullName == $"{connection} {Transaction}::get_Connection()" &&
            get is { HasBody: true, Body.HasExceptionHandlers: false } &&
            get.Body.Instructions is [
                { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Ldfld, Operand: FieldDefinition { FullName: $"{connection} {Transaction}::<Connection>k__BackingField" } },
                { OpCode.Code: Code.Ret }] &&
            detach.FullName == $"System.Void {Transaction}::Detach()" &&
            detach is { HasBody: true, Body.HasExceptionHandlers: false } &&
            detach.Body.Instructions is [
                { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Ldflda, Operand: FieldDefinition { FullName: $"Catch/Deferred {Transaction}::_cleanup" } },
                { OpCode.Code: Code.Call, Operand: MethodReference { FullName: "System.Boolean Catch/Deferred::Cancel()", DeclaringType.Scope.Name: "BflatLib" } },
                { OpCode.Code: Code.Pop }, { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Call } readConnection,
                { OpCode.Code: Code.Ldnull },
                { OpCode.Code: Code.Stfld, Operand: FieldDefinition { FullName: active } },
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldnull },
                { OpCode.Code: Code.Call, Operand: MethodDefinition { FullName: $"System.Void {Transaction}::set_Connection({connection})" } },
                { OpCode.Code: Code.Ret }] && readConnection.Operand == get;
    }

    // A connection can outlive all the commands. Only a reader and a
    // transaction may be installed on it, with matching cleanup below.
    static void CheckDatabaseStores(ModuleDefinition module, string prefix)
    {
        const string connection = "System.Data.Common.DbConnection";
        bool clearsReader = false;
        foreach (var method in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
        foreach (var op in method.Body.Instructions)
        {
            string owner = method.DeclaringType.FullName;
            if (op.Operand is not FieldReference field) continue;
            if (op.OpCode.Code == Code.Stsfld)
            {
                if (owner == "System.DBNull" && method.Name == ".cctor" && field.Name == "Value") continue;
            }
            else if (op.OpCode.Code == Code.Stfld &&
                (field.DeclaringType.FullName == connection || field.DeclaringType.FullName == prefix + "Connection"))
            {
                if (field.FieldType.MetadataType is MetadataType.Boolean or MetadataType.IntPtr or MetadataType.Int64 ||
                    field.FieldType.FullName == "System.Data.ConnectionState" ||
                    (owner == connection && method.IsConstructor && field.Name == "<ConnectionString>k__BackingField"))
                    continue;
                if (owner == DataReader && field.Name == "Reader")
                {
                    if (method.Name == "Attach" && op.Previous.OpCode.Code == Code.Ldarg_0) continue;
                    if (method.Name == "Dispose" && op.Previous.OpCode.Code == Code.Ldnull)
                    {
                        clearsReader = true;
                        continue;
                    }
                }
                if (owner == Transaction && field.Name == "Active")
                {
                    if (method.Name == "Start" && op.Previous.OpCode.Code == Code.Ldarg_0) continue;
                    if (method.Name == "Detach" && op.Previous.OpCode.Code == Code.Ldnull)
                        continue;
                }
            }
            else continue;
            throw new ToolFailure("temporary-contracts", $"ZERO035: {method.FullName} can retain {field.FullName}");
        }
        if (prefix == "" && (!clearsReader || !ClearsActiveTransaction(module)))
            throw new ToolFailure("temporary-contracts", "Cannot verify cleanup of the active reader and transaction.");
    }

    static bool DataPackageName(string name) => name is DataPackage or SqlitePackage or PgPackage;

    // DbConnection keeps Active and Reader until disposal. Require the
    // compiler's using/use around the actual result, inside this round.
    // An ordinary call to Dispose on one branch would not be enough.
    static bool DatabaseUsing(Op call, List<ExceptionHandler>? nested, HashSet<Op> targets)
    {
        static bool Store(Op op) => op.OpCode.Code is Code.Stloc or Code.Stloc_S or >= Code.Stloc_0 and <= Code.Stloc_3;
        var store = call.Next;
        int slot = Local(store);
        if (nested == null || slot < 0 || !Store(store) ||
            targets.Contains(store)) return false;
        var block = nested.FirstOrDefault(h => h.TryStart == store.Next);
        if (block == null || block.HandlerStart != block.TryEnd ||
            Range(block.TryStart, block.TryEnd).Any(i => Local(i) == slot &&
                (Store(i) || i.OpCode.Code is Code.Ldloca or Code.Ldloca_S)))
            return false;
        var cleanup = Range(block.HandlerStart, block.HandlerEnd).Where(i => i.OpCode.Code != Code.Nop).ToArray();
        static bool Load(Op op, int index) => Local(op) == index &&
            op.OpCode.Code is Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3;
        if (cleanup.Length == 0 || !Load(cleanup[0], slot)) return false;
        // F# tests IDisposable and uses a second local for the cast.
        if (cleanup.Length == 9 && cleanup[1].OpCode.Code == Code.Isinst &&
            cleanup[1].Operand is TypeReference { FullName: "System.IDisposable" } type && FromCore(type) &&
            Store(cleanup[2]) && cleanup[7].OpCode.Code == Code.Endfinally)
        {
            slot = Local(cleanup[2]);
            cleanup = cleanup[3..];
        }
        return cleanup.Length is 5 or 6 && Load(cleanup[0], slot) &&
            cleanup[1].OpCode.Code is Code.Brfalse or Code.Brfalse_S && cleanup[1].Operand == cleanup[^1] &&
            Load(cleanup[2], slot) && cleanup[3].OpCode.Code == Code.Callvirt &&
            cleanup[3].Operand is MethodReference { FullName: "System.Void System.IDisposable::Dispose()" } dispose &&
            FromCore(dispose.DeclaringType) && cleanup[4..].All(i => i.OpCode.Code == Code.Endfinally);
    }

    // Only sealed providers create trusted commands. The common abstract
    // base classes can dispatch to application code. A command, parameter
    // collection or parameter passed in by the caller cannot own a local.
    static Value? DatabaseCall(MethodDefinition method, Op op, MethodReference call, Value[] args,
        Lazy<HashSet<string>> contracts, Value fresh, List<ExceptionHandler>? nested, HashSet<Op> targets)
    {
        if (!call.HasThis || args.Length == 0) return null;
        var type = call.DeclaringType;
        if (args[0].Is(R.Database) && FromCore(type) &&
            call.FullName == "System.Void System.IDisposable::Dispose()") return default(Value);
        if (!DataPackageName(type.Scope.Name) || !contracts.Value.Contains(DataPackage)) return null;
        bool Provider(string package) => contracts.Value.Contains(package);
        Value local = fresh with { Receiver = R.Database };
        if (type.Scope.Name == SqlitePackage && Provider(SqlitePackage) &&
            call.FullName == $"{Sqlite}Command {Sqlite}Connection::CreateCommand()" ||
            type.Scope.Name == PgPackage && Provider(PgPackage) &&
            call.FullName == $"{Postgres}Command {Postgres}Connection::CreateCommand()") return local;
        if (type.Scope.Name != DataPackage) return null;

        // BeginTransaction is inherited. Check the receiver before the
        // optional isolation constant, without accepting a branch into it.
        if (call.FullName is $"{Transaction} System.Data.Common.DbConnection::BeginTransaction()" or
            $"{Transaction} System.Data.Common.DbConnection::BeginTransaction(System.Data.IsolationLevel)")
        {
            if (!DatabaseUsing(op, nested, targets) || targets.Contains(op)) return null;
            var load = op.Previous;
            if (call.HasParameters)
            {
                if (targets.Contains(load) || load.OpCode.Code is not (>= Code.Ldc_I4_M1 and <= Code.Ldc_I4))
                    return null;
                load = load.Previous;
            }
            var connection = LoadedParameter(method, load)?.ParameterType;
            if (connection is { FullName: Sqlite + "Connection", Scope.Name: SqlitePackage } && Provider(SqlitePackage) ||
                connection is { FullName: Postgres + "Connection", Scope.Name: PgPackage } && Provider(PgPackage))
                return local;
            return null;
        }
        if (!args[0].Is(R.Database)) return null;
        switch (call.FullName)
        {
            case $"System.Void {Command}::set_CommandText(System.String)":
            case $"System.Void {Command}::set_Transaction({Transaction})" when args[1].Is(R.Database):
            case $"System.Void {Command}::Prepare()":
            case $"System.Void {Command}::Dispose()":
            case $"System.Void {Parameter}::set_Value(System.Object)":
            case $"System.Int32 {Command}::ExecuteNonQuery()":
            case $"System.Void {Transaction}::Commit()":
            case $"System.Void {Transaction}::Rollback()":
            case $"System.Boolean {DataReader}::Read()":
            case $"System.Boolean {DataReader}::IsDBNull(System.Int32)":
            case $"System.Int64 {DataReader}::GetInt64(System.Int32)":
            case $"System.Int32 {DataReader}::GetInt32(System.Int32)":
                return default(Value);
            case $"{Parameters} {Command}::get_Parameters()":
            case $"{Parameter} {Parameters}::AddWithValue(System.String,System.Object)":
            case $"{Parameter} {Parameters}::AddWithValue(System.Object)":
            case $"{Parameter} {Parameters}::get_Item(System.Int32)":
            case $"{DataReader} {Command}::ExecuteReader()" when DatabaseUsing(op, nested, targets):
                return local;
            case DbScalar:
            case $"System.String {DataReader}::GetString(System.Int32)":
                return fresh.Read();
            default: return null;
        }
    }
}

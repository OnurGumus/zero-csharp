// For the SDK and handler-enabled samples, register the local held by a synchronous
// foreach/use with the active recovery mark. Keep the original finally
// for normal exits. Iterator state machines instead own their enumerators
// across calls and are disposed by the consuming loop.
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using static Mono.Cecil.Cil.OpCodes;

namespace ZeroBitcode;

static class LibraryEnumerators
{
    public static void Rewrite(string payload)
    {
        string refs = Path.Combine(payload, "ref");
        string core = Path.Combine(refs, "System.Private.CoreLib.dll");
        string fs = Path.Combine(refs, "fsharp");
        Rewrite(core, Directory.GetFiles(payload, "System.Private.CoreLib.dll", SearchOption.AllDirectories)
            .Concat([Path.Combine(refs, "BflatLib.dll"), Path.Combine(fs, "FSharp.Core.dll")]));
        File.Copy(core, Path.Combine(fs, "System.Runtime.dll"), true);
        File.Copy(Path.Combine(fs, "FSharp.Core.dll"), Path.Combine(refs, "FSharp.Core.dll"), true);
    }

    public static void Rewrite(string core, IEnumerable<string> paths)
    {
        string refs = Path.GetDirectoryName(Path.GetFullPath(core))!;
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(refs);
        resolver.AddSearchDirectory(Path.Combine(refs, "fsharp"));
        foreach (var path in paths.Distinct())
        {
            using var module = CompilerCaches.ReadWithSymbols(path, resolver);
            using var dependency = module.Name == "System.Private.CoreLib.dll" ? null : ModuleDefinition.ReadModule(core);
            var entry = (dependency ?? module).GetType("System.Runtime.Enumeration");
            var enter = module.ImportReference(entry.Methods.Single(m => m.Name == "Enter"));
            var leave = module.ImportReference(entry.Methods.Single(m => m.Name == "Leave"));
            int count = 0;
            foreach (var method in module.GetTypes().SelectMany(t => t.Methods))
            {
                if (!method.HasBody || !method.Body.HasExceptionHandlers) continue;
                var body = method.Body;
                body.SimplifyMacros();
                foreach (var h in body.ExceptionHandlers)
                {
                    // Seq.map2 owns two enumerators in its cleanup closure.
                    // Its try disposes the first and its finally the second.
                    // Register the captured second enumerator for the duration
                    // of the first Dispose, just like a local in a use block.
                    if (method.DeclaringType.DeclaringType?.FullName == "Microsoft.FSharp.Collections.SeqModule" &&
                        h.HandlerType == ExceptionHandlerType.Finally &&
                        h.HandlerStart.OpCode == Ldarg && h.HandlerStart.Operand == body.ThisParameter &&
                        h.HandlerStart.Next is { OpCode.Code: Code.Ldfld, Operand: FieldReference captured } &&
                        captured.FieldType.GetElementType().FullName == "System.Collections.Generic.IEnumerator`1" &&
                        h.HandlerStart.Next.Next.Operand is MethodReference { FullName: "System.Void System.IDisposable::Dispose()" } &&
                        h.HandlerStart.Next.Next.Next.OpCode == Endfinally)
                    {
                        var pending = new VariableDefinition(module.ImportReference(entry));
                        body.Variables.Add(pending);
                        var processor = body.GetILProcessor();
                        processor.InsertBefore(h.TryStart, processor.Create(Ldloca, pending));
                        processor.InsertBefore(h.TryStart, processor.Create(Ldarg, body.ThisParameter));
                        processor.InsertBefore(h.TryStart, processor.Create(Ldfld, captured));
                        processor.InsertBefore(h.TryStart, processor.Create(Call, enter));
                        var handler = h.HandlerStart;
                        handler.OpCode = Ldloca;
                        handler.Operand = pending;
                        processor.InsertAfter(handler, processor.Create(Ldarg, body.ThisParameter));
                        processor.InsertAfter(handler, processor.Create(Call, leave));
                        continue;
                    }
                    // A nested iterator finally can itself throw while the
                    // consumer is disposing Zip or SelectMany. Re-enter Dispose
                    // to finish the outer scopes. csc advances the state before
                    // disposing the current child, so it won't be retried.
                    if (method.Name == "System.IDisposable.Dispose" &&
                        method.DeclaringType.DeclaringType?.FullName == "System.Linq.Enumerable" &&
                        h.HandlerType == ExceptionHandlerType.Finally &&
                        body.ExceptionHandlers.Any(parent => parent.HandlerType == ExceptionHandlerType.Finally &&
                            parent.TryStart.Offset <= h.HandlerStart.Offset && h.HandlerStart.Offset < parent.TryEnd.Offset))
                    {
                        var call = h.HandlerStart.Next;
                        if (h.HandlerStart.OpCode != Ldarg || h.HandlerStart.Operand != body.ThisParameter ||
                            call.OpCode != Call || call.Operand is not MethodReference helper ||
                            !helper.Name.StartsWith("<>m__Finally", StringComparison.Ordinal) ||
                            call.Next.OpCode != Endfinally ||
                            method.DeclaringType.Methods.Single(m => m.Name == helper.Name).Body.Instructions[2]
                                is not { OpCode.Code: Code.Stfld, Operand: FieldReference { Name: "<>1__state" } })
                            throw new ToolFailure("library-enumerators", $"Unexpected iterator finally in {method}");
                        var pending = new VariableDefinition(module.ImportReference(entry));
                        body.Variables.Add(pending);
                        var processor = body.GetILProcessor();
                        processor.InsertBefore(call, processor.Create(Ldloca, pending));
                        processor.InsertBefore(call, processor.Create(Ldarg, body.ThisParameter));
                        processor.InsertBefore(call, processor.Create(Call, enter));
                        var end = call.Next;
                        processor.InsertBefore(end, processor.Create(Ldloca, pending));
                        processor.InsertBefore(end, processor.Create(Call, leave));
                        continue;
                    }
                    if (h.HandlerType != ExceptionHandlerType.Finally ||
                        h.TryStart.Previous is not { OpCode.Code: Code.Stloc, Operand: VariableDefinition local,
                            Previous.Operand: MethodReference { Name: "GetEnumerator" } } ||
                        local.VariableType.GetElementType().FullName != "System.Collections.Generic.IEnumerator`1" ||
                        h.HandlerStart.OpCode != Ldloc || h.HandlerStart.Operand != local ||
                        h.TryEnd != h.HandlerStart) continue;
                    // csc uses a null check. fsc first casts to IDisposable
                    // and tests a second local. Neither writes the iterator.
                    var test = h.HandlerStart.Next;
                    object receiver = local;
                    if (test.OpCode == Isinst && test.Operand is TypeReference { FullName: "System.IDisposable" } &&
                        test.Next.OpCode == Stloc && test.Next.Next.OpCode == Ldloc && test.Next.Operand == test.Next.Next.Operand)
                    {
                        receiver = test.Next.Operand;
                        test = test.Next.Next.Next;
                    }
                    if (test.OpCode != Brfalse || test.Next.OpCode != Ldloc || test.Next.Operand != receiver ||
                        test.Next.Next.Operand is not MethodReference { FullName: "System.Void System.IDisposable::Dispose()" } ||
                        test.Next.Next.Next.OpCode != Endfinally) continue;

                    var il = body.GetILProcessor();
                    var slot = new VariableDefinition(module.ImportReference(entry));
                    body.Variables.Add(slot);
                    il.InsertBefore(h.TryStart, il.Create(Ldloca, slot));
                    il.InsertBefore(h.TryStart, il.Create(Ldloc, local));
                    il.InsertBefore(h.TryStart, il.Create(Call, enter));
                    // The normal path must unregister before Dispose: it
                    // may itself throw. Leave the old handler boundaries.
                    var start = h.HandlerStart;
                    start.OpCode = Ldloca;
                    start.Operand = slot;
                    il.InsertAfter(start, il.Create(Ldloc, local));
                    il.InsertAfter(start, il.Create(Call, leave));
                    count++;
                }
                body.OptimizeMacros();
            }
            if (count == 0) throw new ToolFailure("library-enumerators", $"No enumerator cleanups found in {path}");
            Console.WriteLine($"[enumerators] {path}: {count} loops");
            CompilerCaches.WriteWithSymbols(module, path + ".new");
            File.Move(path + ".new", path, true);
        }
    }
}

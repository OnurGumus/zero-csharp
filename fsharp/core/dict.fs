// Adapted from dotnet/fsharp fslib-extra-pervasives.fs (Microsoft, MIT).
namespace Microsoft.FSharp.Core

open System
open System.Collections.Generic
open Microsoft.FSharp.Core.Operators
open Microsoft.FSharp.Collections

module internal Dictionaries =
    type internal DictImpl<'SafeKey, 'Key, 'T>
        (t: Dictionary<'SafeKey, 'T>, makeSafeKey: 'Key -> 'SafeKey, getKey: 'SafeKey -> 'Key) =

        member _.Count = t.Count

        // Give a read-only view of the dictionary
        interface IDictionary<'Key, 'T> with
            member _.Item
                with get x = t.[makeSafeKey x]
                and set _ _ = raise (NotSupportedException("This value cannot be mutated"))

            member _.Keys =
                let keys = t.Keys

                { new ICollection<'Key> with
                    member _.Add(x) =
                        raise (NotSupportedException("This value cannot be mutated"))

                    member _.Clear() =
                        raise (NotSupportedException("This value cannot be mutated"))

                    member _.Remove(x) =
                        raise (NotSupportedException("This value cannot be mutated"))

                    member _.Contains(x) =
                        t.ContainsKey(makeSafeKey x)

                    member _.CopyTo(arr, i) =
                        let mutable n = 0

                        for k in keys do
                            arr.[i + n] <- getKey k
                            n <- n + 1

                    member _.IsReadOnly = true

                    member _.Count = keys.Count
                  interface IEnumerable<'Key> with
                      member _.GetEnumerator() =
                          (keys |> Seq.map getKey).GetEnumerator()
                  interface System.Collections.IEnumerable with
                      member _.GetEnumerator() =
                          ((keys |> Seq.map getKey) :> System.Collections.IEnumerable).GetEnumerator()
                }

            member _.Values = upcast t.Values

            member _.Add(_, _) =
                raise (NotSupportedException("This value cannot be mutated"))

            member _.ContainsKey(k) =
                t.ContainsKey(makeSafeKey k)

            member _.TryGetValue(k, r) =
                let safeKey = makeSafeKey k

                match t.TryGetValue safeKey with
                | true, tsafe ->
                    (r <- tsafe
                     true)
                | false, _ -> false

            member _.Remove(_: 'Key) =
                (raise (NotSupportedException("This value cannot be mutated")): bool)

        interface IReadOnlyDictionary<'Key, 'T> with

            member _.Item
                with get key = t.[makeSafeKey key]

            member _.Keys = t.Keys |> Seq.map getKey

            member _.TryGetValue(key, r) =
                match t.TryGetValue(makeSafeKey key) with
                | false, _ -> false
                | true, value ->
                    r <- value
                    true

            member _.Values = (t :> IReadOnlyDictionary<_, _>).Values

            member _.ContainsKey k =
                t.ContainsKey(makeSafeKey k)

        interface ICollection<KeyValuePair<'Key, 'T>> with

            member _.Add _ =
                raise (NotSupportedException("This value cannot be mutated"))

            member _.Clear() =
                raise (NotSupportedException("This value cannot be mutated"))

            member _.Remove _ =
                raise (NotSupportedException("This value cannot be mutated"))

            member _.Contains(KeyValue(k, v)) =
                (t :> ICollection<KeyValuePair<'SafeKey, 'T>>).Contains(KeyValuePair(makeSafeKey k, v))

            member _.CopyTo(arr, i) =
                let mutable n = 0

                for KeyValue(k, v) in t do
                    arr.[i + n] <- KeyValuePair<_, _>(getKey k, v)
                    n <- n + 1

            member _.IsReadOnly = true

            member _.Count = t.Count

        interface IReadOnlyCollection<KeyValuePair<'Key, 'T>> with
            member _.Count = t.Count

        interface IEnumerable<KeyValuePair<'Key, 'T>> with
            member _.GetEnumerator() =
                (Seq.map (fun (KeyValue(k,v)) -> KeyValuePair(getKey k,v)) t).GetEnumerator()

        interface System.Collections.IEnumerable with
            member this.GetEnumerator() =
                (this :> seq<KeyValuePair<'Key,'T>>).GetEnumerator() :> System.Collections.IEnumerator

    // A struct wrapper lets the table accept keys whose representation is null.
    let create<'Key, 'T when 'Key: equality> (pairs: seq<'Key * 'T>) =
        let table = Dictionary<'Key voption, 'T>(HashIdentity.Structural)
        for k,v in pairs do table.[ValueSome k] <- v
        DictImpl(table, ValueSome, ValueOption.get)

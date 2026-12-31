// Explicit type arguments, written the way F# users write them. The standard
// FSharp.Core takes each without a warning, because its signature files
// declare the type parameters; ours has no signature files, so each function
// must declare them itself (let f<'T> ...), or fsc warns FS0686 at the call.
// build-core.sh compiles this with --warnaserror:686.
module TypeArgs

#nowarn "9"
open Microsoft.FSharp.NativeInterop

type E = A = 0 | B = 1

let pair () = 1, "one"

let t01 () = Array.zeroCreate<int> 3
let t02 () = Array.empty<int>
let t03 () = Array.create<int> 3 0
let t04 () = Array.init<int> 3 id
let t05 () = List.empty<int>
let t06 () = Seq.empty<int>
let t07 () = Seq.cast<int> [1]
let t08 () = Set.empty<int>
let t09 () = Map.empty<int,string>
let t10 () = NativePtr.stackalloc<byte> 4
let t11 () = NativePtr.nullPtr<int>
let t12 () = NativePtr.ofNativeInt<int> 0n
let t13 () = NativePtr.ofVoidPtr<int> (NativePtr.toVoidPtr (NativePtr.nullPtr<int>))
let t14 () = NativePtr.read<int> (NativePtr.nullPtr<int>)
let t15 () = NativePtr.get<int> (NativePtr.nullPtr<int>) 0
let t16 () = unbox<int> (box 1)
let t17 () = box<int> 1
let t18 () = Unchecked.defaultof<int>
let t19 () = sizeof<int>
let t20 () = enum<E> 1
let t21 () = LanguagePrimitives.GenericZero<int>
let t22 () = LanguagePrimitives.GenericOne<int>
let t23 () = Unchecked.unbox<int> (box 1)
let t24 () = id<int> 1
let t25 () = ignore<int> 1
let t26 () = hash<int> 1
let t27 () = compare<int> 1 2
let t28 () = Array.copy<int> [|1|]
let t29 () = List.ofArray<int> [|1|]
let t30 () = Array.ofSeq<int> [1]
let t31 () = Array.length<int> [|1|]
let t32 () = Seq.toArray<int> [1]
let t34 () = Array.sum<int> [|1|]
let t35 () = List.init<int> 3 id
let t36 () = Seq.init<int> 3 id
let t37 () = List.replicate<int> 3 0
let t38 () = Array.replicate<int> 3 0
let t40 () = Seq.singleton<int> 1
let t41 () = List.singleton<int> 1
let t42 () = Array.singleton<int> 1
let t43 () = Unchecked.equals<int> 1 1
let t44 () = raise<int> (exn "x")
let t45 () = failwith<int> "x"
let t46 () = invalidArg<int> "a" "b"
let t47 () = nullArg<int> "a"
let t48 () = NativePtr.toNativeInt<int> (NativePtr.nullPtr<int>)
let t49 () = NativePtr.add<int> (NativePtr.nullPtr<int>) 1
let t50 () = NativePtr.toByRef<int> (NativePtr.nullPtr<int>)
let t51 () = Array.map<int,int> id [|1|]
let t52 () = List.map<int,int> id [1]
let t53 () = Seq.map<int,int> id [1]
let t54 () = Option.map<int,int> id (Some 1)
let t55 () = Array.sortWith<int> compare [|1|]
let t56 () = Array.zeroCreate<string> 1
let t57 () = Seq.ofArray<int> [|1|]
let t58 () = Seq.ofList<int> [1]
let t59 () = List.toArray<int> [1]
let t60 () = Array.toList<int> [|1|]
let t61 () = LanguagePrimitives.EnumOfValue<int,E> 1
let t62 () = LanguagePrimitives.EnumToValue<E,int> E.A
let t63 () = defaultArg<int> None 1
let t64 () = ref<int> 1
let t66 () = isNull<string> null
let t67 () = Unchecked.compare<int> 1 2
let t68 () = Unchecked.hash<int> 1
let t69 () = NativePtr.write<int> (NativePtr.nullPtr<int>) 1
let t70 () = NativePtr.set<int> (NativePtr.nullPtr<int>) 0 1
let t71 () = List.sum<int> [1]
let t72 () = Seq.average<float> [1.0]
let t73 () = Array.sumBy<int, int> id [|1|]
let t74 () = Array.fold<int, string> (fun s x -> s + string x) "" [|1|]
let t75 () = List.scan<int, int> (+) 0 [1]
let t76 () = Array.unfold<int, int> (fun s -> if s < 3 then Some(s, s + 1) else None) 0
let t77 () = Result.map<int, string, string> string (Ok 1)
let t78 () = Option.defaultValue<int> 0 None
let t79 () = ValueOption.toOption<int> (ValueSome 1)
let t80 () = Seq.concat<int list, int> [[1]]
let t81 () = Seq.collect<int, int list, int> (fun x -> [x]) [1]
let t82 () = NativePtr.ofVoidPtr<byte> (NativePtr.toVoidPtr (NativePtr.nullPtr<byte>))
let t83 () = Map.ofList<string, int> []
let t84 () = Map.tryFind<string, int> "a" Map.empty
let t85 () = Map.add<string, int> "a" 1 Map.empty
let t86 () = Map.map<string, int, string> (fun _ v -> string v) Map.empty
let t87 () = Set.ofList<int> []
let t88 () = Set.contains<int> 1 Set.empty
let t89 () = Set.map<int, string> string Set.empty
let t90 () = Set.unionMany<int> []
let t91 () = Seq.transpose<int list, int> [[1]]
let t92 () = ValueOption.fold<int, string> (fun s x -> s + string x) "" (ValueSome 1)
let t93 () = Result.mapError<string, int, int> String.length (Error "x")

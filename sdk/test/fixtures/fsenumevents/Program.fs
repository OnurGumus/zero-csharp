module EnumEvents

open System

[<Flags>]
type Access =
    | Write = 2s
    | None = 0s
    | Read = 1s
    | All = -1s

type Status =
    | Ready = 1
    | Done = 2

type Label =
    | Cold = 1uy
    | Hot = 2uy

type Change = delegate of int * int -> int

type Update<'T> =
    delegate of value: byref<'T> * previous: outref<'T> * step: inref<'T> -> int

let byReference () =
    let add = Update<int>(fun value previous step ->
        previous <- value
        value <- value + step
        -1)
    let scale = Update<int>(fun value previous step ->
        previous <- value
        value <- value * step
        value + 1)
    let both = Delegate.Combine(add, scale) :?> Update<int>
    let mutable value = 4
    let mutable previous = 0
    let step = 3
    let result = both.Invoke(&value, &previous, &step)
    let separate = result = 22 && value = 21 && previous = 7 && step = 3
    value <- 3
    let aliased = both.Invoke(&value, &previous, &value)
    separate && aliased = 37 && previous = 6 && value = 36 &&
        Object.ReferenceEquals(Delegate.Remove(both, scale), add)

type Edit = delegate of text: byref<string> * suffix: inref<string> -> unit

let editText () =
    let append = Edit(fun text suffix -> text <- text + suffix)
    let twice = Delegate.Combine(append, append) :?> Edit
    let mutable text = "a"
    twice.Invoke(&text, &text)
    let once = Delegate.Remove(twice, append) :?> Edit
    let suffix = "b"
    once.Invoke(&text, &suffix)
    text = "aaaab"

type Boxed =
    | Value = 1

type Formatted =
    | Value = 1

let texts () =
    let box = box Boxed.Value
    box.ToString() = "Value" && String.Format("{0}", Formatted.Value) = "Value"

// Each enum below is formatted only through generic code.
type Shown =
    | Value = 1

type Passed =
    | Value = 1

type Held =
    | Value = 1

type Captured =
    | Value = 1

[<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
let show (value: 'T) = value.ToString()

[<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
let pass (value: 'T) = show value

type Holder<'T>(value: 'T) =
    member _.Text = String.Format("{0}", value)

[<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
let later (value: 'T) = Func<string>(fun () -> value.ToString())

let genericTexts () =
    if show Shown.Value <> "Value" then 1
    elif pass Passed.Value <> "Value" then 2
    elif Holder(Held.Value).Text <> "Value" then 3
    elif (later Captured.Value).Invoke() <> "Value" then 4
    else 0

[<EntryPoint>]
let main _ =
    let mask = Enum.Parse<Access>("read, Write", true)
    let mutable parsed = Access.None
    let mutable calls = 0
    let first = Change(fun x y -> calls <- calls * 10 + x; x + y)
    let last = Change(fun x y -> calls <- calls * 10 + y; x * y)
    let both = Delegate.Combine(first, last) :?> Change
    let three = Delegate.Combine(both, first) :?> Change
    let two = Delegate.Remove(three, first) :?> Change
    let a = Action<int>(fun n -> calls <- calls + n)
    let b = Action<int>(fun n -> calls <- calls * n)
    let actions = Delegate.Combine(a, b) :?> Action<int>
    let inc = Func<int, int>(fun n -> n + 1)
    let twice = Func<int, int>(fun n -> n * 2)
    let transform = Delegate.Combine(inc, twice) :?> Func<int, int>
    if not (mask.HasFlag Access.Read) || mask.ToString() <> "Read, Write"
       || mask.ToString("X") <> "0003" || Enum.IsDefined(mask) then 1
    elif Enum.GetNames<Access>().[1] <> "Read" || Enum.GetValues<Access>().[3] <> Access.All
         || Enum.GetName(Access.Write) <> "Write" then 2
    elif Enum.TryParse<Access>("32768", &parsed) || Enum.Parse<Access>("-1") <> Access.All then 3
    elif Status.Done.ToString() <> "Done" || string Label.Hot <> "Hot"
         || string DateTimeKind.Utc <> "Utc" then 4
    elif Enum.GetName(DayOfWeek.Friday) <> "Friday" || transform.Invoke(4) <> 8 then 5
    elif three.Invoke(2, 3) <> 5 || calls <> 232 then 6
    elif not (isNull (Delegate.RemoveAll(Delegate.Combine(both, both), both))) then 7
    elif two.Invoke(2, 3) <> 6 || calls <> 23223 || two.GetInvocationList().Length <> 2 then 8
    elif not (Object.ReferenceEquals(Delegate.Remove(two, last), first)) then 9
    else
        actions.Invoke 2
        if calls <> 46450 then 10
        elif not (byReference ()) then 11
        elif not (editText ()) then 12
        elif not (texts ()) then 13
        elif genericTexts () <> 0 then 20 + genericTexts ()
        else
            Console.WriteLine(string Boxed.Value)
            Console.WriteLine("PASS enums and events")
            0

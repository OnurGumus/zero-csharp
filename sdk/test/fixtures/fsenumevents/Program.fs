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
        else
            Console.WriteLine("PASS enums and events")
            0

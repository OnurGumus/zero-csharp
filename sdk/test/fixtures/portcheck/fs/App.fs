module App
// try printfn "%A" x with _ -> ()
let first items = async { try return Words.first items with _ -> return 0 }
let read items = task { try return Words.first items with _ -> return 0 }
let background items = backgroundTask { try return Words.first items with _ -> return 0 }
printfn "%d" (Words.first [|42|])

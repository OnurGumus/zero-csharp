open System

let labelLength (fruit: string) (quantity: string) =
    use scope = Temporary.Open()
    let label = fruit + ", " + quantity
    label.Length

let checkLabel fruit quantity =
    let width = labelLength fruit quantity
    if width > 10 then
        printfn "%s needs %d columns" fruit width

checkLabel "apple" "3"
checkLabel "pineapple" "12"

module LargeIntegers

open System

[<EntryPoint>]
let main _ =
    let n: bigint = 123456789012345678901234567890I
    let bytes = n.ToByteArray(isUnsigned = true, isBigEndian = true)
    let decoded = bigint(ReadOnlySpan<byte>(bytes), true, true)
    if 0I <> bigint.Zero || 1I <> bigint.One || bigint 42 <> 42I then 1
    elif bigint Int64.MinValue <> -9223372036854775808I || bigint UInt64.MaxValue <> 18446744073709551615I then 2
    elif n * 13I / 13I <> n || n % 10I <> 0I || abs -n <> n then 3
    elif pown 2I 100 <> (1I <<< 100) || (n &&& 255I) <> bigint (int bytes.[bytes.Length - 1]) then 4
    elif compare n -n <= 0 || List.sum [n; -n; 5I] <> 5I then 5
    elif bigint -12.75 <> -12I || bigint 37.5M <> 37I || int 42I <> 42 || float 123I <> 123.0 then 6
    elif decoded <> n || bigint ((-n).ToByteArray()) <> -n then 7
    elif string n <> "123456789012345678901234567890" then 8
    elif
        // A literal doesn't depend on the culture.
        (let culture = Globalization.CultureInfo.InvariantCulture.Clone() :?> Globalization.CultureInfo
         culture.NumberFormat.NegativeSign <- "1"
         Globalization.CultureInfo.CurrentCulture <- culture
         let literal = 123456789012345678901234567890I
         Globalization.CultureInfo.CurrentCulture <- Globalization.CultureInfo.InvariantCulture
         literal <> n) then 9
    else
        Console.WriteLine("PASS large integers")
        0

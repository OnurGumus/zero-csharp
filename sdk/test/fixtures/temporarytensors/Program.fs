open System
open System.Buffers
open System.Numerics.Tensors

// docs:show
let showTable (values: single[]) =
    use scope = Temporary.Open()
    let shape = [| 2n; 3n |]
    let table = Tensor.Create(values, shape)
    Console.WriteLine(table.ToString(shape))
// docs:end

// docs:half
let halfSum (a: Tensor<single>) (row: Tensor<single>) =
    use scope = Temporary.Open()
    let x = a.AsReadOnlyTensorSpan()
    let y = row.AsReadOnlyTensorSpan()
    let sum = Tensor.Add(&x, &y).AsReadOnlyTensorSpan()
    let next = Tensor.Multiply(&sum, 0.5f).AsReadOnlyTensorSpan()
    Tensor.Sum<single>(&next)
// docs:end

// docs:views
let clearPears (a: Tensor<single>) =
    use scope = Temporary.Open()
    let ranges = [| NRange.All; NRange(NIndex(1n), NIndex(2n)) |]
    let column = a.AsTensorSpan(ReadOnlySpan<NRange>(ranges))
    let read = a.AsReadOnlyTensorSpan(ReadOnlySpan<NRange>(ranges))
    let count = Tensor.Sum<single>(&read)
    column.Fill(0.0f)
    let t = Tensor.Transpose(a)
    let swapped = [| 3n; 2n |]
    let line = [| 6n |]
    Console.WriteLine(t.ToString(swapped))
    let flat = Tensor.Reshape(a, line)
    Console.WriteLine(flat.ToString(line))
    count
// docs:end

// docs:product
let productSum (x: Tensor<single>) (y: Tensor<single>) =
    use scope = Temporary.Open()
    let values = Array.zeroCreate<single> 4
    let vector = [| 3n |]
    for i in 0 .. 1 do
        let range = NRange(NIndex(nativeint i), NIndex(nativeint (i+1)))
        let rows = ReadOnlySpan<NRange>([| range; NRange.All |])
        let r = x.AsReadOnlyTensorSpan(rows)
        let row = Tensor.Reshape<single>(&r, vector)
        for j in 0 .. 1 do
            let range = NRange(NIndex(nativeint j), NIndex(nativeint (j+1)))
            let cols = ReadOnlySpan<NRange>([| NRange.All; range |])
            let c = y.AsReadOnlyTensorSpan(cols)
            let col = Tensor.Reshape<single>(&c, vector)
            values[2 * i + j] <- Tensor.Dot(&row, &col)
    let shape = [| 2n; 2n |]
    let product = Tensor.Create(values, shape)
    Console.WriteLine(product.ToString(shape))
    let result = product.AsReadOnlyTensorSpan()
    Tensor.Sum<single>(&result)
// docs:end

// docs:join
let joinedMean (a: Tensor<single>) (row: Tensor<single>) =
    use scope = Temporary.Open()
    let rows = ReadOnlySpan<Tensor<single>>([| row; row |])
    let stacked = Tensor.Stack<single>(rows)
    let tables = ReadOnlySpan<Tensor<single>>([| a; stacked |])
    let joined = Tensor.Concatenate<single>(tables)
    let data = joined.AsReadOnlyTensorSpan()
    Tensor.Average<single>(&data)
// docs:end

let checkMaximum (a: Tensor<single>) (row: Tensor<single>) =
    use scope = Temporary.Open()
    let rows = ReadOnlySpan<Tensor<single>>([| row; row |])
    let stacked = Tensor.Stack<single>(rows)
    let tables = ReadOnlySpan<Tensor<single>>([| a; stacked |])
    let joined = Tensor.Concatenate<single>(tables)
    let data = joined.AsReadOnlyTensorSpan()
    Tensor.Max<single>(&data) = 30.0f && Tensor.IndexOfMax<single>(&data) = 8n

// docs:mask
let clearNegatives (a: Tensor<single>) =
    use scope = Temporary.Open()
    let data = a.AsReadOnlyTensorSpan()
    let mask = Tensor.LessThan<single>(&data, 0.0f).AsReadOnlyTensorSpan()
    let dest = a.AsTensorSpan()
    let _ = Tensor.FilteredUpdate<single>(&dest, &mask, 0.0f)
    ()
// docs:end

// docs:repeat
let repeat (a: Tensor<single>) (row: Tensor<single>) =
    let mutable total = 0.0f
    for i in 1 .. 1000 do
        total <- total + halfSum a row
    total
// docs:end

#if REJECT
let mutable saved: Tensor<single> = null
let mutable text = ""

let badSave (a: Tensor<single>) (row: Tensor<single>) =
    use scope = Temporary.Open()
    let x = a.AsReadOnlyTensorSpan()
    let y = row.AsReadOnlyTensorSpan()
    saved <- Tensor.Add(&x, &y)

let badReturn (a: Tensor<single>) =
    use scope = Temporary.Open()
    Tensor.Transpose(a)

let badMask (a: Tensor<single>) =
    use scope = Temporary.Open()
    let data = a.AsReadOnlyTensorSpan()
    Tensor.LessThan<single>(&data, 0.0f)

let badText (a: Tensor<single>) (shape: nativeint[]) =
    use scope = Temporary.Open()
    text <- a.ToString(shape)

let badOuter (older: Tensor<single>[]) (row: Tensor<single>) =
    use scope = Temporary.Open()
    let rows = ReadOnlySpan<Tensor<single>>([| row; row |])
    older[0] <- Tensor.Stack<single>(rows)

let badType (a: Tensor<string>) =
    use scope = Temporary.Open()
    Tensor.Transpose(a) |> ignore

let badWrap (values: single[]) (shape: nativeint[]) =
    use scope = Temporary.Open()
    Tensor.Create(values, shape)

let badChoice (a: Tensor<single>) scale (factor: single) =
    use scope = Temporary.Open()
    let data = a.AsReadOnlyTensorSpan()
    if scale then Tensor.Multiply(&data, factor) else a

let badLate (a: Tensor<single>) =
    let view =
        use scope = Temporary.Open()
        Tensor.Transpose(a).AsReadOnlyTensorSpan()
    Tensor.Sum<single>(&view)
#endif

[<EntryPoint>]
let main _ =
    let stock = [| 1.0f; 2.0f; 3.0f; 4.0f; 5.0f; 6.0f |]
    let shape = [| 2n; 3n |]
    let a = Tensor.Create(stock, shape)
    let row = Tensor.Create([| 10.0f; 20.0f; 30.0f |])
    let other = [| 3n; 2n |]
    let y = Tensor.Create([| 1.0f; 0.0f; 0.0f; 1.0f; 2.0f; 2.0f |], other)
    let values = [| -2.0f; -0.5f; 0.0f; 0.5f; 2.0f; -1.0f |]
    let h = Tensor.Create(values, shape)
    let mutable before = 0L
    for i in 0 .. 2 do
        stock[1] <- 2.0f
        stock[4] <- 5.0f
        values[0] <- -2.0f
        showTable stock
        if productSum a y <> 48.0f then exit 1
        if clearPears a <> 7.0f || stock[1] <> 0.0f || stock[4] <> 0.0f then exit 2
        if joinedMean a row <> 134.0f / 12.0f then exit 3
        if not (checkMaximum a row) then exit 8
        clearNegatives h
        if values[0] <> 0.0f || values[3] <> 0.5f || values[5] <> 0.0f then exit 4
        if halfSum a row <> 67.0f then exit 5
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if repeat a row <> 67000.0f then exit 6
    if GC.GetTotalAllocatedBytes() <> before then exit 7
    0

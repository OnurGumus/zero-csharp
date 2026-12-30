// ./test.sh --wasm Beacon
// game.js passes the controls to render and displays the pixels it writes.
module Beacon

#nowarn "9" // The canvas and camera live in WebAssembly linear memory.

open System
open System.Diagnostics.Contracts
open System.Runtime.CompilerServices
open System.Runtime.InteropServices
open Microsoft.FSharp.NativeInterop

let width = 640
let height = 480
let focalLength = 400.0f
let wallHalfHeight = 160 // pixels at a distance of one tile
let tileSize = 64        // texture coordinates per tile
let mazeSize = 13
let exitTile = mazeSize - 2

// Maze ----------------------------------------------------------------------

// Boolean active patterns classify coordinates without allocating an option.
let (|Outside|_|) n = n < 1 || n > exitTile
let (|Odd|_|) n = n &&& 1 = 1
let (|Even|_|) n = n &&& 1 = 0

[<MethodImpl(MethodImplOptions.NoInlining)>]
let wall seed x y =
    Contract.Ensures((x > 0 && x <= exitTile && y > 0 && y <= exitTile) ||
                     Contract.Result<bool>())
    Contract.Ensures(x < 1 || x > exitTile || y < 1 || y > exitTile ||
                     (x &&& y &&& 1) = 0 || not (Contract.Result<bool>()))

    match x, y with
    | Outside, _ | _, Outside -> true
    | 1, _ | _, 1 -> false // open corridors back to the start
    | Odd, Odd -> false     // room
    | Even, Even -> true    // pillar
    | _ ->
        // Each room opens north or west. The two doors share a seed bit
        // but have opposite x parity, so exactly one is a wall.
        let roomsPerRow = (mazeSize - 3) / 2
        let room = x / 2 - 1 + roomsPerRow * (y / 2 - 1)
        ((seed >>> room) ^^^ x) &&& 1 <> 0

// A half-tile square can touch at most four cells.
[<MethodImpl(MethodImplOptions.NoInlining)>]
let clear seed x y =
    let left, right = int (x - 0.25f), int (x + 0.25f)
    let top, bottom = int (y - 0.25f), int (y + 0.25f)
    not (wall seed left top || wall seed right top ||
         wall seed left bottom || wall seed right bottom)

// Movement ------------------------------------------------------------------

[<Struct>]
type Camera =
    { X: float32
      Y: float32
      FacingX: float32
      FacingY: float32 }

let advance seed ms keys camera =
    // Left, up, right and down occupy successive bits.
    let held bit = float32 ((keys >>> bit) &&& 1)
    let left, up, right, down = 0, 1, 2, 3
    let turn = (held right - held left) * ms * 0.0025f
    let walk = (held up - held down) * ms * 0.003f

    // Rotate, then normalize with one Newton step.
    let dx = camera.FacingX - camera.FacingY * turn
    let dy = camera.FacingY + camera.FacingX * turn
    let scale = 1.5f - 0.5f * (dx * dx + dy * dy)
    let facingX, facingY = dx * scale, dy * scale

    // Moving one axis at a time lets us slide along walls.
    let nextX = camera.X + facingX * walk
    let nextY = camera.Y + facingY * walk
    let x = if clear seed nextX camera.Y then nextX else camera.X
    let y = if clear seed x nextY then nextY else camera.Y
    { X = x; Y = y; FacingX = facingX; FacingY = facingY }

// Ray casting ---------------------------------------------------------------

[<Struct>]
type Hit =
    { Distance: float32
      Vertical: bool
      Gate: bool }

let castRay seed camera rayX rayY =
    // Distance to the first grid line on each axis.
    let crossing position step ray =
        if ray = 0.0f then Single.PositiveInfinity
        else
            let edge = if step > 0 then 1.0f else 0.0f
            (float32 (int position) - position + edge) / ray

    let stepX = if rayX < 0.0f then -1 else 1
    let stepY = if rayY < 0.0f then -1 else 1
    let strideX = float32 stepX / rayX
    let strideY = float32 stepY / rayY

    // Step through the nearer grid line. The border always stops the ray.
    let rec trace x y crossX crossY =
        let vertical = crossX < crossY
        let x = if vertical then x + stepX else x
        let y = if vertical then y else y + stepY
        if wall seed x y then
            { Distance = if vertical then crossX else crossY
              Vertical = vertical
              Gate = x + y = 2 * exitTile + 1 }
        elif vertical then trace x y (crossX + strideX) crossY
        else trace x y crossX (crossY + strideY)

    trace (int camera.X) (int camera.Y)
        (crossing camera.X stepX rayX) (crossing camera.Y stepY rayY)

// Colours -------------------------------------------------------------------

// Little-endian RGBA, with alpha added when writing the pixel.
let amber = 0x4cafff
let cyan = 0xedff57
let wallShadow = 0x261407
let wallLight = 0x030200

let mapMargin = 16
let mapTile = 6

// Match a screen coordinate inside the map and return its tile number.
[<return: Struct>]
let inline (|MapTile|_|) pixel =
    let offset = pixel - mapMargin
    if offset >= 0 && offset < mazeSize * mapTile then ValueSome (offset / mapTile)
    else ValueNone

// The white dot sits five pixels ahead of the player's tile centre.
let inline (|HeadingDot|_|) camera struct (column, row) =
    let firstCenter = mapMargin + mapTile / 2
    let offset = float32 (mapTile - 1)
    let delta pixel position facing =
        pixel - firstCenter - int position * mapTile - int (facing * offset)
    let dx = delta column camera.X camera.FacingX
    let dy = delta row camera.Y camera.FacingY
    dx * dx + dy * dy <= 2

let inline (|Player|_|) camera struct (x, y) =
    x = int camera.X && y = int camera.Y

let inline (|Exit|_|) struct (x, y) = x = exitTile && y = exitTile
let inline (|Wall|_|) seed struct (x, y) = wall seed x y

let mapColor seed camera pixel tile =
    match pixel, tile with
    | HeadingDot camera, _ -> 0xffffff
    | _, Player camera -> cyan
    | _, Exit -> amber
    | _, Wall seed -> 0x20110b
    | _ -> 0x71462b

// The sun is visible to the east, with gaps across its lower half.
let inline (|Sun|_|) camera struct (column, row) =
    let dx = column - width / 2 + int (camera.FacingY * focalLength)
    let dy = row - 126
    camera.FacingX > 0.0f && dx * dx + dy * dy < 60 * 60 &&
        (dy < 0 || dy &&& 7 < 5)

let skyColor camera column row =
    match struct (column, row) with
    | Sun camera -> 0x30ffff - row * 0x100
    | _ -> 0x491124 + (row / 2) * 0x0102

// The first two texture coordinates of each tile form the grid lines.
let (|GridLine|_|) texel = texel &&& (tileSize - 1) < 2

let floorColor camera rayX rayY (belowHorizon: int) =
    let depth = float32 wallHalfHeight / float32 belowHorizon
    let texel position ray = int ((position + depth * ray) * float32 tileSize)
    match texel camera.X rayX, texel camera.Y rayY with
    | GridLine, _ | _, GridLine -> 0x914d50
    | _ -> 0x24130f + (belowHorizon / 8) * 0x020101

let (|GateStripe|_|) panel = panel &&& 7 = 0
let (|LightStrip|_|) y = y < -wallHalfHeight + 7 || y > wallHalfHeight - 10
let (|VerticalSeam|_|) panel = panel < 3
let (|HorizontalSeam|_|) y = y &&& (tileSize - 1) = tileSize / 2

let wallColor gate panel light wallY =
    match gate, panel, wallY with
    | true, GateStripe, _ -> 0xe5ffff
    | true, _, _ -> amber
    | _, _, LightStrip -> cyan
    | _, VerticalSeam, _
    | _, _, HorizontalSeam -> wallShadow
    | _ -> wallShadow + light * wallLight

// Rendering -----------------------------------------------------------------

let pageBytes = 65536u
let (|VerticalWall|_|) hit = hit.Vertical
let (|AboveWall|_|) y = y < -wallHalfHeight
let (|BelowWall|_|) y = y > wallHalfHeight

let drawColumn address seed camera column =
    let side = float32 (column - width / 2) / focalLength
    let rayX = camera.FacingX - camera.FacingY * side
    let rayY = camera.FacingY + camera.FacingX * side
    let hit = castRay seed camera rayX rayY
    // Vertical walls run along Y and receive less light.
    let struct (alongWall, brightness) =
        match hit with
        | VerticalWall -> struct (camera.Y + hit.Distance * rayY, 42.0f)
        | _ -> struct (camera.X + hit.Distance * rayX, 64.0f)
    let panel = int (alongWall * float32 tileSize) &&& (tileSize - 1)
    let light = int (brightness / (hit.Distance + 1.0f))

    for row = 0 to height - 1 do
        let belowHorizon = row - height / 2
        let wallY = int (float32 belowHorizon * hit.Distance)
        let color =
            match column, row, wallY with
            | MapTile x, MapTile y, _ ->
                mapColor seed camera (struct (column, row)) (struct (x, y))
            | _, _, AboveWall -> skyColor camera column row
            | _, _, BelowWall -> floorColor camera rayX rayY belowHorizon
            | _ -> wallColor hit.Gate panel light wallY

        // Keep the store outside the null page so LLVM can drop its null check.
        let pixel = address + uint32 (row * width + column) * 4u
        if pixel >= pageBytes then
            NativePtr.write (NativePtr.ofNativeInt<int> (nativeint pixel)) (color ||| (255 <<< 24))

// The browser supplies 19 zero-filled pages and 0..50 ms per frame.
// The camera lives just past the last pixel and persists between frames.
[<UnmanagedCallersOnly(EntryPoint = "render")>]
let render (ms: float32) (keys: int) (address: uint32) (seed: int) =
    if address < pageBytes || address > UInt32.MaxValue - 19u * pageBytes then 0
    else
        let cameraAddress = address + uint32 (width * height * 4)
        let state = NativePtr.ofNativeInt<Camera> (nativeint cameraAddress)
        let previous =
            match NativePtr.read state with
            | { X = 0.0f } -> { X = 1.5f; Y = 1.5f; FacingX = 1.0f; FacingY = 0.0f }
            | saved -> saved

        let camera = advance seed ms keys previous
        NativePtr.write state camera
        for column = 0 to width - 1 do
            drawColumn address seed camera column
        match struct (int camera.X, int camera.Y) with
        | Exit -> 1
        | _ -> 0

[<EntryPoint>]
let main _ = 0

// Run with scripts/prove/beacon/check.sh. The C# copy exposes the same
// helpers as the F# module. Neither game is linked into the other.
module BeaconProofs

open Beacon

type ProveAttribute() = inherit System.Attribute()

[<Prove>]
let sameWalls x y seed = wall seed x y = CsBeacon.Wall(x, y, seed)

[<Prove>]
let sameWallColor gate panel light y =
    Beacon.wallColor gate panel light y = CsBeacon.WallColor(y, panel, light, gate)

[<Prove>]
let gridLine texel =
    let withinTile = uint32 texel % 64u
    match texel with
    | GridLine -> withinTile = 0u || withinTile = 1u
    | _ -> withinTile > 1u

[<Prove>]
let exitCondition x y =
    match struct (x, y) with
    | Exit -> x = 11 && y = 11
    | _ -> x <> 11 || y <> 11

// Every step north or west decreases x+y. Only the start can stop a walk.
[<Prove>]
let pathToStart seed x y =
    if wall seed x y then x <> 11 || y <> 11
    else
        let north = not (wall seed x (y - 1))
        let west = not (wall seed (x - 1) y)
        x >= 1 && x <= 11 && y >= 1 && y <= 11 &&
        (if x = 1 && y = 1 then not north && not west else north <> west)

[<Prove>]
let highSeedBitsUnused seed x y =
    wall seed x y = wall (seed &&& 0x1ffffff) x y

[<Prove>]
let mapTileBounds pixel =
    match pixel with
    | MapTile n -> n >= 0 && n < 13 && 16 + n * 6 <= pixel && pixel < 22 + n * 6
    | _ -> pixel < 16 || pixel >= 94

[<Prove>]
let wallEdges y =
    match y with
    | AboveWall -> y < -160
    | BelowWall -> y > 160
    | _ -> y >= -160 && y <= 160

[<Prove>]
let wallRgb gate light panel y =
    // Brightness is 42 or 64, divided by one plus a nonnegative depth.
    if light < 0 || light > 64 then true
    else uint32 (wallColor gate panel light y) <= 0xffffffu

[<Prove>]
let sameClear seed x y =
    clear seed x y = CsBeacon.Clear(x, y, seed)

[<Prove>]
let sameSky camera column row =
    skyColor camera column row = CsBeacon.SkyColor(column, row, camera.FacingX, camera.FacingY)

[<Prove>]
let sameFloor camera rayX rayY y =
    floorColor camera rayX rayY y = CsBeacon.FloorColor(y, camera.X, camera.Y, rayX, rayY)

[<Prove>]
let sameMap seed camera column row =
    match column, row with
    | MapTile x, MapTile y ->
        mapColor seed camera (struct (column, row)) (struct (x, y)) =
            CsBeacon.MapColor(column, row, seed, camera.X, camera.Y, camera.FacingX, camera.FacingY)
    | _ -> true

[<Prove>]
let startAndFinish seed =
    clear seed 1.5f 1.5f && clear seed 11.5f 11.5f

[<Prove>]
let tileCenters seed x y =
    // All 13 by 13 cells, including the outer walls.
    if x < 0 || x >= 13 || y < 0 || y >= 13 then true
    else
        clear seed (float32 x + 0.5f) (float32 y + 0.5f) <> wall seed x y

[<Prove>]
let clearInsideBorder seed x y =
    not (clear seed x y) || (x >= 1.25f && x < 11.75f && y >= 1.25f && y < 11.75f)

[<Prove>]
let canLeaveStart seed =
    let start = { X = 1.5f; Y = 1.5f; FacingX = 1.0f; FacingY = 0.0f }
    let next = advance seed 50.0f 2 start
    next.X > start.X && next.Y = start.Y && clear seed next.X next.Y

[<Prove>]
let noBackwardEscape seed =
    let start = { X = 1.25f; Y = 1.5f; FacingX = 1.0f; FacingY = 0.0f }
    let next = advance seed 50.0f 8 start
    next.X = start.X && next.Y = start.Y

[<Prove>]
let blockedAxisSlides seed =
    let diagonal = { X = 1.25f; Y = 1.5f; FacingX = -0.6f; FacingY = 0.8f }
    let next = advance seed 50.0f 2 diagonal
    next.X = diagonal.X && next.Y > diagonal.Y && clear seed next.X next.Y

[<Prove>]
let floorPalette camera rayX rayY y =
    // The floor can only appear below the horizon, in rows 241..479.
    if y < 1 || y >= 240 then true
    else
        let color = floorColor camera rayX rayY y
        color = 0x914d50 || (color >= 0x24130f && color <= 0x5e302c)

[<Prove>]
let mapPalette seed camera column row =
    match column, row with
    | MapTile x, MapTile y ->
        match mapColor seed camera (struct (column, row)) (struct (x, y)) with
        | 0xffffff | 0xedff57 | 0x4cafff | 0x20110b | 0x71462b -> true
        | _ -> false
    | _ -> true

// East from the entrance, the first corridor runs straight to the border.
[<Prove>]
let firstRay seed =
    let camera = { X = 1.5f; Y = 1.5f; FacingX = 1.0f; FacingY = 0.0f }
    let hit = castRay seed camera 1.0f 0.0f
    hit.Vertical && hit.Distance = 10.5f && not hit.Gate

[<Prove>]
let gateFaces seed =
    let camera = { X = 11.5f; Y = 11.5f; FacingX = 1.0f; FacingY = 0.0f }
    let east = castRay seed camera 1.0f 0.0f
    let south = castRay seed camera 0.0f 1.0f
    east.Gate && east.Vertical && east.Distance = 0.5f &&
        south.Gate && not south.Vertical && south.Distance = 0.5f

[<Prove>]
let initialMapMarkers seed =
    let camera = { X = 1.5f; Y = 1.5f; FacingX = 1.0f; FacingY = 0.0f }
    mapColor seed camera (struct (25, 25)) (struct (1, 1)) = 0xedff57 &&
    mapColor seed camera (struct (30, 25)) (struct (2, 1)) = 0xffffff &&
    mapColor seed camera (struct (85, 85)) (struct (11, 11)) = 0x4cafff

// Zerocore leaves out-of-range float-to-int casts target-dependent.
// Reuse the original claims above on explicit ranges, including both
// edges of the maze. Ordered comparisons also exclude NaN.
let private (|MazeCoordinate|_|) value =
    value >= 0.0f && value <= 13.0f

let private (|BoundedCamera|_|) camera =
    let direction v = v >= -1.0f && v <= 1.0f
    match camera.X, camera.Y with
    | MazeCoordinate, MazeCoordinate ->
        direction camera.FacingX && direction camera.FacingY
    | _ -> false

let private (|FloorSample|_|) rayX rayY belowHorizon camera =
    let rayComponent v = v >= -2.0f && v <= 2.0f
    match camera with
    | BoundedCamera ->
        rayComponent rayX && rayComponent rayY &&
        belowHorizon >= 1 && belowHorizon < 240
    | _ -> false

[<Prove>]
let boundedSameClear seed x y =
    match x, y with
    | MazeCoordinate, MazeCoordinate -> sameClear seed x y
    | _ -> true

[<Prove>]
let boundedClearInsideBorder seed x y =
    match x, y with
    | MazeCoordinate, MazeCoordinate -> clearInsideBorder seed x y
    | _ -> true

[<Prove>]
let boundedSameSky camera column row =
    match camera with
    | BoundedCamera -> sameSky camera column row
    | _ -> true

[<Prove>]
let boundedSameMap seed camera column row =
    match camera with
    | BoundedCamera -> sameMap seed camera column row
    | _ -> true

[<Prove>]
let boundedMapPalette seed camera column row =
    match camera with
    | BoundedCamera -> mapPalette seed camera column row
    | _ -> true

[<Prove>]
let boundedSameFloor camera rayX rayY y =
    match camera with
    | FloorSample rayX rayY y -> sameFloor camera rayX rayY y
    | _ -> true

[<Prove>]
let boundedFloorPalette camera rayX rayY y =
    match camera with
    | FloorSample rayX rayY y -> floorPalette camera rayX rayY y
    | _ -> true

#if CHECK_MOTION
// Check the full two-axis move for any starting position that is clear.
[<Prove>]
let motionPreservesClear seed ms keys camera =
    if clear seed camera.X camera.Y then
        let next = advance seed ms keys camera
        clear seed next.X next.Y
    else true
#endif

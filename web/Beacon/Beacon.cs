// ./test.sh --wasm Beacon
// game.js supplies input and displays the pixels. Start at Render below.
using System.Diagnostics.Contracts;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

static class Beacon
{
    const int Width = 640, Height = 480;
    const int Horizon = Height / 2;
    const float FocalLength = 400f;
    const int WallHalfHeight = 160; // pixels when the wall is one tile away
    const int TileSize = 64;        // texture coordinates per tile

    const int MazeSize = 13;
    const int ExitTile = MazeSize - 2;
    const int MapMargin = 16;
    const int MapTile = 6;
    const int MapEnd = MapMargin + MazeSize * MapTile;

    // Canvas reads RGBA bytes. A little-endian store puts red first, so
    // the hex pairs below read blue, green, red. Render adds opaque alpha.
    const int Amber = 0x4cafff, Cyan = 0xedff57, White = 0xffffff;
    const int MapWall = 0x20110b, MapPath = 0x71462b;
    const int WallShadow = 0x261407, WallLight = 0x030200;
    const int FloorGrid = 0x914d50, FloorBase = 0x24130f;

    // Odd rows and columns intersect at rooms. Each interior room opens
    // north or west according to one seed bit. Both outer corridors lead
    // back to the start, so every room has a path to the player.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool Wall(int x, int y, int seed)
    {
        Contract.Ensures(x > 0 && x <= ExitTile && y > 0 && y <= ExitTile ||
            Contract.Result<bool>());
        Contract.Ensures(x < 1 || x > ExitTile || y < 1 || y > ExitTile ||
            (x & y & 1) == 0 || !Contract.Result<bool>());

        if (x <= 0 || x >= MazeSize - 1 || y <= 0 || y >= MazeSize - 1)
            return true;
        if (x == 1 || y == 1) return false;

        // Same parity means a room (both odd) or a pillar (both even).
        if (((x ^ y) & 1) == 0) return (x & 1) == 0;

        const int InteriorRoomsPerRow = (MazeSize - 3) / 2;
        int room = (x / 2 - 1) + InteriorRoomsPerRow * (y / 2 - 1);
        return ((seed >> room ^ x) & 1) != 0;
    }

    // A half-tile square overlaps at most four cells. Keep all four corners
    // clear so a wall seam cannot expand to fill the camera at close range.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool Clear(float x, float y, int seed)
    {
        const float Radius = 0.25f;
        int left = (int)(x - Radius), right = (int)(x + Radius);
        int top = (int)(y - Radius), bottom = (int)(y + Radius);
        return !(Wall(left, top, seed) | Wall(right, top, seed) |
            Wall(left, bottom, seed) | Wall(right, bottom, seed));
    }

    static int MapColor(int column, int row, int seed,
        float playerX, float playerY, float facingX, float facingY)
    {
        int tileX = (column - MapMargin) / MapTile;
        int tileY = (row - MapMargin) / MapTile;
        int color = Wall(tileX, tileY, seed) ? MapWall : MapPath;
        if (tileX == ExitTile && tileY == ExitTile) color = Amber;
        if (tileX == (int)playerX && tileY == (int)playerY) color = Cyan;

        // The white dot sits five pixels ahead of the player's tile center.
        const int FirstCenter = MapMargin + MapTile / 2;
        const int DotOffset = MapTile - 1;
        int fromCenterX = column - FirstCenter - (int)playerX * MapTile;
        int fromCenterY = row - FirstCenter - (int)playerY * MapTile;
        int dotX = fromCenterX - (int)(facingX * DotOffset);
        int dotY = fromCenterY - (int)(facingY * DotOffset);
        if (dotX * dotX + dotY * dotY <= 2) color = White;
        return color;
    }

    static int SkyColor(int column, int row, float facingX, float facingY)
    {
        const int SunRadius = 60, SunCenterY = 126;
        int sunY = row - SunCenterY;
        int sunX = column - Width / 2 + (int)(facingY * FocalLength);
        int color = 0x491124 + (row / 2) * 0x0102;

        // Face east to see the sun. Leave gaps in its lower half.
        if (facingX > 0 && sunY * sunY + sunX * sunX < SunRadius * SunRadius &&
            (sunY < 0 || (sunY & 7) < 5))
            color = 0x30ffff - row * 0x100;
        return color;
    }

    static int FloorColor(int belowHorizon, float x, float y,
        float rayX, float rayY)
    {
        // Find where this pixel's ray meets the floor. The first two
        // texture coordinates of each tile form the grid lines.
        float depth = (float)WallHalfHeight / belowHorizon;
        int floorX = (int)((x + depth * rayX) * TileSize);
        int floorY = (int)((y + depth * rayY) * TileSize);
        bool gridLine = (floorX & (TileSize - 1)) < 2 ||
                        (floorY & (TileSize - 1)) < 2;
        return gridLine ? FloorGrid : FloorBase + (belowHorizon / 8) * 0x020101;
    }

    static int WallColor(int wallY, int panel, int light, bool gate)
    {
        if (gate) return (panel & 7) == 0 ? 0xe5ffff : Amber;

        // Cyan strips run along the top and bottom of each wall.
        if (wallY < -WallHalfHeight + 7 || wallY > WallHalfHeight - 10)
            return Cyan;

        bool seam = panel < 3 || (wallY & (TileSize - 1)) == TileSize / 2;
        return WallShadow + (seam ? 0 : light * WallLight);
    }

    public static void Main() { }

    // The browser calls this once per frame with 0..50 elapsed milliseconds.
    [UnmanagedCallersOnly(EntryPoint = "render")]
    static unsafe int Render(float ms, int keys, uint address, int seed)
    {
        // The zero-filled allocation has room for the camera after the image.
        const int PageBytes = 65536, Pages = 19;
        if (address < PageBytes || address > uint.MaxValue - Pages * PageBytes)
            return 0;

        float x, y, facingX, facingY;
        float* camera;
        unsafe
        {
            camera = (float*)(address + Width * Height * sizeof(int));
            x = camera[0];
            y = camera[1];
            facingX = camera[2];
            facingY = camera[3];
        }
        if (x == 0)
        {
            x = y = 1.5f;
            facingX = 1;
        }

        // Each arrow occupies one bit in the mask from game.js.
        const int Left = 0, Up = 1, Right = 2, Down = 3;
        int steering = (keys >> Right & 1) - (keys >> Left & 1);
        int throttle = (keys >> Up & 1) - (keys >> Down & 1);
        float turn = steering * ms * 0.0025f;
        float walk = throttle * ms * 0.003f;

        // Rotate a little, then normalize with one Newton step.
        float turnedX = facingX - facingY * turn;
        float turnedY = facingY + facingX * turn;
        float scale = 1.5f - 0.5f * (turnedX * turnedX + turnedY * turnedY);
        facingX = turnedX * scale;
        facingY = turnedY * scale;

        // Try each axis separately so we can slide along a wall.
        float nextX = x + facingX * walk;
        float nextY = y + facingY * walk;
        if (Clear(nextX, y, seed)) x = nextX;
        if (Clear(x, nextY, seed)) y = nextY;

        unsafe
        {
            camera[0] = x;
            camera[1] = y;
            camera[2] = facingX;
            camera[3] = facingY;
        }

        // Cast one ray per screen column. Its forward component is always
        // one, so distance measures depth along the camera's viewing axis.
        for (int column = 0; column < Width; column++)
        {
            float side = (column - Width / 2) / FocalLength;
            float rayX = facingX - facingY * side;
            float rayY = facingY + facingX * side;

            // Walk the grid one crossing at a time. A ray parallel to a
            // grid line never crosses it, hence the infinite distance.
            int tileX = (int)x, tileY = (int)y;
            int stepX = rayX < 0 ? -1 : 1, stepY = rayY < 0 ? -1 : 1;
            float crossX = rayX == 0 ? float.PositiveInfinity
                : (tileX - x + (stepX > 0 ? 1 : 0)) / rayX;
            float crossY = rayY == 0 ? float.PositiveInfinity
                : (tileY - y + (stepY > 0 ? 1 : 0)) / rayY;
            float distance;
            bool vertical;
            do
            {
                vertical = crossX < crossY;
                if (vertical)
                {
                    tileX += stepX;
                    distance = crossX;
                    crossX += stepX / rayX;
                }
                else
                {
                    tileY += stepY;
                    distance = crossY;
                    crossY += stepY / rayY;
                }
            } while (!Wall(tileX, tileY, seed));

            float alongWall = vertical ? y + distance * rayY
                                       : x + distance * rayX;
            int panel = (int)(alongWall * TileSize) & (TileSize - 1);
            int light = (int)((vertical ? 42 : 64) / (distance + 1));

            // The two outer walls touching the exit form the gate.
            bool gate = tileX + tileY == 2 * ExitTile + 1;

            for (int row = 0; row < Height; row++)
            {
                // Project this pixel onto the wall. Negative is above eye
                // level. Beyond either edge we see the sky or the floor.
                int belowHorizon = row - Horizon;
                int wallY = (int)(belowHorizon * distance);
                int color;
                if (row >= MapMargin && row < MapEnd &&
                    column >= MapMargin && column < MapEnd)
                    color = MapColor(column, row, seed, x, y, facingX, facingY);
                else if (wallY < -WallHalfHeight)
                    color = SkyColor(column, row, facingX, facingY);
                else if (wallY > WallHalfHeight)
                    color = FloorColor(belowHorizon, x, y, rayX, rayY);
                else
                    color = WallColor(wallY, panel, light, gate);

                // Reject a wrapped address before the store. This also lets
                // LLVM eliminate the implicit NullReferenceException path.
                uint pixel = address + (uint)(row * Width + column) * 4;
                if (pixel < PageBytes) return 0;
                unsafe { *(int*)pixel = color | (255 << 24); }
            }
        }
        return (int)x + (int)y == 2 * ExitTile ? 1 : 0;
    }
}

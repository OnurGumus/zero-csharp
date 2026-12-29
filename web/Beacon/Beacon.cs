using System.Diagnostics.Contracts;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

static class Beacon
{
    // Each interior odd/odd room opens north or west to an earlier room.
    // The two outside corridors lead back to the same starting square.
    // Share this code across movement, rays and the map to save space.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool Wall(int u, int v, int bits)
    {
        Contract.Ensures(u > 0 && u < 12 && v > 0 && v < 12 ||
            Contract.Result<bool>());
        Contract.Ensures(u < 1 || u > 11 || v < 1 || v > 11 ||
            (u & v & 1) == 0 || !Contract.Result<bool>());
        if (u <= 0 || u >= 12 || v <= 0 || v >= 12) return true;
        if (u == 1 || v == 1) return false;
        if (((u ^ v) & 1) == 0) return (u & 1) == 0;
        int room = (u / 2 - 1) + 5 * (v / 2 - 1);
        return ((bits >> room ^ u) & 1) != 0;
    }

    // A half-tile square overlaps at most four cells. Keep all four corners
    // clear so a wall seam cannot expand to fill the camera at close range.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool Clear(float x, float y, int seed)
    {
        int left = (int)(x - 0.25f), right = (int)(x + 0.25f);
        int top = (int)(y - 0.25f), bottom = (int)(y + 0.25f);
        return !(Wall(left, top, seed) | Wall(right, top, seed) |
            Wall(left, bottom, seed) | Wall(right, bottom, seed));
    }

    public static void Main() { }

    // The host supplies elapsed milliseconds (0..50) and 640x480 RGBA pixels.
    [UnmanagedCallersOnly(EntryPoint = "render")]
    static unsafe int Render(float ms, int keys, uint address, int seed)
    {
        // A fresh allocation is zero-filled. Keep the camera behind the image
        // in the unused tail of the 19th page. No managed statics or startup.
        if (address < 65536 || address > uint.MaxValue - 19 * 65536) return 0;
        float x, y, dx, dy;
        float* state;
        unsafe
        {
            state = (float*)(address + 640 * 480 * 4);
            x = state[0];
            y = state[1];
            dx = state[2];
            dy = state[3];
        }
        if (x == 0)
        {
            x = y = 1.5f;
            dx = 1;
        }
        float turn = ((keys >> 2 & 1) - (keys & 1)) * ms * 0.0025f;
        float walk = ((keys >> 1 & 1) - (keys >> 3 & 1)) * ms * 0.003f;
        float a = dx - dy * turn, b = dy + dx * turn;
        // One Newton step for 1/length keeps the direction normalized.
        float scale = 1.5f - 0.5f * (a * a + b * b);
        dx = a * scale;
        dy = b * scale;
        float nx = x + dx * walk, ny = y + dy * walk;
        if (Clear(nx, y, seed)) x = nx;
        if (Clear(x, ny, seed)) y = ny;

        unsafe
        {
            state[0] = x;
            state[1] = y;
            state[2] = dx;
            state[3] = dy;
        }
        for (int col = 0; col < 640; col++)
        {
            float side = (col - 320) / 400f;
            float rx = dx - dy * side, ry = dy + dx * side;
            // Follow the next vertical or horizontal grid line until a wall.
            int u = (int)x, v = (int)y;
            int sx = rx < 0 ? -1 : 1, sy = ry < 0 ? -1 : 1;
            float tx = rx == 0 ? float.PositiveInfinity
                : (u - x + (sx > 0 ? 1 : 0)) / rx;
            float ty = ry == 0 ? float.PositiveInfinity
                : (v - y + (sy > 0 ? 1 : 0)) / ry;
            float distance;
            bool vertical;
            do
            {
                vertical = tx < ty;
                if (vertical)
                {
                    u += sx;
                    distance = tx;
                    tx += sx / rx;
                }
                else
                {
                    v += sy;
                    distance = ty;
                    ty += sy / ry;
                }
            } while (!Wall(u, v, seed));

            float along = vertical ? y + distance * ry : x + distance * rx;
            int panel = (int)(along * 64) & 63;
            int light = (int)((vertical ? 42 : 64) / (distance + 1));
            for (int row = 0; row < 480; row++)
            {
                int h = row - 240;
                int t = (int)(h * distance);
                int color;
                if (row >= 16 && row < 94 && col >= 16 && col < 94)
                {
                    int i = (col - 16) / 6, j = (row - 16) / 6;
                    color = Wall(i, j, seed) ? 0x20110b : 0x71462b;
                    if (i == 11 && j == 11) color = 0x4cafff;
                    if (i == (int)x && j == (int)y) color = 0xedff57;
                    // A white point just ahead shows which way we face.
                    int px = col - 19 - (int)x * 6 - (int)(dx * 5);
                    int py = row - 19 - (int)y * 6 - (int)(dy * 5);
                    if (px * px + py * py <= 2) color = 0xffffff;
                }
                else if (t < -160)
                {
                    // Sunset. The lower half of the disc breaks into bands.
                    int sun = row - 126;
                    int offset = col - 320 + (int)(dy * 400);
                    color = 0x491124 + (row / 2) * 0x0102;
                    if (dx > 0 && sun * sun + offset * offset < 3600 &&
                        (sun < 0 || (sun & 7) < 5))
                        color = 0x30ffff - row * 0x100;
                }
                else if (t > 160)
                {
                    float floor = 160f / h;
                    int gridX = (int)((x + floor * rx) * 64);
                    int gridY = (int)((y + floor * ry) * 64);
                    color = (gridX & 63) < 2 || (gridY & 63) < 2
                        ? 0x914d50 : 0x24130f + (h / 8) * 0x020101;
                }
                else if (u + v == 23)
                    color = (panel & 7) == 0 ? 0xe5ffff : 0x4cafff;
                else if (t < -153 || t > 150)
                    color = 0xedff57;
                else
                    color = 0x261407 + (panel < 3 || (t & 63) == 32
                        ? 0 : light * 0x030200);

                // Reject a wrapped address before the store. This also lets
                // LLVM eliminate the implicit NullReferenceException path.
                uint dest = address + (uint)(row * 640 + col) * 4;
                if (dest < 65536) return 0;
                unsafe { *(int*)dest = color | (255 << 24); }
            }
        }
        return (int)x + (int)y == 22 ? 1 : 0;
    }
}

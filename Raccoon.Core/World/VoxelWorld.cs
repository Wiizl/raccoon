using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Raccoon.World.Voxels;

namespace Raccoon.World;

/// <summary>
/// Builds the voxel scenery for a chunk: every tile maps to a voxel block or prop made in code
/// (placeholder art: plain colored boxes, docs/GAME_DESIGN.md "Art direction"), at 16 voxels per tile.
/// Static voxels are merged into one mesh. House tops (upper walls + roof) and tree crowns are kept as
/// separate meshes so they can fade out when the raccoon walks behind them.
/// </summary>
public sealed class VoxelWorld : IDisposable
{
    public const int VoxelsPerTile = 16;
    public const float VoxelSize = 1f / VoxelsPerTile;
    /// <summary>Voxel layers below the walking surface (the road is one layer lower than everything else).</summary>
    private const int GroundBase = 2;
    private const int HeightVoxels = 52;

    private const int HouseSplit = 8;    // walls below this height stay solid; above it they fade with the roof
    private const int HouseWall = 22;    // wall height in voxels
    private const int RoofRise = 14;
    private const int RoofOverhang = 2;
    private const int FenceHeight = 11;
    private const int HedgeHeight = 13;

    /// <summary>A mesh that fades when the raccoon stands inside <see cref="Region"/> (it would hide the raccoon).</summary>
    public sealed class FadeGroup
    {
        public required VoxelMesh Mesh;
        public required Box2 Region;
        public float Alpha = 1f;
    }

    public VoxelMesh Static { get; }
    public IReadOnlyList<FadeGroup> FadeGroups => _fadeGroups;
    public int TriangleCount { get; }

    private readonly List<FadeGroup> _fadeGroups = new();

    /// <summary>Builds and meshes everything on the CPU (safe off the main thread). Call <see cref="Upload"/> before drawing.</summary>
    public VoxelWorld(Chunk chunk)
    {
        var grid = new VoxelGrid(chunk.Width * VoxelsPerTile, HeightVoxels, chunk.Height * VoxelsPerTile);
        var worldOrigin = new Vector3(0, GroundBase, 0);

        for (int z = 0; z < chunk.Height; z++)
        for (int x = 0; x < chunk.Width; x++)
        {
            BuildGround(grid, chunk, x, z);
            switch (chunk.WallAt(x, z))
            {
                case Wall.Hedge: BuildHedge(grid, x, z); break;
                case Wall.Fence: BuildFence(grid, chunk, x, z); break;
                case Wall.Tree: BuildTrunk(grid, x, z); break;
            }
            switch (chunk.DecorationAt(x, z))
            {
                case Decoration.Bush: BuildBush(grid, x, z); break;
                case Decoration.Flowers: BuildFlowers(grid, x, z); break;
            }
        }

        foreach (var house in FindHouses(chunk))
            BuildHouse(grid, house);

        for (int z = 0; z < chunk.Height; z++)
        for (int x = 0; x < chunk.Width; x++)
            if (chunk.WallAt(x, z) == Wall.Tree)
                BuildCrown(x, z);

        Static = VoxelMesh.Build(grid, worldOrigin, VoxelSize);
        TriangleCount = Static.TriangleCount + _fadeGroups.Sum(g => g.Mesh.TriangleCount);
    }

    /// <summary>Creates the GPU buffers (main thread only).</summary>
    public void Upload(GraphicsDevice device)
    {
        Static.Upload(device);
        foreach (var g in _fadeGroups) g.Mesh.Upload(device);
    }

    /// <summary>Eases each fade group toward see-through while the raccoon is in its region.</summary>
    public void UpdateFades(Vector2 raccoon, float dt)
    {
        foreach (var g in _fadeGroups)
        {
            bool inside = raccoon.X >= g.Region.MinX && raccoon.X <= g.Region.MaxX && raccoon.Y >= g.Region.MinZ && raccoon.Y <= g.Region.MaxZ;
            float target = inside ? 0.18f : 1f;
            g.Alpha += (target - g.Alpha) * (1f - MathF.Exp(-8f * dt));
        }
    }

    // ---- Ground ----------------------------------------------------------------------------------

    private static void BuildGround(VoxelGrid g, Chunk chunk, int tx, int tz)
    {
        int x0 = tx * VoxelsPerTile, z0 = tz * VoxelsPerTile, n = VoxelsPerTile;
        var ground = chunk.GroundAt(tx, tz);
        bool road = ground is Ground.Road or Ground.RoadLine;

        // Bottom layer everywhere; the top layer is skipped on roads to form the curb.
        g.Fill(x0, 0, z0, x0 + n, 1, z0 + n, road ? Palette.Road : Palette.DirtDark);
        if (road)
        {
            if (chunk.DecorationAt(tx, tz) == Decoration.StormDrain)
            {
                // Den entrance: dark grate in the road against the curb.
                g.Fill(x0 + 2, 0, z0, x0 + 14, 1, z0 + 8, Palette.Drain);
                for (int x = x0 + 3; x < x0 + 14; x += 3) g.Fill(x, 0, z0 + 1, x + 1, 1, z0 + 7, Palette.DrainBar);
            }
            if (ground == Ground.RoadLine && tx % 2 == 0)
                g.Fill(x0 + 3, 0, z0 - 1, x0 + 13, 1, z0 + 1, Palette.RoadLine);
            return;
        }

        for (int z = 0; z < n; z++)
        for (int x = 0; x < n; x++)
        {
            int vx = x0 + x, vz = z0 + z;
            g[vx, 1, vz] = ground switch
            {
                Ground.Grass => GrassColor(vx, vz),
                Ground.Path => x % 8 == 0 || z % 8 == 0 ? Palette.PathGap : Palette.Path,
                Ground.Dirt => (VoxelGrid.Hash(vx / 2, vz / 2) & 3) == 0 ? Palette.DirtDark : Palette.Dirt,
                Ground.Deck => (z / 4) % 2 == 0 ? Palette.Deck : Palette.DeckDark,
                Ground.Sidewalk => x == 0 || (z == 0 && tz % 2 == 0) ? Palette.SidewalkSeam : Palette.Sidewalk,
                _ => Palette.Grass,
            };
        }

        if (ground == Ground.Grass)
        {
            // A few grass tufts sticking up.
            for (int i = 0; i < 3; i++)
            {
                uint h = VoxelGrid.Hash(tx * 3 + i, tz * 5 - i, 7);
                int vx = x0 + 1 + (int)(h % 14), vz = z0 + 1 + (int)((h >> 8) % 14);
                g[vx, 2, vz] = Palette.GrassLight;
            }
        }
    }

    private static byte GrassColor(int vx, int vz)
    {
        // Color varies in 4×4 voxel patches so the greedy mesher can still merge most of the lawn.
        uint h = VoxelGrid.Hash(vx >> 2, vz >> 2, 1);
        return (h % 10) switch { < 2 => Palette.GrassDark, < 3 => Palette.GrassLight, _ => Palette.Grass };
    }

    // ---- Walls -----------------------------------------------------------------------------------

    private static void BuildHedge(VoxelGrid g, int tx, int tz)
    {
        int x0 = tx * VoxelsPerTile, z0 = tz * VoxelsPerTile, n = VoxelsPerTile;
        g.Fill(x0, GroundBase, z0, x0 + n, GroundBase + HedgeHeight, z0 + n, Palette.Hedge);
        // Leafy bumps on top.
        for (int z = 0; z < n; z += 4)
        for (int x = 0; x < n; x += 4)
        {
            uint h = VoxelGrid.Hash(x0 + x, z0 + z, 3);
            int bump = (int)(h % 3);
            if (bump > 0) g.Fill(x0 + x, GroundBase + HedgeHeight, z0 + z, x0 + x + 4, GroundBase + HedgeHeight + bump, z0 + z + 4, Palette.HedgeLight);
        }
    }

    private static void BuildFence(VoxelGrid g, Chunk chunk, int tx, int tz)
    {
        foreach (var box in chunk.FenceBoxes(tx, tz))
        {
            int bx0 = (int)MathF.Round(box.MinX * VoxelsPerTile), bx1 = (int)MathF.Round(box.MaxX * VoxelsPerTile);
            int bz0 = (int)MathF.Round(box.MinZ * VoxelsPerTile), bz1 = (int)MathF.Round(box.MaxZ * VoxelsPerTile);
            for (int z = bz0; z < bz1; z++)
            for (int x = bx0; x < bx1; x++)
            {
                // Vertical boards in two shades, with a lighter cap rail.
                byte board = ((x + z) / 2) % 2 == 0 ? Palette.Fence : Palette.FenceDark;
                g.Fill(x, GroundBase, z, x + 1, GroundBase + FenceHeight, z + 1, board);
                g[x, GroundBase + FenceHeight, z] = Palette.FenceCap;
            }
        }
        // Taller post in the middle of the tile.
        int c = tx * VoxelsPerTile + Chunk.FenceInner, d = tz * VoxelsPerTile + Chunk.FenceInner;
        g.Fill(c, GroundBase, d, c + 16 - 2 * Chunk.FenceInner, GroundBase + FenceHeight + 2, d + 16 - 2 * Chunk.FenceInner, Palette.FenceCap);
    }

    private static void BuildTrunk(VoxelGrid g, int tx, int tz)
    {
        int cx = tx * VoxelsPerTile + 6, cz = tz * VoxelsPerTile + 6;
        g.Fill(cx, GroundBase, cz, cx + 4, GroundBase + 26, cz + 4, Palette.Trunk);
        // Roots.
        g.Fill(cx - 1, GroundBase, cz + 1, cx + 5, GroundBase + 2, cz + 3, Palette.Trunk);
        g.Fill(cx + 1, GroundBase, cz - 1, cx + 3, GroundBase + 2, cz + 5, Palette.Trunk);
    }

    private void BuildCrown(int tx, int tz)
    {
        const int pad = 16;
        var local = new VoxelGrid(VoxelsPerTile + pad * 2, HeightVoxels, VoxelsPerTile + pad * 2);
        float c = pad + 8f;
        local.Ellipsoid(c, GroundBase + 36, c, 15f, 12f, 15f, (x, y, z, d) =>
        {
            uint h = VoxelGrid.Hash(x + tx * 97, y, z + tz * 89);
            if (d > 0.8f && (h & 3) == 0) return Palette.Empty; // ragged edge
            if (y > GroundBase + 41) return (h & 1) == 0 ? Palette.LeavesLight : Palette.Leaves;
            if (y < GroundBase + 30) return Palette.LeavesDark;
            return (h % 5) == 0 ? Palette.LeavesLight : Palette.Leaves;
        });
        // The top of the trunk reaches into the crown.
        local.Fill(pad + 6, GroundBase + 26, pad + 6, pad + 10, GroundBase + 32, pad + 10, Palette.Trunk);

        var offset = new Vector3(tx * VoxelsPerTile - pad, 0, tz * VoxelsPerTile - pad);
        _fadeGroups.Add(new FadeGroup
        {
            Mesh = VoxelMesh.Build(local, new Vector3(0, GroundBase, 0) - offset, VoxelSize),
            // The crown hides about two tiles of ground behind (north of) the tree.
            Region = new Box2(tx - 0.7f, tz - 2.4f, tx + 1.7f, tz + 0.9f),
        });
    }

    private static void BuildBush(VoxelGrid g, int tx, int tz)
    {
        float cx = tx * VoxelsPerTile + 8, cz = tz * VoxelsPerTile + 8;
        // Taller than the raccoon, so standing in one hides it (hiding comes in a later milestone).
        g.Ellipsoid(cx, GroundBase + 3, cz, 10f, 10f, 9f, (x, y, z, d) =>
        {
            uint h = VoxelGrid.Hash(x, y, z);
            if (d > 0.75f && (h & 3) == 0) return Palette.Empty;
            return y > GroundBase + 8 && (h & 1) == 0 ? Palette.BushLight : Palette.Bush;
        });
    }

    private static void BuildFlowers(VoxelGrid g, int tx, int tz)
    {
        byte[] colors = { Palette.FlowerPink, Palette.FlowerYellow, Palette.FlowerLilac };
        for (int i = 0; i < 5; i++)
        {
            uint h = VoxelGrid.Hash(tx * 11 + i, tz * 17 + i * 3, 5);
            int x = tx * VoxelsPerTile + 2 + (int)(h % 12), z = tz * VoxelsPerTile + 2 + (int)((h >> 8) % 12);
            g.Fill(x, GroundBase, z, x + 1, GroundBase + 2, z + 1, Palette.Stem);
            g.Fill(x - 1, GroundBase + 2, z - 1, x + 2, GroundBase + 3, z + 2, colors[(h >> 16) % 3]);
        }
    }

    // ---- Houses ----------------------------------------------------------------------------------

    private readonly record struct HouseRect(int X0, int Z0, int X1, int Z1); // inclusive tile bounds

    /// <summary>Groups touching house tiles into houses (each is assumed to be a rectangle).</summary>
    private static List<HouseRect> FindHouses(Chunk chunk)
    {
        var seen = new bool[chunk.Width * chunk.Height];
        var houses = new List<HouseRect>();
        for (int z = 0; z < chunk.Height; z++)
        for (int x = 0; x < chunk.Width; x++)
        {
            if (chunk.WallAt(x, z) != Wall.House || seen[z * chunk.Width + x]) continue;
            int x1 = x, z1 = z;
            while (chunk.WallAt(x1 + 1, z) == Wall.House) x1++;
            while (chunk.WallAt(x, z1 + 1) == Wall.House) z1++;
            for (int zz = z; zz <= z1; zz++)
            for (int xx = x; xx <= x1; xx++)
                seen[zz * chunk.Width + xx] = true;
            houses.Add(new HouseRect(x, z, x1, z1));
        }
        return houses;
    }

    private void BuildHouse(VoxelGrid world, HouseRect r)
    {
        int n = VoxelsPerTile;
        int x0 = r.X0 * n, x1 = (r.X1 + 1) * n, z0 = r.Z0 * n, z1 = (r.Z1 + 1) * n;
        int doorTile = (r.X0 + r.X1) / 2;

        // Lower walls go into the static world.
        PaintWalls(world, r, x0, x1, z0, z1, GroundBase, GroundBase + HouseSplit, doorTile, Vector3.Zero);

        // Upper walls and roof go into their own grid so they can fade.
        int pad = RoofOverhang + 1;
        var local = new VoxelGrid(x1 - x0 + pad * 2, HeightVoxels, z1 - z0 + pad * 2);
        var off = new Vector3(x0 - pad, 0, z0 - pad);
        PaintWalls(local, r, x0, x1, z0, z1, GroundBase + HouseSplit, GroundBase + HouseWall, doorTile, off);

        // Stepped gable roof with the ridge running east–west.
        int roofBase = GroundBase + HouseWall;
        float half = (z1 - z0) / 2f + RoofOverhang;
        for (int z = z0 - RoofOverhang; z < z1 + RoofOverhang; z++)
        {
            float fromEdge = MathF.Min(z - (z0 - RoofOverhang) + 0.5f, (z1 + RoofOverhang) - z - 0.5f);
            int top = roofBase + 1 + (int)(RoofRise * fromEdge / half);
            bool ridge = fromEdge > half - 1.5f;
            for (int x = x0 - RoofOverhang; x < x1 + RoofOverhang; x++)
            {
                int lx = x - (int)off.X, lz = z - (int)off.Z;
                local.Fill(lx, roofBase - 1, lz, lx + 1, top, lz + 1, Palette.RoofDark);
                local[lx, top - 1, lz] = ridge ? Palette.RoofRidge : ((top - roofBase) % 2 == 0 ? Palette.Roof : Palette.RoofDark);
            }
        }

        _fadeGroups.Add(new FadeGroup
        {
            Mesh = VoxelMesh.Build(local, new Vector3(0, GroundBase, 0) - off, VoxelSize),
            // Raccoon behind the house (north of it), within the roof's shadow on screen.
            Region = new Box2(r.X0 - 0.5f, r.Z0 - 2.6f, r.X1 + 1.5f, r.Z1 + 1f),
        });
    }

    /// <summary>Paints the house walls between heights y0..y1 into <paramref name="g"/>, whose voxel (0,0,0) sits at <paramref name="off"/>.</summary>
    private static void PaintWalls(VoxelGrid g, HouseRect r, int x0, int x1, int z0, int z1, int y0, int y1, int doorTile, Vector3 off)
    {
        int ox = (int)off.X, oz = (int)off.Z, n = VoxelsPerTile;
        // Hollow shell, so a faded-out top shows a floor inside instead of a solid block.
        g.Fill(x0 - ox, y0, z0 - oz, x1 - ox, y1, z1 - oz, Palette.Wall);
        g.Fill(x0 + 2 - ox, y0, z0 + 2 - oz, x1 - 2 - ox, y1, z1 - 2 - oz, Palette.Empty);
        if (y0 == GroundBase)
            g.Fill(x0 + 2 - ox, y0, z0 + 2 - oz, x1 - 2 - ox, y0 + 1, z1 - 2 - oz, Palette.DeckDark);

        for (int y = y0; y < y1; y++)
        {
            int h = y - GroundBase;
            // Corner trim.
            foreach (int cx in new[] { x0, x1 - 1 })
            foreach (int cz in new[] { z0, z1 - 1 })
                g[cx - ox, y, cz - oz] = Palette.WallTrim;

            // South face (toward the camera): door in the middle, windows on every other tile.
            for (int tx = r.X0; tx <= r.X1; tx++)
            {
                int bx = tx * n;
                if (tx == doorTile)
                {
                    if (h < 14) g.Fill(bx + 4 - ox, y, z1 - 1 - oz, bx + 12 - ox, y + 1, z1 - oz, Palette.Door);
                    if (h is 16 or 17) g.Fill(bx + 7 - ox, y, z1 - oz, bx + 9 - ox, y + 1, z1 + 1 - oz, Palette.PorchLight);
                }
                else if ((tx - r.X0) % 2 == 1 && h is >= 9 and < 17)
                {
                    byte glass = VoxelGrid.Hash(tx, r.Z1, 9) % 3 == 0 ? Palette.WindowLit : Palette.WindowDark;
                    g.Fill(bx + 3 - ox, y, z1 - 1 - oz, bx + 13 - ox, y + 1, z1 - oz, h is 9 or 16 ? Palette.WallTrim : glass);
                }
            }
            // East and west faces: one window per tile row.
            for (int tz = r.Z0; tz <= r.Z1; tz++)
            {
                if (h is < 9 or >= 17) continue;
                int bz = tz * n;
                byte glass = VoxelGrid.Hash(r.X0, tz, 4) % 2 == 0 ? Palette.WindowLit : Palette.WindowDark;
                g.Fill(x0 - ox, y, bz + 4 - oz, x0 + 1 - ox, y + 1, bz + 12 - oz, glass);
                g.Fill(x1 - 1 - ox, y, bz + 4 - oz, x1 - ox, y + 1, bz + 12 - oz, glass);
            }
        }
    }

    public void Dispose()
    {
        Static.Dispose();
        foreach (var g in _fadeGroups) g.Mesh.Dispose();
    }
}

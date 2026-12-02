using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Raccoon.Rendering;

namespace Raccoon.World;

/// <summary>
/// Builds the 3D scenery for a chunk in the smooth low-poly, toon-shaded style: every tile maps to simple
/// shapes made in code (ground quads, boxes, rounded bushes and trees, gable roofs), with dark outlines.
/// Static scenery is one mesh. House tops (upper walls + roof) and tree crowns are separate meshes so they
/// can fade out while they stand between the camera and the raccoon.
/// Units are tiles: X east, Y up, Z south; the walking surface is y = 0.
/// </summary>
public sealed class Scenery : IDisposable
{
    /// <summary>How far the road sits below the curb.</summary>
    public const float RoadDepth = 0.06f;

    private const float WallHeight = 1.375f, WallSplit = 0.5f, WallThickness = 0.12f;
    private const float RoofRise = 0.85f, RoofOverhang = 0.2f;
    private const float FenceHeight = 0.66f, HedgeHeight = 0.62f;

    // Night palette: deep blues and purples with warm lights (docs/GAME_DESIGN.md, "Art direction").
    private static readonly Color GrassA = new(54, 92, 82), GrassB = new(44, 78, 74), GrassC = new(64, 104, 88);
    private static readonly Color PathBase = new(70, 70, 88), PathStone = new(110, 108, 128);
    private static readonly Color DirtA = new(88, 66, 70), DirtB = new(72, 54, 60);
    private static readonly Color DeckA = new(122, 90, 82), DeckB = new(100, 72, 68);
    private static readonly Color Sidewalk = new(104, 108, 130), Seam = new(80, 84, 106);
    private static readonly Color Road = new(44, 46, 64), RoadLine = new(204, 184, 116), Curb = new(120, 124, 146);
    private static readonly Color Drain = new(18, 18, 28), DrainBar = new(88, 90, 110);
    private static readonly Color Hedge = new(40, 84, 68), HedgeTop = new(54, 104, 82);
    private static readonly Color Wall = new(150, 132, 162), Trim = new(186, 174, 196), Door = new(104, 66, 70), Floor = new(92, 70, 66);
    private static readonly Color WindowLit = new(255, 208, 120), WindowDark = new(52, 58, 92), PorchLight = new(255, 232, 160);
    private static readonly Color Roof = new(104, 70, 116), RoofRidge = new(72, 48, 84);
    private static readonly Color Fence = new(150, 114, 100), FenceDark = new(124, 94, 86);
    private static readonly Color Trunk = new(98, 70, 66), Leaves = new(42, 88, 74), LeavesLight = new(58, 110, 88), LeavesDark = new(32, 70, 62);
    private static readonly Color Bush = new(46, 100, 76), BushLight = new(62, 122, 90);
    private static readonly Color Stem = new(52, 104, 72);
    private static readonly Color[] Flowers = { new(236, 150, 188), new(244, 218, 128), new(188, 170, 248) };

    /// <summary>A mesh that fades when its ground footprint <see cref="Region"/> is between the camera and the raccoon.</summary>
    public sealed class FadeGroup
    {
        public required SceneMesh Mesh;
        public required Box2 Region;
        public float Alpha = 1f;
    }

    public SceneMesh Static { get; } = new();
    public IReadOnlyList<FadeGroup> FadeGroups => _fadeGroups;
    public int TriangleCount => Static.TriangleCount + _fadeGroups.Sum(g => g.Mesh.TriangleCount);

    private readonly List<FadeGroup> _fadeGroups = new();
    private readonly Chunk _chunk;
    private readonly ToonMesh _sphere = ToonMesh.Sphere(14, 10);
    private readonly ToonMesh _smallSphere = ToonMesh.Sphere(8, 6);
    private readonly ToonMesh _trunk = ToonMesh.Tube(8, 1.25f, 0.8f);

    /// <summary>Builds everything on the CPU (safe off the main thread). Call <see cref="Upload"/> before drawing.</summary>
    public Scenery(Chunk chunk)
    {
        _chunk = chunk;
        for (int z = 0; z < chunk.Height; z++)
        for (int x = 0; x < chunk.Width; x++)
        {
            BuildGround(x, z);
            switch (chunk.WallAt(x, z))
            {
                case World.Wall.Fence: BuildFence(x, z); break;
                case World.Wall.Tree: BuildTree(x, z); break;
            }
            switch (chunk.DecorationAt(x, z))
            {
                case Decoration.Bush: BuildBush(x, z); break;
                case Decoration.Flowers: BuildFlowers(x, z); break;
            }
        }
        BuildHedges();
        foreach (var house in FindHouses())
            BuildHouse(house);
    }

    /// <summary>Creates the GPU buffers (main thread only).</summary>
    public void Upload(GraphicsDevice device)
    {
        Static.Upload(device);
        foreach (var g in _fadeGroups) g.Mesh.Upload(device);
    }

    /// <summary>
    /// Eases each fade group toward see-through while it stands between the camera and the raccoon
    /// (its footprint crosses the line from the camera to the raccoon on the ground plane), so the raccoon is never hidden.
    /// </summary>
    public void UpdateFades(Vector2 raccoon, Vector2 camera, float dt)
    {
        foreach (var g in _fadeGroups)
        {
            float target = SegmentHitsBox(camera, raccoon, g.Region) ? 0.18f : 1f;
            g.Alpha += (target - g.Alpha) * (1f - MathF.Exp(-8f * dt));
        }
    }

    /// <summary>Slab test: does the segment a→b touch the box?</summary>
    private static bool SegmentHitsBox(Vector2 a, Vector2 b, Box2 box)
    {
        float t0 = 0f, t1 = 1f;
        var d = b - a;
        if (!Clip(-d.X, a.X - box.MinX) || !Clip(d.X, box.MaxX - a.X) ||
            !Clip(-d.Y, a.Y - box.MinZ) || !Clip(d.Y, box.MaxZ - a.Y))
            return false;
        return t0 <= t1;

        bool Clip(float p, float q)
        {
            if (MathF.Abs(p) < 1e-6f) return q >= 0f;
            float r = q / p;
            if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }
    }

    // ---- Ground ----------------------------------------------------------------------------------

    private void BuildGround(int tx, int tz)
    {
        var m = Static;
        var ground = _chunk.GroundAt(tx, tz);
        float x0 = tx, z0 = tz, x1 = tx + 1, z1 = tz + 1;
        switch (ground)
        {
            case Ground.Grass:
                // Colors on shared corners blend smoothly from tile to tile.
                m.Ground(x0, z0, x1, z1, 0f, GrassAt(tx, tz), GrassAt(tx + 1, tz), GrassAt(tx + 1, tz + 1), GrassAt(tx, tz + 1));
                break;
            case Ground.Dirt:
                m.Ground(x0, z0, x1, z1, 0f, DirtAt(tx, tz), DirtAt(tx + 1, tz), DirtAt(tx + 1, tz + 1), DirtAt(tx, tz + 1));
                break;
            case Ground.Path:
                m.Ground(x0, z0, x1, z1, 0f, PathBase);
                for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++)
                    m.Ground(x0 + 0.06f + i * 0.5f, z0 + 0.06f + j * 0.5f, x0 + 0.44f + i * 0.5f, z0 + 0.44f + j * 0.5f, 0.012f, PathStone);
                break;
            case Ground.Deck:
                for (int i = 0; i < 4; i++)
                    m.Ground(x0, z0 + i * 0.25f, x1, z0 + (i + 1) * 0.25f - 0.02f, 0.01f, i % 2 == 0 ? DeckA : DeckB);
                m.Ground(x0, z0, x1, z1, 0f, DeckB);
                break;
            case Ground.Sidewalk:
                m.Ground(x0, z0, x1, z1, 0f, Sidewalk);
                m.Ground(x0, z0, x0 + 0.03f, z1, 0.004f, Seam);
                if (tz % 2 == 0) m.Ground(x0, z0, x1, z0 + 0.03f, 0.004f, Seam);
                break;
            case Ground.Road:
            case Ground.RoadLine:
                m.Ground(x0, z0, x1, z1, -RoadDepth, Road);
                if (ground == Ground.RoadLine && tx % 2 == 0)
                    m.Ground(x0 + 0.2f, z0 - 0.05f, x1 - 0.2f, z0 + 0.05f, -RoadDepth + 0.004f, RoadLine);
                // Curb face where the sidewalk drops to the road.
                if (_chunk.GroundAt(tx, tz - 1) == Ground.Sidewalk)
                    m.Quad(new(x0, 0, z0), new(x1, 0, z0), new(x1, -RoadDepth, z0), new(x0, -RoadDepth, z0), Vector3.UnitZ, Curb);
                if (_chunk.GroundAt(tx, tz + 1) == Ground.Sidewalk)
                    m.Quad(new(x0, 0, z1), new(x1, 0, z1), new(x1, -RoadDepth, z1), new(x0, -RoadDepth, z1), -Vector3.UnitZ, Curb);
                if (_chunk.DecorationAt(tx, tz) == Decoration.StormDrain)
                {
                    // Den entrance: a dark grate against the curb.
                    float y = -RoadDepth + 0.004f;
                    m.Ground(x0 + 0.12f, z0 + 0.02f, x1 - 0.12f, z0 + 0.5f, y, DrainBar);
                    for (int i = 0; i < 5; i++)
                        m.Ground(x0 + 0.18f + i * 0.13f, z0 + 0.07f, x0 + 0.26f + i * 0.13f, z0 + 0.45f, y + 0.002f, Drain);
                }
                break;
        }
    }

    private static Color GrassAt(int x, int z)
    {
        uint h = Hash(x, z, 1);
        return (h % 7) switch { 0 => GrassC, 1 or 2 => GrassB, _ => GrassA };
    }

    private static Color DirtAt(int x, int z) => (Hash(x, z, 2) & 1) == 0 ? DirtA : DirtB;

    // ---- Walls and props -------------------------------------------------------------------------

    /// <summary>Hedges are merged into runs along each row so long hedges read as one shape.</summary>
    private void BuildHedges()
    {
        for (int z = 0; z < _chunk.Height; z++)
        {
            for (int x = 0; x < _chunk.Width;)
            {
                if (_chunk.WallAt(x, z) != World.Wall.Hedge) { x++; continue; }
                int end = x;
                while (_chunk.WallAt(end + 1, z) == World.Wall.Hedge) end++;
                Static.Box(new Vector3(x + 0.02f, 0, z + 0.04f), new Vector3(end + 0.98f, HedgeHeight, z + 0.96f), Hedge);
                for (int t = x; t <= end; t++)
                {
                    uint h = Hash(t, z, 3);
                    for (int i = 0; i < 2; i++)
                    {
                        float ox = 0.25f + i * 0.5f + ((h >> (i * 4)) % 5 - 2) * 0.03f;
                        Static.Ellipsoid(_smallSphere, new Vector3(t + ox, HedgeHeight, z + 0.5f), new Vector3(0.3f, 0.14f, 0.4f), HedgeTop);
                    }
                }
                x = end + 1;
            }
        }
    }

    private void BuildFence(int tx, int tz)
    {
        bool first = true;
        foreach (var box in _chunk.FenceBoxes(tx, tz))
        {
            if (first)
            {
                // Post in the middle of the tile.
                first = false;
                var c = new Vector3((box.MinX + box.MaxX) / 2f, 0, (box.MinZ + box.MaxZ) / 2f);
                Static.Box(c - new Vector3(0.07f, 0, 0.07f), c + new Vector3(0.07f, FenceHeight + 0.1f, 0.07f), FenceDark);
                continue;
            }
            bool alongX = box.MaxX - box.MinX > box.MaxZ - box.MinZ;
            float midA = alongX ? (box.MinZ + box.MaxZ) / 2f : (box.MinX + box.MaxX) / 2f;
            float from = alongX ? box.MinX : box.MinZ, to = alongX ? box.MaxX : box.MaxZ;

            // Two rails behind the boards...
            foreach (float y in new[] { 0.18f, 0.48f })
                Static.Box(P(from, midA - 0.045f, y), P(to, midA - 0.015f, y + 0.07f), FenceDark, outline: false);
            // ...and vertical boards with gaps.
            for (float s = from + 0.02f; s < to - 0.03f; s += 0.125f)
            {
                float e = MathF.Min(s + 0.095f, to);
                Static.Box(P(s, midA - 0.015f, 0f), P(e, midA + 0.025f, FenceHeight), Fence);
            }

            Vector3 P(float along, float across, float y) => alongX ? new Vector3(along, y, across) : new Vector3(across, y, along);
        }
    }

    private void BuildTree(int tx, int tz)
    {
        var baseC = new Vector3(tx + 0.5f, 0, tz + 0.5f);
        // Trunk (tapered tube from y = 0 to 1.7), static.
        Static.AddSmooth(_trunk, Matrix.CreateScale(0.09f, 0.85f, 0.09f) * Matrix.CreateTranslation(baseC + new Vector3(0, 0.85f, 0)), Trunk);

        // Crown: a few overlapping blobs, its own mesh so it can fade.
        var crown = new SceneMesh();
        uint h = Hash(tx, tz, 4);
        float yaw = (h % 628) / 100f;
        crown.Ellipsoid(_sphere, baseC + new Vector3(0, 2.0f, 0), new Vector3(0.78f, 0.62f, 0.78f), Leaves, yaw);
        crown.Ellipsoid(_sphere, baseC + new Vector3(-0.32f, 2.32f, 0.12f), new Vector3(0.46f, 0.4f, 0.46f), LeavesLight, yaw);
        crown.Ellipsoid(_sphere, baseC + new Vector3(0.36f, 2.18f, -0.22f), new Vector3(0.5f, 0.42f, 0.5f), LeavesLight, yaw);
        crown.Ellipsoid(_sphere, baseC + new Vector3(0.12f, 1.66f, 0.3f), new Vector3(0.5f, 0.36f, 0.5f), LeavesDark, yaw);
        _fadeGroups.Add(new FadeGroup { Mesh = crown, Region = new Box2(tx - 0.35f, tz - 0.35f, tx + 1.35f, tz + 1.35f) });
    }

    private void BuildBush(int tx, int tz)
    {
        // Taller than the raccoon, so standing in one hides it (hiding comes in a later milestone).
        var c = new Vector3(tx + 0.5f, 0, tz + 0.5f);
        uint h = Hash(tx, tz, 5);
        float wob = (h % 5 - 2) * 0.03f;
        Static.Ellipsoid(_sphere, c + new Vector3(-0.17f + wob, 0.3f, 0.04f), new Vector3(0.32f, 0.34f, 0.32f), Bush);
        Static.Ellipsoid(_sphere, c + new Vector3(0.18f, 0.28f, -0.06f - wob), new Vector3(0.3f, 0.32f, 0.3f), Bush);
        Static.Ellipsoid(_sphere, c + new Vector3(0, 0.52f, 0), new Vector3(0.3f, 0.3f, 0.3f), BushLight);
    }

    private void BuildFlowers(int tx, int tz)
    {
        for (int i = 0; i < 5; i++)
        {
            uint h = Hash(tx * 11 + i, tz * 17 + i * 3, 6);
            var p = new Vector3(tx + 0.15f + (h % 70) / 100f, 0, tz + 0.15f + ((h >> 8) % 70) / 100f);
            Static.Box(p - new Vector3(0.012f, 0, 0.012f), p + new Vector3(0.012f, 0.12f, 0.012f), Stem, outline: false);
            Static.Ellipsoid(_smallSphere, p + new Vector3(0, 0.13f, 0), new Vector3(0.05f, 0.03f, 0.05f), Flowers[(h >> 16) % 3], outline: false);
        }
    }

    // ---- Houses ----------------------------------------------------------------------------------

    private readonly record struct HouseRect(int X0, int Z0, int X1, int Z1); // inclusive tile bounds

    /// <summary>Groups touching house tiles into houses (each is assumed to be a rectangle).</summary>
    private List<HouseRect> FindHouses()
    {
        var seen = new bool[_chunk.Width * _chunk.Height];
        var houses = new List<HouseRect>();
        for (int z = 0; z < _chunk.Height; z++)
        for (int x = 0; x < _chunk.Width; x++)
        {
            if (_chunk.WallAt(x, z) != World.Wall.House || seen[z * _chunk.Width + x]) continue;
            int x1 = x, z1 = z;
            while (_chunk.WallAt(x1 + 1, z) == World.Wall.House) x1++;
            while (_chunk.WallAt(x, z1 + 1) == World.Wall.House) z1++;
            for (int zz = z; zz <= z1; zz++)
            for (int xx = x; xx <= x1; xx++)
                seen[zz * _chunk.Width + xx] = true;
            houses.Add(new HouseRect(x, z, x1, z1));
        }
        return houses;
    }

    private void BuildHouse(HouseRect r)
    {
        float x0 = r.X0, x1 = r.X1 + 1, z0 = r.Z0, z1 = r.Z1 + 1;
        int doorTile = (r.X0 + r.X1) / 2;

        // Lower walls, floor, door and porch light stay solid; the rest fades with the roof.
        Walls(Static, x0, x1, z0, z1, 0f, WallSplit);
        Static.Ground(x0 + WallThickness, z0 + WallThickness, x1 - WallThickness, z1 - WallThickness, 0.01f, Floor);
        Static.Box(new Vector3(doorTile + 0.28f, 0, z1 - 0.02f), new Vector3(doorTile + 0.72f, 0.92f, z1 + 0.03f), Door);
        Static.Box(new Vector3(doorTile + 0.62f, 0.42f, z1 + 0.03f), new Vector3(doorTile + 0.66f, 0.46f, z1 + 0.045f), WindowLit, outline: false, lit: false);
        Static.Box(new Vector3(doorTile + 0.45f, 1.0f, z1), new Vector3(doorTile + 0.55f, 1.08f, z1 + 0.07f), PorchLight, outline: false, lit: false);

        var top = new SceneMesh();
        Walls(top, x0, x1, z0, z1, WallSplit, WallHeight);

        // Windows: every other tile on the front, one per tile row on the sides.
        for (int tx = r.X0; tx <= r.X1; tx++)
        {
            if (tx == doorTile || (tx - r.X0) % 2 != 1) continue;
            bool lit = Hash(tx, r.Z1, 9) % 3 == 0;
            Window(top, new Vector3(tx + 0.5f, 0.85f, z1), Vector3.UnitZ, lit);
        }
        for (int tz = r.Z0; tz <= r.Z1; tz++)
        {
            bool lit = Hash(r.X0, tz, 7) % 2 == 0;
            Window(top, new Vector3(x0, 0.85f, tz + 0.5f), -Vector3.UnitX, lit);
            Window(top, new Vector3(x1, 0.85f, tz + 0.5f), Vector3.UnitX, lit);
        }

        top.GableRoof(x0 - RoofOverhang, x1 + RoofOverhang, z0 - RoofOverhang, z1 + RoofOverhang,
            WallHeight - 0.05f, WallHeight + RoofRise, Roof, Wall, RoofRidge);

        _fadeGroups.Add(new FadeGroup { Mesh = top, Region = new Box2(x0 - 0.2f, z0 - 0.2f, x1 + 0.2f, z1 + 0.2f) });
    }

    /// <summary>Four thin wall boxes between heights y0 and y1 (hollow, so a faded house shows its floor).</summary>
    private static void Walls(SceneMesh m, float x0, float x1, float z0, float z1, float y0, float y1)
    {
        float t = WallThickness;
        m.Box(new Vector3(x0, y0, z0), new Vector3(x1, y1, z0 + t), Wall);
        m.Box(new Vector3(x0, y0, z1 - t), new Vector3(x1, y1, z1), Wall);
        m.Box(new Vector3(x0, y0, z0 + t), new Vector3(x0 + t, y1, z1 - t), Wall);
        m.Box(new Vector3(x1 - t, y0, z0 + t), new Vector3(x1, y1, z1 - t), Wall);
        // Corner trim.
        foreach (float cx in new[] { x0 - 0.02f, x1 - 0.06f })
        foreach (float cz in new[] { z0 - 0.02f, z1 - 0.06f })
            m.Box(new Vector3(cx, y0, cz), new Vector3(cx + 0.08f, y1, cz + 0.08f), Trim, outline: false);
    }

    /// <summary>A framed window centered at <paramref name="c"/> on a wall facing <paramref name="outward"/>.</summary>
    private static void Window(SceneMesh m, Vector3 c, Vector3 outward, bool lit)
    {
        var side = new Vector3(MathF.Abs(outward.Z), 0, MathF.Abs(outward.X)); // along the wall
        var half = side * 0.27f + Vector3.UnitY * 0.22f;
        var frameOut = outward * 0.03f;
        m.Box(Vector3.Min(c - half - side * 0.04f - Vector3.UnitY * 0.04f, c - half + frameOut),
              Vector3.Max(c + half + side * 0.04f + Vector3.UnitY * 0.04f, c + half + frameOut), Trim, outline: false);
        var glassOut = outward * 0.04f;
        m.Box(Vector3.Min(c - half + frameOut, c - half + glassOut), Vector3.Max(c + half + frameOut, c + half + glassOut),
              lit ? WindowLit : WindowDark, outline: false, lit: !lit);
        // Mullion.
        m.Box(Vector3.Min(c - Vector3.UnitY * 0.22f - side * 0.02f, c + Vector3.UnitY * 0.22f + side * 0.02f + outward * 0.05f),
              Vector3.Max(c - Vector3.UnitY * 0.22f - side * 0.02f, c + Vector3.UnitY * 0.22f + side * 0.02f + outward * 0.05f), Trim, outline: false);
    }

    private static uint Hash(int x, int y, int z = 0)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647);
            h = (h ^ (h >> 13)) * 1274126177;
            return h ^ (h >> 16);
        }
    }

    public void Dispose()
    {
        Static.Dispose();
        foreach (var g in _fadeGroups) g.Mesh.Dispose();
    }
}

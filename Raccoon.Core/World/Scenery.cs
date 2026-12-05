using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Raccoon.Rendering;

namespace Raccoon.World;

/// <summary>
/// Builds the 3D scenery for one rectangular area of a level (a streaming sector, see <see cref="WorldStreamer"/>) in the
/// smooth low-poly, toon-shaded style: every tile maps to simple shapes made in code (ground quads, boxes, rounded bushes
/// and trees, gable roofs), with dark outlines. Static scenery is one mesh. House tops (upper walls and roofs) and tree
/// crowns are separate meshes so they can fade out while they stand between the camera and the raccoon.
/// A house is built by the sector that holds the center of its footprint, so it is always one piece.
/// Units are tiles: X east, Y up, Z south; the walking surface is y = 0.
/// </summary>
public sealed class Scenery : IDisposable
{
    /// <summary>How far the road sits below the curb.</summary>
    public const float RoadDepth = 0.06f;

    // Houses are about 12% larger than the first version, so the raccoon reads as a raccoon, not a person.
    internal const float WallHeight = 1.55f, WallSplit = 0.5f, WallThickness = 0.12f;
    internal const float DoorHeight = 1.04f, LintelY = 1.1f;
    private const float RoofOverhang = 0.2f;
    /// <summary>Height of a cosmetic upper storey (see <see cref="House.UpperFloor"/>).</summary>
    private const float StoreyHeight = 1.3f;
    private const float FenceHeight = 0.66f, HedgeHeight = 0.62f;

    // Night palette: deep blues and purples with warm lights (docs/GAME_DESIGN.md, "Art direction").
    private static readonly Color GrassA = new(54, 92, 82), GrassB = new(44, 78, 74), GrassC = new(64, 104, 88);
    private static readonly Color PathBase = new(70, 70, 88), PathStone = new(110, 108, 128);
    private static readonly Color DirtA = new(88, 66, 70), DirtB = new(72, 54, 60);
    private static readonly Color DeckA = new(122, 90, 82), DeckB = new(100, 72, 68);
    private static readonly Color Sidewalk = new(104, 108, 130), Seam = new(80, 84, 106);
    private static readonly Color DrivewayA = new(92, 94, 112), DrivewayB = new(84, 86, 104);
    private static readonly Color Road = new(44, 46, 64), RoadLine = new(204, 184, 116), Curb = new(120, 124, 146), Crosswalk = new(178, 180, 198);
    private static readonly Color Drain = new(18, 18, 28), DrainBar = new(88, 90, 110);
    private static readonly Color Hedge = new(40, 84, 68), HedgeTop = new(54, 104, 82);
    private static readonly Color Trim = new(186, 174, 196);
    private static readonly Color GarageDoorColor = new(150, 150, 168), GarageGroove = new(118, 118, 138);
    private static readonly Color InteriorWallLit = new(170, 156, 168);
    /// <summary>Room side of the walls, already darkened for being indoors (see <see cref="NightLighting.Indoors"/>).</summary>
    private static readonly Color InteriorWall = new(InteriorWallLit.ToVector3() * NightLighting.Indoors);
    private static readonly Color WindowLit = new(255, 208, 120), WindowDark = new(52, 58, 92), PorchLight = new(255, 232, 160);
    private static readonly (Color Roof, Color Ridge)[] Roofs =
    {
        (new(104, 70, 116), new(72, 48, 84)),
        (new(78, 82, 116), new(56, 58, 86)),
        (new(118, 74, 78), new(84, 52, 58)),
        (new(70, 96, 100), new(50, 70, 74)),
    };
    private static readonly Color Fence = new(150, 114, 100), FenceDark = new(124, 94, 86);
    private static readonly Color Trunk = new(98, 70, 66), Leaves = new(42, 88, 74), LeavesLight = new(58, 110, 88), LeavesDark = new(32, 70, 62);
    private static readonly Color Bush = new(46, 100, 76), BushLight = new(62, 122, 90);
    private static readonly Color Stem = new(52, 104, 72);
    private static readonly Color[] Flowers = { new(236, 150, 188), new(244, 218, 128), new(188, 170, 248) };

    /// <summary>
    /// A mesh that fades when its ground footprint is between the camera and the raccoon (or the raccoon is inside it).
    /// The footprint is one or more boxes, so an L, T or U shaped house does not fade while the raccoon stands in its notch.
    /// </summary>
    public sealed class FadeGroup
    {
        public required SceneMesh Mesh;
        public required IReadOnlyList<Box2> Regions;
        /// <summary>Opacity while faded. Houses go almost clear so the rooms read well; tree crowns keep a hint of shape.</summary>
        public float FadedAlpha = 0.18f;
        public float Alpha = 1f;
        /// <summary>The house this group is the top of, or 0 (tree crowns).</summary>
        public int HouseId;
    }

    public SceneMesh Static { get; } = new();
    public IReadOnlyList<FadeGroup> FadeGroups => _fadeGroups;
    public int TriangleCount => Static.TriangleCount + _fadeGroups.Sum(g => g.Mesh.TriangleCount);

    private readonly List<FadeGroup> _fadeGroups = new();
    private readonly Chunk _chunk;
    private readonly TileRect _area;
    private readonly ToonMesh _sphere = ToonMesh.Sphere(14, 10);
    private readonly ToonMesh _smallSphere = ToonMesh.Sphere(8, 6);
    private readonly ToonMesh _trunk = ToonMesh.Tube(8, 1.25f, 0.8f);

    /// <summary>Builds the scenery of <paramref name="area"/> on the CPU (safe off the main thread). Call <see cref="Upload"/> before drawing.</summary>
    public Scenery(Chunk chunk, TileRect area)
    {
        _chunk = chunk;
        _area = area;
        for (int z = area.Z0; z <= area.Z1; z++)
        for (int x = area.X0; x <= area.X1; x++)
        {
            if (!chunk.InBounds(x, z)) continue;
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
        foreach (var lamp in chunk.StreetLamps)
            if (area.Contains(lamp.TileX, lamp.TileZ))
                BuildStreetLamp(lamp);
        foreach (var house in chunk.Houses)
        {
            var c = house.Bounds.Center;
            if (area.Contains((int)MathF.Floor(c.X), (int)MathF.Floor(c.Y)))
                BuildHouse(house);
        }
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
            bool between = false;
            foreach (var region in g.Regions) between |= SegmentHitsBox(camera, raccoon, region);
            float target = between ? g.FadedAlpha : 1f;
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
            case Ground.Floor:
                m.Tint = NightLighting.Indoors;
                BuildFloor(tx, tz);
                m.Tint = Vector3.One;
                break;
            case Ground.Driveway:
                m.Ground(x0, z0, x1, z1, 0f, (Hash(tx, tz, 8) & 1) == 0 ? DrivewayA : DrivewayB);
                if (tz % 3 == 0) m.Ground(x0, z0, x1, z0 + 0.03f, 0.004f, Seam);
                break;
            case Ground.Road:
            case Ground.RoadLine:
            case Ground.RoadLineNS:
            case Ground.CrosswalkNS:
            case Ground.CrosswalkEW:
            {
                m.Ground(x0, z0, x1, z1, -RoadDepth, Road);
                float paint = -RoadDepth + 0.004f;
                if (ground == Ground.RoadLine && tx % 2 == 0)
                    m.Ground(x0 + 0.2f, z0 - 0.05f, x1 - 0.2f, z0 + 0.05f, paint, RoadLine);
                if (ground == Ground.RoadLineNS && tz % 2 == 0)
                    m.Ground(x0 - 0.05f, z0 + 0.2f, x0 + 0.05f, z1 - 0.2f, paint, RoadLine);
                // Zebra crossing: three bars per tile, running along the traffic.
                for (int i = 0; i < 3 && ground is Ground.CrosswalkNS or Ground.CrosswalkEW; i++)
                {
                    float a = 0.08f + i * 0.33f, b = a + 0.18f;
                    if (ground == Ground.CrosswalkNS) m.Ground(x0 + a, z0 + 0.06f, x0 + b, z1 - 0.06f, paint, Crosswalk);
                    else m.Ground(x0 + 0.06f, z0 + a, x1 - 0.06f, z0 + b, paint, Crosswalk);
                }
                // Curb faces where a sidewalk drops to the road.
                if (_chunk.GroundAt(tx, tz - 1) == Ground.Sidewalk)
                    m.Quad(new(x0, 0, z0), new(x1, 0, z0), new(x1, -RoadDepth, z0), new(x0, -RoadDepth, z0), Vector3.UnitZ, Curb);
                if (_chunk.GroundAt(tx, tz + 1) == Ground.Sidewalk)
                    m.Quad(new(x0, 0, z1), new(x1, 0, z1), new(x1, -RoadDepth, z1), new(x0, -RoadDepth, z1), -Vector3.UnitZ, Curb);
                if (_chunk.GroundAt(tx - 1, tz) == Ground.Sidewalk)
                    m.Quad(new(x0, 0, z1), new(x0, 0, z0), new(x0, -RoadDepth, z0), new(x0, -RoadDepth, z1), Vector3.UnitX, Curb);
                if (_chunk.GroundAt(tx + 1, tz) == Ground.Sidewalk)
                    m.Quad(new(x1, 0, z0), new(x1, 0, z1), new(x1, -RoadDepth, z1), new(x1, -RoadDepth, z0), -Vector3.UnitX, Curb);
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
        for (int z = Math.Max(0, _area.Z0); z <= Math.Min(_chunk.Height - 1, _area.Z1); z++)
        {
            for (int x = Math.Max(0, _area.X0); x <= Math.Min(_chunk.Width - 1, _area.X1);)
            {
                if (_chunk.WallAt(x, z) != World.Wall.Hedge) { x++; continue; }
                int end = x;
                while (end + 1 <= _area.X1 && _chunk.WallAt(end + 1, z) == World.Wall.Hedge) end++;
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
        switch (_chunk.FenceStyleAt(tx, tz))
        {
            case FenceStyle.MetalBars: BuildMetalFence(tx, tz); break;
            case FenceStyle.Brick: BuildBrickWall(tx, tz); break;
            case FenceStyle.ChainLink: BuildChainLink(tx, tz); break;
            default: BuildWoodFence(tx, tz); break;
        }
    }

    private void BuildWoodFence(int tx, int tz)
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
            var arm = FenceArm.Of(box);
            float from = arm.Along0, to = arm.Along1, midA = arm.Across;

            // Two rails behind the boards...
            foreach (float y in new[] { 0.18f, 0.48f })
                Static.Box(arm.P(from, midA - 0.045f, y), arm.P(to, midA - 0.015f, y + 0.07f), FenceDark, outline: false);
            // ...and vertical boards with gaps.
            for (float s = from + 0.02f; s < to - 0.03f; s += 0.125f)
            {
                float e = MathF.Min(s + 0.095f, to);
                Static.Box(arm.P(s, midA - 0.015f, 0f), arm.P(e, midA + 0.025f, FenceHeight), Fence);
            }
        }
    }

    /// <summary>
    /// One rail of a fence tile (a <see cref="Chunk.FenceBoxes"/> box other than the center post) in its own frame:
    /// "along" runs with the fence, "across" through it.
    /// </summary>
    private readonly record struct FenceArm(bool AlongX, float Along0, float Along1, float Across)
    {
        public static FenceArm Of(Box2 box)
        {
            bool alongX = box.MaxX - box.MinX > box.MaxZ - box.MinZ;
            return alongX
                ? new FenceArm(true, box.MinX, box.MaxX, (box.MinZ + box.MaxZ) / 2f)
                : new FenceArm(false, box.MinZ, box.MaxZ, (box.MinX + box.MaxX) / 2f);
        }

        /// <summary>The same arm, stretched from the tile edge to the tile center (for panels hung between center posts).</summary>
        public FenceArm ToCenter(int tx, int tz)
        {
            float center = AlongX ? tx + 0.5f : tz + 0.5f;
            return MathF.Abs(Along0 - center) < MathF.Abs(Along1 - center) ? this with { Along0 = center } : this with { Along1 = center };
        }

        public float Length => Along1 - Along0;
        public Vector3 P(float along, float across, float y) => AlongX ? new Vector3(along, y, across) : new Vector3(across, y, along);
        /// <summary>Axis-aligned box from two corners given in the arm's frame.</summary>
        public void Box(SceneMesh m, float a0, float c0, float y0, float a1, float c1, float y1, Color color, bool outline = true) =>
            m.Box(Vector3.Min(P(a0, c0, y0), P(a1, c1, y1)), Vector3.Max(P(a0, c0, y0), P(a1, c1, y1)), color, outline);
        /// <summary>Unit normal pointing across the arm (toward +across).</summary>
        public Vector3 Side => AlongX ? Vector3.UnitZ : Vector3.UnitX;
    }

    private const float MetalHeight = 0.74f;
    private static readonly Color Metal = new(40, 40, 54), MetalLight = new(62, 62, 80);

    /// <summary>Black metal railing: square posts with a ball cap, two flat rails and thin bars poking up into points.</summary>
    private void BuildMetalFence(int tx, int tz)
    {
        bool first = true;
        foreach (var box in _chunk.FenceBoxes(tx, tz))
        {
            if (first)
            {
                first = false;
                var c = new Vector3(tx + 0.5f, 0, tz + 0.5f);
                Static.Box(c - new Vector3(0.045f, 0, 0.045f), c + new Vector3(0.045f, MetalHeight + 0.06f, 0.045f), Metal);
                Static.Ellipsoid(_smallSphere, c + new Vector3(0, MetalHeight + 0.09f, 0), new Vector3(0.04f), MetalLight);
                continue;
            }
            var arm = FenceArm.Of(box).ToCenter(tx, tz);
            float m = arm.Across;
            foreach (float y in new[] { 0.08f, MetalHeight - 0.1f })
                arm.Box(Static, arm.Along0, m - 0.018f, y, arm.Along1, m + 0.018f, y + 0.035f, Metal, outline: false);
            // Bars on a fixed world grid so they line up from tile to tile; skip the ones hidden in the post.
            const float spacing = 0.1f;
            for (float s = MathF.Ceiling(arm.Along0 / spacing) * spacing + 0.05f; s < arm.Along1; s += spacing)
            {
                float center = arm.AlongX ? tx + 0.5f : tz + 0.5f;
                if (MathF.Abs(s - center) < 0.07f) continue;
                arm.Box(Static, s - 0.011f, m - 0.011f, 0f, s + 0.011f, m + 0.011f, MetalHeight, Metal, outline: false);
                // Spear point: a small pyramid-ish cap made of a narrower box.
                arm.Box(Static, s - 0.006f, m - 0.006f, MetalHeight, s + 0.006f, m + 0.006f, MetalHeight + 0.045f, MetalLight, outline: false);
            }
        }
    }

    private const float BrickHeight = 0.7f;
    private static readonly Color BrickWall = new(146, 82, 84), BrickMortar = new(118, 70, 76), Coping = new(150, 146, 162);

    /// <summary>Low brick wall: solid courses with mortar lines, a pale stone coping, and a taller pier at ends and corners.</summary>
    private void BuildBrickWall(int tx, int tz)
    {
        const float half = 0.1f, cap = 0.04f;
        bool w = _chunk.WallAt(tx - 1, tz) is World.Wall.Fence or World.Wall.Hedge, e = _chunk.WallAt(tx + 1, tz) is World.Wall.Fence or World.Wall.Hedge;
        bool n = _chunk.WallAt(tx, tz - 1) is World.Wall.Fence or World.Wall.Hedge, s = _chunk.WallAt(tx, tz + 1) is World.Wall.Fence or World.Wall.Hedge;
        bool straight = (w && e && !n && !s) || (n && s && !w && !e);
        var c = new Vector3(tx + 0.5f, 0, tz + 0.5f);
        if (!straight || (tx + tz) % 4 == 0)
        {
            // Pier.
            const float p = 0.15f;
            Static.Box(c - new Vector3(p, 0, p), c + new Vector3(p, BrickHeight + 0.1f, p), BrickWall);
            Static.Box(c - new Vector3(p + 0.025f, -(BrickHeight + 0.1f), p + 0.025f), c + new Vector3(p + 0.025f, BrickHeight + 0.1f + cap, p + 0.025f), Coping);
        }
        else
        {
            Static.Box(c - new Vector3(half, 0, half), c + new Vector3(half, BrickHeight, half), BrickWall, outline: false);
        }

        bool first = true;
        foreach (var box in _chunk.FenceBoxes(tx, tz))
        {
            if (first) { first = false; continue; }
            var arm = FenceArm.Of(box).ToCenter(tx, tz);
            float m = arm.Across;
            arm.Box(Static, arm.Along0, m - half, 0f, arm.Along1, m + half, BrickHeight, BrickWall);
            arm.Box(Static, arm.Along0, m - half - 0.02f, BrickHeight, arm.Along1, m + half + 0.02f, BrickHeight + cap, Coping);

            // Mortar on both faces: a line per course and staggered joints between bricks, on a world grid so tiles match.
            const float course = 0.1f, brick = 0.22f;
            for (int side = -1; side <= 1; side += 2)
            {
                float o = m + side * (half + 0.003f);
                var normal = arm.Side * side;
                void Face(float a0, float a1, float y0, float y1) =>
                    Static.Quad(arm.P(a0, o, y0), arm.P(a1, o, y0), arm.P(a1, o, y1), arm.P(a0, o, y1), normal, BrickMortar);
                int row = 0;
                for (float y = course; y < BrickHeight - 0.01f; y += course, row++)
                    Face(arm.Along0, arm.Along1, y - 0.006f, y + 0.006f);
                row = 0;
                for (float y = 0f; y < BrickHeight - 0.01f; y += course, row++)
                {
                    float offset = row % 2 == 0 ? 0f : brick / 2f;
                    for (float a = MathF.Ceiling((arm.Along0 - offset) / brick) * brick + offset; a < arm.Along1 - 0.01f; a += brick)
                        if (a > arm.Along0 + 0.01f)
                            Face(a - 0.006f, a + 0.006f, y + 0.006f, MathF.Min(y + course, BrickHeight) - 0.006f);
                }
            }
        }
    }

    private const float ChainHeight = 0.72f;
    private static readonly Color Steel = new(138, 144, 162), Wire = new(112, 118, 138);

    /// <summary>Chain-link: round-ish steel posts, a top rail, and a diamond mesh (two sets of thin diagonal strips, both sides).</summary>
    private void BuildChainLink(int tx, int tz)
    {
        bool first = true;
        foreach (var box in _chunk.FenceBoxes(tx, tz))
        {
            if (first)
            {
                first = false;
                var c = new Vector3(tx + 0.5f, 0, tz + 0.5f);
                Static.AddSmooth(_trunk, Matrix.CreateScale(0.03f, (ChainHeight + 0.06f) / 2f, 0.03f) * Matrix.CreateTranslation(c + new Vector3(0, (ChainHeight + 0.06f) / 2f, 0)), Steel);
                Static.Ellipsoid(_smallSphere, c + new Vector3(0, ChainHeight + 0.06f, 0), new Vector3(0.035f, 0.02f, 0.035f), Steel);
                continue;
            }
            var arm = FenceArm.Of(box).ToCenter(tx, tz);
            float m = arm.Across;
            arm.Box(Static, arm.Along0, m - 0.015f, ChainHeight - 0.03f, arm.Along1, m + 0.015f, ChainHeight, Steel, outline: false);

            // Diagonal strips at ±45°, spaced on a world grid so the diamonds run on across tiles.
            const float spacing = 0.08f, strip = 0.007f, top = ChainHeight - 0.03f;
            for (int dir = -1; dir <= 1; dir += 2)
            {
                // Line: along = k + dir * y. Clip y to [0, top] and along to [Along0, Along1].
                float kMin = dir > 0 ? arm.Along0 - top : arm.Along0, kMax = dir > 0 ? arm.Along1 : arm.Along1 + top;
                for (float k = MathF.Ceiling(kMin / spacing) * spacing; k < kMax; k += spacing)
                {
                    float y0 = MathF.Max(0f, dir > 0 ? arm.Along0 - k : k - arm.Along1);
                    float y1 = MathF.Min(top, dir > 0 ? arm.Along1 - k : k - arm.Along0);
                    if (y1 - y0 < 0.01f) continue;
                    float a0 = k + dir * y0, a1 = k + dir * y1;
                    float l0 = Math.Clamp(a0 - strip, arm.Along0, arm.Along1), r0 = Math.Clamp(a0 + strip, arm.Along0, arm.Along1);
                    float l1 = Math.Clamp(a1 - strip, arm.Along0, arm.Along1), r1 = Math.Clamp(a1 + strip, arm.Along0, arm.Along1);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float o = m + side * 0.004f;
                        Static.Quad(arm.P(l0, o, y0), arm.P(r0, o, y0), arm.P(r1, o, y1), arm.P(l1, o, y1), arm.Side * side, Wire);
                    }
                }
            }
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
        _fadeGroups.Add(new FadeGroup { Mesh = crown, Regions = new[] { new Box2(tx - 0.35f, tz - 0.35f, tx + 1.35f, tz + 1.35f) } });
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

    // ---- Floors ----------------------------------------------------------------------------------

    private static readonly Color WoodA = new(112, 84, 74), WoodB = new(100, 74, 66);
    private static readonly Color Carpet = new(92, 82, 118), CarpetB = new(86, 76, 110);
    private static readonly Color TileA = new(150, 150, 168), TileB = new(118, 118, 140);
    private static readonly Color BathA = new(136, 164, 176), BathB = new(112, 140, 156);
    private static readonly Color ConcreteFloor = new(92, 94, 108), ConcreteFloorB = new(86, 88, 102);

    private void BuildFloor(int tx, int tz)
    {
        var m = Static;
        float x0 = tx, z0 = tz, x1 = tx + 1, z1 = tz + 1;
        const float y = 0.01f;
        switch (_chunk.RoomAt(tx, tz))
        {
            case RoomType.Living:
                for (int i = 0; i < 4; i++)
                    m.Ground(x0, z0 + i * 0.25f, x1, z0 + (i + 1) * 0.25f, y, ((i + tx) & 1) == 0 ? WoodA : WoodB);
                break;
            case RoomType.Bedroom:
                m.Ground(x0, z0, x1, z1, y, (Hash(tx, tz, 10) & 1) == 0 ? Carpet : CarpetB);
                break;
            case RoomType.Kitchen:
            case RoomType.Bathroom:
                var (a, b) = _chunk.RoomAt(tx, tz) == RoomType.Kitchen ? (TileA, TileB) : (BathA, BathB);
                for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++)
                    m.Ground(x0 + i * 0.5f, z0 + j * 0.5f, x0 + (i + 1) * 0.5f, z0 + (j + 1) * 0.5f, y, ((i + j) & 1) == 0 ? a : b);
                break;
            default:
                m.Ground(x0, z0, x1, z1, y, (Hash(tx, tz, 11) & 1) == 0 ? ConcreteFloor : ConcreteFloorB);
                break;
        }
    }

    // ---- Houses ----------------------------------------------------------------------------------

    /// <summary>One tile edge seen from the tile inside the house: <see cref="Out"/> points to the neighbor.</summary>
    private readonly record struct EdgeFrame(Vector3 Origin, Vector3 Along, Vector3 Out)
    {
        public Vector3 P(float s, float y, float o) => Origin + Along * s + Out * o + Vector3.UnitY * y;

        public static EdgeFrame For(int x, int z, int dx, int dz) => (dx, dz) switch
        {
            (0, -1) => new(new Vector3(x, 0, z), Vector3.UnitX, -Vector3.UnitZ),
            (0, 1) => new(new Vector3(x, 0, z + 1), Vector3.UnitX, Vector3.UnitZ),
            (-1, 0) => new(new Vector3(x, 0, z), Vector3.UnitZ, -Vector3.UnitX),
            _ => new(new Vector3(x + 1, 0, z), Vector3.UnitZ, Vector3.UnitX),
        };
    }

    private static void Box(SceneMesh m, EdgeFrame f, float s0, float s1, float o0, float o1, float y0, float y1, Color color, bool outline = true, bool lit = true)
    {
        var a = f.P(s0, y0, o0);
        var b = f.P(s1, y1, o1);
        m.Box(Vector3.Min(a, b), Vector3.Max(a, b), color, outline, lit);
    }

    private static void FaceQuad(SceneMesh m, EdgeFrame f, float s0, float s1, float y0, float y1, float o, Color color) =>
        m.Quad(f.P(s0, y0, o), f.P(s1, y0, o), f.P(s1, y1, o), f.P(s0, y1, o), f.Out, color);

    private static Color MaterialColor(Material m) => m switch
    {
        Material.Planks => new Color(146, 112, 100),
        Material.Brick => new Color(150, 84, 86),
        Material.Concrete => new Color(128, 132, 148),
        _ => new Color(178, 162, 178),
    };

    /// <summary>Surface detail on an outside wall face: board lines, brick courses, concrete panel seams (stucco stays plain).</summary>
    private static void Finish(SceneMesh m, EdgeFrame f, Material material, float s0, float s1, float y0, float y1, float o, int seed)
    {
        float face = o + 0.004f;
        switch (material)
        {
            case Material.Planks:
            {
                var line = new Color(112, 84, 78);
                for (float y = 0.15f; y < y1; y += 0.15f)
                    if (y > y0 + 0.01f) FaceQuad(m, f, s0, s1, y - 0.012f, y + 0.006f, face, line);
                break;
            }
            case Material.Brick:
            {
                var mortar = new Color(170, 140, 146);
                int row = 0;
                for (float y = 0.11f; y < y1 + 0.11f; y += 0.11f, row++)
                {
                    float rowTop = MathF.Min(y, y1), rowBottom = MathF.Max(y - 0.11f, y0);
                    if (rowTop <= y0) continue;
                    if (y < y1) FaceQuad(m, f, s0, s1, y - 0.008f, y + 0.008f, face, mortar);
                    float offset = (row + seed) % 2 == 0 ? 0f : 0.125f;
                    for (float s = s0 + offset + 0.25f; s < s1 - 0.02f; s += 0.25f)
                        FaceQuad(m, f, s - 0.008f, s + 0.008f, rowBottom, rowTop, face, mortar);
                }
                break;
            }
            case Material.Concrete:
            {
                var seam = new Color(104, 108, 124);
                FaceQuad(m, f, s0 + 0.06f, s0 + 0.08f, y0, y1, face, seam);
                if (y0 < 0.7f && y1 > 0.7f) FaceQuad(m, f, s0, s1, 0.69f, 0.71f, face, seam);
                break;
            }
        }
    }

    private void BuildHouse(House house)
    {
        var top = new SceneMesh(); // upper walls and roofs: fades with the house
        var wallColor = MaterialColor(house.Material);
        var b = house.Bounds;

        for (int z = b.Z0; z <= b.Z1; z++)
        for (int x = b.X0; x <= b.X1; x++)
        {
            if (_chunk.HouseAt(x, z) != house.Id) continue;
            foreach (var (dx, dz) in new[] { (0, -1), (-1, 0), (0, 1), (1, 0) })
            {
                bool outside = _chunk.HouseAt(x + dx, z + dz) != house.Id;
                // Inner edges are drawn once, from the tile north or west of them.
                if (!outside && (dx > 0 || dz > 0)) continue;
                var edge = (dx, dz) switch
                {
                    (0, -1) => _chunk.NorthEdge(x, z),
                    (0, 1) => _chunk.SouthEdge(x, z),
                    (-1, 0) => _chunk.WestEdge(x, z),
                    _ => _chunk.EastEdge(x, z),
                };
                if (edge == Edge.None) continue;
                BuildEdge(house, top, EdgeFrame.For(x, z, dx, dz), edge, outside, wallColor, Hash(x * 4 + dx + 2, z * 4 + dz + 2, 12), _chunk.RoomAt(x, z));
            }
        }

        if (house.UpperFloor) BuildUpperFloor(house, top, house.Wings[0], wallColor);

        // One gable roof per wing, ridge along its longer side. A two-storey main wing has its roof one storey up.
        var (roof, ridge) = Roofs[house.RoofColor % Roofs.Length];
        for (int i = 0; i < house.Wings.Count; i++)
        {
            var w = house.Wings[i];
            float x0 = w.X0 - RoofOverhang, x1 = w.X1 + 1 + RoofOverhang, z0 = w.Z0 - RoofOverhang, z1 = w.Z1 + 1 + RoofOverhang;
            float rise = 0.34f + 0.11f * Math.Min(w.Width, w.Depth);
            float eaves = WallHeight + (house.UpperFloor && i == 0 ? StoreyHeight : 0f);
            top.GableRoof(x0, x1, z0, z1, eaves - 0.05f, eaves + rise, roof, wallColor, ridge, ridgeAlongZ: w.Depth > w.Width);
        }

        Static.Tint = NightLighting.Indoors;
        foreach (var f in _chunk.Furniture)
            if (f.HouseId == house.Id)
                BuildFurniture(f);
        Static.Tint = Vector3.One;

        // One box per wing (walls plus roof overhang), not the bounding box: the notch of an L-shaped house is outside.
        var regions = house.Wings.Select(w => new Box2(w.X0 - RoofOverhang, w.Z0 - RoofOverhang, w.X1 + 1 + RoofOverhang, w.Z1 + 1 + RoofOverhang)).ToList();
        _fadeGroups.Add(new FadeGroup { Mesh = top, Regions = regions, FadedAlpha = 0.08f, HouseId = house.Id });
    }

    /// <summary>
    /// The cosmetic second storey of a wing: outer walls with the house's finish, a trim band at the floor line and some
    /// windows. It is hollow (nothing up there, no stairs) and part of the fading top, so it never hides the rooms below.
    /// </summary>
    private void BuildUpperFloor(House house, SceneMesh top, TileRect wing, Color wallColor)
    {
        const float t = WallThickness / 2f;
        float y0 = WallHeight, y1 = WallHeight + StoreyHeight;
        void Side(int x, int z, int dx, int dz)
        {
            var f = EdgeFrame.For(x, z, dx, dz);
            Box(top, f, -t, 1f + t, 0f, t, y0, y1, wallColor);
            Box(top, f, -t, 1f + t, -t, 0f, y0, y1, InteriorWall);
            Finish(top, f, house.Material, -t, 1f + t, y0, y1, t, (x + z) & 1);
            Box(top, f, -t, 1f + t, t, t + 0.035f, y0 - 0.04f, y0 + 0.05f, Trim, outline: false);
            // Windows, except where a lower wing's roof leans against this wall.
            uint hash = Hash(x * 4 + dx + 2, z * 4 + dz + 2, 31);
            if (_chunk.HouseAt(x + dx, z + dz) != house.Id && hash % 5 < 3)
                Window(top, f.P(0.5f, y0 + 0.62f, t), f.Out, lit: (hash >> 4) % 4 == 0);
        }
        for (int x = wing.X0; x <= wing.X1; x++) { Side(x, wing.Z0, 0, -1); Side(x, wing.Z1, 0, 1); }
        for (int z = wing.Z0; z <= wing.Z1; z++) { Side(wing.X0, z, -1, 0); Side(wing.X1, z, 1, 0); }
    }

    /// <summary>
    /// A wall, doorway or door on one tile edge. Outside walls are two layers: the house's material outside, paint inside.
    /// The lower part is static; the upper part goes in <paramref name="top"/> and fades with the roof, so the rooms are visible.
    /// </summary>
    private void BuildEdge(House house, SceneMesh top, EdgeFrame f, Edge edge, bool outside, Color wallColor, uint hash, RoomType room)
    {
        const float t = WallThickness / 2f;
        void Layer(SceneMesh m, float s0, float s1, float y0, float y1)
        {
            if (y1 <= y0) return;
            if (outside)
            {
                Box(m, f, s0, s1, 0f, t, y0, y1, wallColor);
                Box(m, f, s0, s1, -t, 0f, y0, y1, InteriorWall);
                Finish(m, f, house.Material, s0, s1, y0, y1, t, (int)(hash & 1));
            }
            else Box(m, f, s0, s1, -t, t, y0, y1, InteriorWall);
        }
        void Solid(float s0, float s1, float y0, float y1)
        {
            Layer(Static, s0, s1, y0, MathF.Min(y1, WallSplit));
            Layer(top, s0, s1, MathF.Max(y0, WallSplit), y1);
        }

        switch (edge)
        {
            case Edge.Wall:
                Solid(-t, 1f + t, 0f, WallHeight);
                if (outside && room is not (RoomType.Garage or RoomType.Storage) && hash % 3 != 0)
                    Window(top, f.P(0.5f, 0.97f, t), f.Out, lit: (hash >> 4) % 3 == 0);
                break;

            case Edge.Doorway:
                Solid(-t, 1f + t, LintelY, WallHeight);
                Solid(-t, 0.08f, 0f, LintelY);
                Solid(0.92f, 1f + t, 0f, LintelY);
                break;

            case Edge.Door:
            case Edge.LockedDoor:
                Solid(-t, 1f + t, LintelY, WallHeight);
                Solid(-t, 0.1f, 0f, LintelY);
                Solid(0.9f, 1f + t, 0f, LintelY);
                // The door panel itself moves (it swings open when the raccoon walks into it): see Doors.
                if (outside)
                {
                    // Porch light over the door, and a doormat.
                    // Above the lintel, so it belongs to the fading top (it would hang in the air when the roof fades).
                    Box(top, f, 0.45f, 0.55f, t, t + 0.07f, 1.15f, 1.23f, PorchLight, outline: false, lit: false);
                    Box(Static, f, 0.2f, 0.8f, t + 0.05f, t + 0.4f, 0f, 0.015f, new Color(96, 70, 80), outline: false);
                }
                break;

            case Edge.GarageDoor:
                Solid(-t, 1f + t, LintelY, WallHeight);
                Box(Static, f, -t, 1f + t, -0.03f, 0.03f, 0f, WallSplit, GarageDoorColor);
                Box(top, f, -t, 1f + t, -0.03f, 0.03f, WallSplit, LintelY, GarageDoorColor);
                for (float y = 0.2f; y < LintelY; y += 0.2f)
                    FaceQuad(y < WallSplit ? Static : top, f, -t, 1f + t, y - 0.012f, y + 0.012f, 0.034f, GarageGroove);
                break;
        }
    }

    // ---- Street lamps ---------------------------------------------------------------------------

    private static readonly Color LampPost = new(70, 74, 92), LampBulb = new(255, 226, 170);

    /// <summary>A slim post at the curb, an arm out over the road and a glowing lamp head (its light: <see cref="LightPools"/>).</summary>
    private void BuildStreetLamp(StreetLamp lamp)
    {
        var m = Static;
        const float h = StreetLamp.PostHeight, r = StreetLamp.PostHalf;
        var p = lamp.Post;
        m.Box(new Vector3(p.X - r * 1.6f, 0f, p.Y - r * 1.6f), new Vector3(p.X + r * 1.6f, 0.12f, p.Y + r * 1.6f), LampPost);
        m.Box(new Vector3(p.X - r, 0f, p.Y - r), new Vector3(p.X + r, h, p.Y + r), LampPost);
        // Arm from the top of the post to above the head.
        var head = lamp.Head;
        var lo = Vector2.Min(p, head) - new Vector2(0.03f);
        var hi = Vector2.Max(p, head) + new Vector2(0.03f);
        m.Box(new Vector3(lo.X, h - 0.06f, lo.Y), new Vector3(hi.X, h, hi.Y), LampPost);
        // Hood and the bulb under it.
        m.Box(new Vector3(head.X - 0.13f, h - 0.1f, head.Y - 0.13f), new Vector3(head.X + 0.13f, h - 0.02f, head.Y + 0.13f), LampPost);
        m.Box(new Vector3(head.X - 0.09f, h - 0.16f, head.Y - 0.09f), new Vector3(head.X + 0.09f, h - 0.1f, head.Y + 0.09f), LampBulb, outline: false, lit: false);
    }

    // ---- Furniture -------------------------------------------------------------------------------

    private static readonly Color FurnitureWood = new(118, 84, 74), FurnitureDark = new(92, 66, 62);
    private static readonly Color Porcelain = new(214, 218, 232), Linen = new(204, 200, 220), Cardboard = new(156, 120, 88);
    private static readonly Color[] Fabrics = { new(120, 96, 150), new(150, 90, 96), new(84, 120, 140), new(150, 132, 86) };
    private static readonly Color[] CarPaint = { new(170, 70, 80), new(70, 110, 170), new(200, 196, 210), new(80, 140, 110) };


    private void BuildFurniture(Furniture item)
    {
        var m = Static;
        var r = item.Rect;
        float x0 = r.X0, z0 = r.Z0, x1 = r.X1 + 1, z1 = r.Z1 + 1;
        uint h = Hash(r.X0, r.Z0, 13);
        var wall = FurnitureShape.WallSide(_chunk, r);
        var (wx, wz) = wall;

        void B(float ax, float ay, float az, float bx, float by, float bz, Color c, bool outline = true, bool lit = true) =>
            m.Box(new Vector3(ax, ay, az), new Vector3(bx, by, bz), c, outline, lit);

        // Coordinates relative to the wall: "back" is the side against the wall, "depth" goes out into the room.
        // Returns a box spanning [s0,s1] along the wall and [d0,d1] out from it.
        // (Same mapping as the collision footprints in FurnitureShape.)
        void Against(float s0, float s1, float d0, float d1, float y0, float y1, Color c, bool outline = true)
        {
            var f = FurnitureShape.Against(r, wall, s0, s1, d0, d1);
            m.Box(new Vector3(f.MinX, y0, f.MinZ), new Vector3(f.MaxX, y1, f.MaxZ), c, outline);
        }
        var (len, depth) = FurnitureShape.Size(r, wall);

        switch (item.Kind)
        {
            case FurnitureKind.Bed:
            {
                // Head against the wall when the bed is pushed in end-first, else against the long wall.
                var fabric = Fabrics[h % Fabrics.Length];
                Against(0.06f, len - 0.06f, 0.04f, depth - 0.06f, 0f, 0.22f, FurnitureWood);
                Against(0.1f, len - 0.1f, 0.08f, depth - 0.1f, 0.22f, 0.32f, Linen);
                if (depth > len) // head at the wall
                {
                    Against(0.16f, len - 0.16f, 0.12f, 0.42f, 0.32f, 0.4f, Porcelain, outline: false);
                    Against(0.08f, len - 0.08f, depth * 0.4f, depth - 0.08f, 0.3f, 0.36f, fabric);
                }
                else
                {
                    Against(0.12f, 0.42f, 0.14f, depth - 0.14f, 0.32f, 0.4f, Porcelain, outline: false);
                    Against(len * 0.35f, len - 0.08f, 0.06f, depth - 0.08f, 0.3f, 0.36f, fabric);
                }
                break;
            }
            case FurnitureKind.Wardrobe:
                Against(0.08f, len - 0.08f, 0.04f, 0.55f, 0f, 1.0f, FurnitureDark);
                Against(len / 2f - 0.01f, len / 2f + 0.01f, 0.55f, 0.57f, 0.1f, 0.92f, FurnitureWood, outline: false);
                break;
            case FurnitureKind.Sofa:
            {
                var fabric = Fabrics[(h >> 3) % Fabrics.Length];
                Against(0.06f, len - 0.06f, 0.08f, 0.8f, 0f, 0.24f, fabric);
                Against(0.06f, len - 0.06f, 0.06f, 0.26f, 0.24f, 0.52f, new Color(fabric.ToVector3() * 0.85f));
                Against(0.06f, 0.2f, 0.26f, 0.8f, 0.24f, 0.36f, new Color(fabric.ToVector3() * 0.85f));
                Against(len - 0.2f, len - 0.06f, 0.26f, 0.8f, 0.24f, 0.36f, new Color(fabric.ToVector3() * 0.85f));
                break;
            }
            case FurnitureKind.Table:
            case FurnitureKind.Workbench:
            {
                float y = item.Kind == FurnitureKind.Table ? 0.38f : 0.46f;
                B(x0 + 0.14f, y, z0 + 0.14f, x1 - 0.14f, y + 0.06f, z1 - 0.14f, FurnitureWood);
                foreach (float lx in new[] { x0 + 0.18f, x1 - 0.24f })
                foreach (float lz in new[] { z0 + 0.18f, z1 - 0.24f })
                    B(lx, 0, lz, lx + 0.06f, y, lz + 0.06f, FurnitureDark, outline: false);
                if (item.Kind == FurnitureKind.Workbench)
                    B(x0 + 0.3f, y + 0.06f, z0 + 0.3f, x0 + 0.55f, y + 0.16f, z0 + 0.45f, new Color(170, 70, 80));
                break;
            }
            case FurnitureKind.Counter:
                Against(0.02f, len - 0.02f, 0.02f, 0.62f, 0f, 0.44f, new Color(140, 140, 162));
                Against(0f, len, 0f, 0.66f, 0.44f, 0.49f, new Color(190, 186, 204));
                Against(0.25f, 0.75f, 0.12f, 0.48f, 0.49f, 0.495f, new Color(80, 86, 110), outline: false); // sink
                break;
            case FurnitureKind.Fridge:
                Against(0.12f, len - 0.12f, 0.04f, 0.7f, 0f, 0.95f, Porcelain);
                Against(len - 0.24f, len - 0.2f, 0.7f, 0.74f, 0.5f, 0.75f, new Color(140, 144, 160), outline: false);
                break;
            case FurnitureKind.Tub:
                Against(0.04f, len - 0.04f, 0.04f, depth - 0.1f, 0f, 0.3f, Porcelain);
                Against(0.12f, len - 0.12f, 0.12f, depth - 0.18f, 0.3f, 0.305f, new Color(110, 150, 196), outline: false);
                break;
            case FurnitureKind.Toilet:
                Against(0.3f, 0.7f, 0.04f, 0.22f, 0f, 0.46f, Porcelain);
                Against(0.34f, 0.66f, 0.2f, 0.62f, 0f, 0.24f, Porcelain);
                break;
            case FurnitureKind.Shelf:
                Against(0.06f, len - 0.06f, 0.04f, 0.4f, 0f, 0.92f, FurnitureWood);
                for (int i = 0; i < 3; i++)
                {
                    var c = Fabrics[(h >> (i * 2)) % Fabrics.Length];
                    float s = 0.2f + ((h >> (i * 3)) % 5) * 0.25f;
                    if (s + 0.2f < len) Against(s, s + 0.2f, 0.4f, 0.48f, 0.3f * i + 0.05f, 0.3f * i + 0.2f, c, outline: false);
                }
                break;
            case FurnitureKind.Boxes:
                B(x0 + 0.12f, 0, z0 + 0.14f, x0 + 0.62f, 0.4f, z0 + 0.62f, Cardboard);
                B(x0 + 0.42f, 0, z0 + 0.46f, x1 - 0.1f, 0.3f, z1 - 0.1f, new Color(Cardboard.ToVector3() * 0.9f));
                B(x0 + 0.2f, 0.4f, z0 + 0.2f, x0 + 0.56f, 0.66f, z0 + 0.56f, new Color(Cardboard.ToVector3() * 1.08f));
                break;
            case FurnitureKind.Car:
            {
                var paint = CarPaint[h % CarPaint.Length];
                var glass = new Color(40, 46, 74);
                bool alongZ = z1 - z0 > x1 - x0;
                float ix = alongZ ? 0.22f : 0.2f, iz = alongZ ? 0.2f : 0.22f;
                B(x0 + ix, 0.14f, z0 + iz, x1 - ix, 0.46f, z1 - iz, paint);
                float cx = alongZ ? 0.3f : 0.7f, cz = alongZ ? 0.7f : 0.3f;
                B(x0 + cx, 0.46f, z0 + cz, x1 - cx, 0.74f, z1 - cz, glass);
                B(x0 + cx + 0.02f, 0.74f, z0 + cz + 0.02f, x1 - cx - 0.02f, 0.77f, z1 - cz - 0.02f, paint, outline: false);
                foreach (float fx in new[] { 0.16f, 0.72f })
                foreach (float fz in new[] { 0.16f, 0.72f })
                {
                    float px = alongZ ? x0 + 0.14f + (x1 - x0 - 0.42f) * (fx < 0.5f ? 0 : 1) : x0 + 0.35f + (x1 - x0 - 0.98f) * (fx < 0.5f ? 0 : 1);
                    float pz = alongZ ? z0 + 0.35f + (z1 - z0 - 0.98f) * (fz < 0.5f ? 0 : 1) : z0 + 0.14f + (z1 - z0 - 0.42f) * (fz < 0.5f ? 0 : 1);
                    B(px, 0, pz, px + (alongZ ? 0.14f : 0.28f), 0.22f, pz + (alongZ ? 0.28f : 0.14f), new Color(24, 24, 34));
                }
                break;
            }
        }
    }

    /// <summary>A framed window centered at <paramref name="c"/> on a wall facing <paramref name="outward"/>.</summary>
    private static void Window(SceneMesh m, Vector3 c, Vector3 outward, bool lit)
    {
        var side = new Vector3(MathF.Abs(outward.Z), 0, MathF.Abs(outward.X)); // along the wall
        var half = side * 0.3f + Vector3.UnitY * 0.25f;
        var frameOut = outward * 0.03f;
        m.Box(Vector3.Min(c - half - side * 0.04f - Vector3.UnitY * 0.04f, c - half + frameOut),
              Vector3.Max(c + half + side * 0.04f + Vector3.UnitY * 0.04f, c + half + frameOut), Trim, outline: false);
        var glassOut = outward * 0.04f;
        m.Box(Vector3.Min(c - half + frameOut, c - half + glassOut), Vector3.Max(c + half + frameOut, c + half + glassOut),
              lit ? WindowLit : WindowDark, outline: false, lit: !lit);
        // Mullion.
        m.Box(Vector3.Min(c - Vector3.UnitY * 0.25f - side * 0.02f, c + Vector3.UnitY * 0.25f + side * 0.02f + outward * 0.05f),
              Vector3.Max(c - Vector3.UnitY * 0.25f - side * 0.02f, c + Vector3.UnitY * 0.25f + side * 0.02f + outward * 0.05f), Trim, outline: false);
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

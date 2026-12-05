using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Raccoon.Rendering;

namespace Raccoon.World;

/// <summary>
/// Scenery outside the playable map, so the level does not end in empty space: the street runs on past both ends
/// (closed off by road barriers), and more houses, fences and trees stand all around. It is only for looks: no rooms,
/// no collision (the map edge is solid), and it sinks into the night fog with distance, which gives the depth a
/// parallax layer would. Built once per level from the level's name, so it is the same every time.
/// </summary>
public sealed class Backdrop : IDisposable
{
    /// <summary>How far the backdrop reaches past the map edge, in tiles (the fog ends at 30).</summary>
    public const int Reach = 34;

    private const float WallHeight = 1.78f, StoreyHeight = 1.5f; // same as Scenery
    private static readonly Color[] Walls = { new(146, 112, 100), new(150, 84, 86), new(128, 132, 148), new(178, 162, 178) };
    private static readonly (Color Roof, Color Ridge)[] Roofs =
    {
        (new(104, 70, 116), new(72, 48, 84)), (new(78, 82, 116), new(56, 58, 86)),
        (new(118, 74, 78), new(84, 52, 58)), (new(70, 96, 100), new(50, 70, 74)),
    };
    private static readonly Color WindowLit = new(255, 208, 120), WindowDark = new(52, 58, 92);
    private static readonly Color Lawn = new(50, 86, 78), Sidewalk = new(104, 108, 130), Road = new(44, 46, 64), RoadLine = new(204, 184, 116), Curb = new(120, 124, 146);
    private static readonly Color Fence = new(150, 114, 100), Trunk = new(98, 70, 66), Leaves = new(42, 88, 74), LeavesLight = new(58, 110, 88);
    private static readonly Color BarrierRed = new(200, 70, 70), BarrierWhite = new(220, 220, 230), BarrierLeg = new(70, 70, 86), Lamp = new(255, 190, 110);

    private readonly List<SceneMesh> _meshes = new();
    private readonly ToonMesh _blob = ToonMesh.Sphere(8, 6);
    private readonly ToonMesh _trunk = ToonMesh.Tube(6, 1.25f, 0.8f);

    public int TriangleCount => _meshes.Sum(m => m.TriangleCount);

    /// <summary>Builds on the CPU; call <see cref="Upload"/> on the main thread.</summary>
    public Backdrop(Chunk chunk)
    {
        var rng = new Rng(StableHash.Of(chunk.Name), StableHash.Of("backdrop"));
        int w = chunk.Width, h = chunk.Height;

        // Street rows: the rows of the map's west column that are sidewalk or road.
        var rows = new List<(int Z, Ground G)>();
        for (int z = 0; z < h; z++)
            if (chunk.GroundAt(0, z) is Ground.Sidewalk || Chunk.IsRoad(chunk.GroundAt(0, z)))
                rows.Add((z, chunk.GroundAt(0, z)));
        int streetTop = rows.Count > 0 ? rows[0].Z : h / 2, streetBottom = rows.Count > 0 ? rows[^1].Z + 1 : h / 2;

        // ---- West and east: the street goes on, with houses along it ----
        foreach (bool east in new[] { false, true })
        {
            var m = new SceneMesh();
            float x0 = east ? w : -Reach, x1 = east ? w + Reach : 0;
            foreach (var (z, g) in rows)
            {
                if (g == Ground.Sidewalk) m.Ground(x0, z, x1, z + 1, 0f, Sidewalk);
                else
                {
                    m.Ground(x0, z, x1, z + 1, -Scenery.RoadDepth, Road);
                    if (g == Ground.RoadLine)
                        for (float x = x0; x < x1; x += 2f)
                            m.Ground(x + 0.2f, z - 0.05f, x + 0.8f, z + 0.05f, -Scenery.RoadDepth + 0.004f, RoadLine);
                    if (chunk.GroundAt(0, z - 1) == Ground.Sidewalk)
                        m.Quad(new(x0, 0, z), new(x1, 0, z), new(x1, -Scenery.RoadDepth, z), new(x0, -Scenery.RoadDepth, z), Vector3.UnitZ, Curb);
                    if (chunk.GroundAt(0, z + 1) == Ground.Sidewalk)
                        m.Quad(new(x0, 0, z + 1), new(x1, 0, z + 1), new(x1, -Scenery.RoadDepth, z + 1), new(x0, -Scenery.RoadDepth, z + 1), -Vector3.UnitZ, Curb);
                }
            }
            // Lawns either side of the street, then a row of houses facing it on each side.
            m.Ground(x0, -Reach, x1, streetTop, 0f, Lawn);
            m.Ground(x0, streetBottom, x1, h + Reach, 0f, Lawn);
            // Lots step away from the map: the first house sits close to the barrier, the rest fade into the fog.
            for (float d = 3; d + 12 < Reach; d += rng.Between(16, 20))
            {
                float x = east ? w + d : -d - 12;
                House(m, rng, x, streetTop - 13, facingSouth: true);
                House(m, rng, x, streetBottom + 5, facingSouth: false);
                Tree(m, rng, x - 2, streetTop - 4);
                Tree(m, rng, x - 2, streetBottom + 3);
            }
            Barrier(m, east ? w + 0.4f : -0.6f, streetTop, streetBottom);
            _meshes.Add(m);
        }

        // Cross streets: the columns of the map's north row that are sidewalk or road. They run on past the map edge.
        var columns = new List<(int X, Ground G)>();
        for (int x = 0; x < w; x++)
            if (chunk.GroundAt(x, 0) is Ground.Sidewalk || Chunk.IsRoad(chunk.GroundAt(x, 0)))
                columns.Add((x, chunk.GroundAt(x, 0)));
        var spans = new List<(int X0, int X1)>(); // [X0, X1) of each cross street
        foreach (var (x, _) in columns)
            if (spans.Count > 0 && spans[^1].X1 == x) spans[^1] = (spans[^1].X0, x + 1);
            else spans.Add((x, x + 1));
        bool OnStreet(float a, float b) => spans.Any(s => a < s.X1 + 1 && b > s.X0 - 1);

        // ---- North and south: the next street's back yards, back to back with ours ----
        foreach (bool south in new[] { false, true })
        {
            var m = new SceneMesh();
            float z0 = south ? h : -Reach, z1 = south ? h + Reach : 0;
            // Lawn between the cross streets (the road sits below it, so it must not run underneath).
            float lx = -Reach;
            foreach (var (s0, s1) in spans.Append((w + Reach, w + Reach)))
            {
                if (s0 > lx) m.Ground(lx, z0, s0, z1, 0f, Lawn);
                lx = s1;
            }
            foreach (var (x, g) in columns)
            {
                if (g == Ground.Sidewalk) { m.Ground(x, z0, x + 1, z1, 0.002f, Sidewalk); continue; }
                m.Ground(x, z0, x + 1, z1, -Scenery.RoadDepth, Road);
                if (g == Ground.RoadLineNS)
                    for (float z = z0; z < z1; z += 2f)
                        m.Ground(x - 0.05f, z + 0.2f, x + 0.05f, z + 0.8f, -Scenery.RoadDepth + 0.004f, RoadLine);
                if (chunk.GroundAt(x - 1, 0) == Ground.Sidewalk)
                    m.Quad(new(x, 0, z1), new(x, 0, z0), new(x, -Scenery.RoadDepth, z0), new(x, -Scenery.RoadDepth, z1), Vector3.UnitX, Curb);
                if (chunk.GroundAt(x + 1, 0) == Ground.Sidewalk)
                    m.Quad(new(x + 1, 0, z0), new(x + 1, 0, z1), new(x + 1, -Scenery.RoadDepth, z1), new(x + 1, -Scenery.RoadDepth, z0), -Vector3.UnitX, Curb);
            }
            float fenceZ = south ? h + 0.6f : -0.6f;
            float fx = -Reach;
            foreach (var (s0, s1) in spans.Append((w + Reach, w + Reach)))
            {
                if (s0 > fx) m.Box(new Vector3(fx, 0, fenceZ - 0.03f), new Vector3(s0, 0.66f, fenceZ + 0.03f), Fence);
                fx = s1;
            }
            foreach (var (s0, s1) in spans)
                BarrierAcross(m, south ? h + 0.4f : -0.6f, s0, s1);
            for (float x = -Reach + 2; x < w + Reach - 10; x += rng.Between(16, 20))
            {
                if (OnStreet(x - 1, x + 15)) continue;
                // Houses face away from us (their fronts are on the next street).
                House(m, rng, x, south ? h + 9 : -17, facingSouth: south);
                for (int i = rng.Between(1, 3); i > 0; i--)
                    Tree(m, rng, x + rng.Between(0, 14), south ? h + rng.Between(2, 7) : -rng.Between(2, 7));
            }
            _meshes.Add(m);
        }
    }

    /// <summary>A plain house (walls, a few windows on the side we see, gable roof) with its front edge at z.</summary>
    private void House(SceneMesh m, Rng rng, float x, float z, bool facingSouth)
    {
        int width = rng.Between(8, 11), depth = rng.Between(7, 9);
        var wall = Walls[rng.Range(0, Walls.Length)];
        var (roof, ridge) = Roofs[rng.Range(0, Roofs.Length)];
        float x1 = x + width, z1 = z + depth;
        int storeys = rng.Chance(0.35f) ? 2 : 1;
        float height = WallHeight + (storeys - 1) * StoreyHeight;
        m.Box(new Vector3(x, 0, z), new Vector3(x1, height, z1), wall);
        // Windows on the long walls, some lit.
        for (int s = 0; s < storeys; s++)
            foreach (float wz in new[] { z - 0.02f, z1 - 0.02f })
                for (float wx = x + 1.2f; wx < x1 - 1f; wx += 2f)
                    m.Box(new Vector3(wx, 0.83f + s * StoreyHeight, wz), new Vector3(wx + 0.64f, 1.41f + s * StoreyHeight, wz + 0.04f), rng.Chance(0.3f) ? WindowLit : WindowDark, outline: false, lit: false);
        m.GableRoof(x - 0.2f, x1 + 0.2f, z - 0.2f, z1 + 0.2f, height - 0.05f, height + 0.34f + 0.11f * depth, roof, wall, ridge);
        _ = facingSouth;
    }

    private void Tree(SceneMesh m, Rng rng, float x, float z)
    {
        var c = new Vector3(x + 0.5f, 0, z + 0.5f);
        m.AddSmooth(_trunk, Matrix.CreateScale(0.09f, 0.85f, 0.09f) * Matrix.CreateTranslation(c + new Vector3(0, 0.85f, 0)), Trunk, outline: false);
        m.Ellipsoid(_blob, c + new Vector3(0, 2.0f, 0), new Vector3(0.8f, 0.64f, 0.8f), Leaves, rng.NextFloat() * 6.28f, outline: false);
        m.Ellipsoid(_blob, c + new Vector3(0.3f, 2.3f, -0.1f), new Vector3(0.5f, 0.42f, 0.5f), LeavesLight, 0f, outline: false);
    }

    /// <summary>Striped "road closed" barriers across the street where the map ends, with a little warning lamp.</summary>
    private static void Barrier(SceneMesh m, float x, int zTop, int zBottom)
    {
        for (float z = zTop + 0.2f; z < zBottom - 0.4f; z += 1.6f)
        {
            float z1 = MathF.Min(z + 1.3f, zBottom - 0.1f);
            m.Box(new Vector3(x, 0, z + 0.1f), new Vector3(x + 0.08f, 0.55f, z + 0.18f), BarrierLeg, outline: false);
            m.Box(new Vector3(x, 0, z1 - 0.18f), new Vector3(x + 0.08f, 0.55f, z1 - 0.1f), BarrierLeg, outline: false);
            for (int i = 0; i < 4; i++)
            {
                float s0 = z + (z1 - z) * i / 4f, s1 = z + (z1 - z) * (i + 1) / 4f;
                m.Box(new Vector3(x - 0.02f, 0.38f, s0), new Vector3(x + 0.1f, 0.56f, s1), i % 2 == 0 ? BarrierRed : BarrierWhite);
            }
            m.Box(new Vector3(x, 0.56f, z + 0.6f), new Vector3(x + 0.08f, 0.66f, z + 0.7f), Lamp, outline: false, lit: false);
        }
    }

    /// <summary>The same barriers, across a north-south street (running along X) at <paramref name="z"/>.</summary>
    private static void BarrierAcross(SceneMesh m, float z, int x0, int x1)
    {
        for (float x = x0 + 0.2f; x < x1 - 0.4f; x += 1.6f)
        {
            float b = MathF.Min(x + 1.3f, x1 - 0.1f);
            m.Box(new Vector3(x + 0.1f, 0, z), new Vector3(x + 0.18f, 0.55f, z + 0.08f), BarrierLeg, outline: false);
            m.Box(new Vector3(b - 0.18f, 0, z), new Vector3(b - 0.1f, 0.55f, z + 0.08f), BarrierLeg, outline: false);
            for (int i = 0; i < 4; i++)
            {
                float s0 = x + (b - x) * i / 4f, s1 = x + (b - x) * (i + 1) / 4f;
                m.Box(new Vector3(s0, 0.38f, z - 0.02f), new Vector3(s1, 0.56f, z + 0.1f), i % 2 == 0 ? BarrierRed : BarrierWhite);
            }
            m.Box(new Vector3(x + 0.6f, 0.56f, z), new Vector3(x + 0.7f, 0.66f, z + 0.08f), Lamp, outline: false, lit: false);
        }
    }

    public void Upload(GraphicsDevice device)
    {
        foreach (var m in _meshes) m.Upload(device);
    }

    public void Draw(GraphicsDevice device, BasicEffect effect)
    {
        foreach (var m in _meshes) m.Draw(device, effect);
    }

    public void Dispose()
    {
        foreach (var m in _meshes) m.Dispose();
    }
}

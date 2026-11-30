using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Raccoon.Rendering;

namespace Raccoon.World;

/// <summary>Solid block the raccoon can stand on, in the 2D play lane (x right, y up).</summary>
public readonly record struct Platform(float Left, float Right, float Top, float Bottom);

/// <summary>
/// Test level: the collision layout plus the static scenery around it, baked once into vertex buffers.
/// Play happens on the z = 0 plane; scenery sits behind it (negative z) to give depth and parallax.
/// </summary>
public sealed class Level : IDisposable
{
    public readonly List<Platform> Platforms = new()
    {
        new(-22f, -12f, 6f, -5f),     // cliff at the start
        new(-12f, 12f, 0f, -5f),
        new(4f, 7f, 2.0f, 1.4f),
        new(8.5f, 11f, 3.4f, 2.8f),
        new(12.5f, 15.5f, 2.0f, 1.4f),
        new(16f, 27f, 0f, -5f),
        new(20f, 22.5f, 1.2f, 0f),     // step block
        new(30f, 44f, 0.8f, -5f),
        new(33.5f, 36.5f, 2.8f, 2.2f),
        new(39f, 42f, 4.4f, 3.8f),
        new(47f, 68f, 0f, -5f),
        new(50f, 53f, 2.2f, 1.6f),
        new(55f, 58f, 3.6f, 3.0f),
        new(68f, 78f, 6f, -5f),       // wall at the end
    };

    public readonly Vector2 Spawn = new(-8f, 0f);
    public const float WaterLevel = -2.2f;
    public const float MeadowLevel = -1.1f;
    public const float KillY = -6f;
    public const float LaneDepth = 1.6f;

    private VertexBuffer? _main, _outline, _clouds;

    public void Build(GraphicsDevice device)
    {
        var rng = new Random(7);
        var main = new TriBatch();
        var outline = new TriBatch();
        var clouds = new TriBatch();
        var eye = new Vector3(0, 3, 16);

        // --- Play-lane platforms: dirt body with a chunky grass cap.
        foreach (var p in Platforms)
        {
            float grass = MathF.Min(0.35f, (p.Top - p.Bottom) * 0.5f);
            var dirt = new Mesh();
            Shapes.AddBox(dirt, new Vector3(p.Left, p.Bottom, -LaneDepth), new Vector3(p.Right, p.Top - grass, LaneDepth),
                (n, c) => Jitter(rng, ((int)MathF.Floor(c.Y * 1.4f) & 1) == 0 ? new Color(222, 168, 108) : new Color(204, 148, 94), 10), 1.0f);
            var cap = new Mesh();
            Shapes.AddBox(cap, new Vector3(p.Left - 0.1f, p.Top - grass, -LaneDepth - 0.1f), new Vector3(p.Right + 0.1f, p.Top, LaneDepth + 0.1f),
                (n, c) => Jitter(rng, n.Y > 0.5f ? new Color(126, 214, 92) : new Color(96, 186, 80), 12), 1.0f);
            AddStatic(main, outline, dirt, Matrix.Identity, eye, 0.05f);
            AddStatic(main, outline, cap, Matrix.Identity, eye, 0.05f);

            // A few bushes and flowers along the back edge of wide platforms.
            for (float x = p.Left + 1.2f; x < p.Right - 1f; x += 2.2f + (float)rng.NextDouble() * 2.5f)
            {
                if (rng.NextDouble() < 0.45)
                    AddProp(main, outline, Bush(rng), Matrix.CreateScale(0.45f + (float)rng.NextDouble() * 0.25f) * Matrix.CreateTranslation(x, p.Top + 0.15f, -1.15f), eye);
                else
                    AddFlower(main, rng, new Vector3(x, p.Top, -0.9f - (float)rng.NextDouble() * 0.5f), eye);
            }
        }

        // --- Water below the lane, meadow behind it.
        var water = new Mesh();
        Shapes.AddBox(water, new Vector3(-80, -4, -4.2f), new Vector3(150, WaterLevel, 12),
            (n, c) => Jitter(rng, new Color(96, 202, 240), 14), 1.6f);
        AddStatic(main, null, water, Matrix.Identity, eye, 0);

        var meadow = new Mesh();
        Shapes.AddBox(meadow, new Vector3(-80, -4, -90), new Vector3(150, MeadowLevel, -4.2f),
            (n, c) => Jitter(rng, n.Y > 0.5f ? new Color(112, 192, 104) : new Color(196, 150, 104), 10), 2.2f);
        AddStatic(main, null, meadow, Matrix.Identity, eye, 0);

        // --- Trees on the meadow, close ones outlined.
        for (float x = -30; x < 110; x += 2.5f + (float)rng.NextDouble() * 4f)
        {
            float z = -6f - (float)rng.NextDouble() * 14f;
            AddTree(main, outline, rng, new Vector3(x, MeadowLevel, z), eye);
        }

        // --- Rolling hills and distant mountains.
        for (float x = -60; x < 140; x += 14f + (float)rng.NextDouble() * 10f)
        {
            var hill = Shapes.Sphere(12, 8, (n, c) => Jitter(rng, new Color(118, 204, 112), 14));
            float r = 9f + (float)rng.NextDouble() * 8f;
            AddStatic(main, null, hill, Matrix.CreateScale(r, r * 0.55f, r * 0.7f) * Matrix.CreateTranslation(x, -1.5f, -38f - (float)rng.NextDouble() * 14f), eye, 0);
        }
        for (float x = -90; x < 180; x += 30f + (float)rng.NextDouble() * 20f)
        {
            var mountain = Shapes.Cone(7, (n, c) => Jitter(rng, new Color(120, 150, 196), 10));
            float r = 18f + (float)rng.NextDouble() * 14f;
            var baseAt = new Vector3(x, r * 0.6f - 4f, -110f);
            AddStatic(main, null, mountain, Matrix.CreateScale(r, r * 0.8f, r * 0.6f) * Matrix.CreateTranslation(baseAt), eye, 0);
            // Snow cap: a smaller white cone sharing the same tip.
            var snow = Shapes.Cone(7);
            AddStatic(main, null, snow, Matrix.CreateScale(r * 0.3f, r * 0.24f, r * 0.18f) * Matrix.CreateTranslation(baseAt + new Vector3(0, r * 0.56f + 0.4f, 0.3f)), eye, 0);
        }

        // --- Puffy clouds (kept in their own buffer so they can drift).
        for (float x = -60; x < 160; x += 16f + (float)rng.NextDouble() * 14f)
        {
            var center = new Vector3(x, 11f + (float)rng.NextDouble() * 6f, -45f - (float)rng.NextDouble() * 20f);
            int puffs = 3 + rng.Next(3);
            for (int i = 0; i < puffs; i++)
            {
                var puff = Shapes.Sphere(9, 6);
                float r = 1.6f + (float)rng.NextDouble() * 1.4f;
                var offset = new Vector3((i - puffs / 2f) * 2.0f, (float)rng.NextDouble() * 0.9f, (float)rng.NextDouble());
                clouds.AddLit(puff, Matrix.CreateScale(r, r * 0.75f, r) * Matrix.CreateTranslation(center + offset), Color.White, eye, 0f, true);
            }
        }

        _main = main.ToVertexBuffer(device);
        _outline = outline.ToVertexBuffer(device);
        _clouds = clouds.ToVertexBuffer(device);
    }

    public void DrawOutlines(GraphicsDevice device, BasicEffect effect) => DrawBuffer(device, effect, _outline, Matrix.Identity);

    public void Draw(GraphicsDevice device, BasicEffect effect, float time)
    {
        DrawBuffer(device, effect, _main, Matrix.Identity);
        DrawBuffer(device, effect, _clouds, Matrix.CreateTranslation(MathF.Sin(time * 0.03f) * 10f, 0, 0));
    }

    /// <summary>Top of the highest platform under <paramref name="x"/> at or below <paramref name="y"/>.</summary>
    public float? GroundBelow(float x, float y)
    {
        float? best = null;
        foreach (var p in Platforms)
            if (x >= p.Left && x <= p.Right && p.Top <= y + 0.05f && (best is null || p.Top > best))
                best = p.Top;
        return best;
    }

    private static void DrawBuffer(GraphicsDevice device, BasicEffect effect, VertexBuffer? vb, Matrix world)
    {
        if (vb is null) return;
        effect.World = world;
        device.SetVertexBuffer(vb);
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            device.DrawPrimitives(PrimitiveType.TriangleList, 0, vb.VertexCount / 3);
        }
        effect.World = Matrix.Identity;
    }

    private static void AddStatic(TriBatch main, TriBatch? outline, Mesh mesh, Matrix world, Vector3 eye, float outlineWidth)
    {
        main.AddLit(mesh, world, Color.White, eye, 0f, true);
        if (outline != null && outlineWidth > 0)
        {
            // Inflate around the mesh's own bounds so the dark rim has a constant width.
            var (min, max) = Bounds(mesh, world);
            var center = (min + max) / 2f;
            var half = (max - min) / 2f;
            var grow = new Vector3(
                (half.X + outlineWidth) / MathF.Max(half.X, 1e-3f),
                (half.Y + outlineWidth) / MathF.Max(half.Y, 1e-3f),
                (half.Z + outlineWidth) / MathF.Max(half.Z, 1e-3f));
            var inflate = Matrix.CreateTranslation(-center) * Matrix.CreateScale(grow) * Matrix.CreateTranslation(center);
            outline.AddFlat(mesh, world * inflate, Toon.Outline);
        }
    }

    private static void AddProp(TriBatch main, TriBatch outline, Mesh mesh, Matrix world, Vector3 eye) =>
        AddStatic(main, outline, mesh, world, eye, 0.04f);

    private static (Vector3 min, Vector3 max) Bounds(Mesh mesh, Matrix world)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var t in mesh.Tris)
        {
            foreach (var v in new[] { t.A, t.B, t.C })
            {
                var w = Vector3.Transform(v, world);
                min = Vector3.Min(min, w);
                max = Vector3.Max(max, w);
            }
        }
        return (min, max);
    }

    private static Mesh Bush(Random rng)
    {
        var m = new Mesh();
        var green = new Color(84, 180, 96);
        Shapes.Append(m, Shapes.Sphere(8, 5, (n, c) => Jitter(rng, green, 12)), Matrix.CreateScale(1.0f, 0.8f, 0.8f), Color.White);
        return m;
    }

    private static void AddFlower(TriBatch main, Random rng, Vector3 at, Vector3 eye)
    {
        Color[] petals = { new(255, 128, 160), new(255, 220, 90), new(255, 255, 255), new(170, 140, 255) };
        var stem = Shapes.Cylinder(4);
        main.AddLit(stem, Matrix.CreateScale(0.03f, 0.14f, 0.03f) * Matrix.CreateTranslation(at + new Vector3(0, 0.14f, 0)), new Color(70, 160, 70), eye, 0, true);
        var head = Shapes.Sphere(6, 4);
        main.AddLit(head, Matrix.CreateScale(0.1f, 0.07f, 0.1f) * Matrix.CreateTranslation(at + new Vector3(0, 0.3f, 0)), petals[rng.Next(petals.Length)], eye, 0, true);
    }

    private static void AddTree(TriBatch main, TriBatch outline, Random rng, Vector3 at, Vector3 eye)
    {
        bool blossom = rng.NextDouble() < 0.22;
        float size = 0.8f + (float)rng.NextDouble() * 0.6f;
        float width = at.Z > -12f ? 0.05f : 0f;

        var trunk = Shapes.Cylinder(6, (n, c) => new Color(150, 104, 72));
        AddStatic(main, outline, trunk, Matrix.CreateScale(0.22f * size, 0.9f * size, 0.22f * size) * Matrix.CreateTranslation(at + new Vector3(0, 0.9f * size, 0)), eye, width);

        Color leaf = blossom ? new Color(255, 178, 204) : (rng.NextDouble() < 0.5 ? new Color(80, 176, 92) : new Color(108, 198, 98));
        var crown = Shapes.Sphere(7, 5, (n, c) => Jitter(rng, leaf, 12));
        AddStatic(main, outline, crown, Matrix.CreateScale(1.3f * size, 1.15f * size, 1.3f * size) * Matrix.CreateTranslation(at + new Vector3(0, 2.4f * size, 0)), eye, width);
        var top = Shapes.Sphere(7, 5, (n, c) => Jitter(rng, leaf, 12));
        AddStatic(main, outline, top, Matrix.CreateScale(0.8f * size) * Matrix.CreateTranslation(at + new Vector3(0.25f * size, 3.35f * size, 0.1f)), eye, width);
    }

    private static Color Jitter(Random rng, Color c, int amount)
    {
        int d = rng.Next(-amount, amount + 1);
        return new Color(Math.Clamp(c.R + d, 0, 255), Math.Clamp(c.G + d, 0, 255), Math.Clamp(c.B + d, 0, 255));
    }

    public void Dispose()
    {
        _main?.Dispose();
        _outline?.Dispose();
        _clouds?.Dispose();
    }
}

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Raccoon.Rendering;

/// <summary>
/// A light that throws a warm pool on the ground: a street lamp now; porch lights with motion sensors later (they would
/// ramp <see cref="Intensity"/> up when something moves nearby and back down after a while).
/// </summary>
public sealed class PointLight
{
    /// <summary>The glowing bulb.</summary>
    public required Vector3 Position { get; init; }
    /// <summary>Center of the pool on the ground (X, Z).</summary>
    public required Vector2 Ground { get; init; }
    public required float Radius { get; init; }
    public Vector3 Color { get; init; } = NightLighting.LampColor;
    /// <summary>0 = off, 1 = fully on.</summary>
    public float Intensity { get; set; } = 1f;

    /// <summary>How strongly this light falls on a point at ground position <paramref name="p"/>, 0..1 (soft falloff).</summary>
    public float At(Vector2 p)
    {
        float t = 1f - Vector2.Distance(p, Ground) / Radius;
        return t <= 0f ? 0f : t * t * Intensity;
    }
}

/// <summary>
/// Draws the lights' pools on the ground and the glow around each bulb, all in two draw calls, and tells characters how
/// much lamp light falls on them. There is no per-pixel lighting yet: pools are soft additive discs on the ground
/// (the warm light pools of the art direction), so the cost stays flat on phones.
/// </summary>
public sealed class LightPools : IDisposable
{
    public List<PointLight> Lights { get; } = new();

    private const int Segments = 28;
    // Pool profile: (radius fraction, brightness) from the center out. Roughly (1 - r)^2 with a flatter middle.
    private static readonly (float R, float B)[] Rings = { (0f, 1f), (0.3f, 0.78f), (0.6f, 0.36f), (0.82f, 0.1f), (1f, 0f) };
    private const float PoolStrength = 0.42f, GlowStrength = 0.75f, GlowSize = 0.8f;
    /// <summary>Lights farther than this from the camera are skipped (they are lost in the fog anyway).</summary>
    private const float DrawDistance = 34f;

    private readonly BasicEffect _flat, _glowEffect;
    private readonly Texture2D _glow;
    private VertexPositionColor[] _pool = Array.Empty<VertexPositionColor>();
    private VertexPositionColorTexture[] _glows = Array.Empty<VertexPositionColorTexture>();

    public LightPools(GraphicsDevice device)
    {
        _flat = new BasicEffect(device) { VertexColorEnabled = true, LightingEnabled = false, TextureEnabled = false, FogEnabled = false };
        _glowEffect = new BasicEffect(device) { VertexColorEnabled = true, LightingEnabled = false, TextureEnabled = true, FogEnabled = false };
        const int size = 64;
        var data = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
            float d = MathF.Min(MathF.Sqrt(dx * dx + dy * dy), 1f);
            float a = MathF.Pow(1f - d, 2.2f) + 0.5f * MathF.Max(0f, 1f - d * 3.5f); // soft halo, brighter core
            data[y * size + x] = Microsoft.Xna.Framework.Color.White * MathF.Min(a, 1f);
        }
        _glow = new Texture2D(device, size, size);
        _glow.SetData(data);
        _glowEffect.Texture = _glow;
    }

    /// <summary>Warm light falling on a character standing at <paramref name="p"/> (add to its lighting).</summary>
    public Vector3 LightAt(Vector2 p)
    {
        var sum = Vector3.Zero;
        foreach (var l in Lights) sum += l.Color * l.At(p);
        return sum;
    }

    private int _poolCount, _glowCount;

    /// <summary>
    /// Builds this frame's pools and glows. <paramref name="fogStart"/> and <paramref name="fogEnd"/> fade far lights the
    /// way fog fades the world. Then <see cref="DrawPools"/> after the opaque ground, and <see cref="DrawGlows"/> last.
    /// </summary>
    public void Prepare(Matrix view, Matrix projection, Vector3 eye, float fogStart, float fogEnd)
    {
        _poolCount = _glowCount = 0;
        foreach (var e in new[] { _flat, _glowEffect })
        {
            e.View = view;
            e.Projection = projection;
            e.World = Matrix.Identity;
        }
        int count = 0;
        foreach (var l in Lights)
            if (l.Intensity > 0.01f && Vector2.Distance(l.Ground, new Vector2(eye.X, eye.Z)) < DrawDistance) count++;
        if (count == 0) return;
        int poolVerts = Segments * 3 * (1 + 2 * (Rings.Length - 2));
        if (_pool.Length < count * poolVerts) _pool = new VertexPositionColor[count * poolVerts];
        if (_glows.Length < count * 6) _glows = new VertexPositionColorTexture[count * 6];

        var camRight = Vector3.Normalize(new Vector3(view.M11, view.M21, view.M31));
        var camUp = Vector3.Normalize(new Vector3(view.M12, view.M22, view.M32));
        int pv = 0, gv = 0;
        foreach (var l in Lights)
        {
            if (l.Intensity <= 0.01f || Vector2.Distance(l.Ground, new Vector2(eye.X, eye.Z)) >= DrawDistance) continue;
            float fog = 1f - Math.Clamp((Vector3.Distance(eye, l.Position) - fogStart) / (fogEnd - fogStart), 0f, 1f);
            float k = l.Intensity * fog;

            // Pool: a center fan plus rings, brightness per ring.
            const float y = 0.02f;
            var c = new Vector3(l.Ground.X, y, l.Ground.Y);
            Color Ring(int i) => new(l.Color * (Rings[i].B * PoolStrength * k));
            Vector3 P(int ring, int seg)
            {
                float a = MathHelper.TwoPi * seg / Segments, r = Rings[ring].R * l.Radius;
                return c + new Vector3(MathF.Cos(a) * r, 0f, MathF.Sin(a) * r);
            }
            for (int s = 0; s < Segments; s++)
            {
                _pool[pv++] = new(c, Ring(0)); _pool[pv++] = new(P(1, s), Ring(1)); _pool[pv++] = new(P(1, s + 1), Ring(1));
                for (int i = 1; i < Rings.Length - 1; i++)
                {
                    var a0 = P(i, s); var a1 = P(i, s + 1); var b0 = P(i + 1, s); var b1 = P(i + 1, s + 1);
                    _pool[pv++] = new(a0, Ring(i)); _pool[pv++] = new(b0, Ring(i + 1)); _pool[pv++] = new(b1, Ring(i + 1));
                    _pool[pv++] = new(a0, Ring(i)); _pool[pv++] = new(b1, Ring(i + 1)); _pool[pv++] = new(a1, Ring(i));
                }
            }

            // Bulb glow: a camera-facing quad.
            var gc = new Color(l.Color * (GlowStrength * k));
            var rgt = camRight * GlowSize; var up = camUp * GlowSize;
            var q0 = l.Position - rgt - up; var q1 = l.Position + rgt - up; var q2 = l.Position + rgt + up; var q3 = l.Position - rgt + up;
            _glows[gv++] = new(q0, gc, new Vector2(0, 1)); _glows[gv++] = new(q1, gc, new Vector2(1, 1)); _glows[gv++] = new(q2, gc, new Vector2(1, 0));
            _glows[gv++] = new(q0, gc, new Vector2(0, 1)); _glows[gv++] = new(q2, gc, new Vector2(1, 0)); _glows[gv++] = new(q3, gc, new Vector2(0, 0));
        }

        _poolCount = pv / 3;
        _glowCount = gv / 3;
    }

    /// <summary>The pools on the ground, under everything standing in them.</summary>
    public void DrawPools(GraphicsDevice device) => DrawAdditive(device, () =>
    {
        _flat.CurrentTechnique.Passes[0].Apply();
        device.DrawUserPrimitives(PrimitiveType.TriangleList, _pool, 0, _poolCount);
    }, _poolCount);

    /// <summary>The glow around each bulb. Last, so nothing drawn later paints over it.</summary>
    public void DrawGlows(GraphicsDevice device) => DrawAdditive(device, () =>
    {
        device.SamplerStates[0] = SamplerState.LinearClamp;
        _glowEffect.CurrentTechnique.Passes[0].Apply();
        device.DrawUserPrimitives(PrimitiveType.TriangleList, _glows, 0, _glowCount);
    }, _glowCount);

    private static void DrawAdditive(GraphicsDevice device, Action draw, int triangles)
    {
        if (triangles == 0) return;
        device.BlendState = BlendState.Additive;
        device.DepthStencilState = DepthStencilState.DepthRead;
        device.RasterizerState = RasterizerState.CullNone;
        draw();
        device.BlendState = BlendState.Opaque;
        device.DepthStencilState = DepthStencilState.Default;
        device.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    public void Dispose()
    {
        _flat.Dispose();
        _glowEffect.Dispose();
        _glow.Dispose();
    }
}

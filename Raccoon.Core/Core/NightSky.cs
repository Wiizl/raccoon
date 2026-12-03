using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Raccoon.Core;

/// <summary>
/// Dark blue night sky: a gradient from deep blue overhead to a lighter blue at the horizon, with a scattering of
/// twinkling stars fixed in the sky (they turn with the camera). The horizon color doubles as the fog color,
/// so distant ground melts into the sky instead of ending in a hard line.
/// </summary>
public sealed class NightSky : IDisposable
{
    public static readonly Color Zenith = new(10, 16, 46);
    public static readonly Color Horizon = new(34, 48, 92);

    private const int StarCount = 260;
    private const float StarDistance = 90f;

    private readonly Texture2D _gradient, _dot, _glow;
    private Texture2D? _moon;
    private Vector3 _moonDir;
    private float _moonLit;

    /// <summary>Moon phase of the current level: 0 new, 0.25 first quarter, 0.5 full, 0.75 last quarter.</summary>
    public float MoonPhase { get; private set; }
    public string MoonPhaseName => MoonPhase switch
    {
        < 0.2f => "waxing crescent",
        < 0.3f => "first quarter",
        < 0.45f => "waxing gibbous",
        < 0.55f => "full moon",
        < 0.7f => "waning gibbous",
        < 0.8f => "last quarter",
        _ => "waning crescent",
    };
    private readonly (Vector3 dir, float size, float phase)[] _stars = new (Vector3, float, float)[StarCount];

    public NightSky(GraphicsDevice device, Texture2D dot)
    {
        _dot = dot;
        const int h = 128;
        var data = new Color[h];
        for (int y = 0; y < h; y++)
        {
            float t = y / (h - 1f);
            data[y] = Color.Lerp(Zenith, Horizon, t * t);
        }
        _gradient = new Texture2D(device, 1, h);
        _gradient.SetData(data);
        _glow = MakeGlow(device, 128);

        var rng = new Random(11);
        for (int i = 0; i < StarCount; i++)
        {
            // Mostly in the lower half of the sky, which is the part the low third-person camera sees.
            float yaw = (float)rng.NextDouble() * MathHelper.TwoPi;
            float elevation = MathF.Asin(0.04f + 0.6f * (float)rng.NextDouble());
            var dir = new Vector3(MathF.Cos(elevation) * MathF.Sin(yaw), MathF.Sin(elevation), MathF.Cos(elevation) * MathF.Cos(yaw));
            float size = rng.NextDouble() < 0.12 ? 2.6f : 1.4f + (float)rng.NextDouble() * 0.8f;
            _stars[i] = (dir, size, (float)rng.NextDouble() * MathHelper.TwoPi);
        }
    }

    private const float MoonDistance = 95f;

    /// <summary>
    /// Places the moon for a level: phase (crescent, quarter, gibbous or full; never new) and where it hangs in the sky,
    /// both from <paramref name="rng"/>, so a level always has the same moon.
    /// </summary>
    public void SetMoon(GraphicsDevice device, World.Rng rng)
    {
        // Phases weighted toward the bright ones; a full moon is the most common single phase.
        float[] phases = { 0.12f, 0.25f, 0.37f, 0.5f, 0.63f, 0.75f, 0.88f };
        float[] weights = { 1f, 1.2f, 1.4f, 2f, 1.4f, 1.2f, 1f };
        float total = weights.Sum(), roll = rng.NextFloat() * total;
        int pick = 0;
        while (pick < phases.Length - 1 && (roll -= weights[pick]) > 0f) pick++;
        MoonPhase = phases[pick] + (rng.NextFloat() - 0.5f) * 0.04f;
        _moonLit = (1f - MathF.Cos(MathHelper.TwoPi * MoonPhase)) / 2f;

        // Low over one end of the street (the street runs east-west, which is where the camera looks most), so it is often in view.
        float yaw = (rng.Chance(0.5f) ? MathHelper.PiOver2 : -MathHelper.PiOver2) + MathHelper.ToRadians(rng.NextFloat() * 50f - 25f);
        float elevation = MathHelper.ToRadians(3f + rng.NextFloat() * 2.5f);
        _moonDir = new Vector3(MathF.Cos(elevation) * MathF.Sin(yaw), MathF.Sin(elevation), MathF.Cos(elevation) * MathF.Cos(yaw));

        _moon?.Dispose();
        _moon = MakeMoon(device, 128, MoonPhase, rng.NextUInt());
    }

    /// <summary>The moon's disc: lit part (with a few soft maria) by the phase, the rest a faint earthshine.</summary>
    private static Texture2D MakeMoon(GraphicsDevice device, int size, float phase, uint seed)
    {
        var rng = new World.Rng(seed);
        var maria = new (float X, float Y, float R)[7];
        for (int i = 0; i < maria.Length; i++)
            maria[i] = (rng.NextFloat() * 1.2f - 0.6f, rng.NextFloat() * 1.2f - 0.6f, 0.1f + rng.NextFloat() * 0.22f);
        float k = MathF.Cos(MathHelper.TwoPi * phase);
        bool waxing = phase < 0.5f;
        var lit = new Color(255, 248, 224);
        var mare = new Color(214, 210, 200);
        var dark = new Color(54, 64, 104);
        var data = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f;
            float r = MathF.Sqrt(u * u + v * v);
            float edge = Math.Clamp((1f - r) * size * 0.5f, 0f, 1f);
            if (edge <= 0f) continue;
            // Terminator: an ellipse across the disc. Waxing moons are lit on the right, waning ones on the left.
            float half = MathF.Sqrt(MathF.Max(0f, 1f - v * v));
            float side = waxing ? u - k * half : -k * half - u;
            float light = Math.Clamp(side * size * 0.25f, 0f, 1f);
            var surface = lit;
            foreach (var (mx, my, mr) in maria)
            {
                float d = MathF.Sqrt((u - mx) * (u - mx) + (v - my) * (v - my));
                if (d < mr) surface = Color.Lerp(surface, mare, Math.Clamp((mr - d) / mr * 2f, 0f, 1f) * 0.6f);
            }
            var c = Color.Lerp(dark * 0.55f, surface, light);
            data[y * size + x] = c * edge;
        }
        var tex = new Texture2D(device, size, size);
        tex.SetData(data);
        return tex;
    }

    /// <summary>Soft round glow, brightest in the middle (premultiplied, drawn additively).</summary>
    private static Texture2D MakeGlow(GraphicsDevice device, int size)
    {
        var data = new Color[size * size];
        float c = (size - 1) / 2f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = MathF.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
            float a = MathF.Pow(Math.Clamp(1f - d, 0f, 1f), 2.4f);
            data[y * size + x] = Color.White * a;
        }
        var tex = new Texture2D(device, size, size);
        tex.SetData(data);
        return tex;
    }

    /// <summary>Draws the sky behind everything. Call right after clearing, before the 3D scene.</summary>
    public void Draw(SpriteBatch sb, GraphicsDevice device, Matrix view, Matrix projection, Vector3 eye, float time)
    {
        var vp = device.Viewport;
        float scale = vp.Height / 720f;

        // Where the horizon is on screen: project a far point straight ahead at eye height.
        var inverseView = Matrix.Invert(view);
        var forward = new Vector3(inverseView.Forward.X, 0f, inverseView.Forward.Z);
        forward = forward == Vector3.Zero ? Vector3.Forward : Vector3.Normalize(forward);
        float horizonY = vp.Project(eye + forward * StarDistance, projection, view, Matrix.Identity).Y;
        horizonY = Math.Clamp(horizonY, 1f, vp.Height);

        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        sb.Draw(_gradient, new Rectangle(0, 0, vp.Width, (int)horizonY + 1), Color.White);
        sb.Draw(_gradient, new Rectangle(0, (int)horizonY, vp.Width, vp.Height - (int)horizonY), new Rectangle(0, 127, 1, 1), Color.White);

        foreach (var (dir, size, phase) in _stars)
        {
            var p = vp.Project(eye + dir * StarDistance, projection, view, Matrix.Identity);
            if (p.Z < 0f || p.Z > 1f || p.Y > horizonY - 4f) continue;
            // Fade stars near the horizon haze, and let them twinkle gently.
            float height = Math.Clamp((horizonY - p.Y) / (vp.Height * 0.1f), 0f, 1f);
            float twinkle = 0.75f + 0.25f * MathF.Sin(time * 1.7f + phase);
            float alpha = height * twinkle * 0.9f;
            float r = size * scale;
            sb.Draw(_dot, new Rectangle((int)(p.X - r), (int)(p.Y - r), (int)(r * 2) + 1, (int)(r * 2) + 1), new Color(230, 236, 255) * alpha);
        }
        sb.End();

        if (_moon != null)
        {
            var m = vp.Project(eye + _moonDir * MoonDistance, projection, view, Matrix.Identity);
            if (m.Z is >= 0f and <= 1f)
            {
                var at = new Vector2(m.X, m.Y);
                float disc = 60f * scale;
                // Glow first (additive, two sizes for a soft falloff), brighter the fuller the moon.
                float glow = 0.35f + 0.65f * _moonLit;
                sb.Begin(SpriteSortMode.Deferred, BlendState.Additive, SamplerState.LinearClamp);
                var origin = new Vector2(_glow.Width / 2f);
                sb.Draw(_glow, at, null, new Color(110, 125, 175) * (1.0f * glow), 0f, origin, disc * 10f / _glow.Width, SpriteEffects.None, 0f);
                sb.Draw(_glow, at, null, new Color(235, 225, 195) * (0.9f * glow), 0f, origin, disc * 3.6f / _glow.Width, SpriteEffects.None, 0f);
                sb.End();
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
                sb.Draw(_moon, at, null, Color.White, 0f, new Vector2(_moon.Width / 2f), disc / _moon.Width, SpriteEffects.None, 0f);
                sb.End();
            }
        }
    }

    public void Dispose()
    {
        _gradient.Dispose();
        _glow.Dispose();
        _moon?.Dispose();
    }
}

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

    private readonly Texture2D _gradient, _dot;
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
    }

    public void Dispose() => _gradient.Dispose();
}

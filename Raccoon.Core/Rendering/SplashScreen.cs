using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace Raccoon.Rendering;

/// <summary>
/// The title art (Content/splash.jpg, embedded in the assembly) shown upright while the screen is in portrait, then faded
/// to the night color before the game turns to landscape. It is fitted whole in the middle, over a darkened copy stretched
/// to fill the rest of the screen when the screen is shaped differently. A tap, click or key skips it once it has been up for a moment.
/// </summary>
public sealed class SplashScreen : IDisposable
{
    private const string Resource = "Raccoon.Content.splash.jpg";
    private const float Hold = 2.5f, Fade = 0.6f, SkipAfter = 0.4f;

    private readonly Texture2D _texture;
    private readonly Texture2D? _version;
    private float _time;
    private float? _fadeFrom;

    public SplashScreen(GraphicsDevice device)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"Missing embedded resource {Resource}");
        _texture = Texture2D.FromStream(device, stream);
        if (Version is { Length: > 0 } version) _version = PixelText.Render(device, "Version " + version);
    }

    /// <summary>
    /// The version players see: ApplicationDisplayVersion from Raccoon.Android.csproj (the one the Play Store build carries),
    /// copied into this assembly at build time (Raccoon.Core.csproj), so desktop shows the same number.
    /// </summary>
    public static string? Version =>
        typeof(SplashScreen).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "DisplayVersion")?.Value;

    /// <summary>Gone: the game no longer needs to draw it.</summary>
    public bool Done => Alpha <= 0f;

    private float Alpha => _fadeFrom is float start ? 1f - Math.Clamp((_time - start) / Fade, 0f, 1f) : 1f;

    public void Update(float dt)
    {
        _time += dt;
        if (_fadeFrom == null && (_time >= Hold || (_time >= SkipAfter && SkipPressed()))) _fadeFrom = _time;
    }

    private static bool SkipPressed()
    {
        foreach (var touch in TouchPanel.GetState())
            if (touch.State == TouchLocationState.Pressed) return true;
        return Mouse.GetState().LeftButton == ButtonState.Pressed || Keyboard.GetState().GetPressedKeyCount() > 0;
    }

    public void Draw(SpriteBatch batch, GraphicsDevice device)
    {
        float alpha = Alpha;
        if (alpha <= 0f) return;
        var vp = device.Viewport;
        var screen = new Rectangle(0, 0, vp.Width, vp.Height);

        // Background: the art scaled to cover the screen (cropped top and bottom), dimmed so the real one stands out.
        float cover = MathF.Max(vp.Width / (float)_texture.Width, vp.Height / (float)_texture.Height);
        // Foreground: the whole art at full height (or full width on a portrait screen).
        float fit = MathF.Min(vp.Width / (float)_texture.Width, vp.Height / (float)_texture.Height);

        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
        // Screen shaped about like the art (phones in portrait): stretch it over the whole screen, exactly as the Android
        // launch window background does, so the switch from that to this cannot be seen.
        float shape = vp.Width / (float)vp.Height / (_texture.Width / (float)_texture.Height);
        if (shape is > 0.85f and < 1.18f)
            batch.Draw(_texture, screen, Color.White * alpha);
        else
        {
            batch.Draw(_texture, Centered(screen, cover), new Color(0.35f, 0.35f, 0.4f) * alpha);
            batch.Draw(_texture, Centered(screen, fit), Color.White * alpha);
        }
        batch.End();

        if (_version != null)
        {
            // White version number, centered near the bottom, with a soft dark shadow so it reads over the art.
            int px = Math.Max(1, Math.Min(vp.Width, vp.Height) / 160);
            int w = _version.Width * px, h = _version.Height * px;
            var at = new Rectangle(screen.Center.X - w / 2, vp.Height - h - vp.Height / 20, w, h);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            batch.Draw(_version, new Rectangle(at.X + px / 2, at.Y + px / 2, w, h), Color.Black * (0.6f * alpha));
            batch.Draw(_version, at, Color.White * alpha);
            batch.End();
        }
    }

    private Rectangle Centered(Rectangle screen, float scale)
    {
        int w = (int)MathF.Round(_texture.Width * scale), h = (int)MathF.Round(_texture.Height * scale);
        return new Rectangle(screen.Center.X - w / 2, screen.Center.Y - h / 2, w, h);
    }

    public void Dispose()
    {
        _texture.Dispose();
        _version?.Dispose();
    }
}

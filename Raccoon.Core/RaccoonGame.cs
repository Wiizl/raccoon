using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Raccoon.Input;
using Raccoon.Rendering;
using Raccoon.World;

namespace Raccoon;

/// <summary>
/// Side-scrolling platformer drawn in real 3D with a tilted perspective camera ("2.5D"):
/// low-poly shapes, soft cel shading, dark outlines and hazy depth.
/// Everything is generated in code, so there is no content pipeline to build.
/// </summary>
public class RaccoonGame : Game
{
    /// <summary>When set, a screenshot is saved here after a few seconds and the game exits (desktop testing).</summary>
    public string? CapturePath { get; init; }
    /// <summary>Drives the raccoon with a scripted swipe instead of real input (desktop testing).</summary>
    public bool DemoMode { get; init; }

    private readonly GraphicsDeviceManager _graphics;
    private BasicEffect _effect = null!, _skyEffect = null!;
    private SpriteBatch _spriteBatch = null!;
    private Texture2D _circle = null!;

    private readonly SwipeInput _input = new();
    private readonly Level _level = new();
    private Player _player = null!;
    private readonly TriBatch _dynamic = new(), _dynamicOutline = new(), _shadow = new();
    private readonly VertexPositionColor[] _sky = new VertexPositionColor[6];

    private Vector3 _cameraTarget;
    private float _time;
    private int _frame;

    private static readonly RasterizerState CullFrontFaces = new() { CullMode = CullMode.CullClockwiseFace };

    public RaccoonGame()
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            GraphicsProfile = GraphicsProfile.HiDef,
            // MSAA on desktop only: some GL drivers refuse it and MonoGame then fails to create the device.
            PreferMultiSampling = !OperatingSystem.IsAndroid() && Environment.GetEnvironmentVariable("RACCOON_NO_MSAA") == null,
            PreferredDepthStencilFormat = DepthFormat.Depth24,
            SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight,
        };

        if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
        {
            _graphics.IsFullScreen = true;
        }
        else
        {
            _graphics.PreferredBackBufferWidth = 1280;
            _graphics.PreferredBackBufferHeight = 720;
            Window.AllowUserResizing = true;
        }

        IsMouseVisible = true;
    }

    protected override void Initialize()
    {
        // Let the mouse act as a finger on desktop (needs the window, so not in the constructor).
        Microsoft.Xna.Framework.Input.Touch.TouchPanel.EnableMouseTouchPoint = true;
        base.Initialize();
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);
        _effect = new BasicEffect(GraphicsDevice) { VertexColorEnabled = true, LightingEnabled = false, TextureEnabled = false };
        _skyEffect = new BasicEffect(GraphicsDevice) { VertexColorEnabled = true, World = Matrix.Identity, View = Matrix.Identity, Projection = Matrix.Identity };
        _circle = MakeCircleTexture(GraphicsDevice, 128);

        _level.Build(GraphicsDevice);
        _player = new Player(_level);
        _cameraTarget = new Vector3(_player.Position, 0);

        if (DemoMode)
        {
            // Run right, hop onto the floating platforms, keep going.
            _input.Script = t =>
            {
                float move = t < 0.6f ? 0f : 1f;
                bool jump = (t > 2.0f && t < 2.1f) || (t > 2.8f && t < 2.9f);
                return (move, jump);
            };
        }
    }

    protected override void Update(GameTime gameTime)
    {
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed || Keyboard.GetState().IsKeyDown(Keys.Escape))
            Exit();

        float dt = MathF.Min((float)gameTime.ElapsedGameTime.TotalSeconds, 1f / 30f);
        if (CapturePath != null) dt = 1f / 60f; // deterministic captures regardless of machine speed
        _time += dt;

        var vp = GraphicsDevice.Viewport;
        _input.Update(dt, vp.Width, vp.Height);
        _player.Update(dt, _input);

        // Camera eases after the player and looks a little ahead in the running direction.
        var desired = new Vector3(_player.Position.X + _player.Velocity.X * 0.25f, MathF.Max(_player.Position.Y, 0f), 0);
        _cameraTarget = Vector3.Lerp(_cameraTarget, desired, 1f - MathF.Exp(-4f * dt));

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        var device = GraphicsDevice;
        device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Toon.SkyHorizon, 1f, 0);

        // Slightly elevated camera looking down at the lane: this tilt is what sells the "semi 3D".
        var eye = _cameraTarget + new Vector3(0, 3.0f, 11.5f);
        var lookAt = _cameraTarget + new Vector3(0, 1.2f, 0);
        _effect.View = Matrix.CreateLookAt(eye, lookAt, Vector3.Up);
        _effect.Projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(40f), device.Viewport.AspectRatio, 0.3f, 300f);
        _effect.World = Matrix.Identity;

        DrawSky(device);

        // Opaque world: outlines first (front faces culled), then the lit surfaces.
        device.BlendState = BlendState.Opaque;
        device.DepthStencilState = DepthStencilState.Default;
        device.RasterizerState = CullFrontFaces;
        _level.DrawOutlines(device, _effect);

        _dynamic.Clear();
        _dynamicOutline.Clear();
        _player.Draw(_dynamic, _dynamicOutline, eye);
        _dynamicOutline.Draw(device, _effect);

        device.RasterizerState = RasterizerState.CullCounterClockwise;
        _level.Draw(device, _effect, _time);
        _dynamic.Draw(device, _effect);

        // Soft blob shadow under the raccoon.
        DrawShadow(device);

        DrawStick();

        if (CapturePath != null && ++_frame == 260)
        {
            SaveScreenshot(CapturePath);
            Exit();
        }

        base.Draw(gameTime);
    }

    private void DrawSky(GraphicsDevice device)
    {
        var top = Toon.SkyTop;
        var bottom = Toon.SkyHorizon;
        _sky[0] = new(new Vector3(-1, 1, 0), top);
        _sky[1] = new(new Vector3(1, 1, 0), top);
        _sky[2] = new(new Vector3(-1, -0.2f, 0), bottom);
        _sky[3] = new(new Vector3(1, 1, 0), top);
        _sky[4] = new(new Vector3(1, -0.2f, 0), bottom);
        _sky[5] = new(new Vector3(-1, -0.2f, 0), bottom);

        device.DepthStencilState = DepthStencilState.None;
        device.RasterizerState = RasterizerState.CullNone;
        device.BlendState = BlendState.Opaque;
        foreach (var pass in _skyEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            device.DrawUserPrimitives(PrimitiveType.TriangleList, _sky, 0, 2);
        }
    }

    private void DrawShadow(GraphicsDevice device)
    {
        var ground = _level.GroundBelow(_player.Position.X, _player.Position.Y);
        if (ground is null) return;

        float height = _player.Position.Y - ground.Value;
        float scale = Math.Clamp(1f - height * 0.12f, 0.35f, 1f);
        float alpha = 0.32f * scale;
        var center = new Vector3(_player.Position.X, ground.Value + 0.015f, 0);

        _shadow.Clear();
        const int segments = 20;
        var inner = new Color(0, 0, 0, alpha); // premultiplied black
        var outer = new Color(0, 0, 0, 0);
        for (int i = 0; i < segments; i++)
        {
            float a0 = MathHelper.TwoPi * i / segments, a1 = MathHelper.TwoPi * (i + 1) / segments;
            var p0 = center + new Vector3(MathF.Cos(a0) * 0.62f, 0, MathF.Sin(a0) * 0.42f) * scale;
            var p1 = center + new Vector3(MathF.Cos(a1) * 0.62f, 0, MathF.Sin(a1) * 0.42f) * scale;
            int start = _shadow.VertexCount;
            _shadow.Add(center, p0, p1, inner);
            _shadow.Vertices[start + 1].Color = outer;
            _shadow.Vertices[start + 2].Color = outer;
        }

        device.BlendState = BlendState.AlphaBlend;
        device.DepthStencilState = DepthStencilState.DepthRead;
        device.RasterizerState = RasterizerState.CullNone;
        _shadow.Draw(device, _effect);
    }

    private void DrawStick()
    {
        if (!_input.Active) return;
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        float r = _input.Radius;
        _spriteBatch.Draw(_circle, new Rectangle((int)(_input.Anchor.X - r), (int)(_input.Anchor.Y - r), (int)(r * 2), (int)(r * 2)), Color.White * 0.25f);
        float k = r * 0.45f;
        _spriteBatch.Draw(_circle, new Rectangle((int)(_input.Finger.X - k), (int)(_input.Finger.Y - k), (int)(k * 2), (int)(k * 2)), Color.White * 0.55f);
        _spriteBatch.End();
    }

    private static Texture2D MakeCircleTexture(GraphicsDevice device, int size)
    {
        var data = new Color[size * size];
        float c = (size - 1) / 2f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = MathF.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
            float a = Math.Clamp((1f - d) * size * 0.25f, 0f, 1f);
            data[y * size + x] = Color.White * a;
        }
        var tex = new Texture2D(device, size, size);
        tex.SetData(data);
        return tex;
    }

    private void SaveScreenshot(string path)
    {
        int w = GraphicsDevice.PresentationParameters.BackBufferWidth;
        int h = GraphicsDevice.PresentationParameters.BackBufferHeight;
        var data = new Color[w * h];
        GraphicsDevice.GetBackBufferData(data);
        using var tex = new Texture2D(GraphicsDevice, w, h);
        tex.SetData(data);
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir != null) Directory.CreateDirectory(dir);
        using var stream = File.Create(path);
        tex.SaveAsPng(stream, w, h);
    }

    protected override void UnloadContent()
    {
        _level.Dispose();
        base.UnloadContent();
    }
}

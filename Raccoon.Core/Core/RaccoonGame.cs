using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Raccoon.Actors;
using Raccoon.Core;
using Raccoon.Core.Input;
using Raccoon.World;

namespace Raccoon;

/// <summary>
/// Raccoon Raid, milestone 1 (movement prototype, docs/GAME_DESIGN.md): a voxel raccoon on one hand-made test chunk,
/// always-visible touch controls (movement pad: light push sneaks, full push runs; interact button), a third-person camera,
/// and grid tile collision. Rendering is real 3D; all gameplay runs on the flat 2D tile grid.
/// Everything is generated in code, so there is no content pipeline to build.
/// </summary>
public class RaccoonGame : Game
{
    /// <summary>When set, a screenshot is saved here at <see cref="CaptureFrame"/> and the game exits (desktop testing).</summary>
    public string? CapturePath { get; init; }
    public int CaptureFrame { get; init; } = 260;
    /// <summary>Drives the raccoon with a scripted stick instead of real input (desktop testing).</summary>
    public bool DemoMode { get; init; }
    /// <summary>Close-up camera on the raccoon from this angle in degrees (0 = in front), for checking the model (desktop testing).</summary>
    public float? PreviewAngle { get; init; }
    /// <summary>"idle", "sneak" or "run": a held pose for the preview.</summary>
    public string? PreviewPose { get; init; }

    private static readonly Color Night = new(14, 16, 30);

    private readonly GraphicsDeviceManager _graphics;
    private BasicEffect _effect = null!;
    private SpriteBatch _spriteBatch = null!;
    private Texture2D _circle = null!, _arrow = null!;

    private readonly TouchControls _controls = new();
    private readonly ThirdPersonCamera _camera = new();
    private Chunk _chunk = null!;
    private Task<Scenery> _worldTask = null!;
    private Scenery? _world;
    private RaccoonController _raccoon = null!;
    private RaccoonModel _raccoonModel = null!;
    private readonly VertexPositionColor[] _shadow = new VertexPositionColor[ShadowSegments * 3];
    private const int ShadowSegments = 20;
    private readonly VertexPositionColor[] _skirt = new VertexPositionColor[6];
    private int _frame;

    public RaccoonGame()
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            // HiDef for 32-bit index buffers (a whole chunk is one mesh).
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
        _effect = new BasicEffect(GraphicsDevice)
        {
            VertexColorEnabled = true,
            LightingEnabled = false,
            TextureEnabled = false,
            // Distant ground sinks into the night (the real lighting pass comes later).
            FogEnabled = true,
            FogColor = Night.ToVector3(),
            FogStart = 7f,
            FogEnd = 30f,
        };
        _circle = MakeCircleTexture(GraphicsDevice, 128);
        _arrow = MakeArrowTexture(GraphicsDevice, 64);

        _chunk = Chunk.LoadEmbedded("test_chunk");
        // Building the voxel world takes a moment on phones, so do it off the main thread
        // (blocking it makes Android report the app as not responding). Captures wait for it, for determinism.
        var chunk = _chunk;
        _worldTask = Task.Run(() =>
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var world = new Scenery(chunk);
            Console.WriteLine($"Raccoon: built scenery ({world.TriangleCount} triangles) in {timer.ElapsedMilliseconds} ms");
            return world;
        });
        if (CapturePath != null) _worldTask.Wait();
        var spawn = _chunk.FindObject("spawn") ?? new Vector2(_chunk.Width / 2f, _chunk.Height / 2f);
        _raccoon = new RaccoonController(_chunk, spawn);
        _raccoonModel = new RaccoonModel(GraphicsDevice);

        _camera.Snap(_raccoon.Position, _raccoon.GroundY, _raccoon.Yaw);

        if (DemoMode)
        {
            // World directions (x east, y south). Run east along the sidewalk, sneak north through the garden gate,
            // run up the path and press interact at the door, then go round into the backyard behind the house.
            _controls.Script = t => t switch
            {
                < 0.4f => (Vector2.Zero, 0f, false),
                < 1.25f => (Vector2.UnitX, 1f, false),
                < 3.6f => (-Vector2.UnitY, 0.35f, false),
                < 4.3f => (new Vector2(0.35f, -1f), 1f, false),
                < 4.9f => (Vector2.Zero, 0f, true),
                < 6.5f => (Vector2.UnitX, 1f, false),
                < 7.4f => (-Vector2.UnitY, 1f, false),
                < 8.4f => (-Vector2.UnitX, 1f, false),
                _ => (Vector2.Zero, 0f, false),
            };
        }
        else if (PreviewPose is "run" or "sneak")
        {
            float strength = PreviewPose == "run" ? 1f : 0.35f;
            _controls.Script = _ => (Vector2.UnitX, strength, false);
        }
    }

    /// <summary>Close-up view of the raccoon from <paramref name="degrees"/> around it (0 = facing it).</summary>
    private Matrix PreviewView(float degrees)
    {
        float a = _raccoon.Yaw + MathHelper.ToRadians(degrees);
        var target = new Vector3(_raccoon.Position.X, _raccoon.GroundY + 0.38f, _raccoon.Position.Y);
        var eye = target + new Vector3(MathF.Sin(a), 0.35f, MathF.Cos(a)) * 1.5f;
        return Matrix.CreateLookAt(eye, target, Vector3.Up);
    }

    protected override void Update(GameTime gameTime)
    {
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed || Keyboard.GetState().IsKeyDown(Keys.Escape))
            Exit();

        if (_world is null)
        {
            if (!_worldTask.IsCompleted) { base.Update(gameTime); return; }
            _world = _worldTask.Result; // rethrows if the build failed
            _world.Upload(GraphicsDevice);
        }

        float dt = MathF.Min((float)gameTime.ElapsedGameTime.TotalSeconds, 1f / 30f);
        if (CapturePath != null) dt = 1f / 60f; // deterministic captures regardless of machine speed

        var vp = GraphicsDevice.Viewport;
        _controls.Update(dt, vp.Width, vp.Height);
        // Up on the pad means "away from the camera".
        var move = _controls.DirectionIsWorld ? _controls.Direction : _camera.PadToWorld(_controls.Direction);
        _raccoon.Update(dt, move, _controls.Strength);
        _raccoonModel.Update(dt, _raccoon);

        float moving = Math.Clamp(_raccoon.Velocity.Length() / RaccoonController.RunSpeed, 0f, 1f);
        _camera.Update(_raccoon.Position, _raccoon.GroundY, _raccoon.Yaw, moving, _controls.LookDelta, dt);
        _camera.UpdateMatrices(GraphicsDevice.Viewport.AspectRatio);
        _world.UpdateFades(_raccoon.Position, new Vector2(_camera.Eye.X, _camera.Eye.Z), dt);

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        var device = GraphicsDevice;
        device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Night, 1f, 0);
        if (_world is null) { base.Draw(gameTime); return; } // still building: plain night sky

        _camera.UpdateMatrices(device.Viewport.AspectRatio);
        _effect.View = PreviewAngle is float angle ? PreviewView(angle) : _camera.View;
        _effect.Projection = _camera.Projection;
        _effect.World = Matrix.Identity;
        _effect.Alpha = 1f;

        device.BlendState = BlendState.Opaque;
        device.DepthStencilState = DepthStencilState.Default;
        device.RasterizerState = RasterizerState.CullCounterClockwise;
        device.SamplerStates[0] = SamplerState.LinearClamp;

        DrawSkirt(device);
        _world.Static.Draw(device, _effect);
        _raccoonModel.Draw(device, _effect, _raccoon, _camera.Eye);
        DrawShadow(device);

        // House tops and tree crowns last, see-through while the raccoon is behind them.
        device.DepthStencilState = DepthStencilState.Default;
        foreach (var group in _world.FadeGroups)
            group.Mesh.Draw(device, _effect, group.Alpha);

        DrawControls();

        if (CapturePath != null && ++_frame == CaptureFrame)
        {
            SaveScreenshot(CapturePath);
            Exit();
        }

        base.Draw(gameTime);
    }

    /// <summary>Dark lawn around the chunk, so the view past the map edge reads as ground fading into the night, not a void.</summary>
    private void DrawSkirt(GraphicsDevice device)
    {
        const float m = 40f;
        float y = -Scenery.RoadDepth - 0.04f;
        var c = new Color(30, 52, 50);
        float w = _chunk.Width, h = _chunk.Height;
        _skirt[0] = new(new Vector3(-m, y, -m), c);
        _skirt[1] = new(new Vector3(w + m, y, -m), c);
        _skirt[2] = new(new Vector3(-m, y, h + m), c);
        _skirt[3] = new(new Vector3(w + m, y, -m), c);
        _skirt[4] = new(new Vector3(w + m, y, h + m), c);
        _skirt[5] = new(new Vector3(-m, y, h + m), c);
        device.RasterizerState = RasterizerState.CullNone;
        _effect.World = Matrix.Identity;
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            device.DrawUserPrimitives(PrimitiveType.TriangleList, _skirt, 0, 2);
        }
        device.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    /// <summary>Soft blob shadow under the raccoon.</summary>
    private void DrawShadow(GraphicsDevice device)
    {
        var center = new Vector3(_raccoon.Position.X, _raccoon.GroundY + 0.01f, _raccoon.Position.Y);
        var inner = new Color(0, 0, 0, 0.35f); // premultiplied black
        var outer = new Color(0, 0, 0, 0);
        for (int i = 0; i < ShadowSegments; i++)
        {
            float a0 = MathHelper.TwoPi * i / ShadowSegments, a1 = MathHelper.TwoPi * (i + 1) / ShadowSegments;
            _shadow[i * 3] = new VertexPositionColor(center, inner);
            _shadow[i * 3 + 1] = new VertexPositionColor(center + new Vector3(MathF.Cos(a0) * 0.3f, 0, MathF.Sin(a0) * 0.32f), outer);
            _shadow[i * 3 + 2] = new VertexPositionColor(center + new Vector3(MathF.Cos(a1) * 0.3f, 0, MathF.Sin(a1) * 0.32f), outer);
        }
        device.BlendState = BlendState.AlphaBlend;
        device.DepthStencilState = DepthStencilState.DepthRead;
        device.RasterizerState = RasterizerState.CullNone;
        _effect.World = Matrix.Identity;
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            device.DrawUserPrimitives(PrimitiveType.TriangleList, _shadow, 0, ShadowSegments);
        }
        device.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    /// <summary>
    /// Always-visible controls: the movement pad (rim, arrows, the sneak zone and a knob tinted by gait)
    /// and the interact button with a paw icon, which lights up while held.
    /// </summary>
    private void DrawControls()
    {
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);

        var pad = _controls.PadCenter;
        float r = _controls.PadRadius;
        DrawCircle(pad, r * 1.08f, Color.Black * 0.25f);
        DrawCircle(pad, r, Color.White * 0.14f);
        // Inside this circle is sneaking (matches the pad's dead zone + run threshold).
        float sneak = r * (TouchControls.DeadZone + RaccoonController.RunThreshold * (1f - TouchControls.DeadZone));
        DrawCircle(pad, sneak, Color.White * 0.08f);
        for (int i = 0; i < 4; i++)
        {
            float angle = i * MathHelper.PiOver2;
            var dir = new Vector2(MathF.Sin(angle), -MathF.Cos(angle));
            float size = r * 0.26f;
            _spriteBatch.Draw(_arrow, pad + dir * r * 0.76f, null, Color.White * 0.45f, angle,
                new Vector2(_arrow.Width / 2f), size / _arrow.Width, SpriteEffects.None, 0f);
        }
        var knob = _raccoon.Gait switch
        {
            Gait.Run => new Color(255, 196, 120),
            Gait.Sneak => new Color(170, 200, 255),
            _ => new Color(220, 220, 235),
        };
        DrawCircle(_controls.Knob, r * 0.4f, Color.Black * 0.25f);
        DrawCircle(_controls.Knob, r * 0.36f, knob * 0.8f);

        // Interact button: paw print.
        var b = _controls.ButtonCenter;
        float br = _controls.ButtonRadius * (_controls.InteractHeld ? 0.92f : 1f);
        DrawCircle(b, br * 1.1f, Color.Black * 0.25f);
        DrawCircle(b, br, _controls.InteractHeld ? new Color(255, 206, 116) * 0.85f : Color.White * 0.2f);
        var paw = _controls.InteractHeld ? new Color(60, 40, 30) : Color.White * 0.8f;
        DrawCircle(b + new Vector2(0, br * 0.18f), br * 0.32f, paw);
        for (int i = 0; i < 4; i++)
        {
            float a = MathHelper.ToRadians(-60f + i * 40f);
            DrawCircle(b + new Vector2(MathF.Sin(a), -MathF.Cos(a)) * br * 0.5f + new Vector2(0, br * 0.02f), br * 0.13f, paw);
        }

        _spriteBatch.End();
    }

    private void DrawCircle(Vector2 center, float radius, Color color) =>
        _spriteBatch.Draw(_circle, new Rectangle((int)(center.X - radius), (int)(center.Y - radius), (int)(radius * 2), (int)(radius * 2)), color);

    /// <summary>Soft-edged triangle pointing up, for the pad's arrows.</summary>
    private static Texture2D MakeArrowTexture(GraphicsDevice device, int size)
    {
        var data = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + 0.5f) / size - 0.5f, v = (y + 0.5f) / size; // v: 0 at the tip, 1 at the base
            float half = v * 0.5f;                                      // triangle half width at this row
            float edge = MathF.Min(half - MathF.Abs(u), MathF.Min(v, 1f - v)) * size;
            data[y * size + x] = Color.White * Math.Clamp(edge, 0f, 1f);
        }
        var tex = new Texture2D(device, size, size);
        tex.SetData(data);
        return tex;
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
        _world?.Dispose();
        _raccoonModel?.Dispose();
        base.UnloadContent();
    }
}

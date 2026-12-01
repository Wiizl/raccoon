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
/// a floating virtual joystick (light push sneaks, full push runs), a fixed tilted 3D camera that follows the raccoon,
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

    private static readonly Color Night = new(14, 16, 30);

    private readonly GraphicsDeviceManager _graphics;
    private BasicEffect _effect = null!;
    private SpriteBatch _spriteBatch = null!;
    private Texture2D _circle = null!;

    private readonly VirtualJoystick _stick = new();
    private readonly FollowCamera _camera = new();
    private Chunk _chunk = null!;
    private Task<VoxelWorld> _worldTask = null!;
    private VoxelWorld? _world;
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
            FogStart = FollowCamera.Distance + 3f,
            FogEnd = FollowCamera.Distance + 26f,
        };
        _circle = MakeCircleTexture(GraphicsDevice, 128);

        _chunk = Chunk.LoadEmbedded("test_chunk");
        // Building the voxel world takes a moment on phones, so do it off the main thread
        // (blocking it makes Android report the app as not responding). Captures wait for it, for determinism.
        var chunk = _chunk;
        _worldTask = Task.Run(() =>
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var world = new VoxelWorld(chunk);
            Console.WriteLine($"Raccoon: built voxel world ({world.TriangleCount} triangles) in {timer.ElapsedMilliseconds} ms");
            return world;
        });
        if (CapturePath != null) _worldTask.Wait();
        var spawn = _chunk.FindObject("spawn") ?? new Vector2(_chunk.Width / 2f, _chunk.Height / 2f);
        _raccoon = new RaccoonController(_chunk, spawn);
        _raccoonModel = new RaccoonModel(GraphicsDevice);

        UpdateCameraBounds();
        _camera.Follow(_raccoon.Position, Vector2.Zero, 0f, snap: true);

        if (DemoMode)
        {
            // Run east along the sidewalk, sneak north through the garden gate, then run up the path to the door.
            _stick.Script = t => t switch
            {
                < 0.4f => (Vector2.Zero, 0f),
                < 1.25f => (Vector2.UnitX, 1f),
                < 3.6f => (-Vector2.UnitY, 0.35f),
                < 4.3f => (new Vector2(0.35f, -1f), 1f),
                // Then east along the house front, north through the backyard gap and west behind the house (roof fades).
                < 6.1f => (Vector2.UnitX, 1f),
                < 7.0f => (-Vector2.UnitY, 1f),
                < 8.0f => (-Vector2.UnitX, 1f),
                _ => (Vector2.Zero, 0f),
            };
        }
    }

    /// <summary>Keeps the view inside the chunk: the camera stops when the chunk's edge reaches the screen edge.</summary>
    private void UpdateCameraBounds()
    {
        float aspect = GraphicsDevice.Viewport.AspectRatio;
        float halfWidth = FollowCamera.Distance * MathF.Tan(MathHelper.ToRadians(FollowCamera.FieldOfView / 2f)) * aspect;
        _camera.Bounds = new Vector4(halfWidth - 0.5f, 4.5f, _chunk.Width - halfWidth + 0.5f, _chunk.Height - 3.2f);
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
        _stick.Update(dt, vp.Width, vp.Height);
        _raccoon.Update(dt, _stick);
        _raccoonModel.Update(dt, _raccoon);
        _world.UpdateFades(_raccoon.Position, dt);
        UpdateCameraBounds();
        _camera.Follow(_raccoon.Position, _raccoon.Velocity, dt);

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        var device = GraphicsDevice;
        device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Night, 1f, 0);
        if (_world is null) { base.Draw(gameTime); return; } // still building: plain night sky

        _camera.UpdateMatrices(device.Viewport.AspectRatio);
        _effect.View = _camera.View;
        _effect.Projection = _camera.Projection;
        _effect.World = Matrix.Identity;
        _effect.Alpha = 1f;

        device.BlendState = BlendState.Opaque;
        device.DepthStencilState = DepthStencilState.Default;
        device.RasterizerState = RasterizerState.CullCounterClockwise;
        device.SamplerStates[0] = SamplerState.LinearClamp;

        DrawSkirt(device);
        _world.Static.Draw(device, _effect);
        _raccoonModel.Draw(device, _effect, _raccoon);
        DrawShadow(device);

        // House tops and tree crowns last, see-through while the raccoon is behind them.
        foreach (var group in _world.FadeGroups)
        {
            bool solid = group.Alpha > 0.99f;
            // BasicEffect leaves vertex colors straight (not premultiplied), so blend non-premultiplied.
            device.BlendState = solid ? BlendState.Opaque : BlendState.NonPremultiplied;
            device.DepthStencilState = DepthStencilState.Default;
            _effect.Alpha = solid ? 1f : group.Alpha;
            group.Mesh.Draw(device, _effect);
        }
        _effect.Alpha = 1f;

        DrawStick();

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
        float y = -2f / VoxelWorld.VoxelsPerTile;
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
            _shadow[i * 3 + 1] = new VertexPositionColor(center + new Vector3(MathF.Cos(a0) * 0.42f, 0, MathF.Sin(a0) * 0.5f), outer);
            _shadow[i * 3 + 2] = new VertexPositionColor(center + new Vector3(MathF.Cos(a1) * 0.42f, 0, MathF.Sin(a1) * 0.5f), outer);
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

    /// <summary>The floating stick: outer pad, the sneak/run boundary, and a knob tinted by gait.</summary>
    private void DrawStick()
    {
        if (!_stick.Active) return;
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        float r = _stick.Radius;
        DrawCircle(_stick.Anchor, r, Color.White * 0.16f);
        // Inside this circle is sneaking (matches the joystick's dead zone + run threshold).
        float sneak = r * (VirtualJoystick.DeadZone + RaccoonController.RunThreshold * (1f - VirtualJoystick.DeadZone));
        DrawCircle(_stick.Anchor, sneak, Color.White * 0.1f);
        var knob = _raccoon.Gait == Gait.Run ? new Color(255, 196, 120) : new Color(170, 200, 255);
        DrawCircle(_stick.Knob, r * 0.42f, knob * 0.7f);
        _spriteBatch.End();
    }

    private void DrawCircle(Vector2 center, float radius, Color color) =>
        _spriteBatch.Draw(_circle, new Rectangle((int)(center.X - radius), (int)(center.Y - radius), (int)(radius * 2), (int)(radius * 2)), color);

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

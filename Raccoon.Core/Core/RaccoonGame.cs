using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Raccoon.Actors;
using Raccoon.Core;
using Raccoon.Core.Input;
using Raccoon.Gameplay;
using Raccoon.Meta;
using Raccoon.Rendering;
using Raccoon.World;

namespace Raccoon;

/// <summary>
/// Raccoon Raid, milestone 1 (movement prototype, docs/GAME_DESIGN.md): a toon-shaded raccoon in a generated, seeded level
/// (docs/LEVEL_GENERATION.md; level N is always the same map) with walk-in houses,
/// always-visible touch controls (movement pad at full speed; a Sneak toggle for slow, quiet movement), movement noise, a third-person camera,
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
    /// <summary>Level number to start on (1 = first suburbs mission). On desktop, [ and ] (or PageUp/PageDown) switch levels.</summary>
    public int StartLevel { get; init; } = 1;
    /// <summary>Camera high above the whole level, everything loaded (desktop testing). With <see cref="OverviewRoofs"/> off, roofs are hidden to show the floor plans.</summary>
    public bool Overview { get; init; }
    public bool OverviewRoofs { get; init; } = true;
    /// <summary>Start inside house N, just behind its front door (desktop testing).</summary>
    public int? SpawnInHouse { get; init; }
    /// <summary>Show the title art (<see cref="SplashScreen"/>) at start. The desktop test flags turn it off.</summary>
    public bool ShowSplash { get; init; } = true;
    /// <summary>Holds the test animal control worker on one clip (Idle, Walk, Run, Alert) instead of its idle/alert loop (desktop testing).</summary>
    public string? NpcClip { get; init; }

    private static readonly Color Night = NightSky.Horizon;

    private readonly GraphicsDeviceManager _graphics;
    private BasicEffect _effect = null!;
    private SpriteBatch _spriteBatch = null!;
    private Texture2D _circle = null!, _arrow = null!, _padlock = null!, _bolt = null!;
    private NightSky _sky = null!;
    private SplashScreen? _splash;

    private readonly TouchControls _controls = new();
    private readonly ThirdPersonCamera _camera = new();
    private LevelInfo _level = null!;
    private Chunk _chunk = null!;
    private WorldStreamer _streamer = null!;
    private Backdrop? _backdrop;
    private CharacterRenderer? _characters;
    private Doors? _doors;
    private RoomLids? _lids;
    private FuseBoxes? _fuseBoxes;
    private LightPools? _lights;
    /// <summary>0 outdoors, 1 inside a house, eased so stepping through a door darkens the raccoon smoothly.</summary>
    private float _indoors;
    private readonly Dictionary<int, float> _houseAlpha = new();
    private bool _levelKeyDown;
    private RaccoonController _raccoon = null!;
    private readonly NoiseSystem _noise = new();
    private readonly VertexPositionColor[] _ring = new VertexPositionColor[RingSegments * 6];
    private const int RingSegments = 40;
    private RaccoonModel _raccoonModel = null!;
    private AnimalControlNpc? _npc;  // test NPC near the start until guards have AI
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
        // The title art is portrait: the splash runs upright (Android starts the activity in portrait; desktop gets a
        // tall window), and the game turns to landscape once it is gone (EndSplash).
        if (ShowSplash) SetPortrait(true);
        base.Initialize();
    }

    /// <summary>Raised once the splash has faded out and the game has switched to landscape. Android turns the activity then.</summary>
    public event Action? SplashFinished;

    private void SetPortrait(bool portrait)
    {
        _graphics.SupportedOrientations = portrait
            ? DisplayOrientation.Portrait
            : DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight;
        if (!OperatingSystem.IsAndroid() && !OperatingSystem.IsIOS())
        {
            _graphics.PreferredBackBufferWidth = portrait ? 324 : 1280; // portrait: the shape of the splash art
            _graphics.PreferredBackBufferHeight = 720;
        }
        _graphics.ApplyChanges();
    }

    private void EndSplash()
    {
        _splash!.Dispose();
        _splash = null;
        SetPortrait(false);
        _camera.UpdateMatrices(GraphicsDevice.Viewport.AspectRatio);
        SplashFinished?.Invoke();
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
        _padlock = MakePadlockTexture(GraphicsDevice, 64);
        _bolt = MakeBoltTexture(GraphicsDevice, 64);
        _sky = new NightSky(GraphicsDevice, _circle);
        if (ShowSplash) _splash = new SplashScreen(GraphicsDevice);

        _characters = new CharacterRenderer(GraphicsDevice);
        _lights = new LightPools(GraphicsDevice);
        _raccoonModel = new RaccoonModel(GraphicsDevice, _characters);
        LoadLevel(StartLevel);

        if (DemoMode)
        {
            // World directions (x east, y south). Run east down the sidewalk past the houses (far sectors stream in and out).
            _controls.Script = t => t switch
            {
                < 0.4f => (Vector2.Zero, false),
                < 50f => (Vector2.UnitX, false),
                _ => (Vector2.Zero, false),
            };
        }
        else if (PreviewPose is "run" or "sneak" or "sprint")
        {
            bool sneak = PreviewPose == "sneak";
            _controls.Script = _ => (Vector2.UnitX, sneak);
            if (PreviewPose == "sprint") _controls.SprintScript = _ => true;
        }
        else if (PreviewPose is "door" or "locked")
        {
            // Walk up to the door (north or south, whichever way the house is): it swings open, or the padlock shows.
            var toDoor = _doors!.All.Where(d => d.Locked == (PreviewPose == "locked") && d.Out.Y != 0)
                .OrderByDescending(d => _chunk.GetHouse(d.HouseId)!.LockedUp).ThenBy(d => d.Center.X).FirstOrDefault() is { } door
                ? new Vector2(-door.Out.X, -door.Out.Y) : Vector2.Zero;
            _controls.Script = t => (t < 0.3f ? new Vector2(0.3f, 0f) : toDoor, true);
        }
        else if (PreviewPose == "leave")
        {
            // Walk out of a front door toward the street: the camera ends up with the house right behind it.
            var away = _doors!.All.Where(d => !d.Locked && d.Out.Y != 0).OrderBy(d => d.Center.X).FirstOrDefault() is { } door
                ? new Vector2(door.Out.X, door.Out.Y) : Vector2.Zero;
            _controls.Script = t => (t < 2.2f ? away : Vector2.Zero, false);
        }
        else if (PreviewPose == "fusebox")
        {
            // Walk up to a fuse box (spawned in front of it, see LoadLevel), then hold the context button until the wires are cut.
            var toWall = _fuseBoxes!.All.OrderBy(b => b.WallCenter.X).FirstOrDefault() is { } box ? new Vector2(-box.Out.X, -box.Out.Y) : Vector2.Zero;
            _controls.Script = t => (t < 0.35f ? toWall : Vector2.Zero, false);
            _controls.ContextScript = t => t > 0.8f;
        }
        else if (PreviewPose == "west")
        {
            // Turn to face the west end of the street (the road barriers and the backdrop past the map edge).
            _controls.Script = t => (t < 2f ? Vector2.UnitX : t < 3.6f ? -Vector2.UnitX : Vector2.Zero, true);
        }
    }

    /// <summary>Generates level <paramref name="number"/> from its seed and puts the raccoon at the den.</summary>
    private void LoadLevel(int number)
    {
        _level = Progression.Default.Level(Math.Max(1, number));
        var timer = System.Diagnostics.Stopwatch.StartNew();
        _chunk = LevelGenerator.Generate(_level);
        Console.WriteLine($"Raccoon: {_level} -> {_chunk.Width}x{_chunk.Height} tiles, {_chunk.Houses.Count} houses, " +
                          $"fingerprint {_chunk.Fingerprint():X16}, generated in {timer.ElapsedMilliseconds} ms");
        Window.Title = $"Raccoon Raid - {_level}";
        _sky.SetMoon(GraphicsDevice, new Rng(_level.Seed, StableHash.Of("moon")));
        Console.WriteLine($"Raccoon: {_sky.MoonPhaseName} ({_sky.MoonPhase:0.00})");
        Console.WriteLine("Raccoon: houses " + string.Join(", ", _chunk.Houses.Select(h =>
            $"{h.Id}{(h.UpperFloor ? " two-storey" : "")}{(h.LockedUp ? " locked-up" : "")}{(h.FuseBox != null ? " fuse-box" : "")}")));

        _streamer?.Dispose();
        _streamer = new WorldStreamer(_chunk);
        _backdrop?.Dispose();
        _backdrop = new Backdrop(_chunk);
        _backdrop.Upload(GraphicsDevice);
        _doors?.Dispose();
        _doors = new Doors(_chunk);
        _lids = new RoomLids(_chunk);
        _doors.Upload(GraphicsDevice);
        _fuseBoxes?.Dispose();
        _fuseBoxes = new FuseBoxes(_chunk, _noise);
        _fuseBoxes.Upload(GraphicsDevice);
        _fuseBoxes.WiresCut += box => Console.WriteLine($"Raccoon: cut the wires of house {box.HouseId}: power is out");
        _lights!.Lights.Clear();
        foreach (var lamp in _chunk.StreetLamps)
            _lights.Lights.Add(new PointLight
            {
                Position = new Vector3(lamp.Head.X, StreetLamp.PostHeight - 0.16f, lamp.Head.Y),
                Ground = lamp.Head,
                Radius = StreetLamp.Reach,
            });
        Console.WriteLine($"Raccoon: {_lights.Lights.Count} street lamps");
        var spawn = _chunk.FindObject("spawn") ?? new Vector2(_chunk.Width / 2f, _chunk.Height / 2f);
        if (SpawnInHouse is int id && _chunk.GetHouse(id) is { } house)
            spawn = new Vector2(house.FrontDoor.X + 0.5f, house.FrontDoor.Y + 0.5f);
        // Door previews: start on the street side of a front door (locked or not) and walk up to it.
        if (PreviewPose is "door" or "locked" && _doors.All.Where(d => d.Locked == (PreviewPose == "locked") && d.Out.Y != 0)
                .OrderByDescending(d => _chunk.GetHouse(d.HouseId)!.LockedUp).ThenBy(d => d.Center.X).FirstOrDefault() is { } door)
            spawn = door.Center + new Vector2(door.Out.X, door.Out.Y) * 1.6f;
        if (PreviewPose == "fusebox" && _fuseBoxes.All.OrderBy(b => b.WallCenter.X).FirstOrDefault() is { } fuse)
            spawn = fuse.Front + new Vector2(fuse.Out.X, fuse.Out.Y) * 0.6f;
        if (PreviewPose == "leave" && _doors.All.Where(d => !d.Locked && d.Out.Y != 0).OrderBy(d => d.Center.X).FirstOrDefault() is { } exit)
            spawn = exit.Center - new Vector2(exit.Out.X, exit.Out.Y) * 0.5f;
        _raccoon = new RaccoonController(_chunk, spawn, _noise);
        PlaceTestNpc(spawn);
        // Outdoors the camera stays out of houses (with a margin for the walls and roof overhang). Indoors it stays inside
        // the raccoon's room, clear of its walls: walls are solid, so beyond them it would only see the back of a wall.
        _camera.Blocks = p =>
        {
            var at = _raccoon.Position;
            var room = _lids!.RoomAt((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y));
            float m = room.House == 0 ? 0.4f : 0.3f;
            for (int i = 0; i < 4; i++)
            {
                int x = (int)MathF.Floor(p.X + ((i & 1) == 0 ? -m : m)), z = (int)MathF.Floor(p.Y + (i < 2 ? -m : m));
                if (room.House == 0 ? _chunk.HouseAt(x, z) != 0 : _lids.RoomAt(x, z) != room) return true;
            }
            return false;
        };
        _camera.Snap(_raccoon.Position, _raccoon.GroundY, _raccoon.Yaw);
        // The first frame waits for the sectors around the raccoon (no pop-in at the start).
        timer.Restart();
        _streamer.Update(_raccoon.Position, GraphicsDevice, wait: true, everything: Overview);
        Console.WriteLine($"Raccoon: loaded {_streamer.LoadedSectors}/{_streamer.TotalSectors} sectors ({_streamer.TriangleCount} triangles, backdrop {_backdrop.TriangleCount}) in {timer.ElapsedMilliseconds} ms");
    }

    /// <summary>
    /// Puts the test animal control worker a few tiles ahead of the raccoon (it starts facing east), turned toward it,
    /// on the first free spot found. Only a showcase for the imported model; it has no AI yet.
    /// </summary>
    private void PlaceTestNpc(Vector2 spawn)
    {
        _npc?.Dispose();
        _npc = null;
        foreach (var offset in new[] { new Vector2(2.6f, 0.6f), new Vector2(2.6f, -0.6f), new Vector2(3.5f, 0f), new Vector2(1.8f, 1.2f), new Vector2(1.8f, -1.2f) })
        {
            var at = spawn + offset;
            if (!_chunk.InBounds((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y)) || _raccoon.Blocked(at)) continue;
            _npc = new AnimalControlNpc(GraphicsDevice, _characters!, at, MathF.Atan2(spawn.X - at.X, spawn.Y - at.Y)) { HoldClip = NpcClip };
            return;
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

        // Desktop: [ / ] or PageUp / PageDown step through the levels.
        var keys = Keyboard.GetState();
        int step = keys.IsKeyDown(Keys.OemCloseBrackets) || keys.IsKeyDown(Keys.PageDown) ? 1
                 : keys.IsKeyDown(Keys.OemOpenBrackets) || keys.IsKeyDown(Keys.PageUp) ? -1 : 0;
        if (step != 0 && !_levelKeyDown) LoadLevel(_level.Number + step);
        _levelKeyDown = step != 0;

        float dt = MathF.Min((float)gameTime.ElapsedGameTime.TotalSeconds, 1f / 30f);
        if (CapturePath != null) dt = 1f / 60f; // deterministic captures regardless of machine speed

        // The title art holds the game still until it has faded out.
        if (_splash != null)
        {
            _splash.Update(dt);
            if (_splash.Done) EndSplash();
            base.Update(gameTime);
            return;
        }

        var vp = GraphicsDevice.Viewport;
        _controls.ContextAvailable = _fuseBoxes?.InReach != null;
        _controls.Update(dt, vp.Width, vp.Height);
        // Up on the pad means "away from the camera".
        var move = _controls.DirectionIsWorld ? _controls.Direction : _camera.PadToWorld(_controls.Direction);
        _noise.Update(dt);
        _fuseBoxes?.Update(_raccoon.Position, _controls.ContextHeld, dt);
        if (_fuseBoxes is { Working: true }) move = Vector2.Zero; // hold still while cutting
        _raccoon.Update(dt, move, _controls.Sneaking, _controls.Sprinting);
        _doors?.Update(_raccoon.Position, move, dt);
        _raccoonModel.Update(dt, _raccoon);
        _npc?.Update(dt);
        bool inside = _chunk.HouseAt((int)MathF.Floor(_raccoon.Position.X), (int)MathF.Floor(_raccoon.Position.Y)) != 0;
        _indoors += ((inside ? 1f : 0f) - _indoors) * (1f - MathF.Exp(-6f * dt));
        _lids?.Update(_raccoon.Position, dt);
        _camera.Indoors = _indoors;

        float moving = Math.Clamp(_raccoon.Velocity.Length() / RaccoonController.RunSpeed, 0f, 1f);
        _camera.Update(_raccoon.Position, _raccoon.GroundY, _raccoon.Yaw, moving, _controls.LookDelta, dt);
        _camera.UpdateMatrices(GraphicsDevice.Viewport.AspectRatio);
        _streamer.Update(_raccoon.Position, GraphicsDevice, wait: CapturePath != null, everything: Overview);
        _streamer.UpdateFades(_raccoon.Position, new Vector2(_camera.Eye.X, _camera.Eye.Z), dt);
        _houseAlpha.Clear();
        foreach (var sector in _streamer.Visible)
            foreach (var group in sector.FadeGroups)
                if (group.HouseId > 0) _houseAlpha[group.HouseId] = group.Alpha;

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        var device = GraphicsDevice;
        device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Night, 1f, 0);
        if (_splash != null)
        {
            // Portrait while the splash is up: only the art, fading to the night color.
            _splash.Draw(_spriteBatch, device);
            CaptureIfDue(device);
            base.Draw(gameTime);
            return;
        }
        _camera.UpdateMatrices(device.Viewport.AspectRatio);
        _effect.View = PreviewAngle is float angle ? PreviewView(angle) : _camera.View;
        _effect.Projection = _camera.Projection;
        if (Overview)
        {
            var center = new Vector3(_chunk.Width / 2f, 0, _chunk.Height / 2f);
            float span = MathF.Max(_chunk.Width / device.Viewport.AspectRatio, _chunk.Height) * 0.5f + 2f;
            _effect.View = Matrix.CreateLookAt(center + new Vector3(0, span / MathF.Tan(MathHelper.ToRadians(20f)), span * 0.35f), center, Vector3.Up);
            _effect.Projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(40f), device.Viewport.AspectRatio, 1f, 1000f);
            _effect.FogEnabled = false;
        }
        _effect.World = Matrix.Identity;
        _effect.Alpha = 1f;
        _sky.Draw(_spriteBatch, device, _effect.View, _effect.Projection, Matrix.Invert(_effect.View).Translation, (float)gameTime.TotalGameTime.TotalSeconds);

        device.BlendState = BlendState.Opaque;
        device.DepthStencilState = DepthStencilState.Default;
        device.RasterizerState = RasterizerState.CullCounterClockwise;
        device.SamplerStates[0] = SamplerState.LinearClamp;

        DrawSkirt(device);
        _backdrop?.Draw(device, _effect);
        foreach (var sector in _streamer.Visible) sector.Static.Draw(device, _effect);
        _doors?.Draw(device, _effect, _raccoon.Position);
        _fuseBoxes?.Draw(device, _effect, _raccoon.Position);
        var eye = Matrix.Invert(_effect.View).Translation;
        _lights?.Prepare(_effect.View, _effect.Projection, eye, _effect.FogEnabled ? _effect.FogStart : 1e3f, _effect.FogEnabled ? _effect.FogEnd : 2e3f);
        _lights?.DrawPools(device);
        // Moonlit outdoors, darker indoors; plus the warm light of any lamp the raccoon stands under.
        var brightness = Vector3.Lerp(Vector3.One, NightLighting.Indoors, _indoors) * NightLighting.Exposure;
        var glow = (_lights?.LightAt(_raccoon.Position) ?? Vector3.Zero) * 0.5f * (1f - _indoors);
        _raccoonModel.Draw(device, _effect, _raccoon, _camera.Eye, brightness, glow);
        if (_npc != null)
        {
            float npcGround = _chunk.GroundHeight((int)MathF.Floor(_npc.Position.X), (int)MathF.Floor(_npc.Position.Y));
            var npcGlow = (_lights?.LightAt(_npc.Position) ?? Vector3.Zero) * 0.5f * (1f - _indoors);
            _npc.Draw(device, _effect, npcGround, _camera.Eye, brightness, npcGlow);
            DrawShadow(device, new Vector3(_npc.Position.X, npcGround + 0.01f, _npc.Position.Y), 0.34f);
        }
        DrawShadow(device, new Vector3(_raccoon.Position.X, _raccoon.GroundY + 0.01f, _raccoon.Position.Y), 0.3f);
        DrawNoise(device);

        // House tops and tree crowns last, see-through while the raccoon is behind them.
        if (!Overview || OverviewRoofs) DrawFadeGroups(device);
        _lights?.DrawGlows(device);

        if (!Overview)
        {
            DrawPadlock();
            DrawControls();
        }

        CaptureIfDue(device);
        base.Draw(gameTime);
    }

    private void CaptureIfDue(GraphicsDevice device)
    {
        if (CapturePath != null && ++_frame == CaptureFrame)
        {
            var metrics = device.Metrics;
            Console.WriteLine($"Raccoon: frame {_frame}: {metrics.DrawCount} draw calls, {metrics.PrimitiveCount} triangles drawn, " +
                              $"{_streamer.LoadedSectors}/{_streamer.TotalSectors} sectors loaded");
            SaveScreenshot(CapturePath);
            Exit();
        }
    }

    private readonly List<(float Distance, Scenery.FadeGroup Group)> _seeThrough = new();

    /// <summary>
    /// House tops and tree crowns. Solid ones first, with depth writes. See-through ones after, farthest first and without
    /// writing depth: a faded roof must not hide what is behind it (it would cut a hole in the next house's roof and show its rooms).
    /// </summary>
    private void DrawFadeGroups(GraphicsDevice device)
    {
        device.DepthStencilState = DepthStencilState.Default;
        _seeThrough.Clear();
        var eye = new Vector2(_camera.Eye.X, _camera.Eye.Z);
        foreach (var sector in _streamer.Visible)
            foreach (var group in sector.FadeGroups)
            {
                float alpha = Overview ? 1f : group.Alpha;
                if (alpha > 0.99f) group.Mesh.Draw(device, _effect, 1f);
                else
                {
                    var r = group.Regions[0];
                    foreach (var more in group.Regions)
                        r = new Box2(MathF.Min(r.MinX, more.MinX), MathF.Min(r.MinZ, more.MinZ), MathF.Max(r.MaxX, more.MaxX), MathF.Max(r.MaxZ, more.MaxZ));
                    var center = new Vector2((r.MinX + r.MaxX) / 2f, (r.MinZ + r.MaxZ) / 2f);
                    _seeThrough.Add((Vector2.DistanceSquared(eye, center), group));
                }
            }

        // Rooms under a see-through roof stay dark, except the one the raccoon is in.
        if (!Overview) _lids?.Draw(device, _effect, SeeThroughHouses());

        _seeThrough.Sort((a, b) => b.Distance.CompareTo(a.Distance));
        device.DepthStencilState = DepthStencilState.DepthRead;
        foreach (var (_, group) in _seeThrough) group.Mesh.Draw(device, _effect, group.Alpha);
        device.DepthStencilState = DepthStencilState.Default;
    }

    /// <summary>Dark lawn around the chunk, so the view past the map edge reads as ground fading into the night, not a void.</summary>
    private void DrawSkirt(GraphicsDevice device)
    {
        const float m = Backdrop.Reach + 12f;
        float y = -Scenery.RoadDepth - 0.04f;
        var c = new Color(new Color(30, 52, 50).ToVector3() * NightLighting.Exposure);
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

    /// <summary>
    /// Footstep noise as rings on the ground that grow out to the noise radius and fade: big warm rings when running,
    /// small faint ones when sneaking. Anything inside a ring would hear the raccoon (threats come in week 3).
    /// </summary>
    private void DrawNoise(GraphicsDevice device)
    {
        if (_noise.Active.Count == 0) return;
        device.BlendState = BlendState.AlphaBlend;
        device.DepthStencilState = DepthStencilState.DepthRead;
        device.RasterizerState = RasterizerState.CullNone;
        _effect.World = Matrix.Identity;
        foreach (var n in _noise.Active)
        {
            float t = (_noise.Time - n.Time) / NoiseSystem.Lifetime;              // 0..1 over the ring's life
            float radius = n.Radius * (0.25f + 0.75f * (1f - (1f - t) * (1f - t)));
            // Fade in briefly (no pop), then fade out as the ring spreads.
            float alpha = MathF.Min(t / 0.12f, 1f) * (1f - t) * (n.Radius > 2f ? 0.5f : 0.35f);
            var tint = n.Radius > 2f ? new Vector3(1f, 0.78f, 0.45f) : new Vector3(0.66f, 0.78f, 1f);
            var color = new Color(tint * alpha) { A = (byte)(alpha * 255) };   // premultiplied
            float width = MathF.Max(0.04f, n.Radius * 0.03f);
            // Rings stay centered on the raccoon as it moves (the noise itself was heard where it was made).
            var c = new Vector3(_raccoon.Position.X, _raccoon.GroundY + 0.02f, _raccoon.Position.Y);
            for (int i = 0; i < RingSegments; i++)
            {
                float a0 = MathHelper.TwoPi * i / RingSegments, a1 = MathHelper.TwoPi * (i + 1) / RingSegments;
                var d0 = new Vector3(MathF.Cos(a0), 0, MathF.Sin(a0));
                var d1 = new Vector3(MathF.Cos(a1), 0, MathF.Sin(a1));
                var i0 = c + d0 * (radius - width); var o0 = c + d0 * radius;
                var i1 = c + d1 * (radius - width); var o1 = c + d1 * radius;
                int k = i * 6;
                _ring[k] = new(i0, color); _ring[k + 1] = new(o0, color); _ring[k + 2] = new(o1, color);
                _ring[k + 3] = new(i0, color); _ring[k + 4] = new(o1, color); _ring[k + 5] = new(i1, color);
            }
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                device.DrawUserPrimitives(PrimitiveType.TriangleList, _ring, 0, RingSegments * 2);
            }
        }
        device.RasterizerState = RasterizerState.CullCounterClockwise;
        device.DepthStencilState = DepthStencilState.Default;
    }

    /// <summary>Soft blob shadow under a character.</summary>
    private void DrawShadow(GraphicsDevice device, Vector3 center, float radius)
    {
        var inner = new Color(0, 0, 0, 0.62f); // premultiplied black
        var outer = new Color(0, 0, 0, 0);
        for (int i = 0; i < ShadowSegments; i++)
        {
            float a0 = MathHelper.TwoPi * i / ShadowSegments, a1 = MathHelper.TwoPi * (i + 1) / ShadowSegments;
            _shadow[i * 3] = new VertexPositionColor(center, inner);
            _shadow[i * 3 + 1] = new VertexPositionColor(center + new Vector3(MathF.Cos(a0) * radius, 0, MathF.Sin(a0) * radius * 1.07f), outer);
            _shadow[i * 3 + 2] = new VertexPositionColor(center + new Vector3(MathF.Cos(a1) * radius, 0, MathF.Sin(a1) * radius * 1.07f), outer);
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

    /// <summary>Opacity of a house's roof and upper walls right now (1 when solid, or when its sector is not loaded).</summary>
    private IEnumerable<int> SeeThroughHouses()
    {
        foreach (var (id, alpha) in _houseAlpha)
            if (alpha <= 0.99f) yield return id;
    }

    /// <summary>The padlock that pops up over a locked door (or garage door) the raccoon pushes against.</summary>
    private void DrawPadlock()
    {
        if (_doors is not { PadlockLeft: > 0f } doors) return;
        var vp = GraphicsDevice.Viewport;
        var p = vp.Project(doors.PadlockAt, _effect.Projection, _effect.View, Matrix.Identity);
        if (p.Z is < 0f or > 1f) return;
        float age = Doors.PadlockTime - doors.PadlockLeft;
        float pop = age < 0.15f ? 0.6f + 0.6f * (age / 0.15f) : age < 0.25f ? 1.2f - 2f * (age - 0.15f) : 1f;
        float fade = Math.Clamp(doors.PadlockLeft / 0.35f, 0f, 1f);
        float size = vp.Height * 0.075f * pop;
        float bob = MathF.Sin(age * 6f) * vp.Height * 0.004f;
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        var at = new Vector2(p.X, p.Y + bob);
        _spriteBatch.Draw(_circle, at, null, Color.Black * (0.35f * fade), 0f, new Vector2(_circle.Width / 2f), size * 1.5f / _circle.Width, SpriteEffects.None, 0f);
        _spriteBatch.Draw(_padlock, at, null, Color.White * fade, 0f, new Vector2(_padlock.Width / 2f), size / _padlock.Width, SpriteEffects.None, 0f);
        _spriteBatch.End();
    }

    /// <summary>
    /// Always-visible controls: the movement pad (rim, arrows and a knob tinted by gait), the Sneak button with a
    /// tiptoeing paw icon (lit blue while sneak mode is on) and the Sprint button (lit orange while held).
    /// </summary>
    private void DrawControls()
    {
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);

        var pad = _controls.PadCenter;
        float r = _controls.PadRadius;
        DrawCircle(pad, r * 1.08f, Color.Black * 0.25f);
        DrawCircle(pad, r, Color.White * 0.14f);
        DrawCircle(pad, r * 0.5f, Color.White * 0.06f);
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
            Gait.Sprint => new Color(255, 140, 90),
            Gait.Run => new Color(255, 196, 120),
            Gait.Sneak => new Color(170, 200, 255),
            _ => new Color(220, 220, 235),
        };
        DrawCircle(_controls.Knob, r * 0.4f, Color.Black * 0.25f);
        DrawCircle(_controls.Knob, r * 0.36f, knob * 0.8f);

        // Sneak button: a paw on tiptoe (toes only, heel lifted), lit while sneak mode is on.
        var b = _controls.ButtonCenter;
        float br = _controls.ButtonRadius;
        bool on = _controls.Sneaking;
        DrawCircle(b, br * 1.1f, on ? new Color(170, 200, 255) * 0.5f : Color.Black * 0.25f);
        DrawCircle(b, br, on ? new Color(170, 200, 255) * 0.9f : Color.White * 0.2f);
        var paw = on ? new Color(30, 36, 70) : Color.White * 0.8f;
        DrawCircle(b + new Vector2(0, br * 0.22f), br * 0.26f, paw * 0.55f);
        for (int i = 0; i < 4; i++)
        {
            float a = MathHelper.ToRadians(-60f + i * 40f);
            DrawCircle(b + new Vector2(MathF.Sin(a), -MathF.Cos(a)) * br * 0.48f + new Vector2(0, br * 0.06f), br * 0.14f, paw);
        }

        // Sprint button: two stacked arrows pointing forward, lit orange while held.
        var sp = _controls.SprintCenter;
        bool sprinting = _controls.Sprinting;
        var hot = new Color(255, 150, 90);
        DrawCircle(sp, br * 1.1f, sprinting ? hot * 0.5f : Color.Black * 0.25f);
        DrawCircle(sp, br, sprinting ? hot * 0.9f : Color.White * 0.2f);
        var arrows = sprinting ? new Color(70, 30, 20) : Color.White * 0.8f;
        foreach (float dy in new[] { -0.22f, 0.16f })
            _spriteBatch.Draw(_arrow, sp + new Vector2(0, br * dy), null, arrows, 0f, new Vector2(_arrow.Width / 2f), br * 0.62f / _arrow.Width, SpriteEffects.None, 0f);

        // Context button: only while the raccoon is at something it can work on (a fuse box: a lightning bolt), with a
        // ring of dots filling up while it is held.
        if (_controls.ContextAvailable && _fuseBoxes != null)
        {
            var cc = _controls.ContextCenter;
            bool held = _controls.ContextHeld;
            var amber = new Color(250, 214, 100);
            DrawCircle(cc, br * 1.1f, held ? amber * 0.5f : Color.Black * 0.25f);
            DrawCircle(cc, br, held ? amber * 0.9f : Color.White * 0.2f);
            _spriteBatch.Draw(_bolt, cc, null, held ? new Color(70, 50, 20) : Color.White * 0.85f, 0f,
                new Vector2(_bolt.Width / 2f), br * 1.2f / _bolt.Width, SpriteEffects.None, 0f);
            const int dots = 24;
            int lit = (int)MathF.Round(_fuseBoxes.Progress * dots);
            for (int i = 0; i < lit; i++)
            {
                float a = MathHelper.TwoPi * i / dots;
                DrawCircle(cc + new Vector2(MathF.Sin(a), -MathF.Cos(a)) * br * 1.28f, br * 0.09f, amber);
            }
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

    /// <summary>A lightning bolt icon (white, anti-aliased), for the context button at a fuse box.</summary>
    private static Texture2D MakeBoltTexture(GraphicsDevice device, int size)
    {
        Vector2[] bolt =
        {
            new(0.60f, 0.06f), new(0.24f, 0.56f), new(0.48f, 0.56f), new(0.38f, 0.94f),
            new(0.78f, 0.42f), new(0.54f, 0.42f), new(0.70f, 0.06f),
        };
        static bool InPolygon(Vector2[] poly, Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y) &&
                    p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                    inside = !inside;
            return inside;
        }
        var data = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int hits = 0;
            for (int sy = 0; sy < 4; sy++)
            for (int sx = 0; sx < 4; sx++)
                if (InPolygon(bolt, new Vector2((x + (sx + 0.5f) / 4f) / size, (y + (sy + 0.5f) / 4f) / size))) hits++;
            data[y * size + x] = Color.White * (hits / 16f);
        }
        var tex = new Texture2D(device, size, size);
        tex.SetData(data);
        return tex;
    }

    /// <summary>A brass padlock icon: shackle on top, body with a dark keyhole.</summary>
    private static Texture2D MakePadlockTexture(GraphicsDevice device, int size)
    {
        var data = new Color[size * size];
        var brass = new Color(240, 200, 100);
        var shackle = new Color(200, 204, 220);
        var hole = new Color(60, 40, 40);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
            Color c = Color.Transparent;
            // Shackle: a ring (upper half plus legs) centered at (0.5, 0.36).
            float dx = u - 0.5f, dy = v - 0.36f, r = MathF.Sqrt(dx * dx + dy * dy);
            float ring = 0.04f - MathF.Abs(r - 0.2f);
            if (dy > 0f) ring = MathF.Min(0.04f - MathF.Abs(MathF.Abs(dx) - 0.2f), 0.5f - v);
            if (ring > 0f) c = shackle * Math.Clamp(ring * size, 0f, 1f);
            // Body: rounded rectangle.
            float bx = MathF.Abs(u - 0.5f) - 0.3f, by = MathF.Abs(v - 0.68f) - 0.22f;
            float corner = 0.06f;
            float qx = MathF.Max(bx + corner, 0f), qy = MathF.Max(by + corner, 0f);
            float body = -(MathF.Sqrt(qx * qx + qy * qy) + MathF.Min(MathF.Max(bx + corner, by + corner), 0f) - corner);
            if (body > 0f)
            {
                float shade = v > 0.8f ? 0.85f : 1f;
                var bc = new Color((int)(brass.R * shade), (int)(brass.G * shade), (int)(brass.B * shade));
                // Keyhole: a dot and a slot.
                float kx = u - 0.5f, ky = v - 0.64f;
                bool key = kx * kx + ky * ky < 0.06f * 0.06f || (MathF.Abs(kx) < 0.025f && ky > 0f && ky < 0.12f);
                c = Color.Lerp(c, key ? hole : bc, Math.Clamp(body * size, 0f, 1f));
            }
            data[y * size + x] = c;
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
        _streamer?.Dispose();
        _backdrop?.Dispose();
        _doors?.Dispose();
        _fuseBoxes?.Dispose();
        _padlock?.Dispose();
        _bolt?.Dispose();
        _raccoonModel?.Dispose();
        _npc?.Dispose();
        _characters?.Dispose();
        _lights?.Dispose();
        _sky?.Dispose();
        _splash?.Dispose();
        base.UnloadContent();
    }
}

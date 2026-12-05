using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Raccoon.Gameplay;
using Raccoon.Rendering;

namespace Raccoon.World;

/// <summary>
/// The fuse boxes of a level, drawn and worked on. Standing in front of a box shows the context button; holding it for
/// <see cref="CutTime"/> seconds cuts the wires: the box's door hangs open, the cables are snapped and spark for a moment,
/// it makes a noise, and the house has no power for the rest of the night (<see cref="House.PowerCut"/>).
/// <para>
/// Like <see cref="Doors"/>, boxes change while playing, so they are not part of the streamed scenery. There is at most one
/// per house, so all of them stay loaded; only those near the raccoon are drawn.
/// </para>
/// </summary>
public sealed class FuseBoxes : IDisposable
{
    /// <summary>Seconds of holding the context button to cut the wires.</summary>
    public const float CutTime = 1.6f;
    /// <summary>Noise of the snapping wires and the spark (between sneaking and running).</summary>
    public const float CutNoiseRadius = 2.2f;
    private const float Reach = 0.62f;         // raccoon this close to the spot in front of the box can work on it
    private const float SparkTime = 1.1f;
    private const float DrawRadius = 32f;

    private static readonly Color Metal = new(142, 150, 166), MetalDark = new(104, 110, 128), Inside = new(38, 40, 54);
    private static readonly Color Sticker = new(244, 204, 84), Conduit = new(88, 92, 108), Breaker = new(196, 198, 214);
    private static readonly Color[] Wires = { new(206, 70, 70), new(40, 42, 56), new(80, 150, 210) };
    private static readonly Color Copper = new(255, 170, 90), Spark = new(255, 236, 150);

    private readonly List<FuseBox> _boxes = new();
    private readonly List<Matrix> _frames = new();
    private readonly SceneMesh _intact = new(), _cut = new(), _spark = new();
    private readonly NoiseSystem _noise;
    private float _time, _sparkLeft;
    private int _sparkBox = -1;

    public IReadOnlyList<FuseBox> All => _boxes;
    /// <summary>The box the raccoon is standing at (it can work on it), or null.</summary>
    public FuseBox? InReach { get; private set; }
    /// <summary>How far cutting the box in reach has got, 0..1 (0 when not working on one).</summary>
    public float Progress { get; private set; }
    /// <summary>The raccoon is busy at a box (it holds still while cutting).</summary>
    public bool Working => Progress > 0f && InReach != null;
    /// <summary>
    /// Whether the raccoon carries a tool. No inventory yet, so it has everything.
    /// TODO(tools): ask the backpack once tools exist; a box whose tool is missing should say what it needs.
    /// </summary>
    public Func<Tool, bool> HasTool { get; set; } = _ => true;
    /// <summary>Raised when a box's wires are cut.</summary>
    public event Action<FuseBox>? WiresCut;

    public FuseBoxes(Chunk chunk, NoiseSystem noise)
    {
        _noise = noise;
        foreach (var house in chunk.Houses)
            if (house.FuseBox is { } box)
            {
                _boxes.Add(box);
                _frames.Add(Frame(box));
            }
        BuildBox(_intact, cut: false);
        BuildBox(_cut, cut: true);
        BuildSpark(_spark);
    }

    /// <summary>Local box space → world: origin at the middle of the wall edge, X along the wall, Y up, Z out into the yard.</summary>
    private static Matrix Frame(FuseBox box)
    {
        var normal = new Vector3(box.Out.X, 0f, box.Out.Y);
        var along = Vector3.Cross(Vector3.Up, normal); // keeps the frame right-handed (along × up = out), so winding survives
        var origin = new Vector3(box.WallCenter.X, 0f, box.WallCenter.Y) + along * Offset;
        return new Matrix(
            along.X, along.Y, along.Z, 0f,
            0f, 1f, 0f, 0f,
            normal.X, normal.Y, normal.Z, 0f,
            origin.X, origin.Y, origin.Z, 1f);
    }

    private const float Face = Scenery.WallThickness / 2f; // outer face of the wall in local Z
    private const float BodyDepth = 0.1f, Bottom = 0.2f, Top = 0.56f, Half = 0.14f;
    /// <summary>The box hangs off-center on its wall tile, so the raccoon working in front of it doesn't hide it from the camera.</summary>
    internal const float Offset = 0.24f;

    private static void BuildBox(SceneMesh mesh, bool cut)
    {
        // Body, low on the wall (under any window), with a small meter on top.
        mesh.Box(new Vector3(-Half, Bottom, Face), new Vector3(Half, Top, Face + BodyDepth), Metal);
        mesh.Box(new Vector3(-0.05f, Top, Face), new Vector3(0.05f, Top + 0.07f, Face + 0.06f), Conduit);
        float front = Face + BodyDepth;
        if (!cut)
        {
            // Closed door with a yellow warning sticker and a latch.
            mesh.Box(new Vector3(-Half + 0.015f, Bottom + 0.02f, front), new Vector3(Half - 0.015f, Top - 0.02f, front + 0.012f), MetalDark, outline: false);
            mesh.Box(new Vector3(-0.045f, Top - 0.14f, front + 0.012f), new Vector3(0.045f, Top - 0.05f, front + 0.016f), Sticker, outline: false, lit: false);
            mesh.Box(new Vector3(Half - 0.05f, 0.35f, front + 0.012f), new Vector3(Half - 0.03f, 0.41f, front + 0.03f), Breaker, outline: false);
        }
        else
        {
            // Door swung open on its outer hinge (away from where the raccoon stands); the dark inside with a row of breakers shows.
            mesh.Box(new Vector3(-Half + 0.015f, Bottom + 0.02f, front - 0.002f), new Vector3(Half - 0.015f, Top - 0.02f, front + 0.002f), Inside, outline: false, lit: false);
            for (int i = 0; i < 4; i++)
            {
                float x0 = -0.1f + i * 0.055f;
                mesh.Box(new Vector3(x0, 0.4f, front), new Vector3(x0 + 0.03f, 0.47f, front + 0.02f), Breaker, outline: false);
            }
            mesh.Box(new Vector3(Half, Bottom + 0.02f, front), new Vector3(Half + 0.012f, Top - 0.02f, front + 2f * Half - 0.03f), MetalDark);
        }

        // Three cables from the bottom of the box down into the ground. Cut: snapped in the middle, copper showing, ends bent apart.
        for (int i = 0; i < Wires.Length; i++)
        {
            float x = -0.07f + i * 0.07f, z0 = Face + 0.03f, z1 = z0 + 0.026f, w = 0.013f;
            if (!cut)
            {
                mesh.Box(new Vector3(x - w, 0f, z0), new Vector3(x + w, Bottom, z1), Wires[i], outline: false);
                continue;
            }
            float bend = (i - 1) * 0.02f;
            mesh.Box(new Vector3(x - w, 0.13f, z0), new Vector3(x + w, Bottom, z1), Wires[i], outline: false);
            mesh.Box(new Vector3(x - w, 0.115f, z0), new Vector3(x + w, 0.13f, z1), Copper, outline: false, lit: false);
            mesh.Box(new Vector3(x - w + bend, 0f, z0 + 0.02f), new Vector3(x + w + bend, 0.05f, z1 + 0.02f), Wires[i], outline: false);
            mesh.Box(new Vector3(x - w + bend, 0.05f, z0 + 0.02f), new Vector3(x + w + bend, 0.065f, z1 + 0.02f), Copper, outline: false, lit: false);
        }
    }

    /// <summary>A small burst of unlit sparks around the local origin.</summary>
    private static void BuildSpark(SceneMesh mesh)
    {
        var rng = new Rng(7);
        for (int i = 0; i < 9; i++)
        {
            var c = new Vector3(rng.NextFloat() - 0.5f, rng.NextFloat() - 0.5f, rng.NextFloat() * 0.5f) * 0.14f;
            float s = 0.008f + rng.NextFloat() * 0.01f;
            mesh.Box(c - new Vector3(s), c + new Vector3(s), Spark, outline: false, lit: false);
        }
    }

    /// <param name="raccoon">Raccoon position (X, Z).</param>
    /// <param name="hold">The context button is held.</param>
    public void Update(Vector2 raccoon, bool hold, float dt)
    {
        _time += dt;
        _sparkLeft = MathF.Max(0f, _sparkLeft - dt);

        FuseBox? near = null;
        float best = Reach * Reach;
        foreach (var box in _boxes)
        {
            if (box.Cut) continue;
            float d = Vector2.DistanceSquared(raccoon, box.Front);
            if (d < best) { best = d; near = box; }
        }
        if (near != InReach) Progress = 0f;
        InReach = near;

        if (near == null || !hold || !HasTool(near.RequiredTool))
        {
            Progress = MathF.Max(0f, Progress - dt * 3f);
            return;
        }
        Progress += dt / CutTime;
        if (Progress < 1f) return;

        near.Cut = true;
        Progress = 0f;
        InReach = null;
        _sparkBox = _boxes.IndexOf(near);
        _sparkLeft = SparkTime;
        _noise.Emit(near.Front, CutNoiseRadius);
        WiresCut?.Invoke(near);
    }

    public void Upload(GraphicsDevice device)
    {
        _intact.Upload(device);
        _cut.Upload(device);
        _spark.Upload(device);
    }

    public void Draw(GraphicsDevice device, BasicEffect effect, Vector2 focus)
    {
        for (int i = 0; i < _boxes.Count; i++)
        {
            var box = _boxes[i];
            if (Vector2.DistanceSquared(focus, box.WallCenter) > DrawRadius * DrawRadius) continue;
            var frame = _frames[i];
            // A box being worked on jiggles a little.
            if (box == InReach && Progress > 0f)
                frame = Matrix.CreateTranslation(MathF.Sin(_time * 55f) * 0.006f, 0f, 0f) * frame;
            (box.Cut ? _cut : _intact).Draw(device, effect, 1f, frame);
        }
        if (_sparkLeft > 0f && _sparkBox >= 0 && (int)(_time * 24f) % 3 != 0)
        {
            // Flickering sparks at the cut ends, jumping about and shrinking as they die down.
            float s = 0.4f + 0.6f * (_sparkLeft / SparkTime);
            float spin = _time * 37f;
            var at = Matrix.CreateScale(s) * Matrix.CreateRotationZ(spin) *
                     Matrix.CreateTranslation(MathF.Sin(spin) * 0.03f, 0.09f, Face + 0.06f) * _frames[_sparkBox];
            _spark.Draw(device, effect, 1f, at);
        }
    }

    public void Dispose()
    {
        _intact.Dispose();
        _cut.Dispose();
        _spark.Dispose();
    }
}

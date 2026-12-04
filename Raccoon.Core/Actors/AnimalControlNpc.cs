using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Raccoon.Rendering;

namespace Raccoon.Actors;

/// <summary>
/// The animal control worker (placeholder art from tools/blender/animal_control_npc.py), loaded from a GLB.
/// For now a test NPC with no AI: it stands near the start, idles, and every few seconds plays its Alert clip
/// (crouch, raise the catch pole, look left and right). The guard state machine will drive <see cref="Play"/> later.
/// </summary>
public sealed class AnimalControlNpc : IDisposable
{
    /// <summary>The model is in meters and 1.8 m tall; a door is 1.04 tiles, so a person is a bit under a tile.</summary>
    public const float Scale = 0.53f;
    private const float FadeTime = 0.3f;
    private static readonly Color OutlineColor = new(18, 16, 28);

    private static GlbModel? _model;   // parsed once, shared by every worker
    private readonly CharacterRenderer _renderer;
    private readonly CharacterMesh _mesh;
    private readonly Matrix[] _bones;

    public Vector2 Position;
    public float Yaw;
    /// <summary>Fixed clip for previews (--npc-clip); null runs the idle/alert loop.</summary>
    public string? HoldClip { get; init; }

    private string _clip = "Idle", _previous = "Idle";
    private float _time, _previousTime, _fade, _untilAlert = 4f;

    public AnimalControlNpc(GraphicsDevice device, CharacterRenderer renderer, Vector2 position, float yaw)
    {
        _model ??= GlbModel.FromResource("animal_control.glb");
        _renderer = renderer;
        _mesh = _model.CreateMesh(device, outlineWidth: 0.009f / Scale);
        _bones = new Matrix[_model.Joints.Count];
        Position = position;
        Yaw = yaw;
    }

    public IEnumerable<string> Clips => _model!.Clips.Keys;
    public int TriangleCount => _mesh.TriangleCount;

    /// <summary>Switches to <paramref name="clip"/>, cross-fading from the current one.</summary>
    public void Play(string clip)
    {
        if (clip == _clip) return;
        _previous = _clip;
        _previousTime = _time;
        _clip = clip;
        _time = 0f;
        _fade = 1f;
    }

    public void Update(float dt)
    {
        _time += dt;
        _previousTime += dt;
        _fade = MathF.Max(0f, _fade - dt / FadeTime);
        if (HoldClip != null) { Play(HoldClip); return; }

        _untilAlert -= dt;
        if (_clip == "Idle" && _untilAlert <= 0f) Play("Alert");
        else if (_clip == "Alert" && _time >= _model!.Clips["Alert"].Duration - FadeTime)
        {
            Play("Idle");
            _untilAlert = 6f;
        }
    }

    public void Draw(GraphicsDevice device, BasicEffect effect, float groundY, Vector3 eye, Vector3 brightness, Vector3 glow)
    {
        var world = Matrix.CreateScale(Scale) * Matrix.CreateRotationY(Yaw) * Matrix.CreateTranslation(Position.X, groundY, Position.Y);
        _model!.Pose(_clip, _time, world, _bones, _previous, _previousTime, _fade);
        _renderer.Draw(device, _mesh, _bones, _bones, OutlineColor, effect, eye, brightness, glow);
    }

    public void Dispose() => _mesh.Dispose();
}

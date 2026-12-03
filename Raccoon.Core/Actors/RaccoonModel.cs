using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Raccoon.Rendering;

namespace Raccoon.Actors;

/// <summary>
/// The raccoon hero as a smooth, toon-shaded chibi built from rounded parts, styled after the reference sprite sheet:
/// big head with a black bandit mask and cream brow and muzzle, grey body with a cream belly, a big striped tail,
/// brown boots and gloves, and a red scarf whose ends flutter when running.
/// Parts are animated in code (no rigging): run cycle with leg and arm swing, lean and bob, a low crouch with
/// arms forward while sneaking, idle breathing, tail sway and blinking.
/// Units are tiles; local space is +Y up, +Z forward, origin between the feet.
/// </summary>
public sealed class RaccoonModel : IDisposable
{
    private static readonly Color Fur = new(138, 132, 158);
    private static readonly Color HeadFur = new(152, 147, 172);
    private static readonly Color Cream = new(236, 226, 206);
    private static readonly Color Dark = new(54, 48, 62);
    private static readonly Color Mask = new(38, 32, 46);
    private static readonly Color EarInner = new(72, 58, 66);
    private static readonly Color Boot = new(106, 66, 48);
    private static readonly Color Glove = new(80, 54, 46);
    private static readonly Color Scarf = new(222, 52, 56);
    private static readonly Color Eye = new(16, 14, 22);
    private static readonly Color Shine = new(250, 250, 255);
    private static readonly Color OutlineColor = new(18, 16, 28);
    private const float OutlineWidth = 0.009f;

    private static readonly float[] TailRadii = { 0.08f, 0.105f, 0.122f, 0.12f, 0.098f };
    private static readonly Color[] TailColors = { Dark, Cream, Dark, Cream, Dark };
    private const float TailSegment = 0.09f;

    private readonly ToonMesh _sphere = ToonMesh.Sphere(18, 12);
    private readonly ToonMesh _smallSphere = ToonMesh.Sphere(10, 7);
    // The raccoon is a rig of rigid parts, one per bone: built and uploaded once, then posed every frame by bone matrices.
    private readonly CharacterRenderer _renderer;
    private readonly CharacterMesh _mesh;
    private CharacterMeshBuilder? _builder;  // only while the rig is being built
    private readonly List<bool> _hasOutline = new();
    private Matrix[] _bones = Array.Empty<Matrix>(), _outlineBones = Array.Empty<Matrix>();
    private int _part;

    private float _stride, _time, _crouch, _blink = 2f, _moving;
    private Matrix _root;

    public RaccoonModel(GraphicsDevice device, CharacterRenderer renderer)
    {
        _renderer = renderer;
        // Run the pose code once to learn the parts (Part() registers each one), then upload them as one mesh.
        _builder = new CharacterMeshBuilder();
        _root = Matrix.Identity;
        Build();
        _mesh = _builder.Build(device);
        _builder = null;
        _bones = new Matrix[_mesh.BoneCount];
        _outlineBones = new Matrix[_mesh.BoneCount];
    }

    public int TriangleCount => _mesh.TriangleCount;

    public void Update(float dt, RaccoonController raccoon)
    {
        _time += dt;
        float speed = raccoon.Velocity.Length();
        _moving = Math.Clamp(speed / RaccoonController.RunSpeed, 0f, 1f);
        // Stride follows distance travelled, so the feet don't slide.
        // Longer, slower strides: about 2.5 leg cycles a second at full speed.
        _stride += speed * dt * 4.5f;
        if (speed < 0.05f) _stride = MathHelper.Lerp(_stride, MathF.Round(_stride / MathF.PI) * MathF.PI, 1f - MathF.Exp(-10f * dt));

        float crouchTarget = raccoon.Gait == Gait.Sneak ? 1f : 0f;
        _crouch += (crouchTarget - _crouch) * (1f - MathF.Exp(-10f * dt));

        _blink -= dt;
        if (_blink < -0.13f) _blink = 2.5f + (MathF.Sin(_time * 12.9898f) * 0.5f + 0.5f) * 2.5f;
    }

    /// <summary>Draws the raccoon. <paramref name="brightness"/> and <paramref name="glow"/>: see <see cref="CharacterRenderer.Draw"/>.</summary>
    public void Draw(GraphicsDevice device, BasicEffect effect, RaccoonController raccoon, Vector3 eye, Vector3 brightness, Vector3 glow)
    {
        _root = Matrix.CreateRotationY(raccoon.Yaw) * Matrix.CreateTranslation(raccoon.Position.X, raccoon.GroundY, raccoon.Position.Y);
        Build(); // fills the bone matrices
        _renderer.Draw(device, _mesh, _bones, _outlineBones, OutlineColor, effect, eye, brightness, glow);
    }

    /// <summary>Poses every part. Each Part() call is one bone, always in the same order (hide a part, don't skip it).</summary>
    private void Build()
    {
        _part = 0;
        float g = MathF.Min(_moving * 3f, 1f);          // how much of the run cycle shows
        float c = _crouch;
        float s = _stride;
        float bob = MathF.Abs(MathF.Sin(s)) * 0.03f * g;
        float breathe = MathF.Sin(_time * 2.4f) * (1f - g);
        float hipY = 0.2f - 0.075f * c + bob;
        float lean = 0.22f * _moving + 0.3f * c;

        // Legs and boots (in the root frame, so the feet stay planted when the body leans).
        float legSwing = MathF.Sin(s) * 0.9f * g;
        foreach (float side in new[] { -1f, 1f })
        {
            float swing = legSwing * side;
            float lift = MathF.Max(0f, MathF.Sin(s + (side > 0 ? 0f : MathF.PI))) * 0.035f * g;
            var leg = Matrix.CreateRotationX(swing) * Matrix.CreateTranslation(0.075f * side, hipY, 0f);
            float len = hipY - 0.055f;
            Part(_sphere, E(new Vector3(0, -len * 0.4f, 0), new Vector3(0.05f, len * 0.45f + 0.02f, 0.05f)) * leg, Fur);
            Part(_sphere, E(new Vector3(0, -len + lift, 0.025f), new Vector3(0.062f, 0.058f, 0.088f)) * leg, Boot);
            Part(_sphere, E(new Vector3(0, -len + 0.045f + lift, 0f), new Vector3(0.06f, 0.028f, 0.06f)) * leg, Boot);
        }

        // Torso frame: origin at the hips, leaning forward when running or sneaking.
        var torso = Matrix.CreateRotationX(lean) * Matrix.CreateTranslation(0, hipY, 0);
        var bodyScale = new Vector3(1f + 0.05f * c, 1f - 0.06f * c + 0.03f * g * MathF.Abs(MathF.Cos(s)) + 0.012f * breathe, 1f);
        Part(_sphere, Matrix.CreateScale(0.14f, 0.15f, 0.12f) * Matrix.CreateScale(bodyScale) * Matrix.CreateTranslation(0, 0.11f, 0) * torso, Fur);
        Part(_sphere, Matrix.CreateScale(0.105f, 0.12f, 0.08f) * Matrix.CreateScale(bodyScale) * Matrix.CreateTranslation(0, 0.1f, 0.055f) * torso, Cream);

        // Tail: a chain of fluffy rings that curls up behind, swaying and flattening out when running.
        var link = Matrix.CreateTranslation(0, 0.03f, -0.1f) * torso;
        for (int i = 0; i < TailRadii.Length; i++)
        {
            float pitch = i == 0 ? 1.05f - 0.55f * _moving - 0.35f * c : -0.07f - 0.06f * _moving;
            float wag = MathF.Sin(_time * (3f + 5f * _moving) - i * 0.6f) * (0.08f + 0.05f * i) * (1f - 0.4f * _moving);
            link = Matrix.CreateRotationX(pitch) * Matrix.CreateRotationY(wag) * link;
            float r = TailRadii[i];
            Part(_sphere, E(new Vector3(0, 0, -TailSegment * 0.6f), new Vector3(r, r, r * 0.95f)) * link, TailColors[i]);
            link = Matrix.CreateTranslation(0, 0, -TailSegment) * link;
        }

        // Arms with gloves: swing opposite the legs, reach forward while sneaking.
        foreach (float side in new[] { -1f, 1f })
        {
            float swing = -legSwing * side * 0.9f + 0.9f * c - 0.15f * _moving;
            var arm = Matrix.CreateRotationZ(-0.25f * side) * Matrix.CreateRotationX(swing) * Matrix.CreateTranslation(0.13f * side, 0.17f, 0.02f) * torso;
            Part(_sphere, E(new Vector3(0.012f * side, -0.05f, 0), new Vector3(0.04f, 0.065f, 0.04f)) * arm, Fur);
            Part(_sphere, E(new Vector3(0.015f * side, -0.115f, 0.01f), new Vector3(0.052f, 0.05f, 0.052f)) * arm, Glove);
        }

        // Scarf around the neck, with two ends that trail and flutter.
        Part(_sphere, E(new Vector3(0, 0.235f, 0.005f), new Vector3(0.13f, 0.048f, 0.124f)) * torso, Scarf);
        foreach (float side in new[] { -1f, 1f })
        {
            float flutter = MathF.Sin(_time * 14f + side) * 0.25f * _moving;
            var flap = Matrix.CreateRotationX(-(0.35f + 0.9f * _moving + flutter)) * Matrix.CreateRotationY(0.4f * side)
                       * Matrix.CreateTranslation(0.03f * side, 0.235f, -0.1f) * torso;
            Part(_sphere, E(new Vector3(0, 0, -0.075f), new Vector3(0.045f, 0.02f, 0.09f)) * flap, Scarf);
        }

        // Head: big, held level (it leans back against the body's lean), with a little nod in the stride.
        float nod = MathF.Sin(s * 2f) * 0.05f * g;
        var head = Matrix.CreateRotationX(nod - lean * 0.7f + 0.1f * c) * Matrix.CreateTranslation(0, 0.25f, 0.02f) * torso;
        Part(_sphere, E(new Vector3(0, 0.19f, 0.01f), new Vector3(0.205f, 0.185f, 0.18f)) * head, HeadFur);
        Part(_sphere, E(new Vector3(0, 0.125f, 0.075f), new Vector3(0.155f, 0.09f, 0.115f)) * head, Cream);   // cheeks
        Part(_sphere, E(new Vector3(0, 0.255f, 0.1f), new Vector3(0.15f, 0.055f, 0.088f)) * head, Cream);     // brow
        Part(_sphere, E(new Vector3(0, 0.2f, 0.115f), new Vector3(0.17f, 0.045f, 0.09f)) * head, Mask);            // mask band
        foreach (float side in new[] { -1f, 1f })
        {
            // Bandit mask patch around each eye.
            Part(_sphere, Matrix.CreateScale(0.095f, 0.062f, 0.075f) * Matrix.CreateRotationZ(0.28f * side)
                          * Matrix.CreateTranslation(0.078f * side, 0.195f, 0.118f) * head, Mask);
            // Eye with a highlight; squashed shut when blinking.
            float open = _blink > 0f ? 1f : 0.15f;
            Part(_smallSphere, E(new Vector3(0.07f * side, 0.2f, 0.176f), new Vector3(0.04f, 0.05f * open, 0.028f)) * head, Eye, outline: false);
            Part(_smallSphere, _blink > 0f ? E(new Vector3(0.058f * side, 0.222f, 0.2f), new Vector3(0.014f, 0.014f, 0.008f)) * head : CharacterRenderer.Hidden,
                 Shine, outline: false);
            // Ears: cream rim, dark inside.
            var ear = Matrix.CreateRotationZ(-0.35f * side) * Matrix.CreateTranslation(0.12f * side, 0.34f, -0.02f) * head;
            Part(_sphere, Matrix.CreateScale(0.068f, 0.088f, 0.032f) * ear, Cream);
            Part(_smallSphere, Matrix.CreateScale(0.042f, 0.058f, 0.012f) * Matrix.CreateTranslation(0, -0.005f, 0.024f) * ear, EarInner, outline: false);
        }
        Part(_sphere, E(new Vector3(0, 0.135f, 0.185f), new Vector3(0.068f, 0.05f, 0.075f)) * head, Cream);     // muzzle
        Part(_smallSphere, E(new Vector3(0, 0.16f, 0.255f), new Vector3(0.032f, 0.022f, 0.02f)) * head, Eye); // nose
    }

    /// <summary>Ellipsoid placement: scale to <paramref name="radii"/>, move to <paramref name="center"/>.</summary>
    private static Matrix E(Vector3 center, Vector3 radii) => Matrix.CreateScale(radii) * Matrix.CreateTranslation(center);

    private void Part(ToonMesh mesh, Matrix local, Color color, bool outline = true)
    {
        int i = _part++;
        if (_builder != null)
        {
            _builder.AddPart(mesh, color);
            _hasOutline.Add(outline);
            return;
        }
        var world = local * _root;
        _bones[i] = world;
        _outlineBones[i] = _hasOutline[i] ? CharacterRenderer.Grow(world, OutlineWidth) : CharacterRenderer.Hidden;
    }

    public void Dispose() => _mesh.Dispose();
}

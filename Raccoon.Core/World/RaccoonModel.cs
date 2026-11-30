using Microsoft.Xna.Framework;
using Raccoon.Rendering;

namespace Raccoon.World;

/// <summary>
/// The raccoon, assembled from a handful of faceted spheres and cones (old-school console style),
/// with a tiny bone setup for the run cycle, jump pose, tail sway and blinking.
/// Model space: +X is forward, +Y is up, feet at the origin.
/// </summary>
public sealed class RaccoonModel
{
    private sealed class Bone
    {
        public required Vector3 Pivot;
        public Bone? Parent;
        public Matrix Local = Matrix.Identity;   // applied around Pivot
        public Matrix Model = Matrix.Identity;   // resolved each frame
    }

    private sealed class Part
    {
        public required Mesh Mesh;
        public required Bone Bone;
        public required Vector3 Center;
        public required Vector3 Radii;
        public required Color Color;
        public Matrix Extra = Matrix.Identity;   // fixed orientation of the part itself
        public bool Outline = true;
    }

    // Palette: soft blue-grey fur, charcoal mask and paws, creamy face.
    private static readonly Color Fur = new(140, 148, 166);
    private static readonly Color FurLight = new(178, 186, 202);
    private static readonly Color Dark = new(62, 64, 80);
    private static readonly Color Cream = new(248, 238, 220);
    private static readonly Color White = new(252, 252, 255);
    private static readonly Color Black = new(24, 24, 34);
    private static readonly Color Pink = new(246, 160, 176);

    private const float OutlineWidth = 0.028f;
    private const int TailSegments = 5;

    private readonly Bone _root, _head, _eyes, _armNear, _armFar, _legNear, _legFar;
    private readonly Bone[] _tail = new Bone[TailSegments];
    private readonly List<Part> _parts = new();
    private readonly Random _rng = new();

    private float _time, _runPhase, _runAmount, _airAmount, _squash, _squashVel, _blinkTimer = 2f, _yaw = -MathHelper.ToRadians(35);

    public RaccoonModel()
    {
        var sphere = Shapes.Sphere(10, 7);
        var smallSphere = Shapes.Sphere(7, 5);
        var cone = Shapes.Cone(5);

        _root = new Bone { Pivot = Vector3.Zero };
        _head = new Bone { Pivot = new Vector3(0.12f, 0.98f, 0), Parent = _root };
        _eyes = new Bone { Pivot = new Vector3(0.6f, 1.23f, 0), Parent = _head };
        _armNear = new Bone { Pivot = new Vector3(0.14f, 0.86f, 0.33f), Parent = _root };
        _armFar = new Bone { Pivot = new Vector3(0.14f, 0.86f, -0.33f), Parent = _root };
        _legNear = new Bone { Pivot = new Vector3(0.03f, 0.4f, 0.2f), Parent = _root };
        _legFar = new Bone { Pivot = new Vector3(0.03f, 0.4f, -0.2f), Parent = _root };

        void Add(Mesh mesh, Bone bone, Vector3 center, Vector3 radii, Color color, bool outline = true, Matrix? extra = null) =>
            _parts.Add(new Part { Mesh = mesh, Bone = bone, Center = center, Radii = radii, Color = color, Outline = outline, Extra = extra ?? Matrix.Identity });

        // Body
        Add(sphere, _root, new(0f, 0.64f, 0f), new(0.42f, 0.44f, 0.38f), Fur);
        Add(sphere, _root, new(0.17f, 0.6f, 0f), new(0.28f, 0.32f, 0.28f), Cream);

        // Legs and feet (far side first so the near side wins any overlap)
        foreach (var (leg, z) in new[] { (_legFar, -0.2f), (_legNear, 0.2f) })
        {
            Add(smallSphere, leg, new(0.04f, 0.22f, z), new(0.13f, 0.2f, 0.13f), Dark);
            Add(smallSphere, leg, new(0.1f, 0.06f, z), new(0.17f, 0.075f, 0.13f), Dark);
        }

        // Arms
        foreach (var (arm, z) in new[] { (_armFar, -0.36f), (_armNear, 0.36f) })
            Add(smallSphere, arm, new(0.17f, 0.68f, z), new(0.1f, 0.2f, 0.1f), Dark);

        // Head
        Add(sphere, _head, new(0.2f, 1.2f, 0f), new(0.42f, 0.36f, 0.4f), FurLight);
        Add(sphere, _head, new(0.4f, 1.1f, 0f), new(0.26f, 0.2f, 0.32f), White);
        Add(sphere, _head, new(0.47f, 1.22f, 0f), new(0.17f, 0.12f, 0.41f), Dark);          // bandit mask
        Add(smallSphere, _head, new(0.5f, 1.37f, 0f), new(0.12f, 0.055f, 0.33f), White);   // brow stripe
        Add(sphere, _head, new(0.66f, 1.08f, 0f), new(0.17f, 0.11f, 0.13f), Cream);         // snout
        Add(smallSphere, _head, new(0.83f, 1.11f, 0f), new(0.065f, 0.05f, 0.065f), Black, outline: false);

        // Ears: outer dark cone with a pink inner cone, tilted outwards
        foreach (float side in new[] { -1f, 1f })
        {
            var tilt = Matrix.CreateRotationX(side * 0.38f);
            Add(cone, _head, new(0.08f, 1.55f, side * 0.24f), new(0.14f, 0.15f, 0.13f), Dark, extra: tilt);
            Add(cone, _head, new(0.15f, 1.53f, side * 0.25f), new(0.07f, 0.1f, 0.07f), Pink, outline: false, extra: tilt);
        }

        // Eyes
        foreach (float side in new[] { -1f, 1f })
        {
            Add(sphere, _eyes, new(0.6f, 1.23f, side * 0.15f), new(0.085f, 0.1f, 0.075f), White);
            Add(smallSphere, _eyes, new(0.665f, 1.23f, side * 0.16f), new(0.05f, 0.068f, 0.05f), Black, outline: false);
            Add(smallSphere, _eyes, new(0.705f, 1.265f, side * 0.18f), new(0.02f, 0.02f, 0.02f), White, outline: false);
        }

        // Ringed tail: alternating fur and dark segments, dark tip
        for (int i = 0; i < TailSegments; i++)
        {
            _tail[i] = new Bone { Pivot = Vector3.Zero, Parent = _root };
            float r = 0.17f - i * 0.012f;
            Add(smallSphere, _tail[i], Vector3.Zero, new(0.13f, r, r), i % 2 == 0 ? Fur : Dark);
        }
    }

    /// <summary>Animates the rig from the player's movement state.</summary>
    public void Update(float dt, float speedX, float maxSpeed, bool grounded, bool facingRight)
    {
        _time += dt;

        float targetYaw = MathHelper.ToRadians(facingRight ? -35f : -145f);
        _yaw = MathHelper.Lerp(_yaw, targetYaw, 1f - MathF.Exp(-14f * dt));

        float run = grounded ? Math.Clamp(MathF.Abs(speedX) / maxSpeed, 0f, 1f) : 0f;
        _runAmount = MathHelper.Lerp(_runAmount, run, 1f - MathF.Exp(-12f * dt));
        _airAmount = MathHelper.Lerp(_airAmount, grounded ? 0f : 1f, 1f - MathF.Exp(-14f * dt));
        _runPhase += dt * (4f + 9f * _runAmount);

        // Squash and stretch spring
        _squashVel += (-_squash * 260f - _squashVel * 16f) * dt;
        _squash += _squashVel * dt;

        _blinkTimer -= dt;
        if (_blinkTimer < -0.12f) _blinkTimer = 1.5f + (float)_rng.NextDouble() * 3f;

        float swing = MathF.Sin(_runPhase) * 0.95f * _runAmount;

        _legNear.Local = Matrix.CreateRotationZ(MathHelper.Lerp(swing, 0.7f, _airAmount));
        _legFar.Local = Matrix.CreateRotationZ(MathHelper.Lerp(-swing, -0.35f, _airAmount));
        _armNear.Local = Matrix.CreateRotationZ(-swing * 0.8f * (1f - _airAmount)) * Matrix.CreateRotationX(-1.1f * _airAmount);
        _armFar.Local = Matrix.CreateRotationZ(swing * 0.8f * (1f - _airAmount)) * Matrix.CreateRotationX(1.1f * _airAmount);

        float idle = 1f - MathF.Max(_runAmount, _airAmount);
        _head.Local = Matrix.CreateRotationZ(MathF.Sin(_runPhase * 2f) * 0.05f * _runAmount + MathF.Sin(_time * 1.3f) * 0.04f * idle - 0.15f * _airAmount);

        float blink = _blinkTimer < 0f ? 0.12f : 1f;
        _eyes.Local = Matrix.CreateScale(1f, blink, 1f);

        // Tail: a chain curling up and back, swaying more when idle, streaming out when running.
        var p = new Vector2(-0.38f, 0.52f);
        float angle = MathHelper.ToRadians(MathHelper.Lerp(160f, 172f, _runAmount));
        for (int i = 0; i < TailSegments; i++)
        {
            float wave = MathF.Sin(_time * (3f + 5f * _runAmount) - i * 0.7f) * (0.06f + 0.05f * i) * (1f + _runAmount * 0.5f);
            angle -= MathHelper.ToRadians(MathHelper.Lerp(17f, 7f, _runAmount)) - wave * 0.25f;
            var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            var center = p + dir * 0.08f;
            float sideSway = MathF.Sin(_time * 2.2f - i * 0.5f) * 0.035f * i * idle;
            _tail[i].Local = Matrix.CreateRotationZ(angle) * Matrix.CreateTranslation(center.X, center.Y, sideSway);
            p += dir * 0.17f;
        }

        // Resolve bone hierarchy (parents are always created before children).
        foreach (var bone in new[] { _root, _head, _eyes, _armNear, _armFar, _legNear, _legFar }.Concat(_tail))
        {
            var local = Matrix.CreateTranslation(-bone.Pivot) * bone.Local * Matrix.CreateTranslation(bone.Pivot);
            bone.Model = bone.Parent is null ? local : local * bone.Parent.Model;
        }
    }

    public void OnJump() => _squashVel += 5.5f;

    public void OnLand(float impactSpeed) => _squashVel -= Math.Clamp(impactSpeed * 0.35f, 0f, 7f);

    /// <summary>Adds the raccoon's lit triangles and outline triangles to the frame batches.</summary>
    public void Draw(TriBatch main, TriBatch outline, Vector3 feet, Vector3 eye)
    {
        float bob = MathF.Abs(MathF.Sin(_runPhase)) * 0.07f * _runAmount + MathF.Sin(_time * 2.4f) * 0.012f;
        float sy = 1f + Math.Clamp(_squash, -0.35f, 0.35f);
        float sxz = 1f / MathF.Sqrt(sy);
        float lean = -0.14f * _runAmount;

        var root = Matrix.CreateScale(sxz, sy, sxz)
                   * Matrix.CreateRotationZ(lean)
                   * Matrix.CreateRotationY(_yaw)
                   * Matrix.CreateTranslation(feet + new Vector3(0, bob, 0));

        foreach (var part in _parts)
        {
            var boneWorld = part.Bone.Model * root;
            var placement = part.Extra * Matrix.CreateTranslation(part.Center) * boneWorld;
            main.AddLit(part.Mesh, Matrix.CreateScale(part.Radii) * placement, part.Color, eye, 0.55f, false);
            if (part.Outline)
                outline.AddFlat(part.Mesh, Matrix.CreateScale(part.Radii + new Vector3(OutlineWidth)) * placement, Toon.Outline);
        }
    }
}

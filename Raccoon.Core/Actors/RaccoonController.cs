using Microsoft.Xna.Framework;
using Raccoon.World;

namespace Raccoon.Actors;

/// <summary>How the raccoon is moving.</summary>
public enum Gait { Idle, Sneak, Run, Sprint }

/// <summary>
/// Raccoon movement on the flat ground plane with grid tile collision (docs/GAME_DESIGN.md, "Controls" and
/// "3D look, 2D logic"). It always moves at full speed unless sneak mode is on, which is slower and much quieter.
/// Footsteps emit noise: loud while running, nearly silent while sneaking.
/// <see cref="Position"/> is (X, Z) in tiles; collision uses a small square footprint around it.
/// </summary>
public sealed class RaccoonController
{
    public const float SneakSpeed = 0.9f; // tiles/s
    public const float RunSpeed = 2.5f;   // tiles/s
    public const float SprintSpeed = 3.8f; // tiles/s, while the sprint button is held
    private const float Acceleration = 34f, Deceleration = 44f;

    // Movement noise: radius in tiles, and the distance walked between noise pulses (at full or sneak speed that is one pulse a second).
    public const float RunNoiseRadius = 3.0f, SneakNoiseRadius = 0.9f, SprintNoiseRadius = 4.5f;
    private const float RunStepLength = RunSpeed, SneakStepLength = SneakSpeed, SprintStepLength = SprintSpeed;

    /// <summary>How easy the raccoon is to spot, for vision checks in later milestones (1 = running in the open).</summary>
    public float Visibility => Gait switch { Gait.Sprint => 1.2f, Gait.Run => 1f, Gait.Sneak => 0.5f, _ => 0.65f };

    /// <summary>Half size of the collision footprint, in tiles (narrow enough for one-tile gaps).</summary>
    public const float FootprintHalf = 0.24f;
    /// <summary>How far the raccoon may be nudged sideways to slip around a corner it clips.</summary>
    private const float CornerSlip = 0.3f;
    private static readonly float[] Signs = { 1f, -1f };

    public Vector2 Position;
    public Vector2 Velocity;
    /// <summary>Heading around the vertical axis: 0 faces south (toward the camera), π/2 faces east.</summary>
    public float Yaw { get; private set; }
    public Gait Gait { get; private set; }
    /// <summary>Height of the ground under the raccoon (it steps down onto the road).</summary>
    public float GroundY { get; private set; }

    private readonly Chunk _chunk;
    private readonly Gameplay.NoiseSystem _noise;
    private readonly List<Box2> _boxes = new();
    private float _sinceStep;

    public RaccoonController(Chunk chunk, Vector2 spawn, Gameplay.NoiseSystem noise)
    {
        _chunk = chunk;
        _noise = noise;
        Position = spawn;
        Yaw = MathHelper.PiOver2;
    }

    /// <param name="direction">Unit direction on the ground plane (X, Z), already turned to match the camera; zero when idle.</param>
    /// <param name="sneak">Sneak mode: slower and quieter.</param>
    /// <param name="sprint">Sprint held: faster and much louder. Wins over sneak while held.</param>
    public void Update(float dt, Vector2 direction, bool sneak, bool sprint = false)
    {
        Gait = direction == Vector2.Zero ? Gait.Idle : sprint ? Gait.Sprint : sneak ? Gait.Sneak : Gait.Run;
        float speed = Gait switch { Gait.Sneak => SneakSpeed, Gait.Run => RunSpeed, Gait.Sprint => SprintSpeed, _ => 0f };

        var target = direction * speed;
        float rate = target.LengthSquared() >= Velocity.LengthSquared() ? Acceleration : Deceleration;
        Velocity = Approach(Velocity, target, rate * dt);

        if (direction != Vector2.Zero)
            Yaw = TurnTowards(Yaw, MathF.Atan2(direction.X, direction.Y), 14f * dt);

        // Move and collide one axis at a time, so the raccoon slides along walls.
        var before = Position;
        MoveAxis(new Vector2(Velocity.X * dt, 0f), direction);
        MoveAxis(new Vector2(0f, Velocity.Y * dt), direction);

        // Footsteps: one noise every step length actually walked.
        _sinceStep += Vector2.Distance(before, Position);
        float stepLength = Gait switch { Gait.Sneak => SneakStepLength, Gait.Sprint => SprintStepLength, _ => RunStepLength };
        if (Gait != Gait.Idle && _sinceStep >= stepLength)
        {
            _sinceStep -= stepLength;
            _noise.Emit(Position, Gait switch { Gait.Sneak => SneakNoiseRadius, Gait.Sprint => SprintNoiseRadius, _ => RunNoiseRadius });
        }
        if (Gait == Gait.Idle) _sinceStep = MathF.Min(_sinceStep, stepLength * 0.5f);

        float ground = _chunk.GroundHeight((int)MathF.Floor(Position.X), (int)MathF.Floor(Position.Y));
        GroundY += (ground - GroundY) * (1f - MathF.Exp(-20f * dt));
    }

    private void MoveAxis(Vector2 step, Vector2 intent)
    {
        if (step == Vector2.Zero) return;
        var next = Position + step;
        if (!Blocked(next))
        {
            Position = next;
            return;
        }

        // Corner slip: if only the edge of the footprint clips a wall, nudge sideways so the raccoon
        // flows through gates and gaps instead of snagging on the corner.
        bool horizontal = step.X != 0f;
        var side = horizontal ? Vector2.UnitY : Vector2.UnitX;
        float sideIntent = horizontal ? intent.Y : intent.X;
        for (float d = 0.02f; d <= CornerSlip; d += 0.02f)
        {
            foreach (float sign in Signs)
            {
                // Don't slip against what the player is explicitly asking for.
                if (MathF.Abs(sideIntent) > 0.3f && MathF.Sign(sideIntent) != sign) continue;
                if (Blocked(next + side * sign * d)) continue;
                var nudged = Position + side * sign * MathF.Min(d, step.Length());
                if (!Blocked(nudged)) Position = nudged;
                return;
            }
        }

        // Move flush against the wall instead of stopping short.
        var dir = Vector2.Normalize(step);
        float lo = 0f, hi = step.Length();
        for (int i = 0; i < 8; i++)
        {
            float mid = (lo + hi) / 2f;
            if (Blocked(Position + dir * mid)) hi = mid; else lo = mid;
        }
        Position += dir * lo;
        if (horizontal) Velocity.X = 0f; else Velocity.Y = 0f;
    }

    /// <summary>True if the footprint at <paramref name="p"/> overlaps a collision box.</summary>
    public bool Blocked(Vector2 p)
    {
        var foot = new Box2(p.X - FootprintHalf, p.Y - FootprintHalf, p.X + FootprintHalf, p.Y + FootprintHalf);
        int x0 = (int)MathF.Floor(foot.MinX), x1 = (int)MathF.Floor(foot.MaxX);
        int z0 = (int)MathF.Floor(foot.MinZ), z1 = (int)MathF.Floor(foot.MaxZ);
        for (int z = z0; z <= z1; z++)
        for (int x = x0; x <= x1; x++)
        {
            _boxes.Clear();
            _chunk.CollisionBoxes(x, z, _boxes);
            foreach (var b in _boxes)
                if (b.Overlaps(foot))
                    return true;
        }
        return false;
    }

    private static Vector2 Approach(Vector2 value, Vector2 target, float maxStep)
    {
        var delta = target - value;
        float len = delta.Length();
        return len <= maxStep || len < 1e-5f ? target : value + delta / len * maxStep;
    }

    private static float TurnTowards(float from, float to, float maxStep)
    {
        float diff = MathHelper.WrapAngle(to - from);
        return MathHelper.WrapAngle(from + Math.Clamp(diff, -maxStep, maxStep));
    }
}

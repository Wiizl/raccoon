using Microsoft.Xna.Framework;
using Raccoon.Input;
using Raccoon.Rendering;

namespace Raccoon.World;

/// <summary>Platformer movement and collision for the raccoon. Position is the middle of its feet.</summary>
public sealed class Player
{
    public const float MaxSpeed = 6.5f;
    private const float GroundAccel = 45f, GroundFriction = 38f, AirAccel = 26f;
    private const float Gravity = 34f, JumpSpeed = 14f, MaxFall = 24f;
    private const float CoyoteTime = 0.1f, JumpBufferTime = 0.14f;
    public const float HalfWidth = 0.36f, Height = 1.35f;

    public Vector2 Position;
    public Vector2 Velocity;
    public bool Grounded { get; private set; }
    public bool FacingRight { get; private set; } = true;

    public readonly RaccoonModel Model = new();

    private readonly Level _level;
    private float _coyote, _jumpBuffer;

    public Player(Level level)
    {
        _level = level;
        Position = level.Spawn;
    }

    public void Update(float dt, SwipeInput input)
    {
        // Horizontal
        float target = input.MoveX * MaxSpeed;
        float accel = Grounded ? (MathF.Abs(target) < 0.01f ? GroundFriction : GroundAccel) : AirAccel;
        Velocity.X = Approach(Velocity.X, target, accel * dt);
        if (input.MoveX > 0.1f) FacingRight = true;
        else if (input.MoveX < -0.1f) FacingRight = false;

        // Jump with a little forgiveness on both sides of leaving a ledge / landing.
        _coyote = Grounded ? CoyoteTime : _coyote - dt;
        _jumpBuffer = input.JumpPressed ? JumpBufferTime : _jumpBuffer - dt;
        if (_jumpBuffer > 0f && _coyote > 0f)
        {
            Velocity.Y = JumpSpeed;
            _jumpBuffer = _coyote = 0f;
            Grounded = false;
            Model.OnJump();
        }

        // Gravity, a bit heavier on the way down for a snappier arc.
        float g = Gravity * (Velocity.Y < 0f ? 1.3f : 1f) * (input.FastFall && !Grounded ? 1.8f : 1f);
        Velocity.Y = MathF.Max(Velocity.Y - g * dt, -MaxFall);

        // Move and collide one axis at a time.
        Position.X += Velocity.X * dt;
        foreach (var p in _level.Platforms)
        {
            if (!Overlaps(p)) continue;
            Position.X = Velocity.X > 0f ? p.Left - HalfWidth : p.Right + HalfWidth;
            Velocity.X = 0f;
        }

        bool wasGrounded = Grounded;
        float fallSpeed = -Velocity.Y;
        Position.Y += Velocity.Y * dt;
        Grounded = false;
        foreach (var p in _level.Platforms)
        {
            if (!Overlaps(p)) continue;
            if (Velocity.Y <= 0f)
            {
                Position.Y = p.Top;
                Grounded = true;
            }
            else
            {
                Position.Y = p.Bottom - Height;
            }
            Velocity.Y = 0f;
        }
        if (Grounded && !wasGrounded) Model.OnLand(fallSpeed);

        if (Position.Y < Level.KillY)
        {
            Position = _level.Spawn;
            Velocity = Vector2.Zero;
        }

        Model.Update(dt, Velocity.X, MaxSpeed, Grounded, FacingRight);
    }

    public void Draw(TriBatch main, TriBatch outline, Vector3 eye) =>
        Model.Draw(main, outline, new Vector3(Position, 0f), eye);

    private bool Overlaps(in Platform p) =>
        Position.X + HalfWidth > p.Left && Position.X - HalfWidth < p.Right &&
        Position.Y + Height > p.Bottom && Position.Y < p.Top;

    private static float Approach(float value, float target, float step) =>
        value < target ? MathF.Min(value + step, target) : MathF.Max(value - step, target);
}

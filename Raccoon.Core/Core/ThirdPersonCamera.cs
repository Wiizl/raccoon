using Microsoft.Xna.Framework;

namespace Raccoon.Core;

/// <summary>
/// Third-person camera behind and above the raccoon. It swings round to stay behind the raccoon as it runs,
/// and the player can also turn it by dragging on the right half of the screen.
/// Gameplay stays 2D: the camera only decides which way "up" on the pad points on the ground plane.
/// </summary>
public sealed class ThirdPersonCamera
{
    public const float Distance = 3.6f;      // tiles behind the raccoon
    public const float Height = 1.95f;       // tiles above the ground
    public const float FieldOfView = 55f;    // vertical, degrees
    private const float LookHeight = 0.55f;  // aim a little above the raccoon's back...
    private const float LookAhead = 1.2f;    // ...and a little ahead of it

    // Indoors the walls stay solid, so the camera keeps inside the raccoon's room and looks down from above the wall tops:
    // shorter, higher and steeper, aimed at the raccoon itself. In a small room it ends up nearly overhead.
    public const float IndoorDistance = 2.2f;
    public const float IndoorHeight = 2.55f;
    private const float IndoorLookHeight = 0.3f, IndoorLookAhead = 0.45f;

    /// <summary>Direction the camera faces on the ground plane, same convention as the raccoon's yaw (0 = south, π/2 = east).</summary>
    public float Yaw { get; private set; }
    public Matrix View { get; private set; }
    public Matrix Projection { get; private set; }
    public Vector3 Eye { get; private set; }

    private Vector3 _focus;
    private float _boom = 1f;

    /// <summary>0 outdoors, 1 inside a house (eased by the game), blending between the outdoor and indoor framing.</summary>
    public float Indoors { get; set; }
    private float BoomLength => MathHelper.Lerp(Distance, IndoorDistance, Indoors);

    /// <summary>
    /// Shortest the boom gets, as a share of its length, when something is right behind the raccoon. Outdoors it keeps
    /// some distance; indoors it may go all the way in (the camera is then above the raccoon, looking down).
    /// </summary>
    private float MinBoom => MathHelper.Lerp(0.35f, 0f, Indoors);

    /// <summary>
    /// True where the camera must not be (ground X, Z): inside a house the raccoon is not in, and indoors, outside the
    /// raccoon's room. The camera moves in closer instead, so you can't peek into a house or the next room.
    /// </summary>
    public Func<Vector2, bool>? Blocks { get; set; }

    /// <summary>Ground-plane unit vector the camera looks along (X, Z).</summary>
    public Vector2 Forward => new(MathF.Sin(Yaw), MathF.Cos(Yaw));
    /// <summary>Ground-plane unit vector to the screen's right (X, Z).</summary>
    public Vector2 Right => new(-MathF.Cos(Yaw), MathF.Sin(Yaw));

    /// <summary>Turns a pad direction (x right, y down) into a direction on the ground relative to the camera.</summary>
    public Vector2 PadToWorld(Vector2 pad) => Right * pad.X - Forward * pad.Y;

    public void Snap(Vector2 raccoon, float groundY, float yaw)
    {
        Yaw = yaw;
        _focus = new Vector3(raccoon.X, groundY, raccoon.Y);
        _boom = FreeBoom();
    }

    /// <param name="raccoonYaw">Which way the raccoon faces.</param>
    /// <param name="moving">0..1 how fast it is going; the camera only swings round while it moves.</param>
    /// <param name="look">Manual turn from the player this frame, in radians.</param>
    public void Update(Vector2 raccoon, float groundY, float raccoonYaw, float moving, float look, float dt)
    {
        Yaw = MathHelper.WrapAngle(Yaw + look);

        // Swing round behind the raccoon, but not when it runs straight at the camera (that would spin the view).
        float diff = MathHelper.WrapAngle(raccoonYaw - Yaw);
        if (MathF.Abs(diff) < MathHelper.ToRadians(135f) && MathF.Abs(look) < 1e-4f)
            Yaw = MathHelper.WrapAngle(Yaw + diff * (1f - MathF.Exp(-1.6f * moving * dt)));

        var target = new Vector3(raccoon.X, groundY, raccoon.Y);
        _focus = Vector3.Lerp(_focus, target, 1f - MathF.Exp(-12f * dt));

        // Pull in at once when something is in the way (no frame inside a house), ease back out when it clears.
        float free = FreeBoom();
        _boom = free < _boom ? free : _boom + (free - _boom) * (1f - MathF.Exp(-2.5f * dt));
    }

    /// <summary>How much of the boom (0..1) is clear from the raccoon back toward the camera's full distance.</summary>
    private float FreeBoom()
    {
        if (Blocks == null) return 1f;
        var focus = new Vector2(_focus.X, _focus.Z);
        const float step = 0.04f;
        for (float s = step; s <= 1f + 1e-4f; s += step)
            if (Blocks(focus - Forward * (BoomLength * s)))
                return MathF.Max(MinBoom, s - step);
        return 1f;
    }

    public void UpdateMatrices(float aspectRatio)
    {
        var fwd = new Vector3(Forward.X, 0f, Forward.Y);
        // Outdoors, closer in also means a bit lower, but not all the way: the view tilts down rather than dropping behind
        // the raccoon. Indoors the camera stays above the wall tops however close it gets.
        float height = MathHelper.Lerp(Height * (0.65f + 0.35f * _boom), IndoorHeight, Indoors);
        Eye = _focus - fwd * (BoomLength * _boom) + Vector3.Up * height;
        var lookAt = _focus + fwd * MathHelper.Lerp(LookAhead, IndoorLookAhead, Indoors)
                   + Vector3.Up * MathHelper.Lerp(LookHeight, IndoorLookHeight, Indoors);
        View = Matrix.CreateLookAt(Eye, lookAt, Vector3.Up);
        Projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(FieldOfView), aspectRatio, 0.1f, 120f);
    }
}

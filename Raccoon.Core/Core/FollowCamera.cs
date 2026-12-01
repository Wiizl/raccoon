using Microsoft.Xna.Framework;

namespace Raccoon.Core;

/// <summary>
/// Fixed tilted perspective camera that follows the raccoon (docs/GAME_DESIGN.md, "3D approach").
/// It looks down at <see cref="Pitch"/> degrees from a fixed direction and never rotates; it only slides
/// over the ground plane, leading a little in the direction of travel and staying inside the chunk.
/// </summary>
public sealed class FollowCamera
{
    public const float Pitch = 55f;              // degrees below horizontal (doc: 50–60°)
    public const float FieldOfView = 34f;        // vertical, degrees
    public const float Distance = 17f;           // tiles from the look-at point

    /// <summary>Point on the ground plane (X, Z) the camera looks at.</summary>
    public Vector2 Target;
    public Matrix View { get; private set; }
    public Matrix Projection { get; private set; }
    public Vector3 Eye { get; private set; }

    /// <summary>Ground-plane rectangle the look-at point may move in (min X, min Z, max X, max Z).</summary>
    public Vector4 Bounds;

    public void Follow(Vector2 raccoon, Vector2 velocity, float dt, bool snap = false)
    {
        var desired = Clamp(raccoon + velocity * 0.25f);
        Target = snap ? desired : Vector2.Lerp(Target, desired, 1f - MathF.Exp(-5f * dt));
    }

    public void UpdateMatrices(float aspectRatio)
    {
        float pitch = MathHelper.ToRadians(Pitch);
        var lookAt = new Vector3(Target.X, 0f, Target.Y);
        Eye = lookAt + new Vector3(0f, MathF.Sin(pitch), MathF.Cos(pitch)) * Distance;
        View = Matrix.CreateLookAt(Eye, lookAt, Vector3.Up);
        Projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(FieldOfView), aspectRatio, 0.5f, 100f);
    }

    private Vector2 Clamp(Vector2 p) =>
        new(Math.Clamp(p.X, Bounds.X, MathF.Max(Bounds.X, Bounds.Z)), Math.Clamp(p.Y, Bounds.Y, MathF.Max(Bounds.Y, Bounds.W)));
}

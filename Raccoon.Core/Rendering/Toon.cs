using Microsoft.Xna.Framework;

namespace Raccoon.Rendering;

/// <summary>
/// Soft cel shading done per triangle on the CPU. Keeping lighting here (instead of a custom shader)
/// means the game only needs MonoGame's built-in BasicEffect, so there is no shader content to build.
/// </summary>
public static class Toon
{
    /// <summary>Direction towards the sun: high, a little to the left and in front of the scene.</summary>
    public static readonly Vector3 LightDir = Vector3.Normalize(new Vector3(-0.45f, 0.85f, 0.6f));

    public static readonly Color SkyTop = new(86, 170, 246);
    public static readonly Color SkyHorizon = new(204, 236, 255);
    public static readonly Vector3 Haze = new Color(208, 234, 252).ToVector3();
    public static readonly Color Outline = new(38, 40, 58);

    private static readonly Vector3 ShadowTint = new(0.66f, 0.68f, 0.88f);
    private static readonly Vector3 RimColor = new(1.0f, 0.98f, 0.9f);

    public static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>How much a point fades into the sky haze, based on how far behind the play lane it sits.</summary>
    public static float FogAmount(float z) => Math.Clamp((-z - 8f) / 75f, 0f, 1f) * 0.85f;

    /// <param name="baseColor">Surface color.</param>
    /// <param name="n">World-space unit normal.</param>
    /// <param name="toEye">World-space unit vector from the surface to the camera.</param>
    /// <param name="rim">Strength of the bright edge light used to pop characters off the background.</param>
    /// <param name="fog">0..1 haze amount.</param>
    public static Color Shade(Vector3 baseColor, Vector3 n, Vector3 toEye, float rim, float fog)
    {
        float ndl = Vector3.Dot(n, LightDir);

        // Two soft bands: cool shadow side and warm lit side.
        float lit = SmoothStep(-0.12f, 0.22f, ndl);
        var c = Vector3.Lerp(baseColor * ShadowTint, baseColor * 1.04f, lit);

        // Sky bounce from above, a touch of glossy highlight on faces looking right at the sun.
        c += baseColor * 0.10f * MathF.Max(n.Y, 0f);
        c += new Vector3(0.09f) * SmoothStep(0.86f, 0.97f, ndl);

        if (rim > 0f)
        {
            float edge = 1f - MathF.Abs(Vector3.Dot(n, toEye));
            c = Vector3.Lerp(c, RimColor, SmoothStep(0.55f, 0.9f, edge) * rim);
        }

        if (fog > 0f)
            c = Vector3.Lerp(c, Haze, fog);

        return new Color(Vector3.Clamp(c, Vector3.Zero, Vector3.One));
    }
}

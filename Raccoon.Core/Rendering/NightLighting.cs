using Microsoft.Xna.Framework;

namespace Raccoon.Rendering;

/// <summary>
/// The night's overall brightness, in one place so the mood can be tuned without touching every color.
/// Lit surfaces are baked with these factors (<see cref="SceneMesh"/>); glowing things (lit windows, porch lights, street
/// lamps) are not, so they stand out more the darker the night is. Light pools on the ground come from <see cref="LightPools"/>.
/// </summary>
public static class NightLighting
{
    /// <summary>Multiplier on every moonlit surface outdoors.</summary>
    public const float Exposure = 0.68f;

    /// <summary>Extra multiplier inside houses (floors, inner walls, furniture): no moonlight reaches in. Slightly cool.</summary>
    public static readonly Vector3 Indoors = new(0.56f, 0.56f, 0.64f);

    /// <summary>Warm sodium-ish street lamp light.</summary>
    public static readonly Vector3 LampColor = new(1f, 0.74f, 0.42f);
}

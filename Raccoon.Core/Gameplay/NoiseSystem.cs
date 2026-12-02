using Microsoft.Xna.Framework;

namespace Raccoon.Gameplay;

/// <summary>One noise on the ground plane: a circle that guards inside of can hear.</summary>
public readonly record struct Noise(Vector2 Position, float Radius, float Time);

/// <summary>
/// Noise is the main stealth variable alongside light (docs/GAME_DESIGN.md, "Noise"): every action emits a circle,
/// and threats inside it become suspicious, then alert. For now the raccoon's movement is the only source: one pulse a second while moving.
/// Running is loud, sneaking is nearly silent. Threats (week 3) will ask <see cref="Hears"/>.
/// </summary>
public sealed class NoiseSystem
{
    /// <summary>How long a noise stays audible (and visible as a ring), in seconds.</summary>
    public const float Lifetime = 1.3f;

    private readonly List<Noise> _active = new();
    private float _time;

    public IReadOnlyList<Noise> Active => _active;
    public float Time => _time;

    public void Emit(Vector2 position, float radius) => _active.Add(new Noise(position, radius, _time));

    public void Update(float dt)
    {
        _time += dt;
        _active.RemoveAll(n => _time - n.Time > Lifetime);
    }

    /// <summary>The loudest current noise that reaches <paramref name="listener"/>, if any.</summary>
    public bool Hears(Vector2 listener, out Noise loudest)
    {
        loudest = default;
        bool any = false;
        foreach (var n in _active)
        {
            if (Vector2.DistanceSquared(n.Position, listener) > n.Radius * n.Radius) continue;
            if (!any || n.Radius > loudest.Radius) loudest = n;
            any = true;
        }
        return any;
    }
}

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace Raccoon.Core.Input;

/// <summary>
/// Floating virtual joystick for the left thumb (docs/GAME_DESIGN.md, "Controls").
/// It appears wherever a finger lands on the left part of the screen and follows the finger if it slides
/// past the rim, so changing direction is instant. The right part stays free for the context button (later milestones).
/// Output is a direction plus a strength: a light push means sneak, pushing further means run.
/// On desktop the mouse acts as a finger, and WASD / arrows move (hold Shift to sneak).
/// </summary>
public sealed class VirtualJoystick
{
    /// <summary>Share of the screen width, from the left, where a touch starts the stick.</summary>
    public const float ZoneWidth = 0.55f;
    public const float DeadZone = 0.12f;

    /// <summary>Unit direction in screen space (x right, y down), or zero when idle.</summary>
    public Vector2 Direction { get; private set; }
    /// <summary>0..1 push strength after the dead zone.</summary>
    public float Strength { get; private set; }

    /// <summary>Stick visuals in screen pixels while a finger is down.</summary>
    public bool Active { get; private set; }
    public Vector2 Anchor { get; private set; }
    public Vector2 Knob { get; private set; }
    public float Radius { get; private set; }

    /// <summary>Optional scripted input (time in seconds → direction and strength) for automated captures.</summary>
    public Func<float, (Vector2 direction, float strength)>? Script { get; set; }

    private int _touchId = -1;
    private float _time;

    public void Update(float dt, int screenWidth, int screenHeight)
    {
        _time += dt;
        // Full deflection = 11% of the screen height, so a short thumb slide reaches a run.
        Radius = screenHeight * 0.11f;

        if (Script != null)
        {
            var (dir, strength) = Script(_time);
            Set(dir, strength);
            Active = Strength > 0f;
            Anchor = new Vector2(screenWidth * 0.15f, screenHeight * 0.72f);
            Knob = Anchor + Direction * (DeadZone + Strength * (1f - DeadZone)) * Radius;
            return;
        }

        var stick = Vector2.Zero;
        var touches = TouchPanel.GetState();
        foreach (var touch in touches)
        {
            if (_touchId == -1 && touch.State == TouchLocationState.Pressed && touch.Position.X < screenWidth * ZoneWidth)
            {
                _touchId = touch.Id;
                Anchor = Knob = touch.Position;
                Active = true;
            }
            if (touch.Id != _touchId) continue;

            if (touch.State is TouchLocationState.Released or TouchLocationState.Invalid)
            {
                _touchId = -1;
                Active = false;
                continue;
            }

            // Floating stick: drag the anchor along when the finger goes past the rim.
            var delta = touch.Position - Anchor;
            if (delta.Length() > Radius)
            {
                Anchor = touch.Position - Vector2.Normalize(delta) * Radius;
                delta = touch.Position - Anchor;
            }
            Knob = touch.Position;
            stick = delta / Radius;
        }

        // A lost touch (e.g. the app was paused mid-drag) must not leave the stick stuck on.
        if (_touchId != -1 && !Contains(touches, _touchId))
        {
            _touchId = -1;
            Active = false;
        }

        float length = stick.Length();
        if (length > DeadZone)
        {
            Set(stick / length, (MathF.Min(length, 1f) - DeadZone) / (1f - DeadZone));
            return;
        }

        // Keyboard fallback for desktop testing: full push = run, Shift = sneak.
        var keys = Keyboard.GetState();
        var k = Vector2.Zero;
        if (keys.IsKeyDown(Keys.Left) || keys.IsKeyDown(Keys.A)) k.X -= 1;
        if (keys.IsKeyDown(Keys.Right) || keys.IsKeyDown(Keys.D)) k.X += 1;
        if (keys.IsKeyDown(Keys.Up) || keys.IsKeyDown(Keys.W)) k.Y -= 1;
        if (keys.IsKeyDown(Keys.Down) || keys.IsKeyDown(Keys.S)) k.Y += 1;
        bool sneak = keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift);
        Set(k, k == Vector2.Zero ? 0f : sneak ? 0.35f : 1f);
    }

    private void Set(Vector2 direction, float strength)
    {
        if (direction == Vector2.Zero || strength <= 0f)
        {
            Direction = Vector2.Zero;
            Strength = 0f;
            return;
        }
        Direction = Vector2.Normalize(direction);
        Strength = Math.Clamp(strength, 0f, 1f);
    }

    private static bool Contains(TouchCollection touches, int id)
    {
        foreach (var t in touches)
            if (t.Id == id) return true;
        return false;
    }
}

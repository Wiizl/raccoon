using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace Raccoon.Core.Input;

/// <summary>
/// The on-screen controls, always visible: a movement pad at the bottom left and an interact button at the bottom right.
/// <list type="bullet">
/// <item>Movement pad: analog, so a light push sneaks and pushing to the rim runs (docs/GAME_DESIGN.md, "Controls").</item>
/// <item>Interact button: the single context button (search, climb, hide in later milestones).</item>
/// <item>Dragging anywhere else on the right half turns the camera.</item>
/// </list>
/// On desktop the mouse acts as a finger; WASD / arrows move (Shift sneaks), Space or E interacts, Q / R turn the camera.
/// </summary>
public sealed class TouchControls
{
    public const float DeadZone = 0.12f;

    /// <summary>Unit direction on the pad (x right, y down = toward the camera), or zero.</summary>
    public Vector2 Direction { get; private set; }
    /// <summary>0..1 push strength after the dead zone.</summary>
    public float Strength { get; private set; }
    public bool InteractHeld { get; private set; }
    public bool InteractPressed { get; private set; }
    /// <summary>Camera turn requested this frame, in radians (positive turns the view to the right).</summary>
    public float LookDelta { get; private set; }

    // Layout, in screen pixels (recomputed every frame so rotation and resizing just work).
    public Vector2 PadCenter { get; private set; }
    public float PadRadius { get; private set; }
    public Vector2 Knob { get; private set; }
    public Vector2 ButtonCenter { get; private set; }
    public float ButtonRadius { get; private set; }

    /// <summary>Optional scripted input for automated captures: time → (direction in world X/Z, strength, interact).</summary>
    public Func<float, (Vector2 worldDirection, float strength, bool interact)>? Script { get; set; }
    /// <summary>When scripted, <see cref="Direction"/> is already in world space and must not be turned by the camera.</summary>
    public bool DirectionIsWorld => Script != null;

    private int _padTouch = -1, _buttonTouch = -1, _lookTouch = -1;
    private Vector2 _lastLook;
    private bool _prevInteract;
    private float _time;

    public void Update(float dt, int screenWidth, int screenHeight)
    {
        _time += dt;
        PadRadius = screenHeight * 0.12f;
        PadCenter = new Vector2(PadRadius * 1.9f, screenHeight - PadRadius * 1.75f);
        ButtonRadius = screenHeight * 0.085f;
        ButtonCenter = new Vector2(screenWidth - ButtonRadius * 2.4f, screenHeight - ButtonRadius * 2.3f);
        LookDelta = 0f;

        Vector2 stick = Vector2.Zero;
        bool interact = false;

        if (Script != null)
        {
            var (dir, strength, press) = Script(_time);
            Set(dir, strength);
            Knob = PadCenter + new Vector2(Direction.X, Direction.Y) * (DeadZone + Strength * (1f - DeadZone)) * PadRadius;
            InteractPressed = press && !_prevInteract;
            InteractHeld = _prevInteract = press;
            return;
        }

        var touches = TouchPanel.GetState();
        foreach (var t in touches)
        {
            bool down = t.State is TouchLocationState.Pressed or TouchLocationState.Moved;
            if (t.State == TouchLocationState.Pressed)
            {
                // The pad grabs touches that land near it (generous, thumbs are imprecise); the button likewise.
                if (_padTouch == -1 && Vector2.Distance(t.Position, PadCenter) < PadRadius * 1.8f) _padTouch = t.Id;
                else if (_buttonTouch == -1 && Vector2.Distance(t.Position, ButtonCenter) < ButtonRadius * 1.4f) _buttonTouch = t.Id;
                else if (_lookTouch == -1 && t.Position.X > screenWidth * 0.4f) { _lookTouch = t.Id; _lastLook = t.Position; }
            }

            if (t.Id == _padTouch)
            {
                if (down) stick = Vector2.Clamp((t.Position - PadCenter) / PadRadius, new Vector2(-1.5f), new Vector2(1.5f));
                else _padTouch = -1;
            }
            else if (t.Id == _buttonTouch)
            {
                if (down) interact = true;
                else _buttonTouch = -1;
            }
            else if (t.Id == _lookTouch)
            {
                if (down)
                {
                    LookDelta += (t.Position.X - _lastLook.X) / screenWidth * MathF.PI * 1.4f;
                    _lastLook = t.Position;
                }
                else _lookTouch = -1;
            }
        }
        // Forget touches that vanished without a release (e.g. the app was paused mid-drag).
        if (!Contains(touches, _padTouch)) _padTouch = -1;
        if (!Contains(touches, _buttonTouch)) _buttonTouch = -1;
        if (!Contains(touches, _lookTouch)) _lookTouch = -1;

        float length = stick.Length();
        if (length > 1f) { stick /= length; length = 1f; }
        if (length > DeadZone)
        {
            Set(stick / length, (length - DeadZone) / (1f - DeadZone));
        }
        else
        {
            // Keyboard fallback for desktop testing: full push = run, Shift = sneak.
            var keys = Keyboard.GetState();
            var k = Vector2.Zero;
            if (keys.IsKeyDown(Keys.Left) || keys.IsKeyDown(Keys.A)) k.X -= 1;
            if (keys.IsKeyDown(Keys.Right) || keys.IsKeyDown(Keys.D)) k.X += 1;
            if (keys.IsKeyDown(Keys.Up) || keys.IsKeyDown(Keys.W)) k.Y -= 1;
            if (keys.IsKeyDown(Keys.Down) || keys.IsKeyDown(Keys.S)) k.Y += 1;
            bool sneak = keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift);
            Set(k, k == Vector2.Zero ? 0f : sneak ? 0.35f : 1f);
            stick = Direction * (DeadZone + Strength * (1f - DeadZone));
        }
        Knob = PadCenter + stick * PadRadius;

        var kb = Keyboard.GetState();
        interact |= kb.IsKeyDown(Keys.Space) || kb.IsKeyDown(Keys.E);
        if (kb.IsKeyDown(Keys.Q)) LookDelta -= 2.2f * dt;
        if (kb.IsKeyDown(Keys.R)) LookDelta += 2.2f * dt;

        InteractPressed = interact && !_prevInteract;
        InteractHeld = _prevInteract = interact;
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
        if (id == -1) return true;
        foreach (var t in touches)
            if (t.Id == id) return true;
        return false;
    }
}

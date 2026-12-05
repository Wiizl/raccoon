using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace Raccoon.Core.Input;

/// <summary>
/// The on-screen controls, always visible:
/// <list type="bullet">
/// <item>Movement pad (bottom left): any push moves the raccoon at full speed in that direction.</item>
/// <item>Sneak button (bottom right): tap to toggle sneaking, which is slower and much quieter.</item>
/// <item>Sprint button (left of it): hold to sprint, which is faster and much louder.</item>
/// <item>Context button (above Sneak): only there when the raccoon can work on something next to it (a fuse box); hold it.</item>
/// <item>Dragging anywhere else on the right half turns the camera.</item>
/// </list>
/// On desktop the mouse acts as a finger; WASD / arrows move, Space toggles sneak (or hold Ctrl), hold Shift to sprint, hold E for the context button, Q / R turn the camera.
/// </summary>
public sealed class TouchControls
{
    public const float DeadZone = 0.15f;

    /// <summary>Unit direction on the pad (x right, y down = toward the camera), or zero when not pushed.</summary>
    public Vector2 Direction { get; private set; }
    /// <summary>True while sneak mode is on (toggled by the button, or Shift held on desktop).</summary>
    public bool Sneaking => _sneakToggle || _ctrlHeld;
    /// <summary>True while the sprint button (or Shift on desktop) is held.</summary>
    public bool Sprinting => _sprintTouch != -1 || _shiftHeld || _scriptSprint;
    /// <summary>Camera turn requested this frame, in radians (positive turns the view to the right).</summary>
    public float LookDelta { get; private set; }

    // Layout, in screen pixels (recomputed every frame so rotation and resizing just work).
    public Vector2 PadCenter { get; private set; }
    public float PadRadius { get; private set; }
    public Vector2 Knob { get; private set; }
    public Vector2 ButtonCenter { get; private set; }
    public float ButtonRadius { get; private set; }
    public Vector2 SprintCenter { get; private set; }
    /// <summary>
    /// Show the context button (set by the game each frame: the raccoon is next to something it can work on).
    /// It only takes touches while shown.
    /// </summary>
    public bool ContextAvailable { get; set; }
    /// <summary>The context button (or E on a keyboard) is held down.</summary>
    public bool ContextHeld => _contextTouch != -1 || _eHeld || _scriptContext;
    public Vector2 ContextCenter { get; private set; }

    /// <summary>Optional scripted input for automated captures: time → (direction in world X/Z, sneak).</summary>
    public Func<float, (Vector2 worldDirection, bool sneak)>? Script { get; set; }
    /// <summary>When scripted, <see cref="Direction"/> is already in world space and must not be turned by the camera.</summary>
    public bool DirectionIsWorld => Script != null;
    /// <summary>Optional scripted sprint for automated captures: time → sprint held.</summary>
    public Func<float, bool>? SprintScript { get; set; }
    /// <summary>Optional scripted context button for automated captures: time → held.</summary>
    public Func<float, bool>? ContextScript { get; set; }

    private int _padTouch = -1, _buttonTouch = -1, _sprintTouch = -1, _contextTouch = -1, _lookTouch = -1;
    private Vector2 _lastLook;
    private bool _sneakToggle, _shiftHeld, _ctrlHeld, _scriptSprint, _eHeld, _scriptContext;
    private KeyboardState _prevKeys;
    private float _time;

    public void Update(float dt, int screenWidth, int screenHeight)
    {
        _time += dt;
        PadRadius = screenHeight * 0.155f;
        PadCenter = new Vector2(PadRadius * 1.75f, screenHeight - PadRadius * 1.6f);
        ButtonRadius = screenHeight * 0.095f;
        // Close to the right edge (the game runs full screen with no navigation bar there on Android).
        ButtonCenter = new Vector2(screenWidth - ButtonRadius * 1.5f, screenHeight - ButtonRadius * 2.4f);
        // Sprint sits left of Sneak and a little lower, in easy reach of the same thumb.
        SprintCenter = ButtonCenter + new Vector2(-ButtonRadius * 2.4f, ButtonRadius * 0.9f);
        // The context button sits above Sneak, where the thumb reaches by sliding up.
        ContextCenter = ButtonCenter + new Vector2(-ButtonRadius * 0.6f, -ButtonRadius * 2.5f);
        LookDelta = 0f;
        _scriptSprint = SprintScript?.Invoke(_time) ?? false;
        _scriptContext = ContextScript?.Invoke(_time) ?? false;

        if (Script != null)
        {
            var (dir, sneak) = Script(_time);
            Direction = dir == Vector2.Zero ? Vector2.Zero : Vector2.Normalize(dir);
            _sneakToggle = sneak;
            Knob = PadCenter + Direction * PadRadius * 0.7f;
            return;
        }

        var stick = Vector2.Zero;
        var touches = TouchPanel.GetState();
        foreach (var t in touches)
        {
            bool down = t.State is TouchLocationState.Pressed or TouchLocationState.Moved;
            if (t.State == TouchLocationState.Pressed)
            {
                // The pad and button grab touches that land near them (generous, thumbs are imprecise).
                if (_padTouch == -1 && Vector2.Distance(t.Position, PadCenter) < PadRadius * 1.7f) _padTouch = t.Id;
                else if (ContextAvailable && _contextTouch == -1 && Vector2.Distance(t.Position, ContextCenter) < ButtonRadius * 1.25f) _contextTouch = t.Id;
                else if (_buttonTouch == -1 && Vector2.Distance(t.Position, ButtonCenter) < ButtonRadius * 1.4f)
                {
                    _buttonTouch = t.Id;
                    _sneakToggle = !_sneakToggle;
                }
                else if (_sprintTouch == -1 && Vector2.Distance(t.Position, SprintCenter) < ButtonRadius * 1.25f) _sprintTouch = t.Id;
                else if (_lookTouch == -1 && t.Position.X > screenWidth * 0.4f) { _lookTouch = t.Id; _lastLook = t.Position; }
            }

            if (t.Id == _padTouch)
            {
                if (down) stick = (t.Position - PadCenter) / PadRadius;
                else _padTouch = -1;
            }
            else if (t.Id == _buttonTouch)
            {
                if (!down) _buttonTouch = -1;
            }
            else if (t.Id == _contextTouch)
            {
                if (!down) _contextTouch = -1; // held while working, like Sprint
            }
            else if (t.Id == _sprintTouch)
            {
                if (!down) _sprintTouch = -1; // sprint lasts only while held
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
        if (!Contains(touches, _sprintTouch)) _sprintTouch = -1;
        if (!Contains(touches, _contextTouch)) _contextTouch = -1;
        if (!Contains(touches, _lookTouch)) _lookTouch = -1;

        var keys = Keyboard.GetState();
        float length = stick.Length();
        if (length > DeadZone)
        {
            Direction = stick / length;
            Knob = PadCenter + stick / MathF.Max(length, 1f) * PadRadius;
        }
        else
        {
            // Keyboard fallback for desktop testing.
            var k = Vector2.Zero;
            if (keys.IsKeyDown(Keys.Left) || keys.IsKeyDown(Keys.A)) k.X -= 1;
            if (keys.IsKeyDown(Keys.Right) || keys.IsKeyDown(Keys.D)) k.X += 1;
            if (keys.IsKeyDown(Keys.Up) || keys.IsKeyDown(Keys.W)) k.Y -= 1;
            if (keys.IsKeyDown(Keys.Down) || keys.IsKeyDown(Keys.S)) k.Y += 1;
            Direction = k == Vector2.Zero ? Vector2.Zero : Vector2.Normalize(k);
            Knob = PadCenter + Direction * PadRadius * 0.7f;
        }

        if (keys.IsKeyDown(Keys.Space) && _prevKeys.IsKeyUp(Keys.Space)) _sneakToggle = !_sneakToggle;
        _shiftHeld = keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift);
        _ctrlHeld = keys.IsKeyDown(Keys.LeftControl) || keys.IsKeyDown(Keys.RightControl);
        _eHeld = keys.IsKeyDown(Keys.E);
        if (keys.IsKeyDown(Keys.Q)) LookDelta -= 2.2f * dt;
        if (keys.IsKeyDown(Keys.R)) LookDelta += 2.2f * dt;
        _prevKeys = keys;
    }

    private static bool Contains(TouchCollection touches, int id)
    {
        if (id == -1) return true;
        foreach (var t in touches)
            if (t.Id == id) return true;
        return false;
    }
}

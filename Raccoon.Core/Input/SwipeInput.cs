using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace Raccoon.Input;

/// <summary>
/// Turns a finger sliding on the screen into movement, like a floating thumbstick that appears
/// wherever the finger lands:
/// slide left/right to run, flick up to jump, slide down to drop faster, quick tap to hop.
/// The mouse works the same way on desktop (drag with the left button), and so do arrow keys / WASD / Space.
/// </summary>
public sealed class SwipeInput
{
    /// <summary>-1..1 horizontal run input.</summary>
    public float MoveX { get; private set; }
    /// <summary>True on the frame a jump was requested.</summary>
    public bool JumpPressed { get; private set; }
    public bool FastFall { get; private set; }

    /// <summary>Stick visuals (screen pixels) while a finger is down.</summary>
    public bool Active { get; private set; }
    public Vector2 Anchor { get; private set; }
    public Vector2 Finger { get; private set; }
    public float Radius { get; private set; }

    /// <summary>Optional scripted input (time in seconds → move x, jump) used for automated screenshots.</summary>
    public Func<float, (float moveX, bool jump)>? Script { get; set; }

    private int _touchId = -1;
    private bool _jumpArmed;
    private float _pressTime, _travel, _time;
    private Vector2 _lastFinger;
    private KeyboardState _prevKeys;
    private bool _prevScriptJump;

    public void Update(float dt, int screenWidth, int screenHeight)
    {
        _time += dt;
        JumpPressed = false;
        FastFall = false;
        float moveX = 0f;

        // Full stick deflection = 9% of the screen height, so small thumb slides are enough.
        Radius = screenHeight * 0.09f;

        if (Script != null)
        {
            var (mx, jump) = Script(_time);
            MoveX = mx;
            JumpPressed = jump && !_prevScriptJump;
            _prevScriptJump = jump;
            return;
        }

        foreach (var touch in TouchPanel.GetState())
        {
            if (_touchId == -1 && touch.State == TouchLocationState.Pressed)
            {
                _touchId = touch.Id;
                Anchor = Finger = _lastFinger = touch.Position;
                _pressTime = 0f;
                _travel = 0f;
                _jumpArmed = true;
                Active = true;
            }

            if (touch.Id != _touchId) continue;

            if (touch.State == TouchLocationState.Released || touch.State == TouchLocationState.Invalid)
            {
                // A quick tap without much sliding is a hop.
                if (_pressTime < 0.2f && _travel < Radius * 0.35f)
                    JumpPressed = true;
                _touchId = -1;
                Active = false;
                continue;
            }

            Finger = touch.Position;
            _pressTime += dt;
            var stepVec = Finger - _lastFinger;
            _travel += stepVec.Length();
            _lastFinger = Finger;

            // Floating stick: drag the anchor along when the finger goes past the edge,
            // so reversing direction responds immediately.
            var delta = Finger - Anchor;
            float max = Radius * 1.15f;
            if (delta.Length() > max)
            {
                Anchor = Finger - Vector2.Normalize(delta) * max;
                delta = Finger - Anchor;
            }

            var stick = delta / Radius;
            moveX = MathF.Abs(stick.X) < 0.18f ? 0f : Math.Clamp((stick.X - MathF.Sign(stick.X) * 0.18f) / 0.82f, -1f, 1f);

            // Slide up (or flick up quickly) to jump. Moving back down re-arms it.
            bool flickUp = dt > 0 && stepVec.Y / dt < -screenHeight * 2.2f;
            if (_jumpArmed && (stick.Y < -0.6f || flickUp))
            {
                JumpPressed = true;
                _jumpArmed = false;
            }
            if (stick.Y > -0.25f && !flickUp) _jumpArmed = true;

            FastFall = stick.Y > 0.65f;
        }

        // Keyboard fallback for desktop testing.
        var keys = Keyboard.GetState();
        if (keys.IsKeyDown(Keys.Left) || keys.IsKeyDown(Keys.A)) moveX = -1f;
        if (keys.IsKeyDown(Keys.Right) || keys.IsKeyDown(Keys.D)) moveX = 1f;
        if (Pressed(keys, Keys.Space) || Pressed(keys, Keys.Up) || Pressed(keys, Keys.W)) JumpPressed = true;
        if (keys.IsKeyDown(Keys.Down) || keys.IsKeyDown(Keys.S)) FastFall = true;
        _prevKeys = keys;

        MoveX = moveX;
    }

    private bool Pressed(KeyboardState keys, Keys key) => keys.IsKeyDown(key) && _prevKeys.IsKeyUp(key);
}

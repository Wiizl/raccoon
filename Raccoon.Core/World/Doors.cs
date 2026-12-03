using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Raccoon.Rendering;

namespace Raccoon.World;

/// <summary>
/// The outer doors of every house as moving panels. An unlocked door stands closed and swings open (away from the raccoon)
/// when the raccoon walks into it, then swings shut a moment after it has gone. A locked door stays shut and rattles, and
/// pushing against it (or against a garage door) shows a padlock above it: the way in needs lockpicks.
/// <para>
/// Doors are not part of the streamed scenery because they move. There are only two or three per house, so all of them
/// stay loaded; only those near the raccoon are drawn. The panel's lower half is always solid like the lower walls, and
/// its upper half fades with the house's roof so a closed door never hides the raccoon inside.
/// </para>
/// </summary>
public sealed class Doors : IDisposable
{
    private const float PanelWidth = 0.8f;
    private const float OpenAngle = 1.75f;     // radians, a little past square
    private const float OpenReach = 0.62f;     // raccoon this close to the doorway's center pushes the door open
    private const float LeaveReach = 1.4f, CloseDelay = 1.5f;
    private const float DrawRadius = 32f;      // just past the fog
    /// <summary>How long the padlock shows after the raccoon bumps a locked door.</summary>
    public const float PadlockTime = 1.4f;

    private static readonly Color Panel = new(104, 66, 70), PanelLocked = new(84, 52, 62), Brass = new(230, 196, 110);

    public sealed class Door
    {
        public required int HouseId;
        public required bool Locked;
        /// <summary>Tile inside the house, and the step from it through the door to the outside.</summary>
        public required Point Inside;
        public required Point Out;
        public required Vector2 Center;      // middle of the doorway on the ground plane
        public required Matrix Frame;        // local panel space → world (hinge at the origin, panel along +X, outside +Z)
        public required Vector3 Normal;      // world direction to the outside
        public float Angle, Target, Away, Rattle;
        public bool IsOpen => MathF.Abs(Angle) > 0.3f;
    }

    private readonly Chunk _chunk;
    private readonly List<Door> _doors = new();
    private readonly SceneMesh _lower = new(), _upper = new(), _lockedLower = new(), _lockedUpper = new();
    private float _time;

    public IReadOnlyList<Door> All => _doors;
    /// <summary>Where to show the padlock (world, above the door), while <see cref="PadlockLeft"/> &gt; 0.</summary>
    public Vector3 PadlockAt { get; private set; }
    public float PadlockLeft { get; private set; }

    public Doors(Chunk chunk)
    {
        _chunk = chunk;
        foreach (var house in chunk.Houses)
        {
            var b = house.Bounds;
            for (int z = b.Z0; z <= b.Z1; z++)
            for (int x = b.X0; x <= b.X1; x++)
            {
                if (chunk.HouseAt(x, z) != house.Id) continue;
                foreach (var (dx, dz) in new[] { (0, -1), (1, 0), (0, 1), (-1, 0) })
                {
                    var edge = Between(x, z, dx, dz);
                    if (edge is not (Edge.Door or Edge.LockedDoor) || chunk.HouseAt(x + dx, z + dz) == house.Id) continue;
                    _doors.Add(Make(house.Id, edge == Edge.LockedDoor, x, z, dx, dz));
                }
            }
        }
        BuildPanel(_lower, _upper, Panel, locked: false);
        BuildPanel(_lockedLower, _lockedUpper, PanelLocked, locked: true);
    }

    private Edge Between(int x, int z, int dx, int dz) => (dx, dz) switch
    {
        (-1, _) => _chunk.WestEdge(x, z),
        (1, _) => _chunk.EastEdge(x, z),
        (_, -1) => _chunk.NorthEdge(x, z),
        _ => _chunk.SouthEdge(x, z),
    };

    private static Door Make(int houseId, bool locked, int x, int z, int dx, int dz)
    {
        // The doorway's edge: origin at one end, running along the wall, with the outside normal.
        var (origin, along) = (dx, dz) switch
        {
            (0, -1) => (new Vector3(x, 0, z), Vector3.UnitX),
            (0, 1) => (new Vector3(x, 0, z + 1), Vector3.UnitX),
            (-1, 0) => (new Vector3(x, 0, z), Vector3.UnitZ),
            _ => (new Vector3(x + 1, 0, z), Vector3.UnitZ),
        };
        var normal = new Vector3(dx, 0, dz);
        // Keep the panel's local frame right-handed (along × up = out) so triangle winding survives: flip the hinge end if needed.
        var hinge = origin + along * 0.1f;
        if (Vector3.Dot(Vector3.Cross(along, Vector3.Up), normal) < 0f)
        {
            hinge = origin + along * 0.9f;
            along = -along;
        }
        var frame = new Matrix(
            along.X, along.Y, along.Z, 0f,
            0f, 1f, 0f, 0f,
            normal.X, normal.Y, normal.Z, 0f,
            hinge.X, hinge.Y, hinge.Z, 1f);
        var center = hinge + along * (PanelWidth / 2f);
        return new Door
        {
            HouseId = houseId,
            Locked = locked,
            Inside = new Point(x, z),
            Out = new Point(dx, dz),
            Center = new Vector2(center.X, center.Z),
            Frame = frame,
            Normal = normal,
        };
    }

    /// <summary>The panel in local space: hinge at the origin, PanelWidth along +X, outside toward +Z; split at the wall's fade height.</summary>
    private static void BuildPanel(SceneMesh lower, SceneMesh upper, Color color, bool locked)
    {
        const float t = 0.03f;
        float split = Scenery.WallSplit, top = Scenery.DoorHeight;
        lower.Box(new Vector3(0.01f, 0f, -t), new Vector3(PanelWidth - 0.01f, split, t), color);
        upper.Box(new Vector3(0.01f, split, -t), new Vector3(PanelWidth - 0.01f, top, t), color);
        // Two raised panels on each face, a knob on both sides.
        foreach (float side in new[] { 1f, -1f })
        {
            float z0 = side * t, z1 = side * (t + 0.012f);
            var dark = new Color((int)(color.R * 0.82f), (int)(color.G * 0.82f), (int)(color.B * 0.82f));
            lower.Box(new Vector3(0.12f, 0.08f, MathF.Min(z0, z1)), new Vector3(PanelWidth - 0.12f, split - 0.04f, MathF.Max(z0, z1)), dark, outline: false);
            upper.Box(new Vector3(0.12f, split + 0.06f, MathF.Min(z0, z1)), new Vector3(PanelWidth - 0.12f, top - 0.1f, MathF.Max(z0, z1)), dark, outline: false);
            float k0 = side * t, k1 = side * (t + 0.05f);
            lower.Box(new Vector3(PanelWidth - 0.14f, 0.42f, MathF.Min(k0, k1)), new Vector3(PanelWidth - 0.08f, 0.48f, MathF.Max(k0, k1)), Brass, outline: false, lit: false);
            if (locked)
            {
                // A brass lock plate with a dark keyhole under the knob.
                float p1 = side * (t + 0.02f);
                lower.Box(new Vector3(PanelWidth - 0.15f, 0.27f, MathF.Min(k0, p1)), new Vector3(PanelWidth - 0.07f, 0.37f, MathF.Max(k0, p1)), Brass, outline: false, lit: false);
                float h1 = side * (t + 0.025f);
                lower.Box(new Vector3(PanelWidth - 0.12f, 0.29f, MathF.Min(p1, h1)), new Vector3(PanelWidth - 0.1f, 0.34f, MathF.Max(p1, h1)), new Color(30, 24, 30), outline: false, lit: false);
            }
        }
    }

    /// <param name="raccoon">Raccoon position (X, Z).</param>
    /// <param name="intent">Direction the player is pushing (world X, Z), zero when idle.</param>
    public void Update(Vector2 raccoon, Vector2 intent, float dt)
    {
        _time += dt;
        foreach (var d in _doors)
        {
            float dist = Vector2.Distance(raccoon, d.Center);
            if (d.Locked)
            {
                d.Rattle = MathF.Max(0f, d.Rattle - dt);
                d.Angle = MathF.Sin(_time * 38f) * 0.035f * (d.Rattle / 0.4f);
                continue;
            }
            if (dist < OpenReach)
            {
                d.Away = 0f;
                if (d.Target == 0f)
                {
                    // Swing away from the raccoon: into the house when it comes from outside, out when it leaves.
                    float side = Vector2.Dot(raccoon - d.Center, new Vector2(d.Normal.X, d.Normal.Z));
                    d.Target = side >= 0f ? OpenAngle : -OpenAngle;
                }
            }
            else if (dist > LeaveReach && d.Target != 0f)
            {
                d.Away += dt;
                if (d.Away > CloseDelay) d.Target = 0f;
            }
            float rate = d.Target == 0f ? 4f : 12f;
            d.Angle += (d.Target - d.Angle) * (1f - MathF.Exp(-rate * dt));
        }

        PadlockLeft = MathF.Max(0f, PadlockLeft - dt);
        if (intent.LengthSquared() > 0.25f && Bump(raccoon, intent) is { } bump) Show(bump);
    }

    private void Show((Vector3 Where, Door? Door) bump)
    {
        // Keep the padlock up while the raccoon keeps pushing, without restarting its pop-in every frame.
        if (PadlockLeft < PadlockTime - 0.25f) PadlockLeft = PadlockTime;
        PadlockAt = bump.Where;
        if (bump.Door != null) bump.Door.Rattle = 0.4f;
    }

    /// <summary>A locked door or garage door the raccoon is pressing against, if any.</summary>
    private (Vector3 Where, Door? Door)? Bump(Vector2 raccoon, Vector2 intent)
    {
        int x = (int)MathF.Floor(raccoon.X), z = (int)MathF.Floor(raccoon.Y);
        bool alongX = MathF.Abs(intent.X) >= MathF.Abs(intent.Y);
        int dx = alongX ? MathF.Sign(intent.X) : 0, dz = alongX ? 0 : MathF.Sign(intent.Y);
        var edge = Between(x, z, dx, dz);
        if (edge is not (Edge.LockedDoor or Edge.GarageDoor)) return null;
        // Close enough to the edge line to be touching it.
        float gap = dx switch { 1 => x + 1 - raccoon.X, -1 => raccoon.X - x, _ => dz > 0 ? z + 1 - raccoon.Y : raccoon.Y - z };
        if (gap > Actors.RaccoonController.FootprintHalf + Chunk.EdgeHalfThickness + 0.06f) return null;
        // Middle of the edge, above the door.
        var where = new Vector3(x + 0.5f + dx * 0.5f, Scenery.LintelY + 0.25f, z + 0.5f + dz * 0.5f);
        Door? door = null;
        foreach (var d in _doors)
            if (d.Locked && ((d.Inside == new Point(x, z) && d.Out == new Point(dx, dz)) ||
                             (d.Inside == new Point(x + dx, z + dz) && d.Out == new Point(-dx, -dz))))
                door = d;
        return (where, door);
    }

    public void Upload(GraphicsDevice device)
    {
        _lower.Upload(device);
        _upper.Upload(device);
        _lockedLower.Upload(device);
        _lockedUpper.Upload(device);
    }

    private Matrix World(Door d) => Matrix.CreateRotationY(d.Angle) * d.Frame;

    /// <summary>
    /// Draws the doors near <paramref name="focus"/>: lower halves always, upper halves when their house's roof is solid
    /// (<paramref name="houseAlpha"/> ≥ 1). Faded upper halves are drawn by <see cref="DrawFaded"/> with the see-through roofs.
    /// </summary>
    public void Draw(GraphicsDevice device, BasicEffect effect, Vector2 focus, Func<int, float> houseAlpha)
    {
        foreach (var d in _doors)
        {
            if (Vector2.DistanceSquared(focus, d.Center) > DrawRadius * DrawRadius) continue;
            var world = World(d);
            (d.Locked ? _lockedLower : _lower).Draw(device, effect, 1f, world);
            if (houseAlpha(d.HouseId) > 0.99f) (d.Locked ? _lockedUpper : _upper).Draw(device, effect, 1f, world);
        }
    }

    /// <summary>Upper halves of doors whose house is see-through right now (call without depth writes).</summary>
    public void DrawFaded(GraphicsDevice device, BasicEffect effect, Vector2 focus, Func<int, float> houseAlpha)
    {
        foreach (var d in _doors)
        {
            if (Vector2.DistanceSquared(focus, d.Center) > DrawRadius * DrawRadius) continue;
            float alpha = houseAlpha(d.HouseId);
            if (alpha <= 0.99f) (d.Locked ? _lockedUpper : _upper).Draw(device, effect, alpha, World(d));
        }
    }

    public void Dispose()
    {
        _lower.Dispose();
        _upper.Dispose();
        _lockedLower.Dispose();
        _lockedUpper.Dispose();
    }
}

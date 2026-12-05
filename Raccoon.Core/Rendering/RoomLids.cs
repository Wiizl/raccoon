using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Raccoon.World;

namespace Raccoon.Rendering;

/// <summary>
/// Dark lids on top of the walls of every room but the raccoon's own, in houses whose roof is see-through right now.
/// Walls are always solid and the camera looks down from just above them, so without lids the faded roof would show
/// every room of the house at once. With them a house is explored room by room: the room the raccoon is in opens up
/// (the lid fades out), the rest stay dark until it walks in. A glimpse through a doorway is still possible.
/// </summary>
public sealed class RoomLids
{
    /// <summary>Just above the wall tops, so the walls read as lines around the dark rooms.</summary>
    private const float LidY = Scenery.WallHeight + 0.01f;
    private static readonly Color Lid = new(14, 16, 28);

    private readonly Chunk _chunk;
    /// <summary>Lids that are not fully closed: (house id, room index) → opacity. A missing entry is a closed lid.</summary>
    private readonly Dictionary<(int House, int Room), float> _open = new();
    private readonly List<(int House, int Room)> _keys = new();
    private readonly VertexPositionColor[] _quad = new VertexPositionColor[6];

    public RoomLids(Chunk chunk) => _chunk = chunk;

    /// <summary>The room the raccoon stands in, or (0, -1) outdoors.</summary>
    public (int House, int Room) Current { get; private set; } = (0, -1);

    /// <summary>Index into <see cref="House.Rooms"/> of the room holding tile (x, z), or -1.</summary>
    public static int RoomIndex(House house, int x, int z)
    {
        for (int i = 0; i < house.Rooms.Count; i++)
            if (house.Rooms[i].Rect.Contains(x, z)) return i;
        return -1;
    }

    /// <summary>The room holding tile (x, z): (house id, room index), or (0, -1) outside every house.</summary>
    public (int House, int Room) RoomAt(int x, int z)
    {
        var house = _chunk.GetHouse(_chunk.HouseAt(x, z));
        return house == null ? (0, -1) : (house.Id, RoomIndex(house, x, z));
    }

    /// <summary>Opens the lid of the raccoon's room and eases every other lid shut.</summary>
    public void Update(Vector2 raccoon, float dt)
    {
        Current = RoomAt((int)MathF.Floor(raccoon.X), (int)MathF.Floor(raccoon.Y));
        if (Current.House != 0 && !_open.ContainsKey(Current)) _open[Current] = 1f;
        float k = 1f - MathF.Exp(-10f * dt);
        _keys.Clear();
        _keys.AddRange(_open.Keys);
        foreach (var key in _keys)
        {
            float target = key == Current ? 0f : 1f;
            float a = _open[key] + (target - _open[key]) * k;
            if (target > 0f && a > 0.99f) _open.Remove(key);
            else _open[key] = a;
        }
    }

    /// <summary>
    /// Draws the lids of the houses <paramref name="seeThrough"/> picks (those whose roof is faded). Call after the opaque
    /// scene and before the see-through roofs; lids write depth so a faded roof drawn later does not show what is under them.
    /// </summary>
    public void Draw(GraphicsDevice device, BasicEffect effect, IEnumerable<int> seeThrough)
    {
        effect.World = Matrix.Identity;
        device.RasterizerState = RasterizerState.CullNone;
        foreach (int id in seeThrough)
        {
            var house = _chunk.GetHouse(id);
            if (house == null) continue;
            for (int i = 0; i < house.Rooms.Count; i++)
            {
                float alpha = _open.TryGetValue((id, i), out float a) ? a : 1f;
                if (alpha < 0.01f) continue;
                var r = house.Rooms[i].Rect;
                float x0 = r.X0, z0 = r.Z0, x1 = r.X1 + 1, z1 = r.Z1 + 1;
                _quad[0] = new(new Vector3(x0, LidY, z0), Lid);
                _quad[1] = new(new Vector3(x1, LidY, z0), Lid);
                _quad[2] = new(new Vector3(x0, LidY, z1), Lid);
                _quad[3] = new(new Vector3(x1, LidY, z0), Lid);
                _quad[4] = new(new Vector3(x1, LidY, z1), Lid);
                _quad[5] = new(new Vector3(x0, LidY, z1), Lid);
                bool solid = alpha > 0.99f;
                device.BlendState = solid ? BlendState.Opaque : BlendState.NonPremultiplied;
                effect.Alpha = solid ? 1f : alpha;
                foreach (var pass in effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    device.DrawUserPrimitives(PrimitiveType.TriangleList, _quad, 0, 2);
                }
            }
        }
        effect.Alpha = 1f;
        device.BlendState = BlendState.Opaque;
        device.RasterizerState = RasterizerState.CullCounterClockwise;
    }
}

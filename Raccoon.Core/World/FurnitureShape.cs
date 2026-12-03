namespace Raccoon.World;

/// <summary>
/// Where a piece of furniture actually stands on the floor. Collision uses these footprints, and the renderer
/// (<see cref="Scenery"/>) places its boxes with the same <see cref="Against"/> mapping, so what you bump into is what
/// you see: a sofa is solid up to its front edge, not to the edge of its tiles.
/// </summary>
public static class FurnitureShape
{
    /// <summary>Which side of the rect is against a wall, as a unit step (defaults to north).</summary>
    public static (int Dx, int Dz) WallSide(Chunk chunk, TileRect r)
    {
        bool All(Func<int, Edge> edgeAt, int from, int to)
        {
            for (int i = from; i <= to; i++) if (!Chunk.Blocks(edgeAt(i)) && edgeAt(i) != Edge.Door) return false;
            return true;
        }
        if (All(x => chunk.NorthEdge(x, r.Z0), r.X0, r.X1)) return (0, -1);
        if (All(x => chunk.SouthEdge(x, r.Z1), r.X0, r.X1)) return (0, 1);
        if (All(z => chunk.WestEdge(r.X0, z), r.Z0, r.Z1)) return (-1, 0);
        if (All(z => chunk.EastEdge(r.X1, z), r.Z0, r.Z1)) return (1, 0);
        return (0, -1);
    }

    /// <summary>Length of the rect along its wall, and its depth out into the room.</summary>
    public static (float Length, float Depth) Size(TileRect r, (int Dx, int Dz) wall) =>
        wall.Dz != 0 ? (r.Width, r.Depth) : (r.Depth, r.Width);

    /// <summary>
    /// The floor area spanning [s0, s1] along the wall and [d0, d1] out from it (wall-relative coordinates, in tiles),
    /// as a world box (X, Z).
    /// </summary>
    public static Box2 Against(TileRect r, (int Dx, int Dz) wall, float s0, float s1, float d0, float d1)
    {
        float x0 = r.X0, z0 = r.Z0, x1 = r.X1 + 1, z1 = r.Z1 + 1;
        return wall switch
        {
            (0, -1) => new Box2(x0 + s0, z0 + d0, x0 + s1, z0 + d1),
            (0, 1) => new Box2(x0 + s0, z1 - d1, x0 + s1, z1 - d0),
            (-1, 0) => new Box2(x0 + d0, z0 + s0, x0 + d1, z0 + s1),
            _ => new Box2(x1 - d1, z0 + s0, x1 - d0, z0 + s1),
        };
    }

    /// <summary>The solid floor footprint of <paramref name="item"/>: one box per solid part (a toilet is two).</summary>
    public static Box2[] Footprint(Chunk chunk, Furniture item)
    {
        var r = item.Rect;
        var wall = WallSide(chunk, r);
        var (len, depth) = Size(r, wall);
        float x0 = r.X0, z0 = r.Z0, x1 = r.X1 + 1, z1 = r.Z1 + 1;
        Box2 A(float s0, float s1, float d0, float d1) => Against(r, wall, s0, s1, d0, d1);
        return item.Kind switch
        {
            FurnitureKind.Bed => new[] { A(0.06f, len - 0.06f, 0.04f, depth - 0.06f) },
            FurnitureKind.Wardrobe => new[] { A(0.08f, len - 0.08f, 0.04f, 0.57f) },
            FurnitureKind.Sofa => new[] { A(0.06f, len - 0.06f, 0.06f, 0.8f) },
            FurnitureKind.Table or FurnitureKind.Workbench => new[] { new Box2(x0 + 0.14f, z0 + 0.14f, x1 - 0.14f, z1 - 0.14f) },
            FurnitureKind.Counter => new[] { A(0f, len, 0f, 0.66f) },
            FurnitureKind.Fridge => new[] { A(0.12f, len - 0.12f, 0.04f, 0.74f) },
            FurnitureKind.Tub => new[] { A(0.04f, len - 0.04f, 0.04f, depth - 0.1f) },
            FurnitureKind.Toilet => new[] { A(0.3f, 0.7f, 0.04f, 0.22f), A(0.34f, 0.66f, 0.2f, 0.62f) },
            FurnitureKind.Shelf => new[] { A(0.06f, len - 0.06f, 0.04f, 0.48f) },
            FurnitureKind.Boxes => new[]
            {
                new Box2(x0 + 0.12f, z0 + 0.14f, x0 + 0.62f, z0 + 0.62f),
                new Box2(x0 + 0.42f, z0 + 0.46f, x1 - 0.1f, z1 - 0.1f),
            },
            // Body plus wheels.
            FurnitureKind.Car => z1 - z0 > x1 - x0
                ? new[] { new Box2(x0 + 0.14f, z0 + 0.2f, x1 - 0.14f, z1 - 0.2f) }
                : new[] { new Box2(x0 + 0.2f, z0 + 0.14f, x1 - 0.2f, z1 - 0.14f) },
            _ => new[] { new Box2(x0 + 0.06f, z0 + 0.06f, x1 - 0.06f, z1 - 0.06f) },
        };
    }
}

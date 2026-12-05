using Microsoft.Xna.Framework;

namespace Raccoon.World;

/// <summary>Tools the raccoon can carry. Only a hook for now: there is no inventory yet, so every check passes.</summary>
public enum Tool : byte
{
    None,
    /// <summary>Cuts the wires of a fuse box.</summary>
    WireCutters,
}

/// <summary>
/// An electrical box on the outside of a house's back wall, with its cables running down into the ground. The raccoon can
/// cut the wires (hold the context button next to it): the house loses power for the rest of the night.
/// <para>
/// Where boxes go is part of the seeded level (see <see cref="FuseBoxPlacer"/>); <see cref="Cut"/> is gameplay state that
/// starts false every time the level is generated.
/// </para>
/// </summary>
public sealed class FuseBox
{
    public required int HouseId { get; init; }
    /// <summary>The house tile the box's wall belongs to.</summary>
    public required Point Inside { get; init; }
    /// <summary>Unit step from <see cref="Inside"/> through the wall to the yard tile the box faces.</summary>
    public required Point Out { get; init; }
    /// <summary>
    /// What it takes to cut the wires. <see cref="Tool.None"/> for every box until tools exist.
    /// TODO(tools): roll <see cref="Tool.WireCutters"/> here once the raccoon can buy or find them.
    /// </summary>
    public Tool RequiredTool { get; init; } = Tool.None;
    /// <summary>The wires are cut: <see cref="House.PowerCut"/> is set.</summary>
    public bool Cut { get; internal set; }

    /// <summary>Yard tile in front of the box.</summary>
    public Point Outside => new(Inside.X + Out.X, Inside.Y + Out.Y);
    /// <summary>Middle of the wall edge the box hangs on, on the ground plane.</summary>
    public Vector2 WallCenter => new(Inside.X + 0.5f + Out.X * 0.5f, Inside.Y + 0.5f + Out.Y * 0.5f);
    /// <summary>Where the raccoon stands to work on it.</summary>
    public Vector2 Front => WallCenter + new Vector2(Out.X, Out.Y) * 0.4f;
}

/// <summary>
/// Puts fuse boxes on the back walls of some houses (docs/GAME_DESIGN.md, "Fuse boxes"). Runs after every lot is built,
/// on its own fork of the level's generator, so it never changes the rest of the layout. Like the street lamps, boxes are
/// not part of <see cref="Chunk.Fingerprint"/>.
/// </summary>
internal static class FuseBoxPlacer
{
    /// <summary>Share of houses with a fuse box out the back.</summary>
    public const float Chance = 0.4f;

    public static void Place(Chunk chunk, Rng rng)
    {
        foreach (var house in chunk.Houses)
        {
            // One roll per house, always made, so a house's result doesn't depend on its neighbors' candidates.
            var roll = rng.Fork("house", house.Id);
            if (!roll.Chance(Chance)) continue;
            var spots = Candidates(chunk, house);
            if (spots.Count == 0) continue;
            var (inside, @out) = spots[roll.Range(0, spots.Count)];
            house.FuseBox = new FuseBox { HouseId = house.Id, Inside = inside, Out = @out };
        }
    }

    /// <summary>
    /// Outer back-wall tiles of the house (the side away from the street) with a plain stretch of wall on either side, at
    /// least two tiles from a door, facing a free yard tile.
    /// </summary>
    public static List<(Point Inside, Point Out)> Candidates(Chunk chunk, House house)
    {
        var fd = house.FrontDoor;
        bool frontSouth = chunk.HouseAt(fd.X, fd.Y + 1) != house.Id && chunk.SouthEdge(fd.X, fd.Y) is Edge.Door or Edge.LockedDoor;
        int back = frontSouth ? -1 : 1;

        bool BackWall(int x, int z) =>
            chunk.HouseAt(x, z) == house.Id && chunk.HouseAt(x, z + back) != house.Id &&
            (back < 0 ? chunk.NorthEdge(x, z) : chunk.SouthEdge(x, z)) == Edge.Wall;

        var result = new List<(Point, Point)>();
        var b = house.Bounds;
        for (int z = b.Z0; z <= b.Z1; z++)
        for (int x = b.X0; x <= b.X1; x++)
        {
            bool plain = true;
            for (int dx = -2; dx <= 2 && plain; dx++)
                plain = Math.Abs(dx) == 2 ? !IsDoor(chunk, x + dx, z, back) : BackWall(x + dx, z);
            if (!plain) continue;
            int ox = x, oz = z + back;
            if (!chunk.InBounds(ox, oz) || chunk.HouseAt(ox, oz) != 0) continue;
            if (chunk.WallAt(ox, oz) != Wall.None || chunk.DecorationAt(ox, oz) != Decoration.None) continue;
            if (chunk.GroundAt(ox, oz) is not (Ground.Grass or Ground.Dirt or Ground.Deck or Ground.Path)) continue;
            result.Add((new Point(x, z), new Point(0, back)));
        }
        return result;
    }

    private static bool IsDoor(Chunk chunk, int x, int z, int back) =>
        (back < 0 ? chunk.NorthEdge(x, z) : chunk.SouthEdge(x, z)) is Edge.Door or Edge.LockedDoor;
}

using Microsoft.Xna.Framework;

namespace Raccoon.World;

/// <summary>
/// A street lamp: a post at the curb edge of a sidewalk tile with an arm reaching out over the road.
/// <paramref name="Post"/> and <paramref name="Head"/> are ground positions (X, Z); <paramref name="Out"/> points from the
/// sidewalk toward the road.
/// </summary>
public readonly record struct StreetLamp(int TileX, int TileZ, Vector2 Post, Vector2 Head, Point Out)
{
    public const float PostHeight = 2.05f, PostHalf = 0.05f, ArmReach = 0.45f;
    /// <summary>Where the lamp sits along the sidewalk, from the curb (tiles).</summary>
    public const float CurbInset = 0.16f;
    /// <summary>Radius of the light pool on the ground (tiles).</summary>
    public const float Reach = 2.8f;
}

/// <summary>
/// Places street lamps on the curb side of the sidewalks: every <see cref="Spacing"/> tiles, staggered between the two
/// sides of a street, and kept away from intersections and the den's storm drain.
/// </summary>
internal sealed class StreetLampLayout
{
    private const int Spacing = 10;
    public readonly List<StreetLamp> Lamps = new();
    private readonly Dictionary<int, Box2> _posts = new();
    private readonly int _width;

    public StreetLampLayout(Chunk chunk)
    {
        _width = chunk.Width;
        var steps = new[] { new Point(0, -1), new Point(0, 1), new Point(-1, 0), new Point(1, 0) };
        for (int z = 0; z < chunk.Height; z++)
        for (int x = 0; x < chunk.Width; x++)
        {
            if (chunk.GroundAt(x, z) != Ground.Sidewalk) continue;
            // Exactly one side touches plain road (corners and crosswalks are skipped).
            Point? road = null;
            int roads = 0;
            foreach (var s in steps)
                if (Chunk.IsRoad(chunk.GroundAt(x + s.X, z + s.Y))) { roads++; road = s; }
            if (roads != 1 || road is not { } o) continue;
            if (chunk.GroundAt(x + o.X, z + o.Y) is not (Ground.Road or Ground.RoadLine or Ground.RoadLineNS)) continue;

            // Position along the street, staggered by side.
            int along = o.Y != 0 ? x : z;
            int phase = o.X + o.Y > 0 ? Spacing / 2 : 0;
            if ((along + phase) % Spacing != 3) continue;

            // Keep clear of intersections: the sidewalk runs on, with road beside it, for two tiles each way.
            var a = new Point(o.Y != 0 ? 1 : 0, o.X != 0 ? 1 : 0);
            bool straight = true;
            for (int k = -2; k <= 2 && straight; k++)
            {
                int sx = x + a.X * k, sz = z + a.Y * k;
                straight = chunk.GroundAt(sx, sz) == Ground.Sidewalk && chunk.GroundAt(sx + o.X, sz + o.Y) is Ground.Road or Ground.RoadLine or Ground.RoadLineNS
                           && chunk.DecorationAt(sx + o.X, sz + o.Y) != Decoration.StormDrain;
            }
            if (!straight) continue;

            var center = new Vector2(x + 0.5f, z + 0.5f);
            var outward = new Vector2(o.X, o.Y);
            var post = center + outward * (0.5f - StreetLamp.CurbInset);
            var head = post + outward * StreetLamp.ArmReach;
            Lamps.Add(new StreetLamp(x, z, post, head, o));
            const float h = StreetLamp.PostHalf + 0.02f;
            _posts[z * _width + x] = new Box2(post.X - h, post.Y - h, post.X + h, post.Y + h);
        }
    }

    /// <summary>The collision box of the lamp post on tile (x, z), if there is one.</summary>
    public Box2? PostAt(int x, int z) => _posts.TryGetValue(z * _width + x, out var b) ? b : null;
}

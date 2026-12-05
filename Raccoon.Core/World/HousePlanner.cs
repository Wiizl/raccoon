using Microsoft.Xna.Framework;

namespace Raccoon.World;

/// <summary>
/// Lays out one single-floor house inside a lot, in the lot's own coordinates (front of the lot at the bottom, z = depth − 1).
/// <para>
/// A house is a main block (living room and kitchen at the front, bedroom(s) and bathroom at the back) plus up to three
/// optional wings: a garage with a driveway on one side, a bedroom or storage room on the other side, and a bedroom or
/// storage room out the back. Wings give L, T and U shaped footprints, and each wing gets its own roof.
/// </para>
/// <para>
/// Walls stand on tile edges. Rooms are linked by doorways (a spanning tree from the living room, sometimes with one extra
/// doorway to make a loop), and there is a front door and a back door; either may be locked, never both.
/// Furniture is placed against walls only where it keeps every free tile of the house reachable.
/// </para>
/// </summary>
internal sealed class HousePlanner
{
    public sealed class Plan
    {
        public required int LotWidth;
        public required int LotDepth;
        public required Material Material;
        public required int RoofColor;
        public readonly List<Room> Rooms = new();
        public readonly List<TileRect> Wings = new();
        public readonly List<(FurnitureKind Kind, TileRect Rect)> Furniture = new();
        public int[] RoomOf = null!;          // lot tile → room index, −1 outside
        public Edge[] North = null!, West = null!; // (LotWidth + 1) × (LotDepth + 1)
        public Point FrontDoorInside, FrontDoorOutside;
        public Point BackDoorInside, BackDoorOutside;
        public TileRect? Driveway;            // lot tiles in front of the garage door, down to the lot front

        public TileRect Bounds => Wings.Aggregate((a, b) => a.Union(b));
        public bool InLot(int x, int z) => x >= 0 && z >= 0 && x < LotWidth && z < LotDepth;
        public int Room(int x, int z) => InLot(x, z) ? RoomOf[z * LotWidth + x] : -1;
        public bool Inside(int x, int z) => Room(x, z) >= 0;
        public Edge N(int x, int z) => North[z * (LotWidth + 1) + x];
        public Edge W(int x, int z) => West[z * (LotWidth + 1) + x];
        public void SetN(int x, int z, Edge e) => North[z * (LotWidth + 1) + x] = e;
        public void SetW(int x, int z, Edge e) => West[z * (LotWidth + 1) + x] = e;

        /// <summary>Edge between tile (x, z) and its neighbor one step in (dx, dz).</summary>
        public Edge Between(int x, int z, int dx, int dz) => (dx, dz) switch
        {
            (-1, _) => W(x, z),
            (1, _) => W(x + 1, z),
            (_, -1) => N(x, z),
            _ => N(x, z + 1),
        };

        public void SetBetween(int x, int z, int dx, int dz, Edge e)
        {
            switch (dx, dz)
            {
                case (-1, _): SetW(x, z, e); break;
                case (1, _): SetW(x + 1, z, e); break;
                case (_, -1): SetN(x, z, e); break;
                default: SetN(x, z + 1, e); break;
            }
        }
    }

    private static readonly (int Dx, int Dz)[] Steps = { (0, -1), (1, 0), (0, 1), (-1, 0) };

    /// <summary>Smallest lot that fits a house: 2 tiles of yard on each side of a 9-tile main block.</summary>
    public const int MinLotWidth = 13;

    /// <summary>
    /// Plans a house whose front wall is on lot row <paramref name="frontRow"/>. Returns null if this roll could not make
    /// a valid house (the caller retries with a new fork of the generator).
    /// </summary>
    public static Plan? Build(Rng rng, int lotWidth, int lotDepth, int frontRow, float lockedChance, IReadOnlyList<Material> materials)
    {
        var plan = new Plan
        {
            LotWidth = lotWidth,
            LotDepth = lotDepth,
            Material = materials[rng.Range(0, materials.Count)],
            RoofColor = rng.Range(0, 4),
            RoomOf = new int[lotWidth * lotDepth],
            North = new Edge[(lotWidth + 1) * (lotDepth + 1)],
            West = new Edge[(lotWidth + 1) * (lotDepth + 1)],
        };
        Array.Fill(plan.RoomOf, -1);

        // ---- Footprint: main block and wings ----
        int available = lotWidth - 4; // 2 tiles of yard on each side
        bool garage = rng.Chance(0.55f);
        // Sizes in tiles are about 15% up on the first planner, so rooms leave the indoor camera space behind the raccoon.
        int garageWidth = rng.Between(6, 7);
        bool sideRoom = rng.Chance(0.35f);
        int sideWidth = rng.Between(5, 6);
        var sideType = rng.Chance(0.6f) ? RoomType.Bedroom : RoomType.Storage;
        bool backWing = rng.Chance(0.5f);
        int backWidth = rng.Between(5, 7), backDepth = rng.Between(5, 6);
        var backType = rng.Chance(0.5f) ? RoomType.Bedroom : RoomType.Storage;
        int mainWidth = rng.Between(9, 13);
        int mainDepth = rng.Between(8, 10);
        bool garageLeft = rng.Chance(0.5f);

        while (mainWidth + (garage ? garageWidth : 0) + (sideRoom ? sideWidth : 0) > available)
        {
            if (mainWidth > 9) mainWidth--;
            else if (sideRoom) sideRoom = false;
            else if (garage) garage = false;
            else break;
        }
        if (mainWidth > available) return Fail("lot too narrow");

        int total = mainWidth + (garage ? garageWidth : 0) + (sideRoom ? sideWidth : 0);
        int x = 2 + rng.Between(0, available - total);
        int mainZ1 = frontRow, mainZ0 = frontRow - mainDepth + 1;

        TileRect? garageRect = null, sideRect = null;
        TileRect MakeGarage(int gx) => new(gx, mainZ1 - Math.Min(rng.Between(7, 8), mainDepth) + 1, gx + garageWidth - 1, mainZ1);
        // Side rooms line up with the back of the main block and stop short of its front: an L shape.
        TileRect MakeSide(int sx) => new(sx, mainZ0, sx + sideWidth - 1, mainZ0 + rng.Between(4, mainDepth - 3) - 1);

        // Left wing, main block, right wing. With both side wings, they go on opposite sides.
        bool sideLeft = garage ? !garageLeft : rng.Chance(0.5f);
        int cursor = x;
        if (garage && garageLeft) { garageRect = MakeGarage(cursor); cursor += garageWidth; }
        if (sideRoom && sideLeft) { sideRect = MakeSide(cursor); cursor += sideWidth; }
        var main = new TileRect(cursor, mainZ0, cursor + mainWidth - 1, mainZ1);
        cursor += mainWidth;
        if (garage && !garageLeft) { garageRect = MakeGarage(cursor); cursor += garageWidth; }
        if (sideRoom && !sideLeft) sideRect = MakeSide(cursor);

        TileRect? backRect = null;
        if (backWing)
        {
            backWidth = Math.Min(backWidth, mainWidth - 2);
            int bx = main.X0 + rng.Between(0, mainWidth - backWidth);
            var r = new TileRect(bx, mainZ0 - backDepth, bx + backWidth - 1, mainZ0 - 1);
            if (r.Z0 >= 6) backRect = r; // keep a backyard behind it
        }

        plan.Wings.Add(main);

        // ---- Rooms of the main block ----
        int frontDepth = rng.Between(4, mainDepth - 4);
        int frontZ0 = mainZ1 - frontDepth + 1;
        int backZ1 = frontZ0 - 1;

        int kitchenWidth = mainWidth >= 11 ? rng.Between(4, 6) : rng.Between(4, 5);
        bool kitchenLeft = rng.Chance(0.5f);
        if (kitchenLeft)
        {
            plan.Rooms.Add(new Room(RoomType.Kitchen, new TileRect(main.X0, frontZ0, main.X0 + kitchenWidth - 1, mainZ1)));
            plan.Rooms.Add(new Room(RoomType.Living, new TileRect(main.X0 + kitchenWidth, frontZ0, main.X1, mainZ1)));
        }
        else
        {
            plan.Rooms.Add(new Room(RoomType.Living, new TileRect(main.X0, frontZ0, main.X1 - kitchenWidth, mainZ1)));
            plan.Rooms.Add(new Room(RoomType.Kitchen, new TileRect(main.X1 - kitchenWidth + 1, frontZ0, main.X1, mainZ1)));
        }

        // Back row: a bathroom and one or two bedrooms, in random order.
        int bathWidth = 4;
        int rest = mainWidth - bathWidth;
        var segments = new List<(RoomType Type, int Width)> { (RoomType.Bathroom, bathWidth) };
        if (rest >= 8 && rng.Chance(0.5f))
        {
            int a = rng.Between(4, rest - 4);
            segments.Add((RoomType.Bedroom, a));
            segments.Add((RoomType.Bedroom, rest - a));
        }
        else segments.Add((RoomType.Bedroom, rest));
        rng.Shuffle(segments);
        int sx0 = main.X0;
        foreach (var (type, width) in segments)
        {
            plan.Rooms.Add(new Room(type, new TileRect(sx0, mainZ0, sx0 + width - 1, backZ1)));
            sx0 += width;
        }

        if (garageRect is { } g) { plan.Wings.Add(g); plan.Rooms.Add(new Room(RoomType.Garage, g)); }
        if (sideRect is { } s) { plan.Wings.Add(s); plan.Rooms.Add(new Room(sideType, s)); }
        if (backRect is { } b) { plan.Wings.Add(b); plan.Rooms.Add(new Room(backType, b)); }

        for (int i = 0; i < plan.Rooms.Count; i++)
        {
            var r = plan.Rooms[i].Rect;
            if (r.X0 < 1 || r.X1 > lotWidth - 2 || r.Z0 < 2 || r.Z1 >= lotDepth - 1) return Fail("room outside the lot");
            for (int z = r.Z0; z <= r.Z1; z++)
            for (int xx = r.X0; xx <= r.X1; xx++)
            {
                if (plan.RoomOf[z * lotWidth + xx] >= 0) return Fail("rooms overlap");
                plan.RoomOf[z * lotWidth + xx] = i;
            }
        }

        // ---- Walls on every edge between different rooms or between a room and outside ----
        for (int z = 0; z < lotDepth; z++)
        for (int xx = 0; xx < lotWidth; xx++)
        {
            int room = plan.Room(xx, z);
            if (room < 0) continue;
            foreach (var (dx, dz) in Steps)
                if (plan.Room(xx + dx, z + dz) != room)
                    plan.SetBetween(xx, z, dx, dz, Edge.Wall);
        }

        // ---- Doorways: spanning tree from the living room ----
        int living = plan.Rooms.FindIndex(r => r.Type == RoomType.Living);
        var shared = SharedEdges(plan);
        var connected = new bool[plan.Rooms.Count];
        var linked = new HashSet<(int, int)>();
        var queue = new Queue<int>();
        connected[living] = true;
        queue.Enqueue(living);
        while (queue.Count > 0)
        {
            int from = queue.Dequeue();
            for (int to = 0; to < plan.Rooms.Count; to++)
            {
                if (connected[to] || !shared.TryGetValue(Key(from, to), out var edges)) continue;
                AddDoorway(plan, rng, edges);
                linked.Add(Key(from, to));
                connected[to] = true;
                queue.Enqueue(to);
            }
        }
        if (connected.Any(c => !c)) return Fail("room not connected");

        // Sometimes one extra doorway, so there is a loop to sneak around (never into the bathroom).
        if (rng.Chance(0.4f))
        {
            var loops = shared.Keys.Where(k => !linked.Contains(k)
                && plan.Rooms[k.Item1].Type != RoomType.Bathroom && plan.Rooms[k.Item2].Type != RoomType.Bathroom).ToList();
            if (loops.Count > 0) AddDoorway(plan, rng, shared[loops[rng.Range(0, loops.Count)]]);
        }

        // ---- Front door in the living room's front wall ----
        var livingRect = plan.Rooms[living].Rect;
        int doorLo = livingRect.Width >= 3 ? livingRect.X0 + 1 : livingRect.X0;
        int doorHi = livingRect.Width >= 3 ? livingRect.X1 - 1 : livingRect.X1;
        int doorX = rng.Between(doorLo, doorHi);
        plan.FrontDoorInside = new Point(doorX, mainZ1);
        plan.FrontDoorOutside = new Point(doorX, mainZ1 + 1);

        // ---- Back door: any back wall tile that is not the bathroom or garage ----
        var backCandidates = new List<Point>();
        for (int z = 0; z < lotDepth; z++)
        for (int xx = 0; xx < lotWidth; xx++)
        {
            int room = plan.Room(xx, z);
            if (room < 0 || plan.Inside(xx, z - 1) || z - 1 < 3) continue;
            if (plan.Rooms[room].Type is RoomType.Bathroom or RoomType.Garage) continue;
            var rr = plan.Rooms[room].Rect;
            if (rr.Width >= 3 && (xx == rr.X0 || xx == rr.X1)) continue; // not right in a corner
            backCandidates.Add(new Point(xx, z));
        }
        if (backCandidates.Count == 0) return Fail("no place for a back door");
        var back = backCandidates[rng.Range(0, backCandidates.Count)];
        plan.BackDoorInside = back;
        plan.BackDoorOutside = new Point(back.X, back.Y - 1);

        bool frontLocked = rng.Chance(lockedChance);
        bool backLocked = rng.Chance(lockedChance);
        if (frontLocked && backLocked) backLocked = false; // always at least one way in
        plan.SetN(doorX, mainZ1 + 1, frontLocked ? Edge.LockedDoor : Edge.Door);
        plan.SetN(back.X, back.Y, backLocked ? Edge.LockedDoor : Edge.Door);

        // ---- Garage door across the garage front, driveway down to the street ----
        if (garageRect is { } gr)
        {
            for (int xx = gr.X0; xx <= gr.X1; xx++) plan.SetN(xx, gr.Z1 + 1, Edge.GarageDoor);
            plan.Driveway = new TileRect(gr.X0, gr.Z1 + 1, gr.X1, lotDepth - 1);
        }

        if (!AllReachable(plan, new HashSet<Point>())) return Fail("room not reachable");
        Furnish(plan, rng);
        return plan;
    }

    /// <summary>Why the last <see cref="Build"/> returned null (for tests and debugging).</summary>
    [ThreadStatic] public static string? LastFailure;
    private static Plan? Fail(string why) { LastFailure = why; return null; }

    private static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);

    /// <summary>For each pair of touching rooms, the tile edges they share (as tile + step from the lower-index room).</summary>
    private static Dictionary<(int, int), List<(int X, int Z, int Dx, int Dz)>> SharedEdges(Plan plan)
    {
        var result = new Dictionary<(int, int), List<(int, int, int, int)>>();
        for (int z = 0; z < plan.LotDepth; z++)
        for (int x = 0; x < plan.LotWidth; x++)
        {
            int a = plan.Room(x, z);
            if (a < 0) continue;
            foreach (var (dx, dz) in new[] { (1, 0), (0, 1) }) // each edge once
            {
                int b = plan.Room(x + dx, z + dz);
                if (b < 0 || b == a) continue;
                var key = Key(a, b);
                if (!result.TryGetValue(key, out var list)) result[key] = list = new();
                list.Add((x, z, dx, dz));
            }
        }
        return result;
    }

    private static void AddDoorway(Plan plan, Rng rng, List<(int X, int Z, int Dx, int Dz)> edges)
    {
        // Edges are scanned in order, so the first and last are at the ends of the shared wall: avoid corners when possible.
        int lo = edges.Count > 2 ? 1 : 0, hi = edges.Count > 2 ? edges.Count - 1 : edges.Count;
        var e = edges[rng.Range(lo, hi)];
        plan.SetBetween(e.X, e.Z, e.Dx, e.Dz, Edge.Doorway);
    }

    /// <summary>Flood fill from the front door over free house tiles: true if every free tile is reached.</summary>
    private static bool AllReachable(Plan plan, HashSet<Point> blocked)
    {
        var start = plan.FrontDoorInside;
        int free = 0;
        for (int i = 0; i < plan.RoomOf.Length; i++)
            if (plan.RoomOf[i] >= 0 && !blocked.Contains(new Point(i % plan.LotWidth, i / plan.LotWidth))) free++;
        if (blocked.Contains(start)) return false;

        var seen = new HashSet<Point> { start };
        var stack = new Stack<Point>();
        stack.Push(start);
        while (stack.Count > 0)
        {
            var p = stack.Pop();
            foreach (var (dx, dz) in Steps)
            {
                var n = new Point(p.X + dx, p.Y + dz);
                if (!plan.Inside(n.X, n.Y) || blocked.Contains(n) || seen.Contains(n)) continue;
                if (Chunk.Blocks(plan.Between(p.X, p.Y, dx, dz))) continue;
                seen.Add(n);
                stack.Push(n);
            }
        }
        return seen.Count == free;
    }

    // ---- Furniture --------------------------------------------------------------------------------

    private static void Furnish(Plan plan, Rng rng)
    {
        // Tiles next to any door or doorway stay clear.
        var reserved = new HashSet<Point> { plan.FrontDoorInside, plan.BackDoorInside };
        for (int z = 0; z < plan.LotDepth; z++)
        for (int x = 0; x < plan.LotWidth; x++)
        {
            if (!plan.Inside(x, z)) continue;
            foreach (var (dx, dz) in Steps)
                if (plan.Between(x, z, dx, dz) is Edge.Doorway or Edge.Door or Edge.LockedDoor)
                    reserved.Add(new Point(x, z));
        }

        var blocked = new HashSet<Point>();
        for (int i = 0; i < plan.Rooms.Count; i++)
        {
            var room = plan.Rooms[i];
            var items = new List<(FurnitureKind Kind, int A, int B)>();
            switch (room.Type)
            {
                case RoomType.Living:
                    items.Add((FurnitureKind.Sofa, 2, 1));
                    if (rng.Chance(0.6f)) items.Add((FurnitureKind.Table, 1, 1));
                    break;
                case RoomType.Kitchen:
                    items.Add((FurnitureKind.Counter, Math.Min(3, Math.Max(room.Rect.Width, room.Rect.Depth) - 1), 1));
                    items.Add((FurnitureKind.Fridge, 1, 1));
                    if (rng.Chance(0.4f)) items.Add((FurnitureKind.Table, 1, 1));
                    break;
                case RoomType.Bathroom:
                    if (rng.Chance(0.6f)) items.Add((FurnitureKind.Tub, 2, 1));
                    items.Add((FurnitureKind.Toilet, 1, 1));
                    break;
                case RoomType.Bedroom:
                    items.Add((FurnitureKind.Bed, 2, 1));
                    if (rng.Chance(0.6f)) items.Add((FurnitureKind.Wardrobe, 1, 1));
                    break;
                case RoomType.Garage:
                    if (room.Rect.Width >= 4 && room.Rect.Depth >= 5) items.Add((FurnitureKind.Car, 3, 2));
                    if (rng.Chance(0.5f)) items.Add((FurnitureKind.Workbench, 1, 1));
                    if (rng.Chance(0.5f)) items.Add((FurnitureKind.Boxes, 1, 1));
                    break;
                case RoomType.Storage:
                    items.Add((FurnitureKind.Shelf, 2, 1));
                    items.Add((FurnitureKind.Boxes, 1, 1));
                    if (rng.Chance(0.5f)) items.Add((FurnitureKind.Boxes, 1, 1));
                    break;
            }
            foreach (var item in items)
                TryPlace(plan, rng, room.Rect, item.Kind, item.A, item.B, reserved, blocked);
        }
    }

    /// <summary>Puts a piece of <paramref name="a"/>×<paramref name="b"/> tiles (either way round) against a wall of the room, if it fits.</summary>
    private static void TryPlace(Plan plan, Rng rng, TileRect room, FurnitureKind kind, int a, int b, HashSet<Point> reserved, HashSet<Point> blocked)
    {
        var candidates = new List<TileRect>();
        foreach (var (w, d) in a == b ? new[] { (a, b) } : new[] { (a, b), (b, a) })
        {
            // A car is parked nose to the garage door (long side along z).
            if (kind == FurnitureKind.Car && w > d) continue;
            for (int z = room.Z0; z + d - 1 <= room.Z1; z++)
            for (int x = room.X0; x + w - 1 <= room.X1; x++)
            {
                var r = new TileRect(x, z, x + w - 1, z + d - 1);
                bool againstWall = r.X0 == room.X0 || r.X1 == room.X1 || r.Z0 == room.Z0 || r.Z1 == room.Z1;
                if (kind == FurnitureKind.Car) againstWall = r.Z1 == room.Z1; // in the garage, at the door
                if (againstWall) candidates.Add(r);
            }
        }
        rng.Shuffle(candidates);
        foreach (var r in candidates.Take(30))
        {
            var tiles = new List<Point>();
            for (int z = r.Z0; z <= r.Z1; z++)
            for (int x = r.X0; x <= r.X1; x++)
                tiles.Add(new Point(x, z));
            if (tiles.Any(t => reserved.Contains(t) || blocked.Contains(t))) continue;
            foreach (var t in tiles) blocked.Add(t);
            if (AllReachable(plan, blocked))
            {
                plan.Furniture.Add((kind, r));
                return;
            }
            foreach (var t in tiles) blocked.Remove(t);
        }
    }
}

using Microsoft.Xna.Framework;
using Raccoon.Meta;

namespace Raccoon.World;

/// <summary>
/// Builds a level from its <see cref="LevelInfo"/> (docs/LEVEL_GENERATION.md). Same level number, same map, on every device:
/// all randomness comes from <see cref="Rng"/> forks of the level seed, generation works on integer tiles only, and nothing
/// iterates an unordered collection while rolling.
/// <para>
/// Suburbs layout: one street running west–east, a row of lots on each side. Lots on the north side face south, lots on the
/// south side are the same thing mirrored to face north. Each lot gets a generated house (see <see cref="HousePlanner"/>)
/// and a front and back yard. The den entrance (storm drain) is at the west end of the street.
/// </para>
/// </summary>
public static class LevelGenerator
{
    // Lots grew 15% with the houses on them.
    public const int LotDepth = 31;
    public const int FrontYard = 6;
    public const int MinLotWidth = 18, MaxLotWidth = 23;
    private const int Margin = 2; // grass strip at the west and east ends of the street
    /// <summary>Share of houses with a (cosmetic) second storey on the main wing.</summary>
    private const float UpperFloorChance = 0.35f;
    /// <summary>How often each <see cref="FenceStyle"/> is picked for a lot (Wood, MetalBars, Brick, ChainLink).</summary>
    private static readonly float[] FenceWeights = { 0.4f, 0.2f, 0.2f, 0.2f };

    // Street rows between the two lot rows: sidewalk ×2, road ×4 (center line on the third), sidewalk ×2.
    private static readonly Ground[] StreetRows =
        { Ground.Sidewalk, Ground.Sidewalk, Ground.Road, Ground.Road, Ground.RoadLine, Ground.Road, Ground.Sidewalk, Ground.Sidewalk };

    private static readonly (int Dx, int Dz)[] Steps = { (0, -1), (1, 0), (0, 1), (-1, 0) };

    public static Chunk Generate(LevelInfo level)
    {
        var root = new Rng(level.Seed);
        // Should a roll ever give an unusable map, try again with the next attempt's fork: still the same result every time.
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var chunk = TryGenerate(level, root.Fork("attempt", attempt));
            if (Validate(chunk) is null) return chunk;
        }
        throw new InvalidOperationException($"Could not generate a valid map for {level}.");
    }

    private static Chunk TryGenerate(LevelInfo level, Rng rng)
    {
        var materials = level.Chapter.Materials.Select(ParseMaterial).ToList();
        float locked = level.Chapter.LockedDoorChance.At(level.ChapterProgress);
        int lotsPerSide = Math.Max(1, (int)MathF.Round(level.Chapter.LotsPerSide.At(level.ChapterProgress)) + level.RemixTier);

        // ---- Blocks: cross streets split the main street into blocks of lots ----
        // Every level has at least one intersection; long streets get two. Each block is rolled like a short street:
        // north lot widths freely, south ones to the same length, so the cross streets line up on both sides.
        var layout = rng.Fork("lots");
        int crossings = lotsPerSide >= 6 ? 2 : lotsPerSide >= 2 ? 1 : 0;
        var blockLots = new int[crossings + 1];
        for (int i = 0; i < blockLots.Length; i++) blockLots[i] = 1;
        for (int left = lotsPerSide - blockLots.Length; left > 0; left--) blockLots[layout.Range(0, blockLots.Length)]++;

        // A length can be split into k lots if k × min ≤ length ≤ k × max for some k (19..27 can't, for example).
        static bool Splittable(int r)
        {
            for (int k = 0; k * MinLotWidth <= r; k++)
                if (r <= k * MaxLotWidth) return true;
            return false;
        }
        var blocks = new List<(List<int> North, List<int> South)>();
        foreach (int count in blockLots)
        {
            var north = new List<int>();
            for (int i = 0; i < count; i++) north.Add(layout.Between(MinLotWidth, MaxLotWidth));
            var south = new List<int>();
            int remaining = north.Sum();
            while (remaining > 0)
            {
                var fits = Enumerable.Range(MinLotWidth, MaxLotWidth - MinLotWidth + 1)
                    .Where(w => w <= remaining && Splittable(remaining - w)).ToList();
                int w = fits[layout.Range(0, fits.Count)];
                south.Add(w);
                remaining -= w;
            }
            blocks.Add((north, south));
        }

        int width = Margin + blocks.Sum(b => b.North.Sum()) + crossings * StreetRows.Length + Margin;
        int streetZ = LotDepth;
        int southZ = LotDepth + StreetRows.Length;
        int height = southZ + LotDepth;
        var chunk = new Chunk($"level{level.Number}", width, height);

        // ---- Streets ----
        for (int i = 0; i < StreetRows.Length; i++)
            for (int x = 0; x < width; x++)
                chunk.SetGround(x, streetZ + i, StreetRows[i]);
        var blockX = new List<int>();
        int bx = Margin;
        for (int b = 0; b < blocks.Count; b++)
        {
            blockX.Add(bx);
            bx += blocks[b].North.Sum();
            if (b < crossings)
            {
                BuildCrossStreet(chunk, bx, streetZ);
                bx += StreetRows.Length;
            }
        }
        // Den entrance against the north curb at the west end, raccoon spawns on the sidewalk next to it.
        chunk.SetDecoration(0, streetZ + 2, Decoration.StormDrain);
        chunk.AddObject(new ChunkObject("den", 0, streetZ + 2));
        chunk.AddObject(new ChunkObject("spawn", 1, streetZ + 1));

        // ---- Lots ----
        // Locked-up houses (every outer door locked, needs lockpicks): rolled per lot, at most a quarter of the houses.
        float lockedHouse = level.Chapter.LockedHouseChance.At(level.ChapterProgress);
        var lockRoll = rng.Fork("locked-up");
        int lots = blocks.Sum(b => b.North.Count + b.South.Count), lockedLeft = lots / 4;
        var lockedUp = new bool[lots];
        for (int i = 0; i < lots && lockedLeft > 0; i++)
            if (lockRoll.Chance(lockedHouse)) { lockedUp[i] = true; lockedLeft--; }

        // Two-storey houses (cosmetic upper floor on the main wing), rolled on their own fork so layouts don't change.
        var storeyRoll = rng.Fork("storeys");
        var upperFloor = new bool[lots];
        for (int i = 0; i < lots; i++) upperFloor[i] = storeyRoll.Chance(UpperFloorChance);

        // Fence style per lot (wood, metal bars, brick, chain-link), on its own fork too.
        var fenceRoll = rng.Fork("fences");
        var fences = new FenceStyle[lots];
        for (int i = 0; i < lots; i++) fences[i] = (FenceStyle)fenceRoll.PickWeighted(FenceWeights);

        int houseId = 0;
        int lotIndex = 0;
        for (int b = 0; b < blocks.Count; b++)
        foreach (var (widths, oz, mirror) in new[] { (blocks[b].North, 0, false), (blocks[b].South, southZ, true) })
        {
            int ox = blockX[b];
            foreach (int w in widths)
            {
                var frame = new LotFrame(ox, oz, w, mirror);
                BuildLot(chunk, frame, rng.Fork("lot", lotIndex), ++houseId, locked, lockedUp[lotIndex], upperFloor[lotIndex], fences[lotIndex], materials);
                ox += w;
                lotIndex++;
            }
            // Fence along the east side of the block's last lot, in that lot's style.
            var last = new LotFrame(ox, oz, 1, mirror);
            var lastStyle = fences[lotIndex - 1];
            for (int z = 1; z < LotDepth - FrontYard - 1; z++)
                last.Set(chunk, 0, z, (c, x, zz) => c.SetFence(x, zz, lastStyle));
        }

        // Fuse boxes on some back walls, once the yards are done (own fork: the layout above doesn't change).
        FuseBoxPlacer.Place(chunk, rng.Fork("fuse-boxes"));
        return chunk;
    }

    /// <summary>
    /// A north-south street across the whole map with its west sidewalk at column <paramref name="x0"/>: same profile as the
    /// main street, a plain road where the two cross, and crosswalks where each street's sidewalks meet the other's road.
    /// </summary>
    private static void BuildCrossStreet(Chunk chunk, int x0, int streetZ)
    {
        int n = StreetRows.Length;
        for (int z = 0; z < chunk.Height; z++)
        for (int i = 0; i < n; i++)
        {
            int x = x0 + i;
            var column = StreetRows[i] == Ground.RoadLine ? Ground.RoadLineNS : StreetRows[i];
            bool inMain = z >= streetZ && z < streetZ + n;
            if (!inMain) { chunk.SetGround(x, z, column); continue; }
            var row = StreetRows[z - streetZ];
            bool rowRoad = Chunk.IsRoad(row), columnRoad = Chunk.IsRoad(column);
            chunk.SetGround(x, z, (rowRoad, columnRoad) switch
            {
                (false, false) => Ground.Sidewalk,
                (false, true) => Ground.CrosswalkNS,  // main street's sidewalk crossing the cross street
                (true, false) => Ground.CrosswalkEW,  // cross street's sidewalk crossing the main street
                _ => Ground.Road,                     // the middle of the intersection
            });
        }
    }

    private static Material ParseMaterial(string name) => name switch
    {
        "planks" => Material.Planks,
        "brick" => Material.Brick,
        "concrete" => Material.Concrete,
        "stucco" => Material.Stucco,
        _ => throw new FormatException($"Unknown house material '{name}'."),
    };

    /// <summary>Maps a lot's own coordinates (front at the bottom) to the map, mirrored for lots on the south side of the street.</summary>
    private readonly record struct LotFrame(int Ox, int Oz, int Width, bool Mirror)
    {
        public Point Tile(int x, int z) => new(Ox + x, Mirror ? Oz + LotDepth - 1 - z : Oz + z);
        public TileRect Rect(TileRect r)
        {
            var a = Tile(r.X0, r.Z0);
            var b = Tile(r.X1, r.Z1);
            return new TileRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }
        public void Set(Chunk c, int x, int z, Action<Chunk, int, int> set)
        {
            var p = Tile(x, z);
            set(c, p.X, p.Y);
        }
        /// <summary>Lot edge on the north side of lot tile (x, z): the south side of the map tile when mirrored.</summary>
        public void SetNorthEdge(Chunk c, int x, int z, Edge e)
        {
            if (e == Edge.None) return;
            var p = Tile(x, z);
            if (Mirror) c.SetNorthEdge(p.X, p.Y + 1, e); else c.SetNorthEdge(p.X, p.Y, e);
        }
        public void SetWestEdge(Chunk c, int x, int z, Edge e)
        {
            if (e == Edge.None) return;
            var p = Tile(x, z);
            c.SetWestEdge(p.X, p.Y, e);
        }
    }

    private static void BuildLot(Chunk chunk, LotFrame f, Rng rng, int houseId, float locked, bool lockedUp, bool upperFloor, FenceStyle fence, IReadOnlyList<Material> materials)
    {
        int frontRow = LotDepth - 1 - FrontYard;
        HousePlanner.Plan? plan = null;
        for (int attempt = 0; plan == null && attempt < 12; attempt++)
            plan = HousePlanner.Build(rng.Fork("house", attempt), f.Width, LotDepth, frontRow, locked, materials);
        if (plan == null) throw new InvalidOperationException($"No house fits lot {f}.");
        if (lockedUp)
        {
            plan.SetN(plan.FrontDoorOutside.X, plan.FrontDoorOutside.Y, Edge.LockedDoor);
            plan.SetN(plan.BackDoorInside.X, plan.BackDoorInside.Y, Edge.LockedDoor);
        }

        // ---- House: floors, room map, walls and doors ----
        for (int z = 0; z < LotDepth; z++)
        for (int x = 0; x < f.Width; x++)
        {
            int room = plan.Room(x, z);
            if (room < 0) continue;
            f.Set(chunk, x, z, (c, xx, zz) => { c.SetGround(xx, zz, Ground.Floor); c.SetHouse(xx, zz, houseId, plan.Rooms[room].Type); });
        }
        for (int z = 0; z <= LotDepth; z++)
        for (int x = 0; x <= f.Width; x++)
        {
            f.SetNorthEdge(chunk, x, z, plan.N(x, z));
            f.SetWestEdge(chunk, x, z, plan.W(x, z));
        }
        foreach (var (kind, rect) in plan.Furniture)
        {
            var r = f.Rect(rect);
            chunk.AddFurniture(new Furniture(kind, r, houseId));
            for (int z = r.Z0; z <= r.Z1; z++)
            for (int x = r.X0; x <= r.X1; x++)
                chunk.SetWall(x, z, Wall.Furniture);
        }
        var frontInside = f.Tile(plan.FrontDoorInside.X, plan.FrontDoorInside.Y);
        chunk.AddHouse(new House
        {
            Id = houseId,
            Material = plan.Material,
            RoofColor = plan.RoofColor,
            Rooms = plan.Rooms.Select(r => r with { Rect = f.Rect(r.Rect) }).ToList(),
            Wings = plan.Wings.Select(f.Rect).ToList(),
            FrontDoor = frontInside,
            LockedUp = lockedUp,
            UpperFloor = upperFloor,
        });

        // ---- Yard ----
        var bounds = plan.Bounds;
        var keepClear = new HashSet<Point>(); // lot tiles: paths, doorsteps
        void Clear(int x, int z) => keepClear.Add(new Point(x, z));

        // Hedge along the back of the lot (the map edge), fence along the west side up to the front of the house.
        for (int x = 0; x < f.Width; x++) f.Set(chunk, x, 0, (c, xx, zz) => c.SetWall(xx, zz, Wall.Hedge));
        for (int z = 1; z < LotDepth - FrontYard - 1; z++) f.Set(chunk, 0, z, (c, xx, zz) => c.SetFence(xx, zz, fence));

        // Front path from the door to the sidewalk; driveway from the garage.
        for (int z = plan.FrontDoorOutside.Y; z < LotDepth; z++)
        {
            Clear(plan.FrontDoorOutside.X, z);
            f.Set(chunk, plan.FrontDoorOutside.X, z, (c, xx, zz) => c.SetGround(xx, zz, Ground.Path));
        }
        if (plan.Driveway is { } d)
            for (int z = d.Z0; z <= d.Z1; z++)
            for (int x = d.X0; x <= d.X1; x++)
            {
                Clear(x, z);
                f.Set(chunk, x, z, (c, xx, zz) => c.SetGround(xx, zz, Ground.Driveway));
            }

        // Back door: a small deck, or a stepping-stone path.
        var bd = plan.BackDoorOutside;
        Clear(bd.X, bd.Y);
        if (rng.Chance(0.5f))
        {
            for (int z = bd.Y - 1; z <= bd.Y; z++)
            for (int x = bd.X - 1; x <= bd.X + 1; x++)
                if (x > 0 && x < f.Width && z > 0 && !plan.Inside(x, z))
                {
                    Clear(x, z);
                    f.Set(chunk, x, z, (c, xx, zz) => c.SetGround(xx, zz, Ground.Deck));
                }
        }
        else
        {
            for (int z = bd.Y; z >= Math.Max(1, bd.Y - 2); z--)
            {
                Clear(bd.X, z);
                f.Set(chunk, bd.X, z, (c, xx, zz) => c.SetGround(xx, zz, Ground.Path));
            }
        }

        bool Free(int x, int z, int clearance)
        {
            if (x < 1 || x >= f.Width || z < 1 || z >= LotDepth) return false;
            if (keepClear.Contains(new Point(x, z))) return false;
            var p = f.Tile(x, z);
            if (chunk.WallAt(p.X, p.Y) != Wall.None || chunk.DecorationAt(p.X, p.Y) != Decoration.None) return false;
            if (chunk.GroundAt(p.X, p.Y) is not (Ground.Grass or Ground.Dirt)) return false;
            return x < bounds.X0 - clearance || x > bounds.X1 + clearance || z < bounds.Z0 - clearance || z > bounds.Z1 + clearance;
        }

        // Trees: a few in the back yard, sometimes one in the front yard. Crowns need room, so keep them off the house.
        int trees = rng.Between(1, 3);
        for (int i = 0, tries = 0; i < trees && tries < 40; tries++)
        {
            int x = rng.Between(1, f.Width - 2), z = rng.Between(2, bounds.Z0 - 2);
            if (!Free(x, z, 2) || !Free(x + 1, z, 0) || !Free(x - 1, z, 0)) continue;
            f.Set(chunk, x, z, (c, xx, zz) => c.SetWall(xx, zz, Wall.Tree));
            i++;
        }
        if (rng.Chance(0.4f))
        {
            int x = rng.Chance(0.5f) ? rng.Between(1, 2) : rng.Between(f.Width - 2, f.Width - 1);
            int z = rng.Between(frontRow + 2, LotDepth - 2);
            if (Free(x, z, 1)) f.Set(chunk, x, z, (c, xx, zz) => c.SetWall(xx, zz, Wall.Tree));
        }

        // Bushes along the front of the house (good hiding spots), a few more around the yards.
        for (int x = bounds.X0; x <= bounds.X1; x++)
            if (rng.Chance(0.35f) && !plan.Inside(x, frontRow + 1) && plan.Inside(x, frontRow) && Free(x, frontRow + 1, -1))
                f.Set(chunk, x, frontRow + 1, (c, xx, zz) => c.SetDecoration(xx, zz, Decoration.Bush));
        int bushes = rng.Between(2, 5);
        for (int i = 0, tries = 0; i < bushes && tries < 40; tries++)
        {
            int x = rng.Between(1, f.Width - 1), z = rng.Between(1, LotDepth - 2);
            if (!Free(x, z, 0)) continue;
            f.Set(chunk, x, z, (c, xx, zz) => c.SetDecoration(xx, zz, Decoration.Bush));
            i++;
        }

        // A flower bed on dirt, in the front yard or along the back.
        if (rng.Chance(0.7f))
        {
            int w = rng.Between(2, 4), h = rng.Between(1, 2);
            bool front = rng.Chance(0.5f);
            int x0 = rng.Between(1, f.Width - w - 1);
            int z0 = front ? rng.Between(frontRow + 2, LotDepth - 1 - h) : rng.Between(1, Math.Max(1, bounds.Z0 - 2 - h));
            bool ok = true;
            for (int z = z0; z < z0 + h; z++)
            for (int x = x0; x < x0 + w; x++)
                ok &= Free(x, z, 0);
            if (ok)
                for (int z = z0; z < z0 + h; z++)
                for (int x = x0; x < x0 + w; x++)
                    f.Set(chunk, x, z, (c, xx, zz) => { c.SetGround(xx, zz, Ground.Dirt); c.SetDecoration(xx, zz, Decoration.Flowers); });
        }
    }

    // ---- Validation ---------------------------------------------------------------------------------

    /// <summary>
    /// Flood fill from the spawn: the den and every free tile of every house must be reachable
    /// (through an unlocked door). Returns null when the map is fine, or what is wrong.
    /// </summary>
    public static string? Validate(Chunk chunk)
    {
        var spawn = chunk.FindObject("spawn");
        var den = chunk.FindObject("den");
        if (spawn is null || den is null) return "Missing spawn or den.";
        var reached = Reachable(chunk, (int)spawn.Value.X, (int)spawn.Value.Y);
        var picked = Reachable(chunk, (int)spawn.Value.X, (int)spawn.Value.Y, lockpick: true);
        if (!reached[(int)den.Value.Y * chunk.Width + (int)den.Value.X]) return "Den not reachable.";
        for (int z = 0; z < chunk.Height; z++)
        for (int x = 0; x < chunk.Width; x++)
        {
            int id = chunk.HouseAt(x, z);
            if (id == 0 || chunk.IsSolid(x, z)) continue;
            // Open houses must be reachable as they are; locked-up ones once the raccoon can pick locks.
            bool lockedUp = chunk.GetHouse(id)!.LockedUp;
            if (!(lockedUp ? picked : reached)[z * chunk.Width + x])
                return $"House {id} tile ({x}, {z}) not reachable{(lockedUp ? " even with lockpicks" : "")}.";
        }
        return null;
    }

    /// <summary>Tiles reachable on foot from (x, z), respecting walls, closed doors and solid tiles. With <paramref name="lockpick"/>, locked doors open.</summary>
    public static bool[] Reachable(Chunk chunk, int x, int z, bool lockpick = false)
    {
        var seen = new bool[chunk.Width * chunk.Height];
        var stack = new Stack<Point>();
        seen[z * chunk.Width + x] = true;
        stack.Push(new Point(x, z));
        while (stack.Count > 0)
        {
            var p = stack.Pop();
            foreach (var (dx, dz) in Steps)
            {
                int nx = p.X + dx, nz = p.Y + dz;
                if (!chunk.CanStep(p.X, p.Y, dx, dz, lockpick) || seen[nz * chunk.Width + nx]) continue;
                seen[nz * chunk.Width + nx] = true;
                stack.Push(new Point(nx, nz));
            }
        }
        return seen;
    }
}

using Microsoft.Xna.Framework;

namespace Raccoon.World;

/// <summary>What a tile's ground is made of. Purely visual (and sets the walking height).</summary>
public enum Ground : byte
{
    Grass, Path, Dirt, Deck, Sidewalk, Road,
    /// <summary>Road with the dashed center line on the tile's north edge (east-west street).</summary>
    RoadLine,
    Floor, Driveway,
    /// <summary>Road with the dashed center line on the tile's west edge (north-south cross street).</summary>
    RoadLineNS,
    /// <summary>Crosswalk on a north-south road (zebra stripes run north-south, along the traffic).</summary>
    CrosswalkNS,
    /// <summary>Crosswalk on an east-west road.</summary>
    CrosswalkEW,
}

/// <summary>Solid things that fill (part of) a tile.</summary>
public enum Wall : byte { None, Hedge, Fence, Tree, Furniture }

/// <summary>
/// What a <see cref="Wall.Fence"/> tile is built from. All have the same footprint (a post plus rails toward neighboring
/// fences, see <see cref="Chunk.FenceBoxes"/>); they differ in looks, and only the brick wall hides what is behind it.
/// </summary>
public enum FenceStyle : byte
{
    /// <summary>Wooden boards on two rails.</summary>
    Wood,
    /// <summary>Black metal bars with pointed tops (see-through).</summary>
    MetalBars,
    /// <summary>Low brick wall with a stone coping (solid, blocks sight).</summary>
    Brick,
    /// <summary>Chain-link mesh between steel posts (see-through).</summary>
    ChainLink,
}

/// <summary>Non-solid props.</summary>
public enum Decoration : byte { None, Bush, Flowers, StormDrain }

/// <summary>
/// What stands on the line between two tiles. House walls live on tile edges, not in tiles, so rooms are made of whole
/// walkable tiles and pathfinding stays a plain grid where some steps between neighbors are blocked.
/// </summary>
public enum Edge : byte
{
    None,
    /// <summary>Solid wall (outer or inner).</summary>
    Wall,
    /// <summary>Open gap between two rooms (passable).</summary>
    Doorway,
    /// <summary>Unlocked outside door (passable: it swings open when walked into, see <see cref="Doors"/>).</summary>
    Door,
    /// <summary>Locked outside door (solid until the raccoon can pick locks).</summary>
    LockedDoor,
    /// <summary>Closed garage door (solid).</summary>
    GarageDoor,
}

public enum RoomType : byte { None, Living, Kitchen, Bathroom, Bedroom, Garage, Storage }

/// <summary>Outer wall finish of a house.</summary>
public enum Material : byte { Planks, Brick, Concrete, Stucco }

public enum FurnitureKind : byte { Bed, Wardrobe, Sofa, Table, Counter, Fridge, Tub, Toilet, Shelf, Boxes, Car, Workbench }

/// <summary>Rectangle of tiles, bounds inclusive.</summary>
public readonly record struct TileRect(int X0, int Z0, int X1, int Z1)
{
    public int Width => X1 - X0 + 1;
    public int Depth => Z1 - Z0 + 1;
    public bool Contains(int x, int z) => x >= X0 && x <= X1 && z >= Z0 && z <= Z1;
    public bool Overlaps(TileRect o) => X0 <= o.X1 && X1 >= o.X0 && Z0 <= o.Z1 && Z1 >= o.Z0;
    public TileRect Union(TileRect o) => new(Math.Min(X0, o.X0), Math.Min(Z0, o.Z0), Math.Max(X1, o.X1), Math.Max(Z1, o.Z1));
    public TileRect Offset(int dx, int dz) => new(X0 + dx, Z0 + dz, X1 + dx, Z1 + dz);
    public Vector2 Center => new((X0 + X1 + 1) / 2f, (Z0 + Z1 + 1) / 2f);
}

public sealed record Room(RoomType Type, TileRect Rect);

public sealed record Furniture(FurnitureKind Kind, TileRect Rect, int HouseId);

/// <summary>
/// A house: rooms on one floor, grouped into wings (the main block plus optional garage, storage or bedroom wings),
/// which together give L, T and U shaped footprints. Each wing gets its own roof.
/// </summary>
public sealed class House
{
    public required int Id { get; init; }
    public required Material Material { get; init; }
    /// <summary>Index into the renderer's roof palette.</summary>
    public required int RoofColor { get; init; }
    public required IReadOnlyList<Room> Rooms { get; init; }
    public required IReadOnlyList<TileRect> Wings { get; init; }
    /// <summary>Tile inside the house just behind the front door.</summary>
    public required Point FrontDoor { get; init; }
    /// <summary>
    /// Every outer door is locked: the way in needs lockpicks (bought or found). Meant for the houses with better loot.
    /// </summary>
    public bool LockedUp { get; init; }
    /// <summary>
    /// The main wing (<c>Wings[0]</c>) has a second storey. Only for looks: no stairs, nothing up there, gameplay stays on
    /// the ground floor grid. Garage and side wings stay single storey, which gives the street varied rooflines.
    /// </summary>
    public bool UpperFloor { get; init; }
    /// <summary>Electrical box on the back wall, if the house has one (<see cref="FuseBoxPlacer"/>).</summary>
    public FuseBox? FuseBox { get; internal set; }
    /// <summary>
    /// The raccoon cut the wires of this house's fuse box tonight.
    /// TODO(lights): while this is set the owner can't switch on any lights (porch light, rooms, lit windows).
    /// </summary>
    public bool PowerCut => FuseBox is { Cut: true };
    public TileRect Bounds => Wings.Aggregate((a, b) => a.Union(b));
}

/// <summary>A point of interest, in tile coordinates.</summary>
public readonly record struct ChunkObject(string Type, int X, int Y);

/// <summary>Axis-aligned box on the ground plane, in world units (1 unit = 1 tile; X east, Z south).</summary>
public readonly record struct Box2(float MinX, float MinZ, float MaxX, float MaxZ)
{
    public bool Overlaps(in Box2 o) => MinX < o.MaxX && MaxX > o.MinX && MinZ < o.MaxZ && MaxZ > o.MinZ;
}

/// <summary>
/// The level as gameplay sees it: a flat tile grid with ground, walls and decoration layers, walls and doors on tile edges,
/// houses with their rooms, furniture and points of interest. It is filled by <see cref="LevelGenerator"/>; gameplay only reads it.
/// <para>Row <c>z</c> of the grid is world Z, so z = 0 is the north (far) edge.</para>
/// </summary>
public sealed class Chunk
{
    public string Name { get; }
    public int Width { get; }
    public int Height { get; }
    public IReadOnlyList<ChunkObject> Objects => _objects;
    public IReadOnlyList<House> Houses => _houses;
    public IReadOnlyList<Furniture> Furniture => _furniture;

    private readonly Ground[] _ground;
    private readonly Wall[] _walls;
    private readonly Decoration[] _decoration;
    private readonly FenceStyle[] _fence;
    private readonly Edge[] _edgeNorth; // (Width + 1) × (Height + 1): edge on the north side of tile (x, z)
    private readonly Edge[] _edgeWest;  // (Width + 1) × (Height + 1): edge on the west side of tile (x, z)
    private readonly short[] _house;    // 0 = outside, else House.Id
    private readonly RoomType[] _room;
    private readonly List<ChunkObject> _objects = new();
    private readonly List<House> _houses = new();
    private readonly List<Furniture> _furniture = new();
    private readonly List<Box2[]> _furnitureBoxes = new(); // footprint of each piece (FurnitureShape)
    private readonly Dictionary<int, int> _furnitureAt = new(); // tile index → piece index
    private Lazy<StreetLampLayout>? _lamps;

    /// <summary>
    /// Street lamps along the sidewalks, placed from the finished street layout (not part of the seeded generation, so they
    /// don't change the level fingerprint). Worked out on first use, once the generator is done.
    /// </summary>
    public IReadOnlyList<StreetLamp> StreetLamps => (_lamps ??= new(() => new StreetLampLayout(this))).Value.Lamps;

    public Chunk(string name, int width, int height)
    {
        Name = name;
        Width = width;
        Height = height;
        _ground = new Ground[width * height];
        _walls = new Wall[width * height];
        _decoration = new Decoration[width * height];
        _fence = new FenceStyle[width * height];
        _house = new short[width * height];
        _room = new RoomType[width * height];
        _edgeNorth = new Edge[(width + 1) * (height + 1)];
        _edgeWest = new Edge[(width + 1) * (height + 1)];
    }

    public bool InBounds(int x, int z) => x >= 0 && z >= 0 && x < Width && z < Height;
    public Ground GroundAt(int x, int z) => InBounds(x, z) ? _ground[z * Width + x] : Ground.Grass;
    public Wall WallAt(int x, int z) => InBounds(x, z) ? _walls[z * Width + x] : Wall.None;
    public Decoration DecorationAt(int x, int z) => InBounds(x, z) ? _decoration[z * Width + x] : Decoration.None;
    /// <summary>What the fence on this tile is built from (only meaningful where <see cref="WallAt"/> is <see cref="Wall.Fence"/>).</summary>
    public FenceStyle FenceStyleAt(int x, int z) => InBounds(x, z) ? _fence[z * Width + x] : FenceStyle.Wood;
    /// <summary>True for fences one can see through (all but the brick wall). Meant for NPC sight lines.</summary>
    public static bool SeeThrough(FenceStyle s) => s != FenceStyle.Brick;
    /// <summary>Id of the house this tile is inside of, or 0.</summary>
    public int HouseAt(int x, int z) => InBounds(x, z) ? _house[z * Width + x] : 0;
    public RoomType RoomAt(int x, int z) => InBounds(x, z) ? _room[z * Width + x] : RoomType.None;

    private bool EdgeInBounds(int x, int z) => x >= 0 && z >= 0 && x <= Width && z <= Height;
    public Edge NorthEdge(int x, int z) => EdgeInBounds(x, z) ? _edgeNorth[z * (Width + 1) + x] : Edge.None;
    public Edge WestEdge(int x, int z) => EdgeInBounds(x, z) ? _edgeWest[z * (Width + 1) + x] : Edge.None;
    public Edge SouthEdge(int x, int z) => NorthEdge(x, z + 1);
    public Edge EastEdge(int x, int z) => WestEdge(x + 1, z);

    public static bool Blocks(Edge e) => e is Edge.Wall or Edge.LockedDoor or Edge.GarageDoor;

    /// <summary>Can one walk from tile (x, z) one step in direction (dx, dz) (a unit step on one axis)? <paramref name="lockpick"/> opens locked doors.</summary>
    public bool CanStep(int x, int z, int dx, int dz, bool lockpick = false)
    {
        int nx = x + dx, nz = z + dz;
        if (!InBounds(nx, nz) || IsSolid(nx, nz)) return false;
        Edge e = dx switch { -1 => WestEdge(x, z), 1 => EastEdge(x, z), _ => dz < 0 ? NorthEdge(x, z) : SouthEdge(x, z) };
        return !Blocks(e) || (lockpick && e == Edge.LockedDoor);
    }

    /// <summary>True if the tile itself is blocked for walking (hedge, fence, furniture; a tree only at its trunk, so it counts as open).</summary>
    public bool IsSolid(int x, int z) => WallAt(x, z) is Wall.Hedge or Wall.Fence or Wall.Furniture;

    /// <summary>Walking surface height at a tile (the road sits a little below the curb).</summary>
    public float GroundHeight(int x, int z) => IsRoad(GroundAt(x, z)) ? -Scenery.RoadDepth : 0f;

    /// <summary>Any road surface (it sits <see cref="Scenery.RoadDepth"/> below the curb).</summary>
    public static bool IsRoad(Ground g) => g is Ground.Road or Ground.RoadLine or Ground.RoadLineNS or Ground.CrosswalkNS or Ground.CrosswalkEW;

    /// <summary>Center of the first object of this type on the ground plane (X, Z).</summary>
    public Vector2? FindObject(string type)
    {
        foreach (var o in _objects)
            if (o.Type == type)
                return new Vector2(o.X + 0.5f, o.Y + 0.5f);
        return null;
    }

    public House? GetHouse(int id) => id > 0 && id <= _houses.Count ? _houses[id - 1] : null;

    // ---- Editing (level generation only) --------------------------------------------------------

    internal void SetGround(int x, int z, Ground g) { if (InBounds(x, z)) _ground[z * Width + x] = g; }
    internal void SetWall(int x, int z, Wall w) { if (InBounds(x, z)) _walls[z * Width + x] = w; }
    /// <summary>Puts a fence of the given style on the tile.</summary>
    internal void SetFence(int x, int z, FenceStyle style)
    {
        if (!InBounds(x, z)) return;
        _walls[z * Width + x] = Wall.Fence;
        _fence[z * Width + x] = style;
    }
    internal void SetDecoration(int x, int z, Decoration d) { if (InBounds(x, z)) _decoration[z * Width + x] = d; }
    internal void SetHouse(int x, int z, int id, RoomType room)
    {
        if (!InBounds(x, z)) return;
        _house[z * Width + x] = (short)id;
        _room[z * Width + x] = room;
    }
    internal void SetNorthEdge(int x, int z, Edge e) { if (EdgeInBounds(x, z)) _edgeNorth[z * (Width + 1) + x] = e; }
    internal void SetWestEdge(int x, int z, Edge e) { if (EdgeInBounds(x, z)) _edgeWest[z * (Width + 1) + x] = e; }
    internal void AddObject(ChunkObject o) => _objects.Add(o);
    internal void AddHouse(House h) => _houses.Add(h);
    /// <summary>Adds a piece of furniture. Call after the house's walls are set: its footprint depends on which wall it stands against.</summary>
    internal void AddFurniture(Furniture f)
    {
        for (int z = f.Rect.Z0; z <= f.Rect.Z1; z++)
        for (int x = f.Rect.X0; x <= f.Rect.X1; x++)
            _furnitureAt[z * Width + x] = _furniture.Count;
        _furniture.Add(f);
        _furnitureBoxes.Add(FurnitureShape.Footprint(this, f));
    }

    /// <summary>
    /// Stable fingerprint of everything generated. Two levels with the same fingerprint are the same map;
    /// the golden test compares these against a checked-in list.
    /// </summary>
    public ulong Fingerprint()
    {
        ulong h = StableHash.Of(Name);
        h = StableHash.Add(h, Width);
        h = StableHash.Add(h, Height);
        h = StableHash.Add(h, System.Runtime.InteropServices.MemoryMarshal.AsBytes(_ground.AsSpan()));
        h = StableHash.Add(h, System.Runtime.InteropServices.MemoryMarshal.AsBytes(_walls.AsSpan()));
        h = StableHash.Add(h, System.Runtime.InteropServices.MemoryMarshal.AsBytes(_decoration.AsSpan()));
        h = StableHash.Add(h, System.Runtime.InteropServices.MemoryMarshal.AsBytes(_edgeNorth.AsSpan()));
        h = StableHash.Add(h, System.Runtime.InteropServices.MemoryMarshal.AsBytes(_edgeWest.AsSpan()));
        h = StableHash.Add(h, System.Runtime.InteropServices.MemoryMarshal.AsBytes(_room.AsSpan()));
        h = StableHash.Add(h, System.Runtime.InteropServices.MemoryMarshal.AsBytes(_fence.AsSpan()));
        foreach (var house in _houses)
        {
            h = StableHash.Add(h, house.Id);
            h = StableHash.Add(h, (long)house.Material);
            h = StableHash.Add(h, house.RoofColor);
            h = StableHash.Add(h, house.LockedUp ? 1 : 0);
            h = StableHash.Add(h, house.UpperFloor ? 1 : 0);
            foreach (var w in house.Wings) h = StableHash.Add(StableHash.Add(StableHash.Add(StableHash.Add(h, w.X0), w.Z0), w.X1), w.Z1);
        }
        foreach (var f in _furniture)
            h = StableHash.Add(StableHash.Add(StableHash.Add(h, (long)f.Kind), f.Rect.X0), f.Rect.Z0);
        foreach (var o in _objects)
            h = StableHash.Add(StableHash.Add(StableHash.Add(h, o.Type), o.X), o.Y);
        return h;
    }

    // ---- Collision ------------------------------------------------------------------------------

    /// <summary>Half the thickness of a house wall, in tiles.</summary>
    public const float EdgeHalfThickness = 0.07f;

    /// <summary>
    /// Collision boxes of one tile (grid-based tile collision + AABB, per the doc's stack table): what fills the tile, plus
    /// the walls and closed doors on its four edges. Hedges fill their tile; fences are a post plus rails toward neighboring
    /// fences; trees block only at the trunk; furniture fills most of its tile. Outside the map counts as solid.
    /// </summary>
    public void CollisionBoxes(int x, int z, List<Box2> into)
    {
        if (!InBounds(x, z))
        {
            into.Add(new Box2(x, z, x + 1, z + 1));
            return;
        }
        if (GroundAt(x, z) == Ground.Sidewalk && (_lamps ??= new(() => new StreetLampLayout(this))).Value.PostAt(x, z) is { } post)
            into.Add(post);
        switch (WallAt(x, z))
        {
            case Wall.Hedge:
                into.Add(new Box2(x, z, x + 1, z + 1));
                break;
            case Wall.Tree:
                into.Add(new Box2(x + 0.34f, z + 0.34f, x + 0.66f, z + 0.66f));
                break;
            case Wall.Fence:
                foreach (var b in FenceBoxes(x, z)) into.Add(b);
                break;
            case Wall.Furniture:
                // The piece's real footprint, clipped to this tile (each tile of a big piece adds its own part).
                if (_furnitureAt.TryGetValue(z * Width + x, out int piece))
                    foreach (var b in _furnitureBoxes[piece])
                    {
                        var clip = new Box2(MathF.Max(b.MinX, x), MathF.Max(b.MinZ, z), MathF.Min(b.MaxX, x + 1), MathF.Min(b.MaxZ, z + 1));
                        if (clip.MinX < clip.MaxX && clip.MinZ < clip.MaxZ) into.Add(clip);
                    }
                else into.Add(new Box2(x + 0.06f, z + 0.06f, x + 0.94f, z + 0.94f));
                break;
        }

        const float t = EdgeHalfThickness;
        if (Blocks(NorthEdge(x, z))) into.Add(new Box2(x - t, z - t, x + 1 + t, z + t));
        if (Blocks(SouthEdge(x, z))) into.Add(new Box2(x - t, z + 1 - t, x + 1 + t, z + 1 + t));
        if (Blocks(WestEdge(x, z))) into.Add(new Box2(x - t, z - t, x + t, z + 1 + t));
        if (Blocks(EastEdge(x, z))) into.Add(new Box2(x + 1 - t, z - t, x + 1 + t, z + 1 + t));
    }

    /// <summary>Fence footprint: a center post plus a rail toward each neighbor it connects to. Shared with the scenery builder.</summary>
    public IEnumerable<Box2> FenceBoxes(int x, int z)
    {
        const float lo = FenceInner / 16f, hi = 1f - FenceInner / 16f;
        yield return new Box2(x + lo, z + lo, x + hi, z + hi);
        if (FenceConnects(x - 1, z)) yield return new Box2(x, z + lo, x + lo, z + hi);
        if (FenceConnects(x + 1, z)) yield return new Box2(x + hi, z + lo, x + 1, z + hi);
        if (FenceConnects(x, z - 1)) yield return new Box2(x + lo, z, x + hi, z + lo);
        if (FenceConnects(x, z + 1)) yield return new Box2(x + lo, z + hi, x + hi, z + 1);
    }

    /// <summary>Sixteenths of a tile between the tile edge and the fence; the fence is (16 − 2 × this) / 16 tiles thick.</summary>
    public const int FenceInner = 6;

    private bool FenceConnects(int x, int z) => WallAt(x, z) is Wall.Fence or Wall.Hedge;
}

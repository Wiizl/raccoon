using System.Reflection;
using System.Text.Json;
using Microsoft.Xna.Framework;

namespace Raccoon.World;

/// <summary>What a tile's ground is made of. Purely visual (and sets the walking height).</summary>
public enum Ground : byte { Grass, Path, Dirt, Deck, Sidewalk, Road, RoadLine }

/// <summary>Solid things on the walls/collision layer.</summary>
public enum Wall : byte { None, Hedge, House, Fence, Tree }

/// <summary>Non-solid props.</summary>
public enum Decoration : byte { None, Bush, Flowers, StormDrain }

/// <summary>A point of interest from the chunk's object layer, in tile coordinates.</summary>
public readonly record struct ChunkObject(string Type, int X, int Y);

/// <summary>Axis-aligned box on the ground plane, in world units (1 unit = 1 tile; X east, Z south).</summary>
public readonly record struct Box2(float MinX, float MinZ, float MaxX, float MaxZ)
{
    public bool Overlaps(in Box2 o) => MinX < o.MaxX && MaxX > o.MinX && MinZ < o.MaxZ && MaxZ > o.MinZ;
}

/// <summary>
/// One hand-designed piece of neighborhood (docs/GAME_DESIGN.md, "Level generation"): a tile grid with ground,
/// walls/collision and decoration layers plus an object layer. Gameplay only ever sees this flat grid;
/// the voxel world is built from it for drawing.
/// <para>Row <c>y</c> of the layout is world Z, so the top of the file is the north (far) edge of the screen.</para>
/// </summary>
public sealed class Chunk
{
    public string Name { get; }
    public int Width { get; }
    public int Height { get; }
    public IReadOnlyList<ChunkObject> Objects { get; }

    private readonly Ground[] _ground;
    private readonly Wall[] _walls;
    private readonly Decoration[] _decoration;

    private Chunk(string name, int width, int height, Ground[] ground, Wall[] walls, Decoration[] decoration, List<ChunkObject> objects)
    {
        Name = name;
        Width = width;
        Height = height;
        _ground = ground;
        _walls = walls;
        _decoration = decoration;
        Objects = objects;
    }

    public bool InBounds(int x, int z) => x >= 0 && z >= 0 && x < Width && z < Height;
    public Ground GroundAt(int x, int z) => InBounds(x, z) ? _ground[z * Width + x] : Ground.Grass;
    public Wall WallAt(int x, int z) => InBounds(x, z) ? _walls[z * Width + x] : Wall.None;
    public Decoration DecorationAt(int x, int z) => InBounds(x, z) ? _decoration[z * Width + x] : Decoration.None;

    /// <summary>Walking surface height at a tile (the road sits one voxel below the curb).</summary>
    public float GroundHeight(int x, int z) => GroundAt(x, z) is Ground.Road or Ground.RoadLine ? -Scenery.RoadDepth : 0f;

    /// <summary>Center of the first object of this type on the ground plane (X, Z).</summary>
    public Vector2? FindObject(string type)
    {
        foreach (var o in Objects)
            if (o.Type == type)
                return new Vector2(o.X + 0.5f, o.Y + 0.5f);
        return null;
    }

    // ---- Collision ------------------------------------------------------------------------------

    /// <summary>
    /// Collision boxes of one tile (grid-based tile collision + AABB, per the doc's stack table).
    /// Houses and hedges fill their tile; fences are a post plus rails toward neighboring walls; trees block only at the trunk.
    /// Outside the chunk counts as solid so the map edge is a wall.
    /// </summary>
    public void CollisionBoxes(int x, int z, List<Box2> into)
    {
        if (!InBounds(x, z))
        {
            into.Add(new Box2(x, z, x + 1, z + 1));
            return;
        }
        switch (WallAt(x, z))
        {
            case Wall.House:
            case Wall.Hedge:
                into.Add(new Box2(x, z, x + 1, z + 1));
                break;
            case Wall.Tree:
                into.Add(new Box2(x + 0.34f, z + 0.34f, x + 0.66f, z + 0.66f));
                break;
            case Wall.Fence:
                foreach (var b in FenceBoxes(x, z)) into.Add(b);
                break;
        }
    }

    /// <summary>Fence footprint: a center post plus a rail toward each neighbor it connects to. Shared with the voxel builder.</summary>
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

    private bool FenceConnects(int x, int z) => WallAt(x, z) is Wall.Fence or Wall.House or Wall.Hedge;

    // ---- Loading --------------------------------------------------------------------------------

    /// <summary>Loads a chunk shipped inside this assembly from Data/chunks/&lt;name&gt;.json.</summary>
    public static Chunk LoadEmbedded(string name)
    {
        string resource = $"Raccoon.Data.chunks.{name}.json";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new FileNotFoundException($"Chunk resource '{resource}' not found.");
        return Load(stream);
    }

    public static Chunk Load(Stream json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = doc.RootElement;
        string name = root.GetProperty("name").GetString() ?? "chunk";
        int width = root.GetProperty("width").GetInt32();
        int height = root.GetProperty("height").GetInt32();
        var layers = root.GetProperty("layers");

        var ground = ParseLayer(layers, "ground", width, height, c => c switch
        {
            'g' => Ground.Grass,
            'p' => Ground.Path,
            'd' => Ground.Dirt,
            'k' => Ground.Deck,
            's' => Ground.Sidewalk,
            'r' => Ground.Road,
            'm' => Ground.RoadLine,
            _ => throw new FormatException($"Unknown ground tile '{c}'."),
        });
        var walls = ParseLayer(layers, "walls", width, height, c => c switch
        {
            '.' => Wall.None,
            'S' => Wall.Hedge,
            'H' => Wall.House,
            'F' => Wall.Fence,
            'T' => Wall.Tree,
            _ => throw new FormatException($"Unknown wall tile '{c}'."),
        });
        var decoration = ParseLayer(layers, "decoration", width, height, c => c switch
        {
            '.' => Decoration.None,
            'b' => Decoration.Bush,
            'f' => Decoration.Flowers,
            'o' => Decoration.StormDrain,
            _ => throw new FormatException($"Unknown decoration tile '{c}'."),
        });

        var objects = new List<ChunkObject>();
        if (root.TryGetProperty("objects", out var objs))
            foreach (var o in objs.EnumerateArray())
                objects.Add(new ChunkObject(o.GetProperty("type").GetString() ?? "", o.GetProperty("x").GetInt32(), o.GetProperty("y").GetInt32()));

        return new Chunk(name, width, height, ground, walls, decoration, objects);
    }

    private static T[] ParseLayer<T>(JsonElement layers, string layer, int width, int height, Func<char, T> map)
    {
        var rows = layers.GetProperty(layer);
        if (rows.GetArrayLength() != height)
            throw new FormatException($"Layer '{layer}' has {rows.GetArrayLength()} rows, expected {height}.");

        var result = new T[width * height];
        int y = 0;
        foreach (var row in rows.EnumerateArray())
        {
            string line = row.GetString() ?? "";
            if (line.Length != width)
                throw new FormatException($"Layer '{layer}' row {y} has {line.Length} tiles, expected {width}.");
            for (int x = 0; x < width; x++)
                result[y * width + x] = map(line[x]);
            y++;
        }
        return result;
    }
}

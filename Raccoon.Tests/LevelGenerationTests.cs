using System.Runtime.CompilerServices;
using Raccoon.Meta;
using Raccoon.World;

/// <summary>
/// Level N must be the same map on every device and after every refactor (docs/LEVEL_GENERATION.md, "Determinism rules").
/// If a change alters existing levels on purpose (new generator version, new content), refresh the golden list with
/// UPDATE_GOLDEN=1 dotnet test Raccoon.Tests, and say so in the pull request.
/// </summary>
public class LevelGenerationTests
{
    private const int GoldenLevels = 60;
    private static readonly Progression Config = Progression.Default;

    [Fact]
    public void RngSequenceIsPinned()
    {
        // These numbers are the generator's contract: if they change, every level changes.
        var rng = new Rng(42);
        var first = Enumerable.Range(0, 4).Select(_ => rng.NextUInt()).ToArray();
        Assert.Equal(PinnedRng, first);
    }

    // Filled from the implementation once; see RngSequenceIsPinned.
    private static readonly uint[] PinnedRng = { 1669314965, 1897367909, 478990646, 3341671233 };

    [Fact]
    public void ForksAreIndependentOfOrder()
    {
        var root = new Rng(7);
        uint a1 = root.Fork("lots").NextUInt();
        root.NextUInt(); root.NextUInt(); // using the parent must not change its forks
        uint a2 = root.Fork("lots").NextUInt();
        Assert.Equal(a1, a2);
        Assert.NotEqual(root.Fork("lots").NextUInt(), root.Fork("loot").NextUInt());
    }

    [Fact]
    public void SameLevelGivesSameMap()
    {
        for (int n = 1; n <= 25; n++)
        {
            var a = LevelGenerator.Generate(Config.Level(n)).Fingerprint();
            var b = LevelGenerator.Generate(Config.Level(n)).Fingerprint();
            Assert.Equal(a, b);
        }
    }

    [Fact]
    public void SameMapOnAnyThread()
    {
        var expected = Enumerable.Range(1, 12).Select(n => LevelGenerator.Generate(Config.Level(n)).Fingerprint()).ToArray();
        var parallel = new ulong[12];
        Parallel.For(0, 12, i => parallel[i] = LevelGenerator.Generate(Config.Level(i + 1)).Fingerprint());
        Assert.Equal(expected, parallel);
    }

    [Fact]
    public void LevelsMatchGoldenFingerprints()
    {
        var path = Path.Combine(SourceDir(), "golden", "levels.txt");
        var actual = Enumerable.Range(1, GoldenLevels)
            .Select(n => $"{n} {LevelGenerator.Generate(Config.Level(n)).Fingerprint():X16}").ToList();
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1" || !File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, actual);
            return;
        }
        var golden = File.ReadAllLines(path).Where(l => l.Length > 0).ToList();
        var changed = actual.Zip(golden).Where(p => p.First != p.Second).Select(p => p.Second.Split(' ')[0]).ToList();
        Assert.True(changed.Count == 0, $"Levels changed: {string.Join(", ", changed)}. If intended, run with UPDATE_GOLDEN=1.");
    }

    [Fact]
    public void EveryLevelIsPlayable()
    {
        var materials = new HashSet<Material>();
        int totalLockedUp = 0;
        for (int n = 1; n <= 150; n++)
        {
            var level = Config.Level(n);
            var chunk = LevelGenerator.Generate(level);
            Assert.Null(LevelGenerator.Validate(chunk));
            Assert.NotEmpty(chunk.Houses);
            foreach (var house in chunk.Houses)
            {
                materials.Add(house.Material);
                var rooms = house.Rooms.Select(r => r.Type).ToHashSet();
                foreach (var required in new[] { RoomType.Living, RoomType.Kitchen, RoomType.Bathroom, RoomType.Bedroom })
                    Assert.Contains(required, rooms);
                // Open houses always have a way in; locked-up ones (better loot) need lockpicks for every door.
                if (house.LockedUp) Assert.Equal(0, CountOpenOutsideDoors(chunk, house));
                else Assert.True(CountOpenOutsideDoors(chunk, house) >= 1, $"{level}: house {house.Id} has no unlocked door.");
            }
            int lockedUp = chunk.Houses.Count(h => h.LockedUp);
            Assert.True(lockedUp <= chunk.Houses.Count / 4, $"{level}: {lockedUp} locked-up houses of {chunk.Houses.Count}.");
            if (level.MissionIndex == 0) Assert.Equal(0, lockedUp); // a chapter starts with every house open
            totalLockedUp += lockedUp;
        }
        Assert.Equal(4, materials.Count);
        Assert.InRange(totalLockedUp, 10, 400);
    }

    [Fact]
    public void HouseShapesVary()
    {
        int wings = 0, garages = 0, multiBedroom = 0, storage = 0, houses = 0;
        for (int n = 1; n <= 20; n++)
            foreach (var h in LevelGenerator.Generate(Config.Level(n)).Houses)
            {
                houses++;
                if (h.Wings.Count > 1) wings++;
                if (h.Rooms.Any(r => r.Type == RoomType.Garage)) garages++;
                if (h.Rooms.Count(r => r.Type == RoomType.Bedroom) > 1) multiBedroom++;
                if (h.Rooms.Any(r => r.Type == RoomType.Storage)) storage++;
            }
        // Not rectangles only, and every optional room shows up regularly.
        Assert.True(wings > houses / 2, $"{wings}/{houses} houses have wings");
        Assert.True(garages > houses / 5 && multiBedroom > houses / 10 && storage > houses / 10,
            $"garages {garages}, multi-bedroom {multiBedroom}, storage {storage} of {houses}");
    }

    [Fact]
    public void FenceStylesVary()
    {
        // Every style shows up within a few levels, and a level usually mixes more than one.
        var seen = new HashSet<FenceStyle>();
        int mixed = 0;
        for (int n = 1; n <= 12; n++)
        {
            var chunk = LevelGenerator.Generate(Config.Level(n));
            var styles = new HashSet<FenceStyle>();
            for (int z = 0; z < chunk.Height; z++)
            for (int x = 0; x < chunk.Width; x++)
                if (chunk.WallAt(x, z) == Wall.Fence) styles.Add(chunk.FenceStyleAt(x, z));
            seen.UnionWith(styles);
            if (styles.Count > 1) mixed++;
        }
        Assert.Equal(Enum.GetValues<FenceStyle>().Length, seen.Count);
        Assert.True(mixed >= 9, $"only {mixed} of 12 levels mix fence styles");
    }

    [Fact]
    public void ProgressionNumbersLevelsAcrossChapters()
    {
        var first = Config.Level(1);
        Assert.Equal("suburbs", first.Chapter.Id);
        Assert.Equal(0, first.MissionIndex);
        var remix = Config.Level(Config.Chapters.Sum(c => c.Missions) + 1);
        Assert.Equal(1, remix.RemixTier);
        Assert.True(remix.Difficulty > first.Difficulty);
        // Every level has its own seed.
        Assert.Equal(300, Enumerable.Range(1, 300).Select(n => Config.Level(n).Seed).Distinct().Count());
        // Every fifth mission is a harder one, the next a breather.
        Assert.True(Config.Level(5).Difficulty > Config.Level(6).Difficulty);
    }

    private static int CountOpenOutsideDoors(Chunk chunk, House house)
    {
        int open = 0;
        var b = house.Bounds;
        for (int z = b.Z0; z <= b.Z1; z++)
        for (int x = b.X0; x <= b.X1; x++)
        {
            if (chunk.HouseAt(x, z) != house.Id) continue;
            if (chunk.HouseAt(x, z - 1) != house.Id && chunk.NorthEdge(x, z) == Edge.Door) open++;
            if (chunk.HouseAt(x, z + 1) != house.Id && chunk.SouthEdge(x, z) == Edge.Door) open++;
            if (chunk.HouseAt(x - 1, z) != house.Id && chunk.WestEdge(x, z) == Edge.Door) open++;
            if (chunk.HouseAt(x + 1, z) != house.Id && chunk.EastEdge(x, z) == Edge.Door) open++;
        }
        return open;
    }

    private static string SourceDir([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
}

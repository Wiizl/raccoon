using System.Reflection;
using System.Text.Json;
using Raccoon.World;

namespace Raccoon.Meta;

/// <summary>A min..max pair that is interpolated over a chapter (start at its first mission, end at its last).</summary>
public readonly record struct Ramp(float Start, float End)
{
    public float At(float t) => Start + (End - Start) * Math.Clamp(t, 0f, 1f);
}

/// <summary>One chapter of the level map, read from Data/progression/chapters.json.</summary>
public sealed record ChapterConfig(
    string Id,
    string Name,
    int Missions,
    Ramp Difficulty,
    Ramp LotsPerSide,
    Ramp LockedDoorChance,
    Ramp LockedHouseChance,
    IReadOnlyList<string> Materials);

/// <summary>
/// Everything that defines one numbered level. <see cref="Seed"/> is derived from the chapter and mission, never stored or rolled,
/// so level N is the same map on every device (docs/LEVEL_GENERATION.md, "Seed formula").
/// </summary>
public sealed record LevelInfo(
    int Number,
    ChapterConfig Chapter,
    int MissionIndex,
    int RemixTier,
    float Difficulty,
    ulong Seed)
{
    /// <summary>0 at the chapter's first mission, 1 at its last.</summary>
    public float ChapterProgress => Chapter.Missions <= 1 ? 0f : MissionIndex / (float)(Chapter.Missions - 1);

    public override string ToString() =>
        $"Level {Number}: {Chapter.Name} {MissionIndex + 1}/{Chapter.Missions}" + (RemixTier > 0 ? $" (remix {RemixTier})" : "") +
        $", difficulty {Difficulty:0.00}, seed {Seed:X16}";
}

/// <summary>Maps level numbers to chapters, missions, difficulty and seeds.</summary>
public sealed class Progression
{
    public int GeneratorVersion { get; }
    public IReadOnlyList<ChapterConfig> Chapters { get; }
    private readonly int _repeatFrom;
    private readonly float _remixBonus;

    private Progression(int generatorVersion, List<ChapterConfig> chapters, int repeatFrom, float remixBonus)
    {
        if (chapters.Count == 0) throw new FormatException("chapters.json has no chapters.");
        GeneratorVersion = generatorVersion;
        Chapters = chapters;
        _repeatFrom = repeatFrom;
        _remixBonus = remixBonus;
    }

    private static Progression? _default;

    /// <summary>The configuration shipped in the game (Data/progression/chapters.json).</summary>
    public static Progression Default => _default ??= LoadEmbedded();

    public static Progression LoadEmbedded()
    {
        const string resource = "Raccoon.Data.progression.chapters.json";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new FileNotFoundException($"Resource '{resource}' not found.");
        return Load(stream);
    }

    public static Progression Load(Stream json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = doc.RootElement;
        int version = root.GetProperty("generatorVersion").GetInt32();
        var chapters = new List<ChapterConfig>();
        foreach (var c in root.GetProperty("chapters").EnumerateArray())
        {
            chapters.Add(new ChapterConfig(
                c.GetProperty("id").GetString() ?? throw new FormatException("Chapter without id."),
                c.GetProperty("name").GetString() ?? "",
                c.GetProperty("missions").GetInt32(),
                ReadRamp(c, "difficulty"),
                ReadRamp(c, "lotsPerSide"),
                ReadRamp(c, "lockedDoorChance"),
                ReadRamp(c, "lockedHouseChance"),
                c.GetProperty("materials").EnumerateArray().Select(m => m.GetString() ?? "").ToList()));
        }

        int repeatFrom = 0;
        float bonus = 1f;
        if (root.TryGetProperty("afterLastChapter", out var after))
        {
            string id = after.GetProperty("repeatFrom").GetString() ?? "";
            repeatFrom = Math.Max(0, chapters.FindIndex(c => c.Id == id));
            bonus = after.GetProperty("remixDifficultyBonus").GetSingle();
        }
        return new Progression(version, chapters, repeatFrom, bonus);
    }

    private static Ramp ReadRamp(JsonElement e, string name)
    {
        var r = e.GetProperty(name);
        return new Ramp(r.GetProperty("start").GetSingle(), r.GetProperty("end").GetSingle());
    }

    /// <summary>Level <paramref name="number"/> (1-based). Past the last chapter, chapters repeat as harder remixes.</summary>
    public LevelInfo Level(int number)
    {
        if (number < 1) throw new ArgumentOutOfRangeException(nameof(number), "Levels start at 1.");
        int index = number - 1;
        int chapter = 0, tier = 0;
        while (index >= Chapters[chapter].Missions)
        {
            index -= Chapters[chapter].Missions;
            chapter++;
            if (chapter == Chapters.Count)
            {
                chapter = _repeatFrom;
                tier++;
            }
        }

        var config = Chapters[chapter];
        float t = config.Missions <= 1 ? 0f : index / (float)(config.Missions - 1);
        // Slow rise through the chapter, a harder level every 5th mission and a breather right after it.
        float difficulty = config.Difficulty.At(t) + tier * _remixBonus;
        if ((index + 1) % 5 == 0) difficulty += 0.6f;
        else if (index % 5 == 0 && index > 0) difficulty -= 0.4f;

        ulong seed = StableHash.Add(StableHash.Add(StableHash.Add(StableHash.Add(StableHash.Of("raccoon-level"),
            GeneratorVersion), config.Id), index), tier);
        return new LevelInfo(number, config, index, tier, difficulty, seed);
    }
}

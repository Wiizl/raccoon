# Level generation: chapters, missions, seeds

Design for seeded level generation, chapters, missions and unlocks. Code references are to `main` at b232aea; nothing here is implemented yet.

## TL;DR

- **Yes, Minecraft-style seeds are feasible, and cheap to do now.** There is no generator yet, and the code that exists is already deterministic (window lights use a coordinate hash, stars use a fixed seed). We just have to keep it that way with a few rules.
- **Level N is a pure function:** `level(N) = Generate(seed(N), config)`. Nothing random is stored per level. The seed is derived from the chapter and mission number, so level 37 is the same map on every phone, forever (until we deliberately bump the generator version).
- **Chapters = the districts already in GAME_DESIGN.md**, each with 15–25 missions on a Candy Crush style map. After the last hand-configured chapter, chapters repeat as harder "remixes", so it never ends.
- **Everything that changes over time lives in JSON:** chapter list, difficulty curve, mission goals, and which level unlocks which raccoon, perk or threat.

## 1. Status

Implemented (suburbs only): level numbers, seeds and difficulty from `Data/progression/chapters.json` (`Meta/Progression.cs`),
the generator's own RNG with named forks (`World/Rng.cs`), the street-and-lots generator (`World/LevelGenerator.cs`), room-by-room
house plans with wings, doors, locks, furniture and materials (`World/HousePlanner.cs`), sector streaming (`World/WorldStreamer.cs`),
and tests (`Raccoon.Tests`): same level gives the same map, golden fingerprints for levels 1–60, every room reachable.
The generator is at version 4 (version 2: houses about 12% bigger; version 3: cross streets split the street into blocks; version 4: houses, rooms and lots 15% bigger, so the indoor camera has room). `lockedHouseChance` in
`chapters.json` makes some houses locked up (all outer doors locked, needs lockpicks): 0 at the start of a chapter, at most a quarter of the houses.

Not yet: mission goals, other chapters and themes, `unlocks.json`, loot and guard sockets, hand-made special lots.
Elevation (terraced lots with retaining walls and steps, height visual only so the 2D grid stays) is planned for after enemy AI,
so it can be tuned against guards' sight lines.

## 2. Generation pipeline

Keep the 7 steps from GAME_DESIGN.md and make chunks lot-sized pieces (e.g. a lot unit = 12×12 tiles) instead of a whole map:

1. **Layout template** for the chapter (3×3 blocks, cul-de-sac, main street with alleys, campsite loop road). Fixed street tiles.
2. **Lots:** split blocks into 1×1 / 2×1 / 2×2 lot units.
3. **Chunk pick:** for each lot, pick a chunk whose size, theme and difficulty tags match, weighted, no repeat next to itself.
4. **Stamp** the chunk into the level grid. Optionally mirror it (X flip) for 2× variety for free. Keep a 1-tile margin at lot edges so two `H` rectangles never touch and merge into one house.
5. **Den and exits** at a map edge, a second exit deeper in for higher difficulty.
6. **Sockets:** each chunk lists `container`, `guard`, `light`, `prop` sockets; difficulty decides how many turn on.
7. **Loot and mission items**, then **validate** (flood fill from den reaches every goal). On failure, retry with `attempt + 1` in the seed, which is still deterministic.

Code shape: `ChunkTemplate` (what is in the JSON today) → `LevelGenerator` → `TileMap` (the big grid; today's `Chunk` class renamed). `Scenery` takes a `TileMap` plus a theme.

## 3. Determinism rules (the important part)

| Risk | Rule |
| --- | --- |
| `System.Random` | Don't use it for generation. Its seeded sequence is not guaranteed across .NET versions. Ship our own tiny PRNG (PCG32 or SplitMix64, ~20 lines) with a unit test that pins its first outputs. |
| One RNG for everything | Fork a **sub-stream per step**: `rng.Fork("lots")`, `rng.Fork("loot")`. Then adding a new step or an extra roll in loot does not reshuffle the street layout. |
| `string.GetHashCode()` | Randomized per process in .NET. Never use it for seeds; use our own stable hash (FNV-1a) on strings like chapter ids. |
| `Dictionary` / `HashSet` iteration order | Never iterate them when rolling. Use lists or sort by id first. |
| Loading chunk files | Sort the catalog by chunk id, never rely on file or resource order. |
| Floats | Do generation in integer tile coordinates. Floats are fine afterwards for rendering. |
| Threads | Generate on one thread (the current background `Task` is fine, just no `Parallel.For` inside generation). |
| Content updates | Adding a chunk to a chapter's pool changes every level that could pick it. Each chapter's chunk pool is versioned; new chunks only enter new chapters or a new generator version. |

**Golden test:** a unit test generates levels 1–300 and compares a hash of each grid to a checked-in snapshot. If a change alters an existing level, the test fails, and we decide on purpose.

**Seed formula:**

```
seed(level) = StableHash(generatorVersion, chapter.id, missionIndex, remixTier)
```

Endless nights use a fresh random seed (stored with the run, so a night can be replayed or reported as a bug).

## 4. Chapters

```json
// Data/progression/chapters.json
{
  "generatorVersion": 1,
  "chapters": [
    { "id": "suburbs",    "missions": 20, "theme": "suburbs",  "layouts": ["grid3x3", "culdesac"],
      "chunkPool": "suburbs_v1", "threats": ["porch_light", "dog", "neighbor", "sprinkler"],
      "difficulty": { "start": 1.0, "end": 3.0 } },
    { "id": "campsite",   "missions": 20, "theme": "campsite", "layouts": ["loop_road", "lakeside"],
      "chunkPool": "campsite_v1", "threats": ["ranger", "bear", "dog"],
      "difficulty": { "start": 2.0, "end": 4.0 } },
    { "id": "shopping_street", "missions": 20, "theme": "street", "layouts": ["main_street_alleys"],
      "chunkPool": "street_v1", "threats": ["cat", "camera", "guard"], "difficulty": { "start": 2.5, "end": 4.5 } },
    { "id": "campus",     "missions": 25, "theme": "campus",   "layouts": ["quad", "dorm_row"],
      "chunkPool": "campus_v1", "threats": ["security", "camera", "sprinkler"], "difficulty": { "start": 3.0, "end": 5.0 } }
  ],
  "afterLastChapter": { "repeatFrom": "suburbs", "remixDifficultyBonus": 1.0, "remixModifiers": ["rain", "full_moon", "holiday"] }
}
```

More chapter ideas: harbor, mall loading docks, farm, ski resort, amusement park at closing, airport parking. A theme is mostly data: a palette, which models stand in for `House`/`Fence`/`Hedge` (tent, food stall, dorm), and its chunk pool. Today's `Wall`/`Decoration` enums are suburb-specific, so they need either more values or a per-theme mapping from tile char to model builder.

## 5. Missions and difficulty

**Mission goals** (each a small data-driven class, rolled by seed from what the chapter allows):

| Goal | Example | Stars |
| --- | --- | --- |
| Haul | Bring home 300 Scraps of loot | ★ target, ★★ 1.5×, ★★★ 2× |
| Fetch | Find the golden fork and get home | ★★★ without being spotted |
| Clean sweep | Search all 6 bins on this street | ★★★ under 2 minutes |
| Ghost | Get home with 3 items, never Alert | Stars by items |
| Delivery | Bring 3 hot dogs to the crow on the roof | Stars by time |
| Boss night | Steal from the bear's cooler (campsite) | Every 10th level, hand-tuned |

**Difficulty:** one number `d` (1–5+) per level drives map size, active guard and light sockets, timer length, loot target and which threats may appear.

```
d = lerp(chapter.start, chapter.end, missionIndex / missions)   // slow rise through the chapter
  + sawtooth: +0.6 every 5th mission, −0.4 right after it        // Candy Crush style "hard level, then a breather"
  + remixTier * remixDifficultyBonus
```

**Curated seeds (recommended):** for the first chapter (and boss levels), an offline tool generates ~200 seeds per slot, scores them (route length, loot spread, chokepoints) and we pick the best. Picks are stored as `"seedOverride"` in the chapter config. Later levels use the formula directly. This gives a polished start without hand-building maps.

## 6. Unlocks config

```json
// Data/progression/unlocks.json
{
  "unlocks": [
    { "atLevel": 3,  "type": "mechanic",  "id": "sneak",        "tutorial": "tut_sneak" },
    { "atLevel": 5,  "type": "threat",    "id": "dog",          "intro": true },
    { "atLevel": 8,  "type": "perk",      "id": "soft_paws" },
    { "atLevel": 12, "type": "character", "id": "chonk" },
    { "atLevel": 20, "type": "chapter",   "id": "campsite" },
    { "atLevel": 25, "type": "character", "id": "whisper" },
    { "atLevel": 40, "type": "character", "id": "zoom" },
    { "atLevel": 60, "type": "character", "id": "grandpa" }
  ]
}
```

- `atLevel` is the global level number (levels are numbered across chapters, like Candy Crush). An alternative key `"atChapterComplete": "suburbs"` is handy for chapter rewards.
- A threat only appears in generated levels after its unlock level, so new enemies are introduced one at a time, with a gentle intro level.
- Character and perk stats stay in their own files (`characters.json`, `perks.json`); this file only says *when*.

## 7. What has to change in the code

1. Parse chunk `tags`, add `sockets` and `size` in lot units; split today's `Chunk` into `ChunkTemplate` (piece) and `TileMap` (built level).
2. Add `Rng` (PCG32 with `Fork`), `StableHash`, `LevelGenerator`, and the golden-snapshot test project.
3. Add `Data/progression/chapters.json`, `unlocks.json`; a small `Progression` service that answers "what is level N" and "what is unlocked at N".
4. Make `Scenery` theme-aware and salt its `Hash` with the level seed so the same chunk looks different in different levels.
5. Leave `NightSky`'s `Random(11)` alone (cosmetic), or move it to `Rng` for consistency.

## 8. Decision: missions plus Endless nights

Decided Dec 3, 2026 (also recorded in GAME_DESIGN.md):

- **Missions** on the chapter map are the main progression: fixed seeds, one goal, 1–3 stars, unlocks by level number.
- **Endless nights** keep the roguelite push-your-luck raid: pick any reached chapter, the generator runs with a random seed and the chapter's current difficulty, no goal.
- **No Daily Raid for now.** It would only need a date-based seed, so it can return later without generator changes.

# Raccoon Raid

A top-down stealth extraction roguelite for Android, built with C# on .NET 10 and [MonoGame](https://monogame.net) 3.8.6.
The design lives in [docs/GAME_DESIGN.md](docs/GAME_DESIGN.md).

**Current state: milestone 1, the movement prototype, plus seeded level generation.** A smooth low-poly, toon-shaded raccoon in a generated
suburb street (level N is always the same map, see [docs/LEVEL_GENERATION.md](docs/LEVEL_GENERATION.md)) with walk-in houses, always-visible
on-screen controls (movement pad and Sneak button), movement noise, a third-person camera behind the raccoon, and grid tile collision.
Rendering is real 3D (smooth low-poly with toon shading and outlines); all gameplay runs on the flat 2D tile grid. Models are generated in code,
except rigged characters, which are GLB files made by scripts in [tools/blender](tools/blender) and embedded as resources (no content pipeline).
A placeholder animal control worker stands near the start to show the GLB path.

![Third-person view on the street: brick, concrete and plank houses](docs/screenshot-front-yard.png)
![Inside a house: the roof fades but the walls stay, so you explore room by room](docs/screenshot-indoors.png)
![Level 15 from above with roofs hidden (--plan): L, T and U shaped houses with their rooms and furniture](docs/screenshot-level-plan.png)

## Projects

| Project | What it is |
| --- | --- |
| `Raccoon.Core` | All game code. Shared by both platforms. |
| `Raccoon.Android` | The Android app (`net10.0-android`). Set this as the startup project to deploy to a phone or emulator. |
| `Raccoon.DesktopGL` | The same game in a desktop window, for quick testing on a PC. A mouse drag works like a finger. |
| `Raccoon.Tests` | Fast checks without graphics: level N always gives the same map (golden fingerprints), every level is playable, house rules hold. |

## Opening and running

1. Install Visual Studio 2026 (or 2022 17.14+) with the **.NET Multi-platform App UI / Android** workload, which brings the .NET 10 SDK, Android SDK and an emulator.
2. Open `Raccoon.sln`.
3. Set **Raccoon.Android** as the startup project, pick a device or emulator, and press F5.
   To try it on the PC instead, run **Raccoon.DesktopGL**.

From the command line:

```
dotnet build Raccoon.Android -t:Run        # build, install and start on a connected device
dotnet run --project Raccoon.DesktopGL     # desktop window
dotnet run --project Raccoon.DesktopGL -- --demo --capture shot.png --capture-frame 300   # scripted run + screenshot
dotnet run --project Raccoon.DesktopGL -- --level 15 --plan --capture plan.png --capture-frame 10   # whole level from above, roofs hidden
dotnet run --project Raccoon.DesktopGL -- --house 2         # start inside house 2
dotnet test Raccoon.Tests                                   # generation and determinism tests
```

On desktop, `[` and `]` (or PageUp and PageDown) step through the levels; the window title shows the level, chapter, difficulty and seed.

## Controls

| Touch | Mouse (desktop) | Keyboard |
| --- | --- | --- |
| Push the movement pad (bottom left) to run at full speed | Drag on the pad | WASD / arrows |
| Tap Sneak (bottom right) to toggle slow, quiet movement | Click it | Space (toggle) or hold Ctrl |
| Hold Sprint (left of Sneak) to run faster, and much louder | Hold the click | Hold Shift |
| Drag on the right half of the screen to turn the camera | Drag | Q / R |

Up on the pad always means away from the camera. The camera swings round behind the raccoon as it runs.
The knob turns orange when running and blue when sneaking. Movement makes noise, drawn as a ring on the ground once a second:
running rings reach 3 tiles, sneaking rings only 0.9 tiles. Threats that will listen for it come in week 3.

## Code layout

Folders follow the modules in the design doc.

* `Core/` — `RaccoonGame` (game loop and drawing), `NightSky` (dark blue gradient with twinkling stars), `ThirdPersonCamera` (behind and above the raccoon), `Input/TouchControls` (movement pad, Sneak toggle, camera drag).
* `Meta/Progression.cs` — level numbers to chapter, mission, difficulty and seed, from `Data/progression/chapters.json`.
* `World/Rng.cs` — the generator's own random numbers (PCG32 with named forks) and stable hashing; never `System.Random` or `GetHashCode` for anything seeded.
* `World/LevelGenerator.cs` — builds a level from its seed: street, lots on both sides, yards, den and spawn; checks that every room can be reached.
* `World/HousePlanner.cs` — one single-floor house per lot: main block (living room, kitchen, bathroom, one or two bedrooms) plus optional garage with driveway, side room and back wing (L, T and U shapes), doorways between rooms, front and back door (one may be locked), furniture that never blocks a room, and a wall material (planks, brick, concrete, stucco).
* `World/Chunk.cs` — the level as gameplay sees it: tile layers, walls and doors on tile edges, houses and rooms, and collision queries (boxes per tile).
* `World/Scenery.cs` — turns one area of the level into simple shapes (lawn, paths, driveways, road and curb, hedges, fences (wood, metal bars, brick wall, chain-link), trees, bushes, flowers, floors per room type, walls with material detail, doors, windows, porch lights, furniture, a gable roof per house wing).
  Roofs and tree crowns are separate meshes that fade out while they stand between the camera and the raccoon. Walls are always solid; indoors `Rendering/RoomLids.cs` keeps every room but the raccoon's own dark, and the camera stays inside that room, so a house is explored room by room.
* `World/WorldStreamer.cs` — loads the scenery of 16×16-tile sectors near the raccoon on a worker thread and frees far ones; `IsActive` is there for NPCs to sleep when far away.
* `World/Doors.cs` — outer doors as moving panels: swing open when walked into, rattle and show a padlock when locked.
* `World/Backdrop.cs` — scenery past the map edge (the street running on to road barriers, more houses and trees), looks only.
* `Rendering/` — `SceneMesh` bakes toon shading into vertex colors for static scenery and adds an outline hull; `ToonMesh` holds smooth spheres and tubes. Characters go through `CharacterMesh` + `CharacterRenderer`: a skinned mesh uploaded once and posed by bone matrices each frame with MonoGame's built-in `SkinnedEffect` (two draw calls per character). The procedural raccoon is one rigid part per bone; an imported rigged model (glTF/GLB) would fill the same `CharacterMesh`. Only built-in effects are used, so there are no shaders to build.
* `Actors/RaccoonController.cs` — full-speed or sneak movement, movement noise, axis-separated collision with corner slipping.
* `Gameplay/NoiseSystem.cs` — active noise circles; threats will ask it whether they hear the raccoon.
* `Actors/RaccoonModel.cs` — the raccoon hero (styled after the reference sprite sheet: chibi head, mask, striped tail, boots, gloves, red scarf) built from rounded parts (one bone each, uploaded once) and animated in code: run cycle, lean and bob, crouch when sneaking, tail sway, fluttering scarf, blinking.

## Todo liste

* Make interior walls ot trasparent so we have to actually explore every house. Also no need to see outside. Maybe make windows actually transparent
* Add trash cans in backyard, trash bags in front of house
* Make proof of concemt NPC AI - animal control, later make it react to seeing/hearing raccoon
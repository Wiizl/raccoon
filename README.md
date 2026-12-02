# Raccoon Raid

A top-down stealth extraction roguelite for Android, built with C# on .NET 10 and [MonoGame](https://monogame.net) 3.8.6.
The design lives in [docs/GAME_DESIGN.md](docs/GAME_DESIGN.md).

**Current state: milestone 1, the movement prototype.** A smooth low-poly, toon-shaded raccoon on one hand-made test chunk, always-visible
on-screen controls (movement pad and Sneak button), movement noise, a third-person camera behind the raccoon, and grid tile collision.
Rendering is real 3D (smooth low-poly with toon shading and outlines); all gameplay runs on the flat 2D tile grid. Every model is generated in code,
so there is no content pipeline or art assets to build.

![Third-person view on the street](docs/screenshot-front-yard.png)
![House fades while it is between the camera and the raccoon](docs/screenshot-roof-fade.png)

## Projects

| Project | What it is |
| --- | --- |
| `Raccoon.Core` | All game code. Shared by both platforms. |
| `Raccoon.Android` | The Android app (`net10.0-android`). Set this as the startup project to deploy to a phone or emulator. |
| `Raccoon.DesktopGL` | The same game in a desktop window, for quick testing on a PC. A mouse drag works like a finger. |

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
```

## Controls

| Touch | Mouse (desktop) | Keyboard |
| --- | --- | --- |
| Push the movement pad (bottom left) to run at full speed | Drag on the pad | WASD / arrows |
| Tap Sneak (bottom right) to toggle slow, quiet movement | Click it | Space (toggle) or hold Shift |
| Drag on the right half of the screen to turn the camera | Drag | Q / R |

Up on the pad always means away from the camera. The camera swings round behind the raccoon as it runs.
The knob turns orange when running and blue when sneaking. Movement makes noise, drawn as a ring on the ground once a second:
running rings reach 3 tiles, sneaking rings only 0.9 tiles. Threats that will listen for it come in week 3.

## Code layout

Folders follow the modules in the design doc.

* `Core/` — `RaccoonGame` (game loop and drawing), `NightSky` (dark blue gradient with twinkling stars), `ThirdPersonCamera` (behind and above the raccoon), `Input/TouchControls` (movement pad, Sneak toggle, camera drag).
* `World/Chunk.cs` — loads a chunk from `Data/chunks/*.json` (a JSON grid with ground, walls and decoration layers plus an object layer) and answers collision queries: one or more boxes per tile.
* `World/Scenery.cs` — turns every tile into simple shapes (lawn, stone path, road and curb, hedges, picket fences, trees, bushes, flowers, houses with gable roofs, windows, door and porch light).
  House tops and tree crowns are separate meshes that fade out while they stand between the camera and the raccoon.
* `Rendering/` — `SceneMesh` bakes toon shading into vertex colors for static scenery and adds an outline hull; `ToonMesh` (smooth spheres and tubes) and `ToonBatch` shade the animated raccoon each frame. Only MonoGame's built-in `BasicEffect` is used, so there are no shaders to build.
* `Actors/RaccoonController.cs` — full-speed or sneak movement, movement noise, axis-separated collision with corner slipping.
* `Gameplay/NoiseSystem.cs` — active noise circles; threats will ask it whether they hear the raccoon.
* `Actors/RaccoonModel.cs` — the raccoon hero (styled after the reference sprite sheet: chibi head, mask, striped tail, boots, gloves, red scarf) built from rounded parts and animated in code: run cycle, lean and bob, crouch when sneaking, tail sway, fluttering scarf, blinking.

# Raccoon Raid

A top-down stealth extraction roguelite for Android, built with C# on .NET 10 and [MonoGame](https://monogame.net) 3.8.6.
The design lives in [docs/GAME_DESIGN.md](docs/GAME_DESIGN.md).

**Current state: milestone 1, the movement prototype.** A voxel raccoon on one hand-made test chunk, a floating
virtual joystick, a fixed tilted 3D camera that follows the raccoon, and grid tile collision.
Rendering is real 3D (voxels); all gameplay runs on the flat 2D tile grid. Every model is generated in code,
so there is no content pipeline or art assets to build.

![Front yard](docs/screenshot-front-yard.png)
![Roof fades while the raccoon is behind the house](docs/screenshot-roof-fade.png)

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
| Light push on the stick (left side of the screen) to sneak | Short drag | WASD / arrows + Shift |
| Push further to run | Long drag | WASD / arrows |

The stick floats: it appears where your thumb lands and follows it if it slides past the rim.
The inner circle marks the sneak zone; the knob turns orange when you run.
The right side of the screen is kept free for the context button (later milestones).

## Code layout

Folders follow the modules in the design doc.

* `Core/` — `RaccoonGame` (game loop and drawing), `FollowCamera` (fixed 55° tilt, never rotates, leads in the direction of travel), `Input/VirtualJoystick`.
* `World/Chunk.cs` — loads a chunk from `Data/chunks/*.json` (a JSON grid with ground, walls and decoration layers plus an object layer) and answers collision queries: one or more boxes per tile.
* `World/VoxelWorld.cs` — maps every tile to voxels at 16 voxels per tile (lawn, paths, road and curb, hedges, fences, trees, bushes, houses with windows, door and porch light).
  House tops and tree crowns are separate meshes that fade out while the raccoon is behind them.
* `World/Voxels/` — `VoxelGrid`, the shared `Palette`, and `VoxelMesh`, which removes hidden faces and merges same-colored faces (greedy meshing) so the whole chunk is one draw call.
* `Actors/RaccoonController.cs` — sneak/run movement, axis-separated collision with corner slipping.
* `Actors/RaccoonModel.cs` — the raccoon in voxel parts (body, head, legs, tail rings) animated in code: leg swing, bob, tail wag, squash and stretch, crouch when sneaking, blinking.

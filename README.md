# Raccoon

A 2D platformer for Android, built with C# on .NET 10 and [MonoGame](https://monogame.net) 3.8.6.
You play a raccoon made of low-poly shapes, and it runs in whatever direction you slide your finger.

The world is rendered in real 3D and viewed from a tilted side-on camera, so it has a "2.5D" look:
faceted shapes, soft two-tone cel shading, dark outlines and hazy hills in the distance.
Every model is built from primitives in code, so there is no content pipeline or art assets to build.

![Idle](docs/screenshot-idle.png)
![Jumping](docs/screenshot-jump.png)

## Projects

| Project | What it is |
| --- | --- |
| `Raccoon.Core` | All game code (rendering, level, player, input). Shared by both platforms. |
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
```

## Controls

| Touch | Mouse (desktop) | Keyboard |
| --- | --- | --- |
| Slide left or right to run | Drag left or right | ← → or A D |
| Slide or flick up to jump | Drag up | Space, ↑ or W |
| Quick tap to hop | Click | |
| Slide down to fall faster | Drag down | ↓ or S |

The stick floats: it starts wherever your finger lands and follows the finger if it slides far, so reversing direction is instant.

## How the look is made

* `Rendering/Shapes.cs` builds faceted spheres, cones, cylinders and boxes.
* `Rendering/Toon.cs` lights each triangle on the CPU with a soft two-band ramp, cool shadows, a rim light on the raccoon and distance haze.
  This keeps the GPU side to MonoGame's built-in `BasicEffect`, so there are no shaders to compile.
* Outlines use the "inverted hull" trick: a slightly larger copy of each shape is drawn in a dark color with its front faces culled.
* `World/RaccoonModel.cs` assembles the raccoon from about 30 shapes and animates the run cycle, jump pose, ringed tail, blinking and squash and stretch.
* `World/Level.cs` holds the test level layout and bakes the static scenery into vertex buffers once.

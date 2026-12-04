# Blender model generators

Scripts that build placeholder models in Blender from code, so they can be regenerated and tweaked without a .blend file.

| Script | Output |
| --- | --- |
| `animal_control_npc.py` | `Raccoon.Core/Content/Models/animal_control.glb`: blocky animal control worker with a catch pole |

Run with Blender 4.2 or newer (tested with 5.3), or with the `bpy` pip module (Python 3.13):

```
blender --background --python tools/blender/animal_control_npc.py -- --preview out/
python tools/blender/animal_control_npc.py --preview out/          # after: pip install bpy pillow
```

`--preview DIR` also renders a contact sheet and an animated GIF of the four clips (Pillow needed for those two).

![Animal control placeholder: rest pose from four sides, then Idle, Walk, Run and Alert](../../docs/npc-animal-control.png)

## animal_control.glb

- 1,776 triangles, 23 bones, one mesh, one material, one 16x16 palette texture (nearest filtering), about 310 KB.
- Meters, 1.8 m tall, origin between the feet, facing +Z, Y up. The game is in tiles (a door is 1.04 tiles), so scale by about 0.53.
- Bones: `Root`, `Hips`, `Spine`, `Chest`, `Neck`, `Head`, and per side (`.L` / `.R`) `Shoulder`, `UpperArm`, `LowerArm`, `Hand`,
  `UpperLeg`, `LowerLeg`, `Foot`, `Toes`, plus `Prop.R` under `Hand.R` holding the catch pole. No finger bones, so it stays far
  under MonoGame's 72-bone `SkinnedEffect` limit and a real model or extra clips can reuse the same skeleton.
- Every vertex is weighted 100% to one bone (rigid parts), so it maps directly onto `CharacterVertex` with one bone index.
- Clips, all in place and looping at 24 fps: `Idle` (3 s), `Walk` (1.17 s), `Run` (0.67 s), `Alert` (4 s: crouch, raise the pole, look left then right).

In game it is loaded by `Rendering/GlbModel.cs` (embedded resource, parsed on the CPU, uploaded as a `CharacterMesh` with an
outline hull) and drawn by `CharacterRenderer` like the raccoon. `Actors/AnimalControlNpc.cs` is a test worker placed a few tiles
ahead of the raccoon at the start: it idles and plays Alert every few seconds. `--npc-clip Walk` (desktop) holds it on one clip.

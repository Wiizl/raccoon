using Microsoft.Xna.Framework;

namespace Raccoon.World.Voxels;

/// <summary>
/// The one shared voxel palette (docs/GAME_DESIGN.md, "Art direction"): night blues and purples with warm lights.
/// Index 0 is empty. Lit colors (windows, porch lights) skip face shading so they read as glowing.
/// </summary>
public static class Palette
{
    public const byte Empty = 0;
    // Ground
    public const byte Grass = 1, GrassDark = 2, GrassLight = 3;
    public const byte Path = 4, PathGap = 5;
    public const byte Dirt = 6, DirtDark = 7;
    public const byte Deck = 8, DeckDark = 9;
    public const byte Sidewalk = 10, SidewalkSeam = 11;
    public const byte Road = 12, RoadLine = 13;
    public const byte Drain = 14, DrainBar = 15;
    // Walls and props
    public const byte Hedge = 16, HedgeLight = 17;
    public const byte Wall = 18, WallTrim = 19, Door = 20, WindowLit = 21, WindowDark = 22, PorchLight = 23;
    public const byte Roof = 24, RoofDark = 25, RoofRidge = 26;
    public const byte Fence = 27, FenceDark = 28, FenceCap = 29;
    public const byte Trunk = 30, Leaves = 31, LeavesLight = 32, LeavesDark = 33;
    public const byte Bush = 34, BushLight = 35;
    public const byte Stem = 36, FlowerPink = 37, FlowerYellow = 38, FlowerLilac = 39;
    // Raccoon
    public const byte Fur = 40, FurLight = 41, FurDark = 42, Mask = 43, Muzzle = 44, Eye = 45, Nose = 46, Belly = 47;

    public static readonly Color[] Colors = Build();

    public static bool IsLit(byte c) => c is WindowLit or PorchLight;

    private static Color[] Build()
    {
        var p = new Color[256];
        p[Grass] = new(52, 86, 80); p[GrassDark] = new(44, 76, 72); p[GrassLight] = new(66, 104, 90);
        p[Path] = new(104, 102, 122); p[PathGap] = new(78, 76, 96);
        p[Dirt] = new(84, 64, 70); p[DirtDark] = new(66, 50, 58);
        p[Deck] = new(116, 86, 80); p[DeckDark] = new(94, 68, 66);
        p[Sidewalk] = new(98, 102, 124); p[SidewalkSeam] = new(78, 82, 104);
        p[Road] = new(42, 44, 62); p[RoadLine] = new(196, 178, 112);
        p[Drain] = new(18, 18, 28); p[DrainBar] = new(84, 86, 106);
        p[Hedge] = new(38, 80, 66); p[HedgeLight] = new(52, 100, 78);
        p[Wall] = new(140, 124, 152); p[WallTrim] = new(176, 164, 186); p[Door] = new(96, 62, 66);
        p[WindowLit] = new(255, 206, 116); p[WindowDark] = new(50, 56, 88); p[PorchLight] = new(255, 228, 150);
        p[Roof] = new(98, 66, 108); p[RoofDark] = new(84, 56, 94); p[RoofRidge] = new(66, 44, 76);
        p[Fence] = new(146, 112, 100); p[FenceDark] = new(124, 94, 86); p[FenceCap] = new(166, 132, 116);
        p[Trunk] = new(92, 66, 64); p[Leaves] = new(40, 82, 72); p[LeavesLight] = new(54, 102, 84); p[LeavesDark] = new(30, 64, 60);
        p[Bush] = new(44, 96, 74); p[BushLight] = new(60, 118, 88);
        p[Stem] = new(50, 100, 70); p[FlowerPink] = new(232, 146, 184); p[FlowerYellow] = new(240, 214, 124); p[FlowerLilac] = new(184, 166, 244);
        p[Fur] = new(150, 150, 168); p[FurLight] = new(196, 196, 210); p[FurDark] = new(66, 64, 80);
        p[Mask] = new(34, 32, 44); p[Muzzle] = new(236, 234, 242); p[Eye] = new(250, 250, 255); p[Nose] = new(20, 18, 26); p[Belly] = new(176, 174, 192);
        return p;
    }
}

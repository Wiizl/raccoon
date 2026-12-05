// Desktop entry point. Optional arguments for automated checks:
//   --capture <file.png>  render, save a screenshot after a few seconds, then exit
//   --capture-frame <n>   which frame to capture (default 260)
//   --demo                drive the raccoon with a scripted stick instead of real input
//   --preview <degrees>   close-up camera on the raccoon from this angle (0 = in front, 90 = its left side)
//   --pose idle|sneak|run hold a pose for the preview (sneak and run move the raccoon east); leave walks out of a front door (camera vs. houses); fusebox walks up to a fuse box and cuts its wires
//   --level <n>           start on level n (default 1); [ and ] switch levels while playing
//   --house <n>           start inside house n, behind its front door
//   --overview            camera high above the whole level; --plan does the same with roofs hidden (floor plans)
//   --npc-clip <name>     hold the test animal control worker on one clip: Idle, Walk, Run or Alert
//   --splash              show the title art at start (on by default with no arguments; the flags above skip it)
string? capture = null;
int frame = 260;
bool demo = false;
float? preview = null;
string? pose = null;
int level = 1;
int? house = null;
bool overview = false, roofs = true;
bool splash = args.Length == 0;
string? npcClip = null;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--capture" && i + 1 < args.Length) capture = args[++i];
    else if (args[i] == "--demo") demo = true;
    else if (args[i] == "--capture-frame" && i + 1 < args.Length) frame = int.Parse(args[++i]);
    else if (args[i] == "--preview" && i + 1 < args.Length) preview = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
    else if (args[i] == "--pose" && i + 1 < args.Length) pose = args[++i];
    else if (args[i] == "--level" && i + 1 < args.Length) level = int.Parse(args[++i]);
    else if (args[i] == "--house" && i + 1 < args.Length) house = int.Parse(args[++i]);
    else if (args[i] == "--overview") overview = true;
    else if (args[i] == "--plan") { overview = true; roofs = false; }
    else if (args[i] == "--splash") splash = true;
    else if (args[i] == "--npc-clip" && i + 1 < args.Length) npcClip = args[++i];
}

using var game = new Raccoon.RaccoonGame { CapturePath = capture, CaptureFrame = frame, DemoMode = demo, PreviewAngle = preview, PreviewPose = pose, StartLevel = level, Overview = overview, OverviewRoofs = roofs, SpawnInHouse = house, ShowSplash = splash, NpcClip = npcClip };
game.Run();

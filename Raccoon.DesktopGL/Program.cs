// Desktop entry point. Optional arguments for automated checks:
//   --capture <file.png>  render, save a screenshot after a few seconds, then exit
//   --capture-frame <n>   which frame to capture (default 260)
//   --demo                drive the raccoon with a scripted stick instead of real input
//   --preview <degrees>   close-up camera on the raccoon from this angle (0 = in front, 90 = its left side)
//   --pose idle|sneak|run hold a pose for the preview (sneak and run move the raccoon east)
string? capture = null;
int frame = 260;
bool demo = false;
float? preview = null;
string? pose = null;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--capture" && i + 1 < args.Length) capture = args[++i];
    else if (args[i] == "--demo") demo = true;
    else if (args[i] == "--capture-frame" && i + 1 < args.Length) frame = int.Parse(args[++i]);
    else if (args[i] == "--preview" && i + 1 < args.Length) preview = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
    else if (args[i] == "--pose" && i + 1 < args.Length) pose = args[++i];
}

using var game = new Raccoon.RaccoonGame { CapturePath = capture, CaptureFrame = frame, DemoMode = demo, PreviewAngle = preview, PreviewPose = pose };
game.Run();

// Desktop entry point. Optional arguments for automated checks:
//   --capture <file.png>  render, save a screenshot after a few seconds, then exit
//   --demo                drive the raccoon with a scripted stick instead of real input
//   --capture-frame <n>   which frame to capture (default 260)
string? capture = null;
int frame = 260;
bool demo = false;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--capture" && i + 1 < args.Length) capture = args[++i];
    else if (args[i] == "--demo") demo = true;
    else if (args[i] == "--capture-frame" && i + 1 < args.Length) frame = int.Parse(args[++i]);
}

using var game = new Raccoon.RaccoonGame { CapturePath = capture, CaptureFrame = frame, DemoMode = demo };
game.Run();

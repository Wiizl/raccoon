// Desktop entry point. Optional arguments for automated checks:
//   --capture <file.png>  render, save a screenshot after a few seconds, then exit
//   --demo                drive the raccoon with a scripted swipe instead of real input
string? capture = null;
bool demo = false;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--capture" && i + 1 < args.Length) capture = args[++i];
    else if (args[i] == "--demo") demo = true;
}

using var game = new Raccoon.RaccoonGame { CapturePath = capture, DemoMode = demo };
game.Run();

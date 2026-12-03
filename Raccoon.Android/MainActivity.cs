using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Microsoft.Xna.Framework;

namespace Raccoon.Android;

[Activity(
    Label = "@string/app_name",
    MainLauncher = true,
    Icon = "@drawable/icon",
    Theme = "@style/RaccoonTheme",
    AlwaysRetainTaskState = true,
    LaunchMode = LaunchMode.SingleInstance,
    // Starts upright for the title art; the game turns the screen to landscape when the splash ends (OnCreate).
    ScreenOrientation = ScreenOrientation.Portrait,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenSize
)]
public class MainActivity : AndroidGameActivity
{
    private RaccoonGame? _game;
    private View? _view;

    protected override void OnCreate(Bundle? bundle)
    {
        base.OnCreate(bundle);

        _game = new RaccoonGame();
        _game.SplashFinished += () => RunOnUiThread(() => RequestedOrientation = ScreenOrientation.SensorLandscape);
        _view = (View)_game.Services.GetService(typeof(View))!;

        SetContentView(_view);
        HideSystemBars();
        _game.Run();
    }

    // Android shows the bars again after dialogs, the app switcher or a swipe; hide them whenever we get focus back.
    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) HideSystemBars();
    }

    /// <summary>
    /// Full screen ("sticky immersive"): no status bar or navigation bar. Swiping in from an edge shows them for a
    /// moment over the game, and they hide again by themselves. Android 11+ uses WindowInsetsController; older versions
    /// the legacy system UI flags.
    /// </summary>
    private void HideSystemBars()
    {
        var window = Window;
        if (window == null) return;
        if (System.OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            // Draw behind where the bars were (Android 15+ always does this, and drops the call).
            if (!System.OperatingSystem.IsAndroidVersionAtLeast(35)) window.SetDecorFitsSystemWindows(false);
            var controller = window.InsetsController;
            if (controller == null) return;
            controller.Hide(WindowInsets.Type.SystemBars());
            controller.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
        }
        else
        {
#pragma warning disable CA1422 // the legacy flags are what Android 6-10 understand
            window.DecorView.SystemUiVisibility = (StatusBarVisibility)(
                SystemUiFlags.ImmersiveSticky | SystemUiFlags.Fullscreen | SystemUiFlags.HideNavigation |
                SystemUiFlags.LayoutStable | SystemUiFlags.LayoutFullscreen | SystemUiFlags.LayoutHideNavigation);
#pragma warning restore CA1422
        }
    }
}

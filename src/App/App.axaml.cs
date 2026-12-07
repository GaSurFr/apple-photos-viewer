using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using App.ViewModels;
using App.Views;

namespace App;

public partial class App : Application
{
    /// <summary>
    /// Set explicitly by tools/HeadlessPreview/Program.cs (before any window is created) and by
    /// tests/PhotosEngine.Tests/AvaloniaTestSetup.cs (module initializer, runs before any test), never
    /// read-written by the app itself when run normally. Same convention as MainWindow's own
    /// StartupLibraryPathOverride (a flag the real app never needs, only dev/test callers).
    ///
    /// PhotoDetailWindow checks this before ever constructing the real NativeWebView-based embedded
    /// video player (see PhotoDetailWindow.OnCurrentAssetChanged): a NativeWebView is, like the
    /// LibVLCSharp VideoView tried earlier in this project's video-playback story, a real native
    /// control-host surface (unlike FFMediaElement.Avalonia's software WriteableBitmap) — exactly the
    /// kind of component that hung this project's headless Skia render indefinitely the first time,
    /// with no way back then to tell a sandbox artifact from a real bug. This flag exists so that
    /// mistake is never repeated: while it's true, PhotoDetailWindow goes straight to the "open in
    /// system player" fallback for every video, without ever touching the real control.
    /// </summary>
    public static bool IsHeadlessForTesting { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainViewModel(),
                // Dev/test convenience: pass a library path on the command line to skip the
                // remembered-path/folder-picker flow MainWindow otherwise runs on Opened.
                StartupLibraryPathOverride = desktop.Args is { Length: > 0 } args ? args[0] : null,
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}

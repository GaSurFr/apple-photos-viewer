using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;

namespace PhotosEngine.Tests;

/// <summary>
/// Any test touching an Avalonia Bitmap (ThumbnailCacheTests, via ImageLoader) needs Avalonia's
/// rendering platform initialized first — without it, Bitmap/WriteableBitmap construction fails
/// silently (caught by this codebase's own defensive try/catch, surfacing as a confusing null
/// rather than a clear error). Runs once per test assembly load.
/// </summary>
internal static class AvaloniaTestSetup
{
    [ModuleInitializer]
    public static void Initialize()
    {
        // No test currently constructs PhotoDetailWindow, but this guarantees it stays true for the
        // whole test run regardless — see App.IsHeadlessForTesting's doc comment: the real
        // NativeWebView-based embedded video player must never be instantiated here.
        App.App.IsHeadlessForTesting = true;

        AppBuilder.Configure<App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();
    }
}

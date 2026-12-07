// Dev-only diagnostic: renders MainWindow through Avalonia's headless Skia
// renderer and saves the result as a PNG. Lets this UI be visually checked
// in an environment with no usable real display/screen-recording access,
// without relying on a screenshot of the physical screen.
//
// Usage: dotnet run --project tools/HeadlessPreview -- <libraryPath> <outputPng> [width] [height] [navTitle] [searchText] [detailIndex] [gamepadFlag] [viewMode]
// detailIndex, when given, renders PhotoDetailWindow (the fullscreen single-photo viewer) at that
// position in the current nav/search scope instead of MainWindow's grid.
// viewMode (9th arg): "AllPhotos" (default), "Months" or "Years" — sets MainViewModel.SelectedViewMode
// before the first capture, to check the 3 grid view modes added for the Apple-Photos-style
// Years/Months/All Photos toggle (see GridViewMode.cs). Ignored when detailIndex is given.

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using App.ViewModels;
using App.Views;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: HeadlessPreview <libraryPath> <outputPng> [width] [height]");
    return 1;
}

var libraryPath = args[0];
var outputPath = args[1];
var width = args.Length > 2 ? double.Parse(args[2]) : 1280;
var height = args.Length > 3 ? double.Parse(args[3]) : 800;
var selectNavTitle = args.Length > 4 ? args[4] : null;
var searchText = args.Length > 5 ? args[5] : null;

// Must be set before any window (in particular PhotoDetailWindow) is constructed — see
// App.IsHeadlessForTesting's doc comment: it keeps the real NativeWebView-based embedded video player
// from ever being instantiated under this headless Skia renderer, the same kind of native control-host
// surface that hung this tool indefinitely the first time (the since-removed LibVLCSharp VideoView).
App.App.IsHeadlessForTesting = true;

AppBuilder.Configure<App.App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var viewModel = new MainViewModel();

// Special sentinel to preview the drive-wait overlay, which otherwise only appears while
// MainWindow.axaml.cs is actually polling for a missing external drive (not reachable by loading any
// real/fake library — this bypasses LoadLibrary entirely).
if (libraryPath == "--drive-wait")
{
    viewModel.WaitingForDrivePath = "/Volumes/ExternalDrive/MaPhototheque.photoslibrary";
    viewModel.IsWaitingForDrive = true;
}
else
{
    viewModel.LoadLibrary(libraryPath);
}

// Same reasoning as --drive-wait above: the gamepad's B-button "quit?" overlay otherwise only appears
// via a real controller press, which this tool can't simulate — pass "--quit-confirm" as the 5th
// argument (selectNavTitle's slot) to force it on a real, already-loaded library.
if (selectNavTitle == "--quit-confirm")
{
    viewModel.IsQuitConfirmationVisible = true;
    selectNavTitle = null;
}

if (!string.IsNullOrEmpty(selectNavTitle))
{
    var item = viewModel.NavigationItems.FirstOrDefault(i => i.Title == selectNavTitle);
    if (item is null)
    {
        Console.Error.WriteLine($"Aucun élément de navigation nommé '{selectNavTitle}'.");
        return 1;
    }

    viewModel.SelectedNavigationItem = item;
}

if (searchText is not null)
{
    viewModel.SearchText = searchText;
}

// Dev-only override to visually check the gamepad hints bar (otherwise only toggled by a real
// gamepad press, which this headless preview cannot simulate): pass "gamepad" as the 8th argument.
var forceGamepadHints = args.Length > 7 && args[7] == "gamepad";

// "Months:2022" additionally simulates a year drill-down (as if a Years tile had been clicked),
// to check the breadcrumb/back button — DrillIntoYearCommand itself isn't reachable from this CLI.
if (args.Length > 8)
{
    var viewModeParts = args[8].Split(':', 2);
    if (Enum.TryParse<GridViewMode>(viewModeParts[0], ignoreCase: true, out var viewMode))
    {
        viewModel.SelectedViewMode = viewMode;
        if (viewModeParts.Length > 1 && int.TryParse(viewModeParts[1], out var drillYear))
        {
            viewModel.SelectedYearFilter = drillYear;
        }
    }
}

Window window;
if (args.Length > 6 && int.TryParse(args[6], out var detailIndex))
{
    if (detailIndex < 0 || detailIndex >= viewModel.DisplayedAssets.Count)
    {
        Console.Error.WriteLine($"Index {detailIndex} hors limites (0..{viewModel.DisplayedAssets.Count - 1}).");
        return 1;
    }

    var detailViewModel = new PhotoDetailViewModel(viewModel.DisplayedAssets, detailIndex)
    {
        IsGamepadHintsVisible = forceGamepadHints,
    };
    window = new PhotoDetailWindow
    {
        DataContext = detailViewModel,
        Width = width,
        Height = height,
    };
}
else
{
    viewModel.IsGamepadHintsVisible = forceGamepadHints;
    window = new MainWindow
    {
        DataContext = viewModel,
        Width = width,
        Height = height,
        // MainWindow.Opened runs its own startup flow (InitializeLibraryAsync), which would otherwise
        // race with/overwrite the --drive-wait sentinel's manually-set state above (it reads the real,
        // on-disk LibrarySettings — not this preview's business). A non-null override makes it resolve
        // immediately to a (nonexistent, harmless) path instead of touching IsWaitingForDrive/
        // WaitingForDrivePath. Every other preview mode already avoids this via LoadLibrary() having
        // set IsLibraryLoaded beforehand; --drive-wait is the one mode that doesn't load a library.
        StartupLibraryPathOverride = libraryPath == "--drive-wait" ? "--unused" : null,
    };
}

window.Show();

// Thumbnails (step 5) decode asynchronously; capture once right away — to show cells still
// popping in — and once after letting pending work settle, for a "steady state" reference.
if (window is MainWindow)
{
    var immediateFrame = window.CaptureRenderedFrame();
    immediateFrame?.Save(InsertSuffix(outputPath, "_immediate"));

    // Deliberately a blocking Thread.Sleep, not await Task.Delay: RunJobs() must be called from the
    // thread that owns Avalonia's Dispatcher, and an awaited Task.Delay's continuation is not
    // guaranteed to resume on that same thread (confirmed the hard way — this threw
    // "calling thread cannot access this object" once there was enough background work, i.e.
    // a library large enough, contending for the thread pool, to make the race visible).
    for (var i = 0; i < 100; i++)
    {
        Dispatcher.UIThread.RunJobs();
        System.Threading.Thread.Sleep(50);
    }
}

var frame = window.CaptureRenderedFrame();
if (frame is null)
{
    Console.Error.WriteLine("CaptureRenderedFrame() a renvoyé null — rien à enregistrer.");
    return 1;
}

frame.Save(outputPath);
Console.WriteLine($"Capture enregistrée : {outputPath}");
return 0;

static string InsertSuffix(string path, string suffix)
{
    var directory = System.IO.Path.GetDirectoryName(path) ?? "";
    var name = System.IO.Path.GetFileNameWithoutExtension(path);
    var extension = System.IO.Path.GetExtension(path);
    return System.IO.Path.Combine(directory, $"{name}{suffix}{extension}");
}

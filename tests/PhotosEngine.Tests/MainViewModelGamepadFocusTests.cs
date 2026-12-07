using App.ViewModels;

namespace PhotosEngine.Tests;

/// <summary>
/// Covers the pure, testable half of gamepad grid/nav-list navigation — see MainViewModel's
/// "Gamepad focus navigation" region. The actual XInput polling is Windows-only and unverifiable
/// in this environment (no physical controller); this only exercises the focus-index arithmetic and
/// the resulting IsFocused flags, which is everything that can be checked without real hardware.
/// </summary>
public class MainViewModelGamepadFocusTests : IDisposable
{
    private readonly string _libraryPath = Path.Combine(Path.GetTempPath(), $"GamepadFocusTests_{Guid.NewGuid():N}.photoslibrary");

    public MainViewModelGamepadFocusTests()
    {
        TestLibraryBuilder.Build(_libraryPath,
        [
            new TestLibraryBuilder.AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.jpg", "2023/06", DateTimeOffset.UtcNow),
            new TestLibraryBuilder.AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_0002.jpg", "2023/06", DateTimeOffset.UtcNow),
            new TestLibraryBuilder.AssetSpec("33333333-0000-0000-0000-000000000003", "IMG_0003.jpg", "2023/06", DateTimeOffset.UtcNow),
            new TestLibraryBuilder.AssetSpec("44444444-0000-0000-0000-000000000004", "IMG_0004.jpg", "2023/06", DateTimeOffset.UtcNow),
            new TestLibraryBuilder.AssetSpec("55555555-0000-0000-0000-000000000005", "IMG_0005.jpg", "2023/06", DateTimeOffset.UtcNow),
        ],
        []);
    }

    public void Dispose()
    {
        if (Directory.Exists(_libraryPath))
        {
            Directory.Delete(_libraryPath, recursive: true);
        }
    }

    private MainViewModel LoadViewModel()
    {
        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);
        return viewModel;
    }

    [Fact]
    public void GridFocus_StartsAtFirstThumbnail_WhenScopeLoads()
    {
        var viewModel = LoadViewModel();

        Assert.True(viewModel.Thumbnails[0].IsFocused);
        Assert.All(viewModel.Thumbnails.Skip(1), t => Assert.False(t.IsFocused));
    }

    [Fact]
    public void MoveFocusRight_AdvancesByOne_AndClampsAtTheLastThumbnail()
    {
        var viewModel = LoadViewModel();

        viewModel.MoveFocusRight();
        Assert.True(viewModel.Thumbnails[1].IsFocused);
        Assert.False(viewModel.Thumbnails[0].IsFocused);

        for (var i = 0; i < 10; i++)
        {
            viewModel.MoveFocusRight();
        }

        Assert.True(viewModel.Thumbnails[^1].IsFocused);
    }

    [Fact]
    public void MoveFocusLeft_AtTheFirstColumn_SwitchesToTheNavigationPaneInstead()
    {
        // Per the user's request: nowhere further left to go in the grid now means "leave for the nav
        // menu" rather than silently doing nothing — see MoveFocusLeft's remarks.
        var viewModel = LoadViewModel();

        viewModel.MoveFocusLeft();

        Assert.False(viewModel.IsGridFocusActive);
        Assert.False(viewModel.Thumbnails[0].IsFocused); // hidden, not shown twice at once, while the grid isn't the active pane
    }

    [Fact]
    public void MoveFocusLeft_NotAtTheFirstColumn_JustMovesWithinTheGrid()
    {
        var viewModel = LoadViewModel();
        viewModel.GridColumnsEstimate = 2;
        viewModel.MoveFocusRight(); // -> index 1, not a row start when there are 2 columns

        viewModel.MoveFocusLeft();

        Assert.True(viewModel.IsGridFocusActive);
        Assert.True(viewModel.Thumbnails[0].IsFocused);
    }

    [Fact]
    public void MoveFocusDown_StepsByGridColumnsEstimate()
    {
        var viewModel = LoadViewModel();
        viewModel.GridColumnsEstimate = 2;

        viewModel.MoveFocusDown();

        Assert.True(viewModel.Thumbnails[2].IsFocused);
    }

    [Fact]
    public void ActivateFocusedItem_OnGrid_RaisesActivateFocusedThumbnailRequested_WithTheFocusedIndex()
    {
        var viewModel = LoadViewModel();
        viewModel.MoveFocusRight();
        viewModel.MoveFocusRight();

        int? raisedIndex = null;
        viewModel.ActivateFocusedThumbnailRequested += i => raisedIndex = i;

        viewModel.ActivateFocusedItem();

        Assert.Equal(2, raisedIndex);
    }

    [Fact]
    public void SwitchToNavigationPane_MovesFocusUpDown_AcrossNavigationItems_InsteadOfTheGrid()
    {
        var viewModel = LoadViewModel();
        viewModel.SwitchToNavigationPane();

        Assert.False(viewModel.IsGridFocusActive);
        Assert.True(viewModel.NavigationItems[0].IsFocused); // "Tous"

        viewModel.MoveFocusDown();
        Assert.True(viewModel.NavigationItems[1].IsFocused); // "Années"
        Assert.False(viewModel.NavigationItems[0].IsFocused);

        // The grid's own focus ring is hidden while the nav pane is active (not shown twice at once —
        // see SwitchToNavigationPane's remarks) but its position isn't lost: switching back resumes it.
        Assert.False(viewModel.Thumbnails[0].IsFocused);
        viewModel.SwitchToGridPane();
        Assert.True(viewModel.Thumbnails[0].IsFocused);
    }

    [Fact]
    public void ActivateFocusedItem_OnNavigationPane_SelectsThatItemAsTheScope()
    {
        var viewModel = LoadViewModel();
        viewModel.SwitchToNavigationPane();
        viewModel.MoveFocusDown();
        viewModel.MoveFocusDown();
        viewModel.MoveFocusDown(); // -> "Souvenirs"

        viewModel.ActivateFocusedItem();

        Assert.Equal("Souvenirs", viewModel.SelectedNavigationItem?.Title);
        Assert.True(viewModel.IsShowingVacationsGrid);

        // Real user request: confirming a real scope from the nav list jumps the focus ring straight to
        // the grid, instead of leaving it on the nav list (needing a separate "move right" to get there).
        Assert.True(viewModel.IsGridFocusActive);
    }

    [Fact]
    public void ActivateFocusedItem_OnNavigationPane_OnRandomFavoritesSlideshowRow_RaisesTheRequestedEvent_InsteadOfSelectingIt()
    {
        var viewModel = LoadViewModel();
        viewModel.SwitchToNavigationPane();
        viewModel.MoveFocusDown();
        viewModel.MoveFocusDown(); // -> "Au hasard"

        var requested = false;
        viewModel.RandomFavoritesSlideshowRequested += () => requested = true;

        viewModel.ActivateFocusedItem();

        Assert.True(requested);
        Assert.NotEqual("Au hasard", viewModel.SelectedNavigationItem?.Title);
    }

    [Fact]
    public void PaneSwitching_RoundTrips_BetweenGridAndNavigation()
    {
        var viewModel = LoadViewModel();

        Assert.True(viewModel.IsGridFocusActive);
        viewModel.SwitchToNavigationPane();
        Assert.False(viewModel.IsGridFocusActive);
        viewModel.SwitchToGridPane();
        Assert.True(viewModel.IsGridFocusActive);
    }

    [Fact]
    public void MoveFocusRight_RaisesGridFocusChanged_WithTheNewIndex_SoTheViewCanScrollToIt()
    {
        var viewModel = LoadViewModel();
        var raisedIndexes = new List<int>();
        viewModel.GridFocusChanged += raisedIndexes.Add;

        viewModel.MoveFocusRight();
        viewModel.MoveFocusRight();

        Assert.Equal([1, 2], raisedIndexes);
    }

    [Fact]
    public void MoveFocusDown_OnNavigationPane_RaisesNavigationFocusChanged_WithTheNewIndex()
    {
        var viewModel = LoadViewModel();
        viewModel.SwitchToNavigationPane();
        var raisedIndexes = new List<int>();
        viewModel.NavigationFocusChanged += raisedIndexes.Add;

        viewModel.MoveFocusDown();

        Assert.Equal([1], raisedIndexes);
    }

    [Fact]
    public void SetColumnCount_ComputesTheThumbnailSize_ForExactlyThatManyColumns_WithinSliderBounds()
    {
        // Real user request: jump directly to a given column count instead of nudging the pixel size
        // and hoping it crosses a threshold — see MainViewModel.SetColumnCount's remarks.
        var viewModel = LoadViewModel();

        viewModel.SetColumnCount(6, availableWidth: 1200);
        Assert.Equal(194, viewModel.ThumbnailSize); // 1200/6 - 6px margin

        viewModel.SetColumnCount(1, availableWidth: 2000);
        Assert.Equal(660, viewModel.ThumbnailSize); // below the 3-6 range — clamps to 3 columns: 2000/3 - 6

        viewModel.SetColumnCount(10, availableWidth: 1200); // beyond the 3-6 range — clamps to 6 columns, same as the first case
        Assert.Equal(194, viewModel.ThumbnailSize);

        viewModel.SetColumnCount(0, availableWidth: 2000); // clamps to 3 columns, same as above
        Assert.Equal(660, viewModel.ThumbnailSize);
    }

    [Fact]
    public void DecreaseColumns_NeverGoesBelowThreeColumns()
    {
        // Real user request: 1 and 2 columns weren't useful enough to keep as stops.
        var viewModel = LoadViewModel();
        viewModel.GridColumnsEstimate = 3;

        viewModel.DecreaseColumns(availableWidth: 1200);

        Assert.Equal(394, viewModel.ThumbnailSize); // clamped to 3 columns: 1200/3 - 6, same as before the call
    }

    [Fact]
    public void SetColumnCount_FillsTheRow_EvenForAFewColumnsOnAWideTvScreen()
    {
        // Real user report: picking 3 columns left a gap on the right instead of filling the width — a
        // wide (TV) screen with few columns wants a bigger thumbnail than the old 320px cap allowed,
        // which silently shrank it below what 3 columns should actually be. 3840/3 - 6 = 1274, well
        // under the new, much higher cap, so nothing should clamp it here.
        var viewModel = LoadViewModel();

        viewModel.SetColumnCount(3, availableWidth: 3840);

        Assert.Equal(1274, viewModel.ThumbnailSize);
    }

    [Fact]
    public void SetColumnCount_NeverProducesACellWidthThatOverflowsTheAvailableWidth()
    {
        // Real user report: asking for 5 columns only rendered 4, with a gap on the right. An exact
        // availableWidth/columns division can land the computed cell width exactly on the available
        // width's boundary — fine in this test's own exact arithmetic, but sub-pixel/DPI-scale rounding
        // in the real rendered layout can then push the actual row a hair over, which is enough for the
        // WrapPanel to drop the last column. SetColumnCount must floor to a whole pixel first so
        // columns * (ThumbnailSize + margin) never exceeds availableWidth, whatever the division's
        // remainder — 1256/5 = 251.2, a case that doesn't divide evenly, is exactly the kind that broke.
        var viewModel = LoadViewModel();

        viewModel.SetColumnCount(5, availableWidth: 1256);

        const double thumbnailCellMargin = 6; // mirrors MainViewModel's own private constant
        var actualRowWidth = 5 * (viewModel.ThumbnailSize + thumbnailCellMargin);
        Assert.True(actualRowWidth <= 1256, $"5 columns at {viewModel.ThumbnailSize}px each take {actualRowWidth}px, more than the 1256px available.");
    }

    [Fact]
    public void JumpFocus_OnAFlatList_MovesBySeveralRows_ClampedToTheEnds()
    {
        // Real user request: LB/RB (JumpFocusBackward/Forward) should move several rows at once on a
        // flat list (Tous/Années) — faster than stepping one row at a time with the stick. GridColumnsEstimate
        // is 1 here (each "row" is a single item), so FastJumpRows alone already overshoots this small
        // fixture's 5 items — exactly the clamping JumpFocus/MoveGridFocus must do.
        var viewModel = LoadViewModel();
        viewModel.GridColumnsEstimate = 1;
        viewModel.MoveFocusRight(); // -> index 1

        viewModel.JumpFocusForward();
        Assert.True(viewModel.Thumbnails[^1].IsFocused); // clamped at the last thumbnail

        viewModel.JumpFocusBackward();
        Assert.True(viewModel.Thumbnails[0].IsFocused); // clamped back at the first
    }

    [Fact]
    public void SetColumnCount_DoesNothing_WhenTheRealGridWidthIsNotYetKnown()
    {
        var viewModel = LoadViewModel();
        var startSize = viewModel.ThumbnailSize;

        viewModel.SetColumnCount(3, availableWidth: 0);

        Assert.Equal(startSize, viewModel.ThumbnailSize);
    }

    [Fact]
    public void IncreaseColumns_And_DecreaseColumns_StepFromTheCurrentColumnEstimate()
    {
        var viewModel = LoadViewModel();
        viewModel.GridColumnsEstimate = 4; // simulates a real, already-measured layout at 4 columns

        viewModel.IncreaseColumns(availableWidth: 1200); // 4 -> 5 columns
        Assert.Equal(234, viewModel.ThumbnailSize); // 1200/5 - 6

        viewModel.GridColumnsEstimate = 5; // simulates the view re-measuring after the size change above
        viewModel.DecreaseColumns(availableWidth: 1200); // 5 -> 4 columns
        Assert.Equal(294, viewModel.ThumbnailSize); // 1200/4 - 6
    }

    [Fact]
    public void SetGridFocusToAsset_MovesFocusToThatAsset_RegardlessOfWhereItWasBeforeOpeningTheDetailViewer()
    {
        // Real user report: closing the photo/video detail viewer always left the grid focused/scrolled
        // wherever it was when the viewer was opened, even after navigating Next/Previous to a
        // different photo inside it — see MainWindow.OpenDetailWindow, which calls this by Uuid once
        // the viewer's dialog returns.
        var viewModel = LoadViewModel();
        Assert.True(viewModel.Thumbnails[0].IsFocused);

        viewModel.SetGridFocusToAsset(viewModel.Thumbnails[3].Uuid);

        Assert.True(viewModel.Thumbnails[3].IsFocused);
        Assert.False(viewModel.Thumbnails[0].IsFocused);
    }

    [Fact]
    public void SetGridFocusToAsset_DoesNothing_WhenTheAssetIsntInTheCurrentFocusItems()
    {
        var viewModel = LoadViewModel();

        viewModel.SetGridFocusToAsset("not-a-real-uuid");

        Assert.True(viewModel.Thumbnails[0].IsFocused); // unchanged
    }
}

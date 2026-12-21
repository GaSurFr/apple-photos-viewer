using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using App.Localization;
using App.Services;
using Avalonia.Data.Converters;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotosEngine;

namespace App.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "";

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial NavigationItemViewModel? SelectedNavigationItem { get; set; }

    [ObservableProperty]
    public partial MediaTypeFilter SelectedMediaTypeFilter { get; set; } = MediaTypeFilter.All;

    /// <summary>Which of the 3 Apple-Photos-style grid layouts is shown — see GridViewMode.cs.</summary>
    [ObservableProperty]
    public partial GridViewMode SelectedViewMode { get; set; } = GridViewMode.AllPhotos;

    /// <summary>
    /// Set only by <see cref="DrillIntoYear"/> (clicking a year tile in Years mode): filters
    /// <see cref="MonthGroups"/> down to that one year's months. Null means Months mode shows every
    /// month in the current scope — the state reached by the "Mois" toggle button directly, or by
    /// <see cref="ReturnToYears"/> on the way back out.
    /// </summary>
    [ObservableProperty]
    public partial int? SelectedYearFilter { get; set; }

    partial void OnSelectedViewModeChanged(GridViewMode value) => ResetFocusForCurrentMode();

    partial void OnIsShowingVacationsGridChanged(bool value) => ResetFocusForCurrentMode();

    partial void OnIsShowingLocationsMapChanged(bool value) => ResetFocusForCurrentMode();

    partial void OnSelectedYearFilterChanged(int? value)
    {
        // Real user report: drilling straight into an older year (Years tile → Months) showed the
        // right month headers and counts (RebuildMonthGroupShells counts every asset up front) but
        // "0 photos de chargé" — LoadMore's global, newest-first cursor hadn't gotten anywhere near
        // that year yet, and for an older year in a large library that could mean many "load more"
        // pages before it naturally got there. Realizing the whole selected year immediately fixes
        // this without reviving the original whole-library freeze PageSize/LoadMore guards against
        // (see PageSize's remarks): a single year is inherently a small slice of even a very large
        // library, not the tens-of-thousands-at-once case that caused that freeze.
        if (value is int year)
        {
            EnsureYearRealized(year);
        }

        RefreshVisibleMonthGroups();
    }

    /// <summary>Top bar's 3 view-mode buttons. Always resets any year drill-down — it's "top level" navigation.</summary>
    [RelayCommand]
    private void SetViewMode(GridViewMode mode)
    {
        SelectedYearFilter = null;
        SelectedViewMode = mode;
    }


    /// <summary>
    /// A Years-grid tile's click (or the gamepad confirming one — see ActivateFocusedItem): drills
    /// down into Months filtered to this year. Pairs with <see cref="ReturnToYears"/>. MainWindow
    /// plays a scale/fade transition on <see cref="SelectedViewMode"/> changing (see its
    /// "AnimateModeTransition" — the ViewModel itself has no notion of animation).
    /// </summary>
    [RelayCommand]
    private void DrillIntoYear(int year)
    {
        SelectedYearFilter = year;
        SelectedViewMode = GridViewMode.Months;
    }

    /// <summary>Breadcrumb/back button shown while <see cref="SelectedYearFilter"/> is set.</summary>
    [RelayCommand]
    private void ReturnToYears()
    {
        SelectedYearFilter = null;
        SelectedViewMode = GridViewMode.Years;
    }

    /// <summary>Breadcrumb/back button shown while <see cref="SelectedVacationTitle"/> is set (see <see cref="SelectVacation"/>) — goes back to the "Souvenirs" card grid instead of the single vacation's own photos.</summary>
    [RelayCommand]
    private void ReturnToSouvenirs()
    {
        SelectedVacationTitle = null;
        IsShowingVacationsGrid = true;
    }

    /// <summary>Breadcrumb/back button shown while <see cref="IsViewingSingleLocation"/> is set (see <see cref="SelectLocationGroup"/>) — goes back to the "Lieux" map/card grid instead of that one cluster's own photos.</summary>
    [RelayCommand]
    private void ReturnToLocations()
    {
        IsViewingSingleLocation = false;
        IsShowingLocationsMap = true;
    }

    /// <summary>
    /// Persisted via <see cref="LibrarySettings"/> so it survives a restart, and read by every new
    /// <see cref="PhotoDetailViewModel"/> as its slideshow's starting interval — adjustable from here
    /// (the settings panel, before opening any photo) or from the in-viewer slider, either one updates
    /// the same stored value.
    /// </summary>
    [ObservableProperty]
    public partial double SlideshowIntervalSeconds { get; set; } = LibrarySettings.LoadSlideshowIntervalSeconds();

    partial void OnSlideshowIntervalSecondsChanged(double value) => LibrarySettings.SaveSlideshowIntervalSeconds(value);

    /// <summary>
    /// Off by default, per the user's explicit request: the photo detail view only shows the date
    /// unless this settings checkbox is turned on, in which case every metadata row (dimensions,
    /// camera, location, file name, favorite, position) shows again. Persisted the same way as
    /// <see cref="SlideshowIntervalSeconds"/>, read by every new PhotoDetailViewModel.
    /// </summary>
    [ObservableProperty]
    public partial bool ShowAllMetadata { get; set; } = LibrarySettings.LoadShowAllMetadata();

    partial void OnShowAllMetadataChanged(bool value) => LibrarySettings.SaveShowAllMetadata(value);

    /// <summary>
    /// Off by default, per the user's explicit request: a photo belonging to one of the user's own
    /// vacation albums (see <see cref="VacationYearGroups"/>/<see cref="_vacationAssetUuids"/>) shows in
    /// "Tous" (and so in its Mois/Années groupings too) same as any other photo unless this settings
    /// checkbox is turned on, in which case those photos are hidden there — reachable only via
    /// "Souvenirs" from then on. Persisted the same way as <see cref="ShowAllMetadata"/>.
    /// </summary>
    [ObservableProperty]
    public partial bool HideVacationPhotosFromAll { get; set; } = LibrarySettings.LoadHideVacationPhotosFromAll();

    partial void OnHideVacationPhotosFromAllChanged(bool value)
    {
        LibrarySettings.SaveHideVacationPhotosFromAll(value);

        if (SelectedNavigationItem?.Kind == NavigationKind.All)
        {
            _scopedAssets = GetAllScopeAssets();
            ApplyFilter();
        }
    }

    /// <summary>
    /// Thumbnail cell size (width/height, square) in the grid, adjustable via the density slider next
    /// to the search box — mirrors Apple Photos' own grid zoom control. Persisted via
    /// <see cref="LibrarySettings"/> so it survives a restart.
    /// </summary>
    [ObservableProperty]
    public partial double ThumbnailSize { get; set; } = LibrarySettings.LoadThumbnailSize();

    partial void OnThumbnailSizeChanged(double value) => LibrarySettings.SaveThumbnailSize(value);

    /// <summary>
    /// The "Lieux" map's MapTiler API key, entered by the user in Settings rather than compiled into the
    /// app — see <see cref="LibrarySettings.LoadMapTilerApiKey"/>'s remarks for why. Empty by default
    /// (not null, so the Settings TextBox has something bindable); MainWindow.BuildMapHtml treats an
    /// empty key the same as a missing one (tiles just fail to load).
    /// </summary>
    [ObservableProperty]
    public partial string MapTilerApiKey { get; set; } = LibrarySettings.LoadMapTilerApiKey() ?? "";

    partial void OnMapTilerApiKeyChanged(string value) => LibrarySettings.SaveMapTilerApiKey(value);

    // Must match the density Slider's own Minimum/Maximum in MainWindow.axaml — mirrored here rather
    // than shared via a binding, since Slider.Minimum/Maximum aren't bindable properties.
    private const double MinThumbnailSize = 140;

    // Real user report: picking 3 columns left a gap on the right instead of filling the width. Root
    // cause: SetColumnCount's computed size for a LOW column count on a wide (TV) screen could exceed
    // the old 320 cap, which then silently clamped it down — defeating the one job SetColumnCount has
    // (fill the row with exactly that many columns). Raised to cover even 3 columns on a true 4K-logical-
    // pixel-wide screen (3840/3 - margin ≈ 1274) with room to spare; still a real cap (not fully
    // unbounded) so a mismeasured width, or a very low column count on a very wide screen, can't somehow
    // produce an absurd thumbnail size.
    private const double MaxThumbnailSize = 1280;

    // Mirrors MainWindow.axaml.cs's own ThumbnailCellMargin — same reasoning as Min/MaxThumbnailSize
    // above: needed here too so SetColumnCount's math matches what the WrapPanel actually renders.
    private const double ThumbnailCellMargin = 6;

    // Real user request: 1 and 2 columns weren't useful enough to keep as stops — the smallest jump now lands on 3.
    private const int MinColumns = 3;
    private const int MaxColumns = 6;

    /// <summary>
    /// Real user report: the previous pixel-step density control (±20px per trigger press) often
    /// needed 2-3 presses before the grid's visible column count actually changed, since a column only
    /// changes at specific size thresholds — not "more logical" as the user put it. This instead jumps
    /// straight from the current column count to the next/previous one (1 through 6), computing exactly
    /// the thumbnail size that produces it for the real, currently-measured grid width — one press,
    /// one column, every time. <paramref name="availableWidth"/> is measured by the view (MainWindow's
    /// own UpdateGridColumnsEstimate already needs the same number — see its remarks on where it comes
    /// from); MainViewModel has no layout access of its own, so it can't measure this itself, but the
    /// resulting math belongs here where it can be unit-tested with a given width instead of a real
    /// rendered window. Clamped to [1, 6] columns and, as a result, to the slider's own [140, 320] range.
    /// </summary>
    public void SetColumnCount(int columns, double availableWidth)
    {
        if (availableWidth <= 0)
        {
            return;
        }

        // Real user report: 5 columns rendered as only 4 with a gap on the right. Root cause: an exact
        // availableWidth/columns division can land the computed cell width exactly ON the available
        // width's boundary (columns * cellWidth == availableWidth to the bit), which sub-pixel/DPI-scale
        // rounding in the actual rendered layout can then push a hair over — just enough for the
        // WrapPanel to decide the last column doesn't fit after all. Flooring to a whole pixel first
        // guarantees columns * targetCellWidth <= availableWidth with room to spare, every time.
        var targetCellWidth = Math.Floor(availableWidth / Math.Clamp(columns, MinColumns, MaxColumns));
        ThumbnailSize = Math.Clamp(targetCellWidth - ThumbnailCellMargin, MinThumbnailSize, MaxThumbnailSize);
    }

    /// <summary>Fewer, bigger thumbnails. Gamepad RT in MainWindow — see XInputGamepad.DecreaseThumbnailDensityRequested.</summary>
    public void DecreaseColumns(double availableWidth) => SetColumnCount(GridColumnsEstimate - 1, availableWidth);

    /// <summary>More, smaller thumbnails. Gamepad LT in MainWindow — see XInputGamepad.IncreaseThumbnailDensityRequested.</summary>
    public void IncreaseColumns(double availableWidth) => SetColumnCount(GridColumnsEstimate + 1, availableWidth);

    /// <summary>
    /// True once the gamepad has been touched; false again once the keyboard or mouse is used. Drives
    /// the on-screen button hints (MainWindow sets this — see its gamepad event handlers and its
    /// PointerMoved/PointerPressed/KeyDown handlers), so they only show up for someone actually using a
    /// controller instead of permanently cluttering the screen for mouse/keyboard/touch users.
    /// </summary>
    [ObservableProperty]
    public partial bool IsGamepadHintsVisible { get; set; }

    #region Gamepad focus navigation

    // Unverified on real hardware/controller (see XInputGamepad's own caveats) — this is the pure,
    // testable half of that feature: which row/cell currently has the focus ring, kept as plain index
    // fields (not ObservableProperty) because the *visible* state lives on the individual item view
    // models' own IsFocused flag (NavigationItemViewModel/PhotoThumbnailViewModel), not on an index a
    // view could bind to directly.

    /// <summary>True while the grid holds the gamepad's focus ring; false while the nav list does. Toggled by the shoulder buttons.</summary>
    [ObservableProperty]
    public partial bool IsGridFocusActive { get; set; } = true;

    /// <summary>
    /// How many thumbnails the View estimates fit per row of the WrapPanel-based grid, recomputed by
    /// MainWindow from the real layout whenever it changes size. Used as the Up/Down step size; a
    /// grid that hasn't reported a real width yet falls back to 1 (degrades to "next/previous item"
    /// rather than a true 2D move, better than a step size of 0).
    /// </summary>
    public int GridColumnsEstimate { get; set; } = 1;

    /// <summary>
    /// Read-only view of the current grid focus index — exposed so MainWindow can re-scroll the
    /// viewport to the focused item after the column count changes (gamepad LT/RT — see
    /// MainWindow.UpdateGridColumnsEstimate's PropertyChanged handler). Real bug report: changing the
    /// thumbnail density reflows the WrapPanel to the new cell size, but nothing re-synced the scroll
    /// offset to match, so the focus ring could end up misaligned with or scrolled off from the item it
    /// was actually on. Changing the column count doesn't itself raise <see cref="GridFocusChanged"/>
    /// (only <see cref="SetGridFocusedIndex"/> does, and the index value doesn't change here) — this
    /// lets the caller re-fire that scroll without needing a new event just for it.
    /// </summary>
    public int GridFocusedIndex => _gridFocusedIndex;

    private int _gridFocusedIndex;
    private int _navigationFocusedIndex;

    /// <summary>
    /// The actual focusable object currently holding the grid's blue focus border — tracked directly,
    /// not just recovered from <see cref="_gridFocusedIndex"/>/<see cref="CurrentFocusItems"/>, because a
    /// <see cref="PhotoThumbnailViewModel"/> is a shared, cached instance (see <see cref="_thumbnailsByUuid"/>)
    /// reused across scopes/filters: real user report — after changing the media-type filter or scope
    /// and coming back, an old photo from before the change still showed its blue border alongside the
    /// new one, because clearing it by re-using the old numeric index into the NEW (different)
    /// CurrentFocusItems either cleared the wrong item or, since <see cref="ResetFocusForCurrentMode"/>
    /// set the index to -1 first, cleared nothing at all. Holding the reference itself means it can
    /// always be turned off directly, however much the surrounding list has changed since.
    /// </summary>
    private IGamepadFocusable? _focusedGridItem;

    /// <summary>Raised when the gamepad's confirm button is pressed while the grid holds focus — MainWindow opens the detail viewer at this index (a ViewModel shouldn't construct a Window itself).</summary>
    public event Action<int>? ActivateFocusedThumbnailRequested;

    /// <summary>
    /// Raised whenever the gamepad's focus ring moves to a new cell/row. Real report: moving the
    /// focus with the gamepad didn't scroll the view, so it was easy to push the cursor off-screen
    /// without any visual feedback. MainWindow uses this to scroll the newly-focused item into view
    /// (a ViewModel shouldn't reach into the View's ScrollViewer itself).
    /// </summary>
    public event Action<int>? GridFocusChanged;

    /// <summary>Same as <see cref="GridFocusChanged"/>, for the navigation list.</summary>
    public event Action<int>? NavigationFocusChanged;

    /// <summary>
    /// At the start of a row there's nowhere further left to go in the grid — per the user's request,
    /// that's now treated as "leave the grid for the nav menu" instead of doing nothing, so LB/RB are
    /// free to mean something else entirely (see MainWindow's gamepad wiring: they now cycle the
    /// media-type filter). <see cref="MoveFocusRight"/> is the mirror: pressed from the nav menu, it
    /// goes back to the grid.
    /// </summary>
    public void MoveFocusLeft()
    {
        if (!IsGridFocusActive)
        {
            return;
        }

        var atRowStart = IsShowingVacationsGrid
            ? GetVacationFocusRows().Any(row => row.Start == _gridFocusedIndex)
            : IsShowingLocationsMap
                ? _gridFocusedIndex == 0 // flat list of map markers, no row/column shape to it at all
                : _gridFocusedIndex % Math.Max(1, GridColumnsEstimate) == 0;

        if (atRowStart)
        {
            SwitchToNavigationPane();
        }
        else
        {
            MoveGridFocus(-1);
        }
    }

    public void MoveFocusRight()
    {
        if (IsGridFocusActive)
        {
            MoveGridFocus(1);
        }
        else
        {
            SwitchToGridPane();
        }
    }

    public void MoveFocusUp()
    {
        if (!IsGridFocusActive)
        {
            MoveNavigationFocus(-1);
        }
        else if (IsShowingVacationsGrid)
        {
            MoveVacationFocusVertically(-1);
        }
        else if (IsShowingLocationsMap)
        {
            MoveGridFocus(-1); // flat list of map markers (geographic position, not a grid) — same step as Left
        }
        else
        {
            MoveGridFocus(-Math.Max(1, GridColumnsEstimate));
        }
    }

    public void MoveFocusDown()
    {
        if (!IsGridFocusActive)
        {
            MoveNavigationFocus(1);
        }
        else if (IsShowingVacationsGrid)
        {
            MoveVacationFocusVertically(1);
        }
        else if (IsShowingLocationsMap)
        {
            MoveGridFocus(1);
        }
        else
        {
            MoveGridFocus(Math.Max(1, GridColumnsEstimate));
        }
    }

    /// <summary>
    /// Row boundaries of the Souvenirs grid's own flattened focus sequence (<see cref="VacationFocusItems"/>):
    /// each year section wraps its own cards independently (see MainWindow.axaml's nested per-year
    /// WrapPanels) and always starts a fresh row, regardless of how many cards the previous section's
    /// last row held. A plain "index ± GridColumnsEstimate" jump — correct for every other mode, where
    /// the whole sequence really is one rectangular grid — walks into the wrong row/card whenever a
    /// section's own card count isn't a multiple of the column count (real user report: a short year
    /// section made the row below it unreachable, or jumped past it entirely). This recomputes the real
    /// row boundaries from each section's actual card count instead.
    /// </summary>
    private List<(int Start, int Count)> GetVacationFocusRows()
    {
        var rows = new List<(int Start, int Count)>();
        var columns = Math.Max(1, GridColumnsEstimate);
        var index = 0;

        foreach (var yearGroup in VacationYearGroups)
        {
            for (var offset = 0; offset < yearGroup.Vacations.Count; offset += columns)
            {
                rows.Add((index + offset, Math.Min(columns, yearGroup.Vacations.Count - offset)));
            }

            index += yearGroup.Vacations.Count;
        }

        return rows;
    }

    /// <summary>Up/down movement for the Souvenirs grid, using <see cref="GetVacationFocusRows"/>'s real row boundaries instead of a flat column-count jump — see that method's remarks.</summary>
    private void MoveVacationFocusVertically(int rowDelta)
    {
        var rows = GetVacationFocusRows();
        if (rows.Count == 0)
        {
            return;
        }

        var currentRow = rows.FindIndex(row => _gridFocusedIndex >= row.Start && _gridFocusedIndex < row.Start + row.Count);
        if (currentRow < 0)
        {
            currentRow = rows.Count - 1;
        }

        var targetRow = Math.Clamp(currentRow + rowDelta, 0, rows.Count - 1);
        var column = _gridFocusedIndex - rows[currentRow].Start;
        var (start, count) = rows[targetRow];
        SetGridFocusedIndex(start + Math.Min(column, count - 1));
    }

    /// <summary>
    /// Real user report: moving into the nav pane left the grid's own last-focused cell still showing
    /// its blue focus border too, so both a grid cell and a nav row looked "focused" at once — confusing,
    /// since only one pane is actually active. Hiding the pane being left (without forgetting its index
    /// — <see cref="_gridFocusedIndex"/>/<see cref="_navigationFocusedIndex"/> are untouched, so coming
    /// back resumes at the same spot) and showing the one being entered keeps exactly one ring visible.
    /// </summary>
    public void SwitchToNavigationPane()
    {
        if (!IsGridFocusActive)
        {
            return;
        }

        if (_focusedGridItem is not null)
        {
            _focusedGridItem.IsFocused = false;
        }

        IsGridFocusActive = false;
        SetItemFocusVisible(NavigationItems, _navigationFocusedIndex, isFocused: true);
    }

    /// <summary>Mirror of <see cref="SwitchToNavigationPane"/>, same reasoning.</summary>
    public void SwitchToGridPane()
    {
        if (IsGridFocusActive)
        {
            return;
        }

        SetItemFocusVisible(NavigationItems, _navigationFocusedIndex, isFocused: false);
        IsGridFocusActive = true;

        if (_focusedGridItem is not null)
        {
            _focusedGridItem.IsFocused = true;
        }
    }

    private static void SetItemFocusVisible(IReadOnlyList<IGamepadFocusable> items, int index, bool isFocused)
    {
        if (index >= 0 && index < items.Count)
        {
            items[index].IsFocused = isFocused;
        }
    }

    /// <summary>
    /// The flat, focusable sequence the gamepad's grid focus ring currently moves over — generalizes
    /// the single "Thumbnails" list this used to always be into whichever of the 3 view modes is
    /// active, so MoveGridFocus/SetGridFocusedIndex/ActivateFocusedItem need only one implementation
    /// each instead of one per mode. Years mode is one tile per year (<see cref="YearGroups"/>);
    /// Months mode concatenates every month section's thumbnails in order (<see cref="MonthModeFocusItems"/>)
    /// — moving past the end of one section's row continues into the next section's, same as Apple
    /// Photos' own continuous scroll, rather than stopping at each section's boundary.
    /// </summary>
    private IReadOnlyList<IGamepadFocusable> CurrentFocusItems =>
        IsShowingVacationsGrid ? VacationFocusItems :
        IsShowingLocationsMap ? LocationGroups :
        SelectedViewMode switch
        {
            GridViewMode.Years => YearGroups,
            GridViewMode.Months => MonthModeFocusItems,
            _ => Thumbnails,
        };

    private IReadOnlyList<IGamepadFocusable> MonthModeFocusItems =>
        MonthGroups.SelectMany(g => g.Thumbnails).Cast<IGamepadFocusable>().ToList();

    public void ActivateFocusedItem()
    {
        if (IsGridFocusActive)
        {
            ActivateFocusedGridItem();
        }
        else if (_navigationFocusedIndex >= 0 && _navigationFocusedIndex < NavigationItems.Count)
        {
            var focused = NavigationItems[_navigationFocusedIndex];
            if (focused.Kind == NavigationKind.RandomFavoritesSlideshow)
            {
                // Mouse reaches this row via MainWindow's Tapped interception instead (see
                // OnNavigationItemTapped) — this is the gamepad path's equivalent, so both ways in
                // actually trigger the slideshow instead of selecting it as a scope.
                RandomFavoritesSlideshowRequested?.Invoke();
            }
            else
            {
                SelectedNavigationItem = focused;

                // Real user request: picking a real scope from the nav list with the gamepad used to
                // leave the focus ring sitting on the nav list itself, requiring a separate "move right"
                // press to actually start browsing it — confirming a choice should jump straight there.
                SwitchToGridPane();
            }
        }
    }

    /// <summary>Gamepad Confirm on the "Au hasard" row — see MainWindow's subscription for the actual window-opening logic (a ViewModel shouldn't construct a Window itself).</summary>
    public event Action? RandomFavoritesSlideshowRequested;

    private void ActivateFocusedGridItem()
    {
        if (IsShowingVacationsGrid)
        {
            var vacationItems = VacationFocusItems;
            if (_gridFocusedIndex >= 0 && _gridFocusedIndex < vacationItems.Count &&
                vacationItems[_gridFocusedIndex] is VacationGroupViewModel vacation)
            {
                SelectVacation(vacation);
            }

            return;
        }

        if (IsShowingLocationsMap)
        {
            if (_gridFocusedIndex >= 0 && _gridFocusedIndex < LocationGroups.Count)
            {
                SelectLocationGroup(LocationGroups[_gridFocusedIndex]);
            }

            return;
        }

        switch (SelectedViewMode)
        {
            case GridViewMode.Years:
                if (_gridFocusedIndex >= 0 && _gridFocusedIndex < YearGroups.Count)
                {
                    DrillIntoYear(YearGroups[_gridFocusedIndex].Year);
                }

                break;

            case GridViewMode.Months:
                var flatItems = MonthModeFocusItems;
                if (_gridFocusedIndex >= 0 && _gridFocusedIndex < flatItems.Count &&
                    flatItems[_gridFocusedIndex] is PhotoThumbnailViewModel thumbnail)
                {
                    // Same Uuid lookup as MainWindow's mouse double-tap handler: a thumbnail's position
                    // within the flattened Months sequence isn't its index into DisplayedAssets (the
                    // sequence is split into per-month buckets), but its Uuid is stable either way.
                    var index = DisplayedAssets
                        .Select((asset, i) => (asset, i))
                        .FirstOrDefault(pair => pair.asset.Uuid == thumbnail.Uuid, (null!, -1))
                        .i;

                    if (index >= 0)
                    {
                        ActivateFocusedThumbnailRequested?.Invoke(index);
                    }
                }

                break;

            default:
                if (_gridFocusedIndex >= 0 && _gridFocusedIndex < Thumbnails.Count)
                {
                    ActivateFocusedThumbnailRequested?.Invoke(_gridFocusedIndex);
                }

                break;
        }
    }

    private void MoveGridFocus(int delta)
    {
        var items = CurrentFocusItems;
        if (items.Count == 0)
        {
            return;
        }

        SetGridFocusedIndex(Math.Clamp(_gridFocusedIndex + delta, 0, items.Count - 1));
    }

    /// <summary>
    /// Moves the grid focus ring (and, via <see cref="GridFocusChanged"/>, MainWindow's own scroll) to
    /// whichever asset the detail viewer was actually showing when it closed — called from there once
    /// its dialog returns. Real user report: closing the detail viewer always left the grid focused/
    /// scrolled to wherever it was when the viewer was *opened*, even if the user had since navigated
    /// Next/Previous to a completely different photo inside it (most noticeable right after watching an
    /// embedded video, since that's usually a deliberate, attention-grabbing detour away from whichever
    /// thumbnail was originally confirmed). A no-op if the asset isn't part of whatever
    /// <see cref="CurrentFocusItems"/> currently is (e.g. "Au hasard"'s shuffled list under a
    /// media-type filter that now excludes it) — nothing sensible to focus instead.
    /// </summary>
    public void SetGridFocusToAsset(string uuid)
    {
        var items = CurrentFocusItems;

        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is PhotoThumbnailViewModel thumbnail && thumbnail.Uuid == uuid)
            {
                SetGridFocusedIndex(i);
                return;
            }
        }
    }

    private void SetGridFocusedIndex(int index)
    {
        if (_focusedGridItem is not null)
        {
            _focusedGridItem.IsFocused = false;
            _focusedGridItem = null;
        }

        var items = CurrentFocusItems;
        _gridFocusedIndex = index;

        if (index >= 0 && index < items.Count)
        {
            _focusedGridItem = items[index];
            _focusedGridItem.IsFocused = true;
            GridFocusChanged?.Invoke(index);
        }
    }

    /// <summary>
    /// Resets the grid focus ring to the first cell of whichever mode is now active — called when
    /// <see cref="SelectedViewMode"/> changes (the old index belongs to a different sequence) and from
    /// <see cref="ApplyFilter"/> (a new scope/search/filter always starts back at the top).
    /// <see cref="SetGridFocusedIndex"/> itself clears whatever <see cref="_focusedGridItem"/> currently
    /// is first, regardless of whether it's even still part of the new <see cref="CurrentFocusItems"/>.
    /// </summary>
    private void ResetFocusForCurrentMode() => SetGridFocusedIndex(CurrentFocusItems.Count > 0 ? 0 : -1);

    private void MoveNavigationFocus(int delta)
    {
        if (NavigationItems.Count == 0)
        {
            return;
        }

        SetNavigationFocusedIndex(Math.Clamp(_navigationFocusedIndex + delta, 0, NavigationItems.Count - 1));
    }

    private void SetNavigationFocusedIndex(int index)
    {
        if (_navigationFocusedIndex >= 0 && _navigationFocusedIndex < NavigationItems.Count)
        {
            NavigationItems[_navigationFocusedIndex].IsFocused = false;
        }

        _navigationFocusedIndex = index;

        if (index >= 0 && index < NavigationItems.Count)
        {
            NavigationItems[index].IsFocused = true;
            NavigationFocusChanged?.Invoke(index);
        }
    }

    #endregion

    /// <summary>Always exactly 3 fixed entries ("Tous", "Au hasard", "Souvenirs") per the user's own explicit request — see BuildNavigationItems.</summary>
    public ObservableCollection<NavigationItemViewModel> NavigationItems { get; } = [];
    public ObservableCollection<PhotoThumbnailViewModel> Thumbnails { get; } = [];

    /// <summary>Years mode's tiles, one per distinct year in <see cref="DisplayedAssets"/>, newest first.</summary>
    public ObservableCollection<YearGroupViewModel> YearGroups { get; } = [];

    /// <summary>
    /// "Souvenirs" row's card grid: one section per year, each holding one card per vacation album that
    /// year (see BuildNavigationItems' remarks on the real folder convention this comes from), fixed for
    /// the whole library load — unlike <see cref="YearGroups"/>/<see cref="MonthGroups"/>, not
    /// recomputed by <see cref="ApplyFilter"/>, since it isn't scoped to the currently-selected nav
    /// item/media-type filter at all.
    /// </summary>
    public ObservableCollection<VacationYearGroupViewModel> VacationYearGroups { get; } = [];

    /// <summary>The gamepad focus ring's flattened view over <see cref="VacationYearGroups"/> — every vacation card across every year section, in display order. Same role as <see cref="MonthModeFocusItems"/> for the Months grid.</summary>
    private IReadOnlyList<IGamepadFocusable> VacationFocusItems =>
        VacationYearGroups.SelectMany(g => g.Vacations).Cast<IGamepadFocusable>().ToList();

    /// <summary>True while "Souvenirs" is the selected nav item — shows <see cref="VacationYearGroups"/> instead of the normal photo grid (see MainWindow.axaml). Selecting any other nav item, or a vacation's own card, clears it again.</summary>
    [ObservableProperty]
    public partial bool IsShowingVacationsGrid { get; set; }

    /// <summary>
    /// "Lieux" row's card grid/map pins: every geotagged photo in the whole library, grouped by rough
    /// proximity (see <see cref="BuildLocationGroups"/>) — fixed for the whole library load, same
    /// reasoning as <see cref="VacationYearGroups"/> (not scoped to the current nav item/media-type
    /// filter). Flat, unlike VacationYearGroups: a location cluster has no natural "section" to group
    /// several of them under (no reverse geocoding — see LocationGroupViewModel's remarks), so this
    /// doubles as its own <see cref="IGamepadFocusable"/> sequence directly, no flattening needed.
    /// </summary>
    public ObservableCollection<LocationGroupViewModel> LocationGroups { get; } = [];

    /// <summary>True while "Lieux" is the selected nav item — shows <see cref="LocationGroups"/> (map + card grid) instead of the normal photo grid. Selecting any other nav item, or a location's own card, clears it again.</summary>
    [ObservableProperty]
    public partial bool IsShowingLocationsMap { get; set; }

    /// <summary>
    /// Months mode's visible sections: every month in <see cref="DisplayedAssets"/>, or just one
    /// year's months when <see cref="SelectedYearFilter"/> is set (see RefreshVisibleMonthGroups) —
    /// a view over <see cref="_allMonthGroups"/>, not a separate data set.
    /// </summary>
    public ObservableCollection<MonthGroupViewModel> MonthGroups { get; } = [];

    /// <summary>
    /// A persistent, always-visible reminder of which month (and year) is currently at the top of the
    /// Mois grid — real user request: scrolling a long list of months made it easy to lose track of
    /// where you were, since each month's own header scrolls away with its photos. Kept in sync with
    /// the real scroll position by MainWindow's OnGridScrollChanged (a ViewModel has no layout access of
    /// its own), seeded here to the first visible month so it's already correct before any scrolling.
    /// </summary>
    [ObservableProperty]
    public partial string? CurrentMonthBannerText { get; set; }

    /// <summary>Same idea as <see cref="CurrentMonthBannerText"/>, for the Souvenirs grid's year sections.</summary>
    [ObservableProperty]
    public partial string? CurrentVacationYearBannerText { get; set; }

    /// <summary>Every month in the current scope/filter, unfiltered by <see cref="SelectedYearFilter"/> — rebuilt by RebuildMonthGroupShells, read by RefreshVisibleMonthGroups and by LoadMore (via <see cref="_monthGroupsByKey"/>).</summary>
    private List<MonthGroupViewModel> _allMonthGroups = [];

    /// <summary>Same groups as <see cref="_allMonthGroups"/>, keyed for LoadMore to file each newly-realized thumbnail into its month's bucket without a linear search.</summary>
    private Dictionary<(int Year, int Month), MonthGroupViewModel> _monthGroupsByKey = [];

    /// <summary>
    /// One <see cref="PhotoThumbnailViewModel"/> per asset actually realized so far (by <see cref="LoadMore"/>
    /// or a year cover — see RebuildYearGroups), keyed by <see cref="PhotoAsset.Uuid"/> so the flat
    /// <see cref="Thumbnails"/> list and the relevant <see cref="MonthGroupViewModel.Thumbnails"/> bucket
    /// share the same instance (and so the same decoded bitmap) instead of decoding it twice.
    /// </summary>
    private readonly Dictionary<string, PhotoThumbnailViewModel> _thumbnailsByUuid = [];

    private PhotoLibraryReader? _reader;
    private IReadOnlyList<PhotoAsset> _allAssets = [];
    private IReadOnlyList<PhotoAsset> _scopedAssets = [];

    /// <summary>Every asset belonging to one of the user's own vacation albums (see <see cref="VacationYearGroups"/>), built alongside them in BuildNavigationItems — read by <see cref="GetAllScopeAssets"/> to back <see cref="HideVacationPhotosFromAll"/>.</summary>
    private HashSet<string> _vacationAssetUuids = [];

    /// <summary>"Tous"' own asset list — every asset, minus the user's vacation photos when <see cref="HideVacationPhotosFromAll"/> is on (they stay reachable via "Souvenirs" either way).</summary>
    private IReadOnlyList<PhotoAsset> GetAllScopeAssets() =>
        HideVacationPhotosFromAll ? _allAssets.Where(a => !_vacationAssetUuids.Contains(a.Uuid)).ToList() : _allAssets;

    private static readonly NavigationItemViewModel AllItem = new() { Title = Strings.All, Kind = NavigationKind.All, Icon = "🖼️", IconImagePath = "avares://App/Assets/Icons/nav-all.png" };
    private static readonly NavigationItemViewModel YearsItem = new() { Title = Strings.ViewModeYears, Kind = NavigationKind.YearsGrid, Icon = "📅", IconImagePath = "avares://App/Assets/Icons/nav-years.png" };
    private static readonly NavigationItemViewModel VacationsItem = new() { Title = Strings.Vacations, Kind = NavigationKind.VacationsGrid, Icon = "🏖️", IconImagePath = "avares://App/Assets/Icons/nav-vacations.png" };
    private static readonly NavigationItemViewModel LocationsItem = new() { Title = Strings.Locations, Kind = NavigationKind.LocationsMap, Icon = "📍", IconImagePath = "avares://App/Assets/Icons/nav-locations.png" };

    /// <summary>
    /// True once a library has successfully loaded. MainWindow's startup logic checks this before
    /// running its own load/pick flow, so callers that already loaded a library directly (tests,
    /// HeadlessPreview) are left alone.
    /// </summary>
    public bool IsLibraryLoaded { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>
    /// True while MainWindow is waiting for the remembered library's external drive to show up —
    /// drives this screen's full overlay (shadows the rest of the app) rather than just a status-bar
    /// message, per the user's explicit request. Waits indefinitely (see LibraryResolver.WaitForPathAsync)
    /// — the overlay's two buttons ("change library" / "quit") are the only way out besides the drive
    /// actually appearing.
    /// </summary>
    [ObservableProperty]
    public partial bool IsWaitingForDrive { get; set; }

    [ObservableProperty]
    public partial string WaitingForDrivePath { get; set; } = "";

    /// <summary>
    /// True while the gamepad's "quit?" confirmation overlay is shown — per the user's explicit
    /// request, pressing B on the main grid (nothing was wired to it there before) asks for
    /// confirmation instead of either doing nothing or quitting outright; A confirms, B cancels (see
    /// MainWindow's gamepad wiring, which gates ConfirmRequested/CloseRequested on this while it's up).
    /// </summary>
    [ObservableProperty]
    public partial bool IsQuitConfirmationVisible { get; set; }

    /// <summary>
    /// Opens the library and reads it synchronously on the calling thread. Used by tests and
    /// HeadlessPreview, where there is no real UI thread to keep responsive and the test libraries
    /// are small. The real app (MainWindow) uses <see cref="LoadLibraryAsync"/> instead — see there
    /// for why: calling this directly from the UI thread against a real, large library froze the
    /// window and eventually crashed it (observed on real hardware, ~1TB library).
    /// </summary>
    public void LoadLibrary(string libraryPath)
    {
        _reader?.Dispose();
        _reader = null;
        NavigationItems.Clear();
        Thumbnails.Clear();
        HasError = false;
        IsLibraryLoaded = false;

        try
        {
            var reader = PhotoLibraryReader.Open(libraryPath);
            _reader = reader;
            _allAssets = reader.ListAssets();
            BuildNavigationItems(reader.ListAlbums());

            StatusMessage = BuildLibraryLoadedMessage(reader.SchemaProfile.Name, libraryPath);
            SelectedNavigationItem = AllItem;
            IsLibraryLoaded = true;
        }
        catch (PhotosLibraryException ex)
        {
            HasError = true;
            StatusMessage = ex.Message;
        }
    }

    /// <summary>Splits <see cref="_allAssets"/> (the whole library, not the current scope/filter) into photo/video counts for the status bar — per the user's explicit request, in place of a single combined count.</summary>
    private string BuildLibraryLoadedMessage(string schemaName, string libraryPath)
    {
        var videoCount = _allAssets.Count(a => a.Kind == PhotoKind.Video);
        var photoCount = _allAssets.Count - videoCount;
        return Strings.LibraryLoaded(photoCount, videoCount, schemaName, libraryPath);
    }

    /// <summary>
    /// Same as <see cref="LoadLibrary"/>, but the slow, non-UI part (opening the database, reading
    /// every asset and album — potentially tens of thousands of SQLite rows) runs on a background
    /// thread via Task.Run, with <see cref="IsLoading"/> true for the duration so MainWindow can
    /// show a spinner instead of looking frozen. Collection updates (NavigationItems, Thumbnails)
    /// still happen back on the calling (UI) thread after the await, same as before.
    /// </summary>
    public async Task LoadLibraryAsync(string libraryPath)
    {
        _reader?.Dispose();
        _reader = null;
        NavigationItems.Clear();
        Thumbnails.Clear();
        HasError = false;
        IsLibraryLoaded = false;
        IsLoading = true;
        StatusMessage = Strings.Loading;

        try
        {
            var (reader, allAssets, albums) = await Task.Run(() =>
            {
                var openedReader = PhotoLibraryReader.Open(libraryPath);
                return (openedReader, openedReader.ListAssets(), openedReader.ListAlbums());
            });

            _reader = reader;
            _allAssets = allAssets;
            BuildNavigationItems(albums);

            StatusMessage = BuildLibraryLoadedMessage(reader.SchemaProfile.Name, libraryPath);
            SelectedNavigationItem = AllItem;
            IsLibraryLoaded = true;
        }
        catch (PhotosLibraryException ex)
        {
            HasError = true;
            StatusMessage = ex.Message;
        }
        finally
        {
            IsLoading = false;
        }

        StartUpdateCheckOnce();
    }

    /// <summary>Guards <see cref="StartUpdateCheckOnce"/> so re-loading (e.g. "Changer de bibliothèque" from the settings flyout) never fires a second network call this process's whole lifetime.</summary>
    private bool _hasStartedUpdateCheck;

    /// <summary>
    /// Fire-and-forget, same reasoning as every other best-effort network call in this app (e.g.
    /// PhotoDetailWindow's embedded-video open attempt): a failed/slow update check must never block or
    /// visibly affect library loading. Only ever called from <see cref="LoadLibraryAsync"/> — not the
    /// synchronous <see cref="LoadLibrary"/> used by tests/HeadlessPreview, which have no business
    /// reaching the real network.
    /// </summary>
    private void StartUpdateCheckOnce()
    {
        if (_hasStartedUpdateCheck)
        {
            return;
        }

        _hasStartedUpdateCheck = true;
        _ = CheckForUpdateAsync();
    }

    private async Task CheckForUpdateAsync()
    {
        var update = await UpdateChecker.CheckForUpdateAsync(AppVersion.Current).ConfigureAwait(true);
        if (update is { } available)
        {
            AvailableUpdateVersion = available.Version;
            AvailableUpdateUrl = available.Url;
        }
    }

    /// <summary>Null until <see cref="CheckForUpdateAsync"/> finds a genuinely newer release — drives the dismissible banner (see MainWindow.axaml) alongside <see cref="AvailableUpdateUrl"/>.</summary>
    [ObservableProperty]
    public partial string? AvailableUpdateVersion { get; set; }

    [ObservableProperty]
    public partial string? AvailableUpdateUrl { get; set; }

    /// <summary>Opens the release page in the system's default browser — same Process.Start pattern as PhotoDetailViewModel.OpenVideoInSystemPlayer.</summary>
    [RelayCommand]
    private void OpenAvailableUpdate()
    {
        if (AvailableUpdateUrl is not { } url)
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // No registered browser, etc. — nothing useful to do beyond not crashing.
        }
    }

    /// <summary>Dismisses the banner without clearing <see cref="AvailableUpdateUrl"/> — re-showing it after a dismiss within the same run would be annoying, but it should still open the right page if the user later reaches for it some other way.</summary>
    [ObservableProperty]
    public partial bool IsUpdateBannerDismissed { get; set; }

    [RelayCommand]
    private void DismissUpdateBanner() => IsUpdateBannerDismissed = true;

    public bool IsUpdateBannerVisible => AvailableUpdateVersion is not null && !IsUpdateBannerDismissed;

    /// <summary>Formats <see cref="AvailableUpdateVersion"/> for the banner's TextBlock — a plain string binding can't call <see cref="Strings.UpdateAvailable"/> directly.</summary>
    public static readonly IValueConverter UpdateAvailableTextConverter =
        new FuncValueConverter<string?, string>(version => version is null ? "" : Strings.UpdateAvailable(version));

    partial void OnAvailableUpdateVersionChanged(string? value) => OnPropertyChanged(nameof(IsUpdateBannerVisible));

    partial void OnIsUpdateBannerDismissedChanged(bool value) => OnPropertyChanged(nameof(IsUpdateBannerVisible));

    /// <summary>
    /// True for a folder title that is plainly a 4-digit year (the user's own top-level naming
    /// convention, e.g. "2021") — used by <see cref="BuildNavigationItems"/> to find each vacation's year.
    /// Deliberately narrow (exactly 4 digits, parses as a plausible year) rather than a loose "contains
    /// digits" check, so a folder someone happens to name e.g. "Trip 2021" isn't mistaken for a year.
    /// </summary>
    private static bool IsPlainYear(string title) =>
        title.Length == 4 && int.TryParse(title, out var year) && year is >= 1900 and <= 2100;

    /// <summary>
    /// Builds the fixed 5-entry <see cref="NavigationItems"/> list ("Tous", "Année", "Au hasard",
    /// "Souvenirs", "Lieux" — per the user's own explicit request, nothing else: individual albums/
    /// folders, and a "People" section, were both tried and then removed at the user's own later
    /// request) and populates <see cref="VacationYearGroups"/> from the user's own vacation-folder
    /// convention, plus <see cref="LocationGroups"/> (see <see cref="BuildLocationGroups"/>).
    /// </summary>
    private void BuildNavigationItems(IReadOnlyList<AlbumInfo> albums)
    {
        NavigationItems.Clear();
        NavigationItems.Add(AllItem);
        NavigationItems.Add(YearsItem);
        NavigationItems.Add(new NavigationItemViewModel { Title = Strings.RandomFavoritesSlideshow, Kind = NavigationKind.RandomFavoritesSlideshow, Icon = "🔀", IconImagePath = "avares://App/Assets/Icons/nav-random.png" });
        NavigationItems.Add(VacationsItem);
        NavigationItems.Add(LocationsItem);

        // The user's own folder convention, changed on 2026-11-14 from an earlier, more nested one
        // (see git history for that version): a year folder ("2019", "2020"...) directly contains one
        // album per vacation/trip, named after it ("Alsace", "Barcelone"...) — no vacation sub-folder,
        // no "Toutes (<nom>)" album, just the vacation's own album right there. A year folder may still
        // carry a couple of unreadable smart albums alongside the real ones (named after the year
        // itself, or "Favorites"/"Favoris (year)" — the same two the previous convention also had to
        // skip), excluded by name below since nothing in the schema distinguishes a smart album from a
        // regular one (see PhotoLibraryReader.ListAlbums).
        var yearFolderUuids = albums
            .Where(a => a.IsFolder && IsPlainYear(a.Title))
            .ToDictionary(a => a.Uuid, a => int.Parse(a.Title));

        var vacationLinks = new List<(int Year, string VacationTitle, string AlbumUuid, string? KeyAssetUuid)>();

        foreach (var album in albums.Where(a => !a.IsFolder && a.ParentUuid is not null && yearFolderUuids.ContainsKey(a.ParentUuid)))
        {
            var year = yearFolderUuids[album.ParentUuid!];
            var isUnreadableSmartAlbum = album.Title == year.ToString() ||
                album.Title.Contains("Favorites", StringComparison.OrdinalIgnoreCase) ||
                album.Title.Contains("Favoris", StringComparison.OrdinalIgnoreCase);

            if (isUnreadableSmartAlbum)
            {
                continue;
            }

            vacationLinks.Add((year, album.Title, album.Uuid, album.KeyAssetUuid));
        }

        VacationYearGroups.Clear();
        _vacationAssetUuids = [];

        foreach (var yearLinks in vacationLinks.GroupBy(l => l.Year).OrderByDescending(g => g.Key))
        {
            var yearGroup = new VacationYearGroupViewModel { Year = yearLinks.Key };

            foreach (var link in yearLinks.OrderByDescending(l => l.VacationTitle))
            {
                // ListAssets orders newest-first; the user's own words were "une favorite... si pas de
                // favorites la première" — the vacation's first (oldest, chronologically) photo, not its
                // most recent, so that fallback takes the LAST element of this newest-first list. Above
                // both: the photo the user explicitly pinned as this album's own cover in Apple Photos
                // (AlbumInfo.KeyAssetUuid), per the user's own later request — but only if it's actually
                // one of this album's own assets (FirstOrDefault returns null otherwise, falling through
                // to the favorite/oldest logic below — e.g. KeyAssetUuid unverified on this schema, or a
                // pinned photo later removed from the album).
                var assets = _reader!.ListAssets(link.AlbumUuid);
                var coverAsset = (link.KeyAssetUuid is { } keyUuid ? assets.FirstOrDefault(a => a.Uuid == keyUuid) : null)
                    ?? assets.FirstOrDefault(a => a.IsFavorite)
                    ?? assets.LastOrDefault();

                yearGroup.Vacations.Add(new VacationGroupViewModel
                {
                    Title = link.VacationTitle,
                    AlbumUuid = link.AlbumUuid,
                    Count = assets.Count,
                    Cover = coverAsset is null ? null : GetOrCreateThumbnail(coverAsset),
                });

                _vacationAssetUuids.UnionWith(assets.Select(a => a.Uuid));
            }

            VacationYearGroups.Add(yearGroup);
        }

        // Correct as soon as Souvenirs is shown, before any scroll happens — see
        // CurrentMonthBannerText's remarks, same reasoning here via MainWindow's OnGridScrollChanged.
        CurrentVacationYearBannerText = VacationYearGroups.FirstOrDefault()?.Year.ToString();

        BuildLocationGroups();

        _navigationFocusedIndex = 0; // a freshly (re)loaded library always starts focus back at the top
    }

    /// <summary>
    /// How close two geotagged photos' coordinates need to be (as the crow flies) to count as "the same
    /// place" for <see cref="LocationGroups"/> — wide enough to merge normal GPS jitter and photos taken
    /// at different spots within the same city/area, narrow enough to keep visibly distinct trips apart.
    /// Not a scientifically tuned value — a reasonable default for a personal library, not a named-place
    /// lookup (see LocationGroupViewModel's remarks on why there's no reverse geocoding here at all).
    /// </summary>
    private const double LocationClusterRadiusKm = 25;

    /// <summary>
    /// Groups every geotagged asset in the whole library (<see cref="_allAssets"/>, not the current
    /// scope/filter — same reasoning as <see cref="VacationYearGroups"/>) into <see cref="LocationGroups"/>
    /// by rough proximity. A simple greedy single-pass clustering, not a proper algorithm (k-means etc.):
    /// each asset joins the first existing cluster within <see cref="LocationClusterRadiusKm"/> of its
    /// own coordinates (growing that cluster's running-average centroid as it goes), or starts a new one
    /// — order-dependent and not globally optimal, but more than adequate for "group nearby photos
    /// together" on a personal library, and keeps this a single pass over the assets rather than
    /// recomputing distances between every pair of clusters.
    /// </summary>
    private void BuildLocationGroups()
    {
        LocationGroups.Clear();

        var clusters = new List<(double Lat, double Lng, List<PhotoAsset> Assets)>();

        foreach (var asset in _allAssets.Where(a => a.Location is not null))
        {
            var (lat, lng) = asset.Location!.Value;
            var matchedCluster = clusters.FindIndex(c => HaversineDistanceKm(lat, lng, c.Lat, c.Lng) <= LocationClusterRadiusKm);

            if (matchedCluster < 0)
            {
                clusters.Add((lat, lng, [asset]));
                continue;
            }

            var (clusterLat, clusterLng, clusterAssets) = clusters[matchedCluster];
            clusterAssets.Add(asset);
            var count = clusterAssets.Count;
            clusters[matchedCluster] = (clusterLat + (lat - clusterLat) / count, clusterLng + (lng - clusterLng) / count, clusterAssets);
        }

        foreach (var cluster in clusters.OrderByDescending(c => c.Assets.Count))
        {
            // _allAssets is newest-first — the most recent favorite in the cluster, or else its most
            // recent photo at all, same cover convention as RebuildYearGroups.
            var coverAsset = cluster.Assets.FirstOrDefault(a => a.IsFavorite) ?? cluster.Assets.First();

            LocationGroups.Add(new LocationGroupViewModel
            {
                Latitude = cluster.Lat,
                Longitude = cluster.Lng,
                Count = cluster.Assets.Count,
                AssetUuids = cluster.Assets.Select(a => a.Uuid).ToList(),
                Cover = GetOrCreateThumbnail(coverAsset),
            });
        }
    }

    private static double HaversineDistanceKm(double lat1, double lng1, double lat2, double lng2)
    {
        const double earthRadiusKm = 6371.0;
        var dLat = double.DegreesToRadians(lat2 - lat1);
        var dLng = double.DegreesToRadians(lng2 - lng1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
            Math.Cos(double.DegreesToRadians(lat1)) * Math.Cos(double.DegreesToRadians(lat2)) *
            Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return earthRadiusKm * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    /// <summary>Called when the user picks a card or map pin in "Lieux" (tap, gamepad confirm, or a WebMessageReceived click on the map — see MainWindow): scopes the photo grid to that cluster's own photos and switches back to it (<see cref="IsShowingLocationsMap"/> false), same as <see cref="SelectVacation"/>.</summary>
    public void SelectLocationGroup(LocationGroupViewModel location)
    {
        IsShowingLocationsMap = false;
        IsViewingSingleLocation = true;
        SelectedViewMode = GridViewMode.AllPhotos;
        SelectedYearFilter = null;

        var uuids = new HashSet<string>(location.AssetUuids);
        _scopedAssets = _allAssets.Where(a => uuids.Contains(a.Uuid)).ToList();
        ApplyFilter();
    }

    partial void OnSelectedNavigationItemChanged(NavigationItemViewModel? value)
    {
        IsShowingVacationsGrid = value?.Kind == NavigationKind.VacationsGrid;
        IsShowingLocationsMap = value?.Kind == NavigationKind.LocationsMap;
        SelectedVacationTitle = null; // leaving a single vacation's photos, whatever's newly selected
        IsViewingSingleLocation = false; // leaving a single location cluster's photos, whatever's newly selected

        if (value is null || value.Kind == NavigationKind.RandomFavoritesSlideshow || _reader is null)
        {
            return;
        }

        if (value.Kind is NavigationKind.VacationsGrid or NavigationKind.LocationsMap)
        {
            return; // the Souvenirs/Lieux card grid is shown instead of the normal photo grid — no scope change
        }

        // "Tous" and "Année" share the exact same scope (every photo) — only the presentation differs,
        // per the user's own explicit request replacing the old on-screen view-mode toggle buttons.
        SelectedViewMode = value.Kind == NavigationKind.YearsGrid ? GridViewMode.Years : GridViewMode.AllPhotos;
        SelectedYearFilter = null;
        _scopedAssets = GetAllScopeAssets();
        ApplyFilter();
    }

    /// <summary>Called when the user picks a card in the Souvenirs grid (tap or gamepad confirm): scopes the photo grid to that vacation's album and switches back to it (<see cref="IsShowingVacationsGrid"/> false), same as selecting any other scope.</summary>
    public void SelectVacation(VacationGroupViewModel vacation)
    {
        if (_reader is null)
        {
            return;
        }

        IsShowingVacationsGrid = false;
        SelectedVacationTitle = vacation.Title;

        // Real user request: straight to the photos (no Années/Mois detour — MainWindow shows
        // SelectedVacationTitle as the same kind of big sticky banner Mois' own month grouping uses,
        // instead of offering that grouping here at all), and in chronological order (oldest first),
        // unlike every other scope here, which is newest-first — reliving a trip reads more naturally
        // "day 1 to the last day" than most-recent-first.
        SelectedViewMode = GridViewMode.AllPhotos;
        SelectedYearFilter = null;
        _scopedAssets = _reader.ListAssets(vacation.AlbumUuid).Reverse().ToList();
        ApplyFilter();
    }

    /// <summary>Breadcrumb shown while viewing a single vacation's own photos (see <see cref="SelectVacation"/>/<see cref="ReturnToSouvenirsCommand"/>) — null the rest of the time, including while "Souvenirs" itself (the card grid) is showing.</summary>
    [ObservableProperty]
    public partial string? SelectedVacationTitle { get; set; }

    /// <summary>
    /// Breadcrumb/back-button trigger shown while viewing a single location cluster's own photos (see
    /// <see cref="SelectLocationGroup"/>/<see cref="ReturnToLocationsCommand"/>) — false the rest of the
    /// time, including while "Lieux" itself (the map/card grid) is showing. A plain bool, not a title
    /// string like <see cref="SelectedVacationTitle"/>: a location cluster has no name to show (no
    /// reverse geocoding — see LocationGroupViewModel's remarks).
    /// </summary>
    [ObservableProperty]
    public partial bool IsViewingSingleLocation { get; set; }

    private readonly Random _random = new();

    /// <summary>
    /// Every favorite photo/video in the whole library (not the current scope/filter — "toutes les
    /// photos Favorites" per the user's own words), in a freshly randomized order each time this is
    /// called — see MainWindow's "Au hasard" row (NavigationKind.RandomFavoritesSlideshow), which opens
    /// the detail viewer on this list with the slideshow already running.
    /// </summary>
    public IReadOnlyList<PhotoAsset> GetShuffledFavorites()
    {
        var favorites = _allAssets.Where(a => a.IsFavorite).ToList();

        // Fisher-Yates — uniform shuffle in place, O(n), no sort-by-random-key bias.
        for (var i = favorites.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (favorites[i], favorites[j]) = (favorites[j], favorites[i]);
        }

        return favorites;
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedMediaTypeFilterChanged(MediaTypeFilter value) => ApplyFilter();

    [RelayCommand]
    private void SetMediaTypeFilter(MediaTypeFilter filter) => SelectedMediaTypeFilter = filter;

    private static readonly MediaTypeFilter[] MediaTypeFilterCycleOrder =
        [MediaTypeFilter.All, MediaTypeFilter.Photos, MediaTypeFilter.Videos, MediaTypeFilter.Favorites];

    /// <summary>Gamepad Y in MainWindow — cycles Tout → Photos → Vidéos → Favoris → Tout, same order as the on-screen filter buttons. Re-added at the user's own follow-up request after LB/RB (which used to do this) were repurposed for JumpFocus.</summary>
    public void CycleMediaTypeFilter()
    {
        var currentIndex = Array.IndexOf(MediaTypeFilterCycleOrder, SelectedMediaTypeFilter);
        var nextIndex = (currentIndex + 1) % MediaTypeFilterCycleOrder.Length;
        SelectedMediaTypeFilter = MediaTypeFilterCycleOrder[nextIndex];
    }

    /// <summary>
    /// LB — a faster way to move through the current grid than the stick one row at a time, per the
    /// user's own explicit request (this used to cycle the media-type filter instead; that's reachable
    /// from the on-screen buttons now). What one "jump" means depends on what's actually showing: a
    /// whole year section in the Souvenirs grid, a whole month section in Mois, or several rows at once
    /// on a flat list (Tous/Année) — each is a context where the stick alone is slow to get anywhere.
    /// </summary>
    public void JumpFocusBackward() => JumpFocus(-1);

    /// <summary>Mirror of <see cref="JumpFocusBackward"/>, forward (gamepad RB).</summary>
    public void JumpFocusForward() => JumpFocus(1);

    /// <summary>How many rows a jump moves on a flat grid (Tous/Année) — enough to meaningfully outpace stepping one row at a time with the stick, not so many it jumps past what the user meant to reach.</summary>
    private const int FastJumpRows = 5;

    private void JumpFocus(int direction)
    {
        if (!IsGridFocusActive)
        {
            return;
        }

        if (IsShowingVacationsGrid)
        {
            JumpToAdjacentSection(GetVacationSectionBoundaries(), direction);
        }
        else if (IsShowingLocationsMap)
        {
            MoveGridFocus(direction * FastJumpRows); // flat list of map markers — no column multiplier, there's no row/column shape to it
        }
        else if (SelectedViewMode == GridViewMode.Months)
        {
            JumpToAdjacentSection(GetMonthSectionBoundaries(), direction);
        }
        else
        {
            MoveGridFocus(direction * FastJumpRows * Math.Max(1, GridColumnsEstimate));
        }
    }

    /// <summary>Moves focus to the first item of the next/previous section, wherever the focus currently is within its own section — used by <see cref="JumpFocus"/> for both the Souvenirs grid (year sections) and Mois (month sections).</summary>
    private void JumpToAdjacentSection(List<(int Start, int Count)> sections, int direction)
    {
        if (sections.Count == 0)
        {
            return;
        }

        var currentSection = sections.FindIndex(s => _gridFocusedIndex >= s.Start && _gridFocusedIndex < s.Start + s.Count);
        if (currentSection < 0)
        {
            currentSection = direction > 0 ? -1 : sections.Count;
        }

        var targetSection = Math.Clamp(currentSection + direction, 0, sections.Count - 1);
        SetGridFocusedIndex(sections[targetSection].Start);
    }

    private List<(int Start, int Count)> GetVacationSectionBoundaries()
    {
        var sections = new List<(int Start, int Count)>();
        var index = 0;

        foreach (var yearGroup in VacationYearGroups)
        {
            sections.Add((index, yearGroup.Vacations.Count));
            index += yearGroup.Vacations.Count;
        }

        return sections;
    }

    private List<(int Start, int Count)> GetMonthSectionBoundaries()
    {
        var sections = new List<(int Start, int Count)>();
        var index = 0;

        foreach (var group in MonthGroups)
        {
            sections.Add((index, group.Thumbnails.Count));
            index += group.Thumbnails.Count;
        }

        return sections;
    }

    /// <summary>
    /// The assets matching the current scope/search, in the same order shown in the grid — the full
    /// set, independent of how many of them have actually been loaded into <see cref="Thumbnails"/>
    /// (see <see cref="PageSize"/>). The detail viewer's Next/Previous navigates this whole list, not
    /// just the page currently rendered.
    /// </summary>
    public IReadOnlyList<PhotoAsset> DisplayedAssets { get; private set; } = [];

    /// <summary>
    /// How many assets are added to <see cref="Thumbnails"/> (and so realized as grid cells, each
    /// decoding its own thumbnail) at a time. A real library can hold tens of thousands of items;
    /// adding them all to a non-virtualizing WrapPanel in one go was observed to make the UI
    /// thread unresponsive and eventually crash the app outright (real hardware, ~1TB library) —
    /// this cap exists because of that, not as a preemptive guess.
    /// </summary>
    public const int PageSize = 300;

    [ObservableProperty]
    public partial bool HasMoreToLoad { get; set; }

    /// <summary>Total of the current scope/filter (not the whole library — see BuildLibraryLoadedMessage for that), split photos/videos. Always current, not a loading-progress indicator.</summary>
    [ObservableProperty]
    public partial string CurrentScopeCountLabel { get; set; } = "";

    private void ApplyFilter()
    {
        Thumbnails.Clear();
        _thumbnailsByUuid.Clear();

        var query = _scopedAssets.AsEnumerable();
        query = SelectedMediaTypeFilter switch
        {
            MediaTypeFilter.Photos => query.Where(a => a.Kind == PhotoKind.Photo),
            MediaTypeFilter.Videos => query.Where(a => a.Kind == PhotoKind.Video),
            MediaTypeFilter.Favorites => query.Where(a => a.IsFavorite),
            _ => query,
        };

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            // Covers "nom" and "date" from the brief. Metadata search (keywords) is out of scope: the
            // engine does not read keyword/tag columns.
            query = query.Where(a =>
                a.FileName.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                a.DateCreated.ToString("yyyy-MM-dd").Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                a.DateCreated.ToString("d MMMM yyyy").Contains(SearchText, StringComparison.OrdinalIgnoreCase));
        }

        DisplayedAssets = query.ToList();
        _loadedCount = 0;

        // Real user request: not a loading-progress indicator (that was confusing as "X / Y") — the
        // total of the current scope/filter, split photos/videos, same wording as the global status
        // bar's library-wide count (see BuildLibraryLoadedMessage) but scoped to DisplayedAssets.
        var videoCount = DisplayedAssets.Count(a => a.Kind == PhotoKind.Video);
        CurrentScopeCountLabel = Strings.PhotoVideoCount(DisplayedAssets.Count - videoCount, videoCount);

        RebuildYearGroups();
        RebuildMonthGroupShells();
        LoadMore(); // realizes the first page of Thumbnails and files them into their month's bucket

        // Real user report: already drilled into an (often older) year, then switching the media-type
        // filter (e.g. Videos -> Photos) showed the right month headers and counts but most months
        // empty again — RebuildMonthGroupShells above always starts every month's Thumbnails bucket
        // empty, and LoadMore's cursor is global/newest-first across the WHOLE scope regardless of
        // SelectedYearFilter, so for an older year it wouldn't get back there again on its own (same
        // root cause OnSelectedYearFilterChanged's own call to this already fixed for the initial
        // drill-down — this covers every other reason DisplayedAssets can change while a year stays
        // selected: the media-type filter, search text, or the nav scope itself).
        if (SelectedYearFilter is int year)
        {
            EnsureYearRealized(year);
        }

        // A new scope/search always starts the gamepad focus ring back at the first cell of whichever
        // mode is active.
        ResetFocusForCurrentMode();
    }

    /// <summary>
    /// Years mode's tiles: one per distinct year in <see cref="DisplayedAssets"/>, each with its full
    /// count and a cover thumbnail. Covers are realized immediately (not paged like <see cref="Thumbnails"/>)
    /// — bounded by the number of distinct years in the library, not its total asset count, so this
    /// stays cheap even for a very large library.
    /// </summary>
    private void RebuildYearGroups()
    {
        YearGroups.Clear();

        foreach (var yearAssets in DisplayedAssets.GroupBy(a => a.DateCreated.Year))
        {
            // Real user request: a random favorite from the year, not always the same (most recent)
            // one — picking a different cover each time the library reloads is the whole point, same
            // spirit as "Au hasard"'s own shuffle (see _random). Falls back to the year's most recent
            // photo only when it has no favorite at all.
            var favoritesThisYear = yearAssets.Where(a => a.IsFavorite).ToList();
            var coverAsset = favoritesThisYear.Count > 0 ? favoritesThisYear[_random.Next(favoritesThisYear.Count)] : yearAssets.First();
            var cover = GetOrCreateThumbnail(coverAsset);

            YearGroups.Add(new YearGroupViewModel { Year = yearAssets.Key, Count = yearAssets.Count(), Cover = cover });
        }
    }

    /// <summary>
    /// Rebuilds <see cref="_allMonthGroups"/>/<see cref="_monthGroupsByKey"/> (every month, full counts)
    /// from <see cref="DisplayedAssets"/>, then applies <see cref="SelectedYearFilter"/> via
    /// <see cref="RefreshVisibleMonthGroups"/>. Each group starts with an empty Thumbnails collection —
    /// LoadMore fills it as assets are realized.
    /// </summary>
    private void RebuildMonthGroupShells()
    {
        _allMonthGroups = DisplayedAssets
            .GroupBy(a => (a.DateCreated.Year, a.DateCreated.Month))
            .Select(g => new MonthGroupViewModel { Year = g.Key.Year, Month = g.Key.Month, Count = g.Count() })
            .ToList();

        _monthGroupsByKey = _allMonthGroups.ToDictionary(g => (g.Year, g.Month));

        RefreshVisibleMonthGroups();
    }

    /// <summary>Recomputes <see cref="MonthGroups"/> (the bound, visible collection) from <see cref="_allMonthGroups"/> given <see cref="SelectedYearFilter"/>.</summary>
    private void RefreshVisibleMonthGroups()
    {
        MonthGroups.Clear();

        // Real user request: reading a single year's months in calendar order (January first, December
        // last) rather than newest-first — the convention the rest of the app uses (and still does here
        // too whenever _allMonthGroups spans more than one year, though Mois is only ever reached
        // already scoped to one specific year via DrillIntoYear/ReturnToYears).
        IEnumerable<MonthGroupViewModel> visible = SelectedYearFilter is int year
            ? _allMonthGroups.Where(g => g.Year == year).OrderBy(g => g.Month)
            : _allMonthGroups;

        foreach (var group in visible)
        {
            MonthGroups.Add(group);
        }

        // Correct as soon as Mois is shown, before any scroll happens — MainWindow's OnGridScrollChanged
        // keeps it in sync with whatever section is actually at the top from then on.
        CurrentMonthBannerText = MonthGroups.FirstOrDefault()?.Header;
    }

    /// <summary>Shares one <see cref="PhotoThumbnailViewModel"/> (and so one decoded bitmap) per asset across every place it's displayed — see <see cref="_thumbnailsByUuid"/>.</summary>
    private PhotoThumbnailViewModel GetOrCreateThumbnail(PhotoAsset asset)
    {
        if (!_thumbnailsByUuid.TryGetValue(asset.Uuid, out var thumbnail))
        {
            thumbnail = PhotoThumbnailViewModel.FromAsset(asset);
            _thumbnailsByUuid[asset.Uuid] = thumbnail;
        }

        return thumbnail;
    }

    private int _loadedCount;

    public void LoadMore()
    {
        foreach (var asset in DisplayedAssets.Skip(_loadedCount).Take(PageSize))
        {
            var thumbnail = GetOrCreateThumbnail(asset);
            Thumbnails.Add(thumbnail);

            // The Contains guard (absent before EnsureYearRealized existed, when every asset could only
            // ever reach a month bucket through this one loop) now matters: an asset LoadMore's cursor
            // hasn't reached yet can already be in its bucket if the user drilled straight into its year
            // — without it, this cursor eventually catching up to that same asset would add it twice.
            if (_monthGroupsByKey.TryGetValue((asset.DateCreated.Year, asset.DateCreated.Month), out var monthGroup)
                && !monthGroup.Thumbnails.Contains(thumbnail))
            {
                monthGroup.Thumbnails.Add(thumbnail);
            }
        }

        _loadedCount = Math.Min(_loadedCount + PageSize, DisplayedAssets.Count);
        HasMoreToLoad = _loadedCount < DisplayedAssets.Count; // still needed: OnGridScrollChanged checks this to know whether to keep auto-loading
    }

    /// <summary>
    /// Realizes every one of <paramref name="year"/>'s assets into their month bucket right away,
    /// instead of waiting for <see cref="LoadMore"/>'s global cursor to eventually reach that far back
    /// — see <see cref="OnSelectedYearFilterChanged"/>. Always goes through <see cref="GetOrCreateThumbnail"/>
    /// (idempotent: shares the same instance/decoded bitmap rather than re-decoding one already
    /// realized elsewhere — e.g. as a Years-tile cover, which creates the instance but does NOT file it
    /// into a month bucket, so checking <see cref="_thumbnailsByUuid"/> alone isn't enough here), but
    /// only adds it to the month bucket if it isn't there yet — safe to call repeatedly for the same
    /// year (drilling in, backing out, drilling in again) without duplicating entries in that bucket.
    /// </summary>
    private void EnsureYearRealized(int year)
    {
        foreach (var asset in DisplayedAssets.Where(a => a.DateCreated.Year == year))
        {
            if (!_monthGroupsByKey.TryGetValue((asset.DateCreated.Year, asset.DateCreated.Month), out var monthGroup))
            {
                continue;
            }

            var thumbnail = GetOrCreateThumbnail(asset);
            if (!monthGroup.Thumbnails.Contains(thumbnail))
            {
                monthGroup.Thumbnails.Add(thumbnail);
            }
        }
    }
}

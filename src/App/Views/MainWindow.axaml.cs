using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using App.Localization;
using App.Services;
using App.ViewModels;
using PhotosEngine;

namespace App.Views;

public partial class MainWindow : Window
{
    /// <summary>Set by App.axaml.cs before Show() when a library path was given on the command line (dev/test convenience).</summary>
    public string? StartupLibraryPathOverride { get; set; }

    // Margin added on each side of a grid cell (see MainWindow.axaml) — combined with the user-adjustable
    // MainViewModel.ThumbnailSize to estimate one cell's total on-screen footprint, itself only used to
    // estimate how many thumbnails fit per WrapPanel row so the gamepad's Up/Down can step by a full row
    // instead of a single item. An estimate, not a layout computation: pixel-perfect accuracy isn't
    // needed for a step size.
    private const double ThumbnailCellMargin = 6;

    // The Margin="16" each of the 3 view modes' outer ItemsControl carries (see MainWindow.axaml) —
    // subtracted from GridAreaHost's full width in UpdateGridColumnsEstimate so the column estimate
    // matches the WrapPanel's actual available width, not the whole content area.
    private const double ThumbnailsItemsControlMargin = 16;

    private readonly DispatcherTimer _gamepadTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    /// <summary>
    /// Real user request: the on-screen gamepad hints used to stay up for as long as the gamepad kept
    /// being used, cluttering the screen indefinitely — now hidden again 3s after the last gamepad
    /// action (restarted on every one, not a one-shot from the first — see <see cref="OnGamepadAction"/>).
    /// PhotoDetailWindow has its own copy of this same mechanism.
    /// </summary>
    private readonly DispatcherTimer _gamepadHintsHideTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly XInputGamepad _gamepad = new();
    private CancellationTokenSource? _driveWaitCts;

    /// <summary>
    /// "Lieux"'s interactive map — null whenever <see cref="App.IsHeadlessForTesting"/> is set, same
    /// reasoning as <see cref="PhotoDetailWindow"/>'s own embedded video player: a NativeWebView is a
    /// real native control-host surface, always constructed regardless of a check made afterwards, so
    /// it's built here in code rather than declared in MainWindow.axaml (which only carries the
    /// "LocationsMapHost" placeholder Border it gets inserted into as a Child).
    /// </summary>
    private readonly NativeWebView? _locationsMapPlayer;
    private string? _locationsMapHtmlPath;

    /// <summary>Last position a real PointerMoved reported — see that subscription's own remarks.</summary>
    private Point? _lastPointerPosition;

    public MainWindow()
    {
        InitializeComponent();
        Opened += async (_, _) => await InitializeLibraryAsync();

        if (!App.IsHeadlessForTesting)
        {
            _locationsMapPlayer = new NativeWebView { Background = Brushes.Black, Focusable = false, IsTabStop = false };
            if (this.FindControl<Border>("LocationsMapHost") is { } mapHost)
            {
                mapHost.Child = _locationsMapPlayer;
            }

            _locationsMapPlayer.WebMessageReceived += OnLocationsMapMessageReceived;
        }

        Closed += (_, _) => DeleteLocationsMapHtmlFile();

        _gamepad.DirectionUpRequested += () => OnGamepadAction(vm => vm.MoveFocusUp());
        _gamepad.DirectionDownRequested += () => OnGamepadAction(vm => vm.MoveFocusDown());
        _gamepad.DirectionLeftRequested += () => OnGamepadAction(vm => vm.MoveFocusLeft());
        _gamepad.DirectionRightRequested += () => OnGamepadAction(vm => vm.MoveFocusRight());
        _gamepad.ConfirmRequested += () => OnGamepadAction(vm =>
        {
            if (vm.IsQuitConfirmationVisible)
            {
                OnQuitClick(this, new RoutedEventArgs());
            }
            else
            {
                vm.ActivateFocusedItem();
            }
        });
        // B used to ask to quit here — real user request: reaching for B instinctively means "go back
        // one level", so it's now exactly that instead (cancels the quit confirmation if it's up,
        // otherwise backs out of a year drill-down or a single Souvenirs album's photos, whichever
        // breadcrumb is currently showing — see MainViewModel.SelectedYearFilter/SelectedVacationTitle).
        // Quitting moved to its own dedicated button: Start (see StartRequested below).
        _gamepad.CloseRequested += () => OnGamepadAction(vm =>
        {
            if (vm.IsQuitConfirmationVisible)
            {
                vm.IsQuitConfirmationVisible = false;
            }
            else if (vm.SelectedYearFilter is not null)
            {
                vm.ReturnToYearsCommand.Execute(null);
            }
            else if (vm.SelectedVacationTitle is not null)
            {
                vm.ReturnToSouvenirsCommand.Execute(null);
            }
            else if (vm.IsViewingSingleLocation)
            {
                vm.ReturnToLocationsCommand.Execute(null);
            }
        });
        _gamepad.StartRequested += () => OnGamepadAction(vm => vm.IsQuitConfirmationVisible = true);
        // LT/RT: thumbnail density almost everywhere, but zoom on the "Lieux" map instead (a density
        // control is meaningless there) — real user request, see ZoomLocationsMap.
        _gamepad.IncreaseThumbnailDensityRequested += () => OnGamepadAction(vm =>
        {
            if (vm.IsShowingLocationsMap) { ZoomLocationsMap(1); return; }
            vm.IncreaseColumns(GetAvailableGridWidth());
        });
        _gamepad.DecreaseThumbnailDensityRequested += () => OnGamepadAction(vm =>
        {
            if (vm.IsShowingLocationsMap) { ZoomLocationsMap(-1); return; }
            vm.DecreaseColumns(GetAvailableGridWidth());
        });
        // Right stick: otherwise unused anywhere in this app — pans the "Lieux" map (real user request).
        // Not routed through OnGamepadAction: that would reset the 3s gamepad-hints timer and re-hide
        // the cursor on every single poll tick while the stick merely rests in its own deadzone (0, 0).
        _gamepad.RightStickChanged += (dx, dy) =>
        {
            if (DataContext is MainViewModel { IsShowingLocationsMap: true } vm && (dx != 0 || dy != 0))
            {
                vm.IsGamepadHintsVisible = true;
                _gamepadHintsHideTimer.Stop();
                _gamepadHintsHideTimer.Start();
                SetGamepadCursorHidden(true);
                PanLocationsMap(dx, dy);
            }
        };

        // LB/RB: a faster way to move through the current grid than the stick one row at a time — see
        // MainViewModel.JumpFocus for what a "jump" means in each mode. Repurposed from the media-type
        // filter cycle, which the user then asked back for — see Y below — at the user's own explicit
        // request.
        _gamepad.PaneLeftRequested += () => OnGamepadAction(vm => vm.JumpFocusBackward());
        _gamepad.PaneRightRequested += () => OnGamepadAction(vm => vm.JumpFocusForward());

        // Y: cycles the media-type filter (Tout/Photos/Vidéos/Favoris) — the user's own follow-up
        // request once LB/RB (which used to do this) were repurposed for JumpFocus above. Reuses the
        // same OpenInSystemPlayerRequested event PhotoDetailWindow binds Y to ("open in system player"
        // there) — meaningless in the main grid, so free to mean something else entirely here; each
        // window only subscribes to what's relevant to it.
        _gamepad.OpenInSystemPlayerRequested += () => OnGamepadAction(vm => vm.CycleMediaTypeFilter());

        _gamepadTimer.Tick += (_, _) => _gamepad.Poll();
        Opened += (_, _) => _gamepadTimer.Start();
        Closed += (_, _) =>
        {
            _gamepadTimer.Stop();
            _gamepadHintsHideTimer.Stop();
        };

        _gamepadHintsHideTimer.Tick += (_, _) =>
        {
            _gamepadHintsHideTimer.Stop();
            HideGamepadHints();
        };
        Resized += (_, _) => UpdateGridColumnsEstimate();

        // Any real keyboard/mouse/touch input hides the gamepad hints again — see
        // MainViewModel.IsGamepadHintsVisible. Added at the window level (not a specific control) so
        // it fires regardless of which control currently has focus.
        PointerMoved += (_, _) => HideGamepadHints();
        PointerPressed += (_, _) => HideGamepadHints();
        KeyDown += (_, _) => HideGamepadHints();

        // Real user request: the mouse cursor stays visible (and, on a TV with no real mouse plugged
        // in, often frozen mid-screen) the whole time the gamepad is actually being used — hidden on
        // the next gamepad action, shown again the moment the pointer actually moves. Deliberately NOT
        // tied to HideGamepadHints/_gamepadHintsHideTimer: that 3s timeout is about the on-screen hint
        // overlay's own visibility, not about which input device is currently "active" — the cursor
        // should stay hidden for as long as nothing but the gamepad has been touched, however long that is.
        //
        // Real user report (after "Lieux"'s map was added): the cursor sometimes reappeared on its own
        // despite only the gamepad being used. A plain PointerMoved subscription re-shows it on ANY
        // event, including a synthetic one the OS can raise at the pointer's CURRENT position with no
        // real physical movement at all (e.g. around a child HWND's focus/Z-order changes — this
        // window's second NativeWebView, the Lieux map, re-navigates every time that tab is revisited).
        // Comparing against the last known position filters those out — unverified against the real
        // report in this sandbox (no functional WebView2/real mouse here), but a real mouse move always
        // changes the reported position, so this can only ever suppress a position-identical, therefore
        // definitely-not-a-real-move, event.
        PointerMoved += (_, e) =>
        {
            var position = e.GetPosition(this);
            if (_lastPointerPosition == position)
            {
                return;
            }

            _lastPointerPosition = position;
            SetGamepadCursorHidden(false);
        };

        // The window now runs borderless/fullscreen (no title bar, no close button) — Escape is the
        // one keyboard way out, same convention as a lot of fullscreen games/kiosk apps.
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                OnQuitClick(this, new RoutedEventArgs());
            }
        };

        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel viewModel)
            {
                viewModel.ActivateFocusedThumbnailRequested += index => OpenDetailWindow(viewModel, viewModel.DisplayedAssets, index);
                viewModel.RandomFavoritesSlideshowRequested += () => OpenRandomFavoritesSlideshow(viewModel);
                viewModel.Thumbnails.CollectionChanged += (_, _) => UpdateGridColumnsEstimate();
                viewModel.YearGroups.CollectionChanged += (_, _) => UpdateGridColumnsEstimate();
                viewModel.MonthGroups.CollectionChanged += (_, _) => UpdateGridColumnsEstimate();
                viewModel.GridFocusChanged += index => ScrollFocusedItemIntoView(viewModel, index);
                viewModel.NavigationFocusChanged += ScrollNavigationItemIntoView;
                viewModel.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(MainViewModel.ThumbnailSize))
                    {
                        UpdateGridColumnsEstimate();

                        // Real bug report: changing the thumbnail density (gamepad LT/RT) reflowed the
                        // WrapPanel to the new cell size without re-syncing the scroll offset, so the
                        // focused item's cell could end up misaligned with, or scrolled off from, where
                        // the focus ring actually was. Posted at Loaded priority so the WrapPanel has
                        // already re-measured/re-arranged at the new ThumbnailSize before BringIntoView
                        // computes against it — same ordering concern as the fade-in elsewhere in this
                        // codebase (see PhotoDetailWindow.OnViewModelPropertyChanged's remarks).
                        if (viewModel.IsGridFocusActive && viewModel.GridFocusedIndex >= 0)
                        {
                            var index = viewModel.GridFocusedIndex;
                            Dispatcher.UIThread.Post(() => ScrollFocusedItemIntoView(viewModel, index), DispatcherPriority.Loaded);
                        }
                    }
                    else if (e.PropertyName == nameof(MainViewModel.SelectedViewMode))
                    {
                        AnimateModeTransition();
                        ResetGridScrollPosition();
                    }
                    else if (e.PropertyName is nameof(MainViewModel.SelectedMediaTypeFilter) or nameof(MainViewModel.SelectedYearFilter))
                    {
                        ResetGridScrollPosition();
                    }
                    else if (e.PropertyName == nameof(MainViewModel.IsShowingLocationsMap) && viewModel.IsShowingLocationsMap)
                    {
                        RenderLocationsMap(viewModel);
                    }
                };
            }
        };
    }

    /// <summary>
    /// Real bug report: moving the gamepad's focus ring past the edge of the visible grid didn't
    /// scroll the view, so the cursor could end up off-screen with no visual feedback at all. The
    /// WrapPanel here isn't virtualizing (every realized Thumbnails item already has a container,
    /// capped at PageSize anyway), so ContainerFromIndex reliably finds it regardless of scroll
    /// position. Generalized across the 3 view modes — see MainViewModel.GridFocusChanged, raised
    /// with an index into whichever sequence MainViewModel.CurrentFocusItems currently is.
    /// </summary>
    private void ScrollFocusedItemIntoView(MainViewModel viewModel, int index)
    {
        if (viewModel.IsShowingVacationsGrid)
        {
            ScrollVacationCardIntoView(viewModel, index);
            return;
        }

        if (viewModel.IsShowingLocationsMap)
        {
            // No Avalonia-side card to bring into view any more — each location is a marker drawn
            // directly on the map's own HTML page (real user request: "les cartes sur la carte et pas
            // en bas") — push the focus ring in there instead, via InvokeScript.
            HighlightFocusedLocationMarker(index);
            return;
        }

        switch (viewModel.SelectedViewMode)
        {
            case GridViewMode.Years:
                this.FindControl<ItemsControl>("YearsItemsControl")?.ContainerFromIndex(index)?.BringIntoView();
                break;

            case GridViewMode.Months:
                ScrollMonthThumbnailIntoView(viewModel, index);
                break;

            default:
                this.FindControl<ItemsControl>("ThumbnailsItemsControl")?.ContainerFromIndex(index)?.BringIntoView();
                break;
        }
    }

    /// <summary>
    /// Months mode's focus index is into the flattened concatenation of every section's Thumbnails
    /// (see MainViewModel.MonthModeFocusItems), not a single ItemsControl's own items — this walks
    /// MonthGroups to find which section (and which position within it) that flattened index falls
    /// into, then reaches that section's own nested ItemsControl (one per month, inside the outer
    /// "MonthsItemsControl") via its visual tree rather than by name: a DataTemplate's named elements
    /// don't register in the Window's NameScope (they're generated once per section), unlike
    /// "ThumbnailsItemsControl"/"YearsItemsControl" above, which are declared directly in MainWindow.axaml.
    /// </summary>
    private void ScrollMonthThumbnailIntoView(MainViewModel viewModel, int flattenedIndex)
    {
        var remaining = flattenedIndex;
        var groupIndex = 0;

        foreach (var group in viewModel.MonthGroups)
        {
            if (remaining < group.Thumbnails.Count)
            {
                break;
            }

            remaining -= group.Thumbnails.Count;
            groupIndex++;
        }

        var outer = this.FindControl<ItemsControl>("MonthsItemsControl");
        var groupContainer = outer?.ContainerFromIndex(groupIndex);
        var nestedItemsControl = groupContainer?.FindDescendantOfType<ItemsControl>();
        nestedItemsControl?.ContainerFromIndex(remaining)?.BringIntoView();
    }

    /// <summary>Same reasoning as <see cref="ScrollMonthThumbnailIntoView"/>: the Souvenirs grid's focus index is into the flattened concatenation of every year section's cards (see MainViewModel.VacationFocusItems), not a single ItemsControl's own items.</summary>
    private void ScrollVacationCardIntoView(MainViewModel viewModel, int flattenedIndex)
    {
        var remaining = flattenedIndex;
        var groupIndex = 0;

        foreach (var yearGroup in viewModel.VacationYearGroups)
        {
            if (remaining < yearGroup.Vacations.Count)
            {
                break;
            }

            remaining -= yearGroup.Vacations.Count;
            groupIndex++;
        }

        var outer = this.FindControl<ItemsControl>("VacationYearsItemsControl");
        var groupContainer = outer?.ContainerFromIndex(groupIndex);
        var nestedItemsControl = groupContainer?.FindDescendantOfType<ItemsControl>();
        nestedItemsControl?.ContainerFromIndex(remaining)?.BringIntoView();
    }

    /// <summary>Same fix as <see cref="ScrollFocusedItemIntoView"/>, for the navigation list.</summary>
    private void ScrollNavigationItemIntoView(int index)
    {
        if (DataContext is not MainViewModel viewModel || index < 0 || index >= viewModel.NavigationItems.Count)
        {
            return;
        }

        this.FindControl<ListBox>("NavigationListBox")?.ScrollIntoView(viewModel.NavigationItems[index]);
    }

    /// <summary>Runs a gamepad-triggered action and marks the gamepad as the active input device (shows the on-screen hints).</summary>
    private void OnGamepadAction(Action<MainViewModel> action)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        viewModel.IsGamepadHintsVisible = true;
        _gamepadHintsHideTimer.Stop();
        _gamepadHintsHideTimer.Start();
        SetGamepadCursorHidden(true);
        action(viewModel);
    }

    private void HideGamepadHints()
    {
        _gamepadHintsHideTimer.Stop();
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.IsGamepadHintsVisible = false;
        }
    }

    private void SetGamepadCursorHidden(bool hidden) => Cursor = hidden ? new Cursor(StandardCursorType.None) : Cursor.Default;

    /// <summary>
    /// Estimates how many thumbnails/tiles fit per WrapPanel row from the real rendered width, for the
    /// gamepad's Up/Down step size (see <see cref="MainViewModel.GridColumnsEstimate"/>). Measured off
    /// "GridAreaHost" (the content area shared by all 3 view modes) rather than any one mode's own
    /// ItemsControl: all 3 use the same cell size (ThumbnailSize) and the same 16px ItemsControl
    /// margin on each side, so one formula covers every mode, including the Months grid's several
    /// per-section nested WrapPanels. Unverified on a real window/screen (no display in this dev
    /// environment) — same caveat as the rest of the gamepad support.
    /// </summary>
    private void UpdateGridColumnsEstimate()
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        var availableWidth = GetAvailableGridWidth();
        var cellWidth = viewModel.ThumbnailSize + ThumbnailCellMargin;
        viewModel.GridColumnsEstimate = availableWidth > 0 ? Math.Max(1, (int)(availableWidth / cellWidth)) : 1;
    }

    /// <summary>The real, currently-rendered width available to the grid — shared by UpdateGridColumnsEstimate and MainViewModel.SetColumnCount (via IncreaseColumns/DecreaseColumns) so both agree on the same number.</summary>
    private double GetAvailableGridWidth()
    {
        var hostWidth = this.FindControl<Control>("GridAreaHost")?.Bounds.Width ?? 0;
        return Math.Max(0, hostWidth - (2 * ThumbnailsItemsControlMargin));
    }

    /// <summary>
    /// Real user report: switching the media-type filter, the Mois/Années toggle, or drilling into/out
    /// of a year left whichever grid was showing at whatever scroll position it happened to be at,
    /// instead of starting back at the top of the now-different content. Resets all 3 — only the
    /// currently-visible one matters, but an invisible one's scroll offset is harmless to reset too and
    /// this avoids having to track which mode is active here as well as in the ViewModel.
    /// </summary>
    private void ResetGridScrollPosition()
    {
        foreach (var name in new[] { "AllPhotosScrollViewer", "YearsScrollViewer", "MonthsScrollViewer" })
        {
            if (this.FindControl<ScrollViewer>(name) is { } scrollViewer)
            {
                scrollViewer.Offset = default;
            }
        }
    }

    private async Task InitializeLibraryAsync()
    {
        if (DataContext is not MainViewModel viewModel || viewModel.IsLibraryLoaded)
        {
            return; // already loaded directly by the caller (tests, HeadlessPreview) — don't override it
        }

        var resolved = LibraryResolver.Resolve(
            StartupLibraryPathOverride, LibrarySettings.LoadLastLibraryPath(), Directory.Exists);

        var path = resolved.PathToLoad;

        if (path is null && resolved.UnavailableRememberedPath is not null)
        {
            path = await WaitForRememberedLibraryAsync(viewModel, resolved.UnavailableRememberedPath);
        }

        path ??= await LibraryFolderPicker.PickAsync(TopLevel.GetTopLevel(this));

        if (path is null)
        {
            if (!viewModel.HasError)
            {
                viewModel.StatusMessage = Strings.NoLibrarySelected;
                viewModel.HasError = true;
            }

            return;
        }

        await viewModel.LoadLibraryAsync(path);
        if (viewModel.IsLibraryLoaded)
        {
            LibrarySettings.SaveLastLibraryPath(path);
        }
    }

    /// <summary>
    /// Real-world report: on launch, the remembered library (on an external drive) is sometimes not
    /// yet mounted — the drive takes a moment to finish mounting after the PC/TV powers on together —
    /// so the very first check failed and showed a "library not found" error on an otherwise normal
    /// startup. Shows a full overlay (shadowing the rest of the app, per the user's explicit request)
    /// and polls indefinitely (see <see cref="LibraryResolver.WaitForPathAsync"/>) — there is no
    /// timeout; the overlay's own "change library" / "quit" buttons (<see cref="OnCancelDriveWaitClick"/>,
    /// <see cref="OnQuitClick"/>) are the only way out besides the drive actually showing up.
    /// </summary>
    private async Task<string?> WaitForRememberedLibraryAsync(MainViewModel viewModel, string rememberedPath)
    {
        viewModel.WaitingForDrivePath = rememberedPath;
        viewModel.IsWaitingForDrive = true;

        _driveWaitCts = new CancellationTokenSource();
        try
        {
            var becameAvailable = await LibraryResolver.WaitForPathAsync(
                rememberedPath, Directory.Exists, TimeSpan.FromSeconds(1),
                (interval, ct) => Task.Delay(interval, ct), _driveWaitCts.Token);

            return becameAvailable ? rememberedPath : null;
        }
        finally
        {
            viewModel.IsWaitingForDrive = false;
            _driveWaitCts.Dispose();
            _driveWaitCts = null;
        }
    }

    /// <summary>Overlay's "change library" button: stops the indefinite wait so <see cref="InitializeLibraryAsync"/>'s normal fallthrough opens the folder picker.</summary>
    private void OnCancelDriveWaitClick(object? sender, RoutedEventArgs e) => _driveWaitCts?.Cancel();

    /// <summary>Quit-confirmation overlay's "cancel" button — dismisses it without quitting (same as pressing B again).</summary>
    private void OnCancelQuitConfirmationClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.IsQuitConfirmationVisible = false;
        }
    }

    /// <summary>Overlay's "quit" button.</summary>
    private void OnQuitClick(object? sender, RoutedEventArgs e)
    {
        _driveWaitCts?.Cancel();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            lifetime.Shutdown();
        }
        else
        {
            Close();
        }
    }

    private async void OnChangeLibraryClick(object? sender, RoutedEventArgs e)
    {
        var path = await LibraryFolderPicker.PickAsync(TopLevel.GetTopLevel(this));
        if (path is null || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        await viewModel.LoadLibraryAsync(path);
        if (viewModel.IsLibraryLoaded)
        {
            LibrarySettings.SaveLastLibraryPath(path);
        }
    }

    // How far from the bottom of the scrollable content (in pixels) the next page is loaded, so new
    // thumbnails are already there by the time the user actually reaches the end instead of hitting a
    // hard stop and having to click "Show more" — requested explicitly ("anticiper les photos bien
    // plus bas"). The manual button stays as a fallback (e.g. if a resize or a very fast scroll skips
    // past this margin in one jump) but shouldn't normally need to be clicked anymore.
    private const double ScrollLoadAheadMargin = 800;

    private void OnGridScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer scrollViewer || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        if (viewModel.HasMoreToLoad)
        {
            var remaining = scrollViewer.Extent.Height - (scrollViewer.Offset.Y + scrollViewer.Viewport.Height);
            if (remaining <= ScrollLoadAheadMargin)
            {
                viewModel.LoadMore();
            }
        }

        if (scrollViewer.Name == "MonthsScrollViewer")
        {
            UpdateCurrentMonthBanner(viewModel, scrollViewer);
        }
    }

    /// <summary>Same idea as <see cref="UpdateCurrentMonthBanner"/>, for the Souvenirs grid's year sections — wired to VacationsScrollViewer's own ScrollChanged (no pagination to check there, unlike Mois/Tous).</summary>
    private void OnVacationsScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer scrollViewer || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        var outer = this.FindControl<ItemsControl>("VacationYearsItemsControl");
        if (outer is null)
        {
            return;
        }

        var index = FindTopmostVisibleSectionIndex(outer, scrollViewer, viewModel.VacationYearGroups.Count);
        if (index is int i)
        {
            viewModel.CurrentVacationYearBannerText = viewModel.VacationYearGroups[i].Year.ToString();
        }
    }

    /// <summary>
    /// Real user request: a long list of months (or Souvenirs' years) made it easy to lose track of
    /// where you were, since each section's own header scrolls away with its photos — keeps
    /// MainViewModel.CurrentMonthBannerText in sync with whichever month has actually scrolled to the
    /// top, in a banner that stays on screen instead. A ViewModel has no layout access of its own, so
    /// this (and OnVacationsScrollChanged's equivalent) lives here, driven by each ScrollViewer's own
    /// ScrollChanged.
    /// </summary>
    private void UpdateCurrentMonthBanner(MainViewModel viewModel, ScrollViewer scrollViewer)
    {
        var outer = this.FindControl<ItemsControl>("MonthsItemsControl");
        if (outer is null)
        {
            return;
        }

        var index = FindTopmostVisibleSectionIndex(outer, scrollViewer, viewModel.MonthGroups.Count);
        if (index is int i)
        {
            viewModel.CurrentMonthBannerText = viewModel.MonthGroups[i].Header;
        }
    }

    /// <summary>
    /// Finds whichever of <paramref name="outer"/>'s first <paramref name="sectionCount"/> containers has
    /// scrolled up to or past <paramref name="scrollViewer"/>'s own top edge — the section actually in
    /// view right now. Sections are rendered in visual order, so the search can stop at the first one
    /// that hasn't reached the top yet.
    /// </summary>
    private static int? FindTopmostVisibleSectionIndex(ItemsControl outer, ScrollViewer scrollViewer, int sectionCount)
    {
        int? current = null;

        for (var i = 0; i < sectionCount; i++)
        {
            var container = outer.ContainerFromIndex(i);
            if (container is null)
            {
                break;
            }

            var top = container.TranslatePoint(new Point(0, 0), scrollViewer)?.Y ?? double.PositiveInfinity;
            if (top > 0)
            {
                break;
            }

            current = i;
        }

        return current;
    }

    private void OnThumbnailDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel ||
            sender is not Control { DataContext: PhotoThumbnailViewModel thumbnail })
        {
            return;
        }

        var index = viewModel.DisplayedAssets
            .Select((asset, i) => (asset, i))
            .FirstOrDefault(pair => pair.asset.Uuid == thumbnail.Uuid, (null!, -1))
            .i;

        if (index < 0)
        {
            return;
        }

        OpenDetailWindow(viewModel, viewModel.DisplayedAssets, index);
    }

    /// <summary>"Au hasard" row's tap (see OnNavigationItemTapped below) — opens the detail viewer on a freshly shuffled list of every favorite in the library, slideshow already running.</summary>
    private void OpenRandomFavoritesSlideshow(MainViewModel viewModel)
    {
        var favorites = viewModel.GetShuffledFavorites();
        if (favorites.Count == 0)
        {
            return; // nothing to show — silently a no-op, nothing useful to say beyond that
        }

        OpenDetailWindow(viewModel, favorites, index: 0, startSlideshow: true);
    }

    /// <summary>
    /// Opens the fullscreen viewer at the given index into <see cref="MainViewModel.DisplayedAssets"/>
    /// — shared by a mouse double-tap and the gamepad's confirm button. Stops this window's own
    /// gamepad polling for the dialog's lifetime: PhotoDetailWindow has its own XInputGamepad instance,
    /// and without this, both would react to the same button press at once (e.g. "A" simultaneously
    /// toggling the slideshow in the now-open viewer and re-activating a grid cell behind it).
    ///
    /// Real user report: pressing A several times in a row opened that many separate detail windows.
    /// Root cause: <c>ShowDialog</c> returns a <see cref="Task"/> that only completes once the dialog
    /// closes, but the call here was never awaited — so the <c>finally</c> block's
    /// <see cref="_gamepadTimer"/>.Start() ran immediately instead of once the viewer actually closed,
    /// resuming this window's own gamepad polling (and so its own reaction to further A presses) while
    /// the dialog was still open. Awaiting it properly keeps polling stopped for the dialog's real
    /// lifetime, same as the comment above always said it should.
    /// </summary>
    private async void OpenDetailWindow(MainViewModel viewModel, IReadOnlyList<PhotoAsset> assets, int index, bool startSlideshow = false)
    {
        _gamepadTimer.Stop();
        try
        {
            var detailViewModel = new PhotoDetailViewModel(assets, index);
            if (startSlideshow)
            {
                detailViewModel.ToggleSlideshow();
            }

            var detailWindow = new PhotoDetailWindow { DataContext = detailViewModel };
            await detailWindow.ShowDialog(this);

            // Real user report: closing the viewer left the grid focused/scrolled wherever it was
            // opened from, even after navigating Next/Previous to a different photo inside it — see
            // MainViewModel.SetGridFocusToAsset's remarks.
            viewModel.SetGridFocusToAsset(detailViewModel.CurrentAsset.Uuid);
        }
        finally
        {
            _gamepadTimer.Start();
        }
    }

    /// <summary>
    /// Intercepts "Au hasard"'s tap before it reaches the ListBox's bound SelectedItem — it's a one-shot
    /// action (launches a slideshow), not a scope to select/highlight (see
    /// MainViewModel.NavigationKind.RandomFavoritesSlideshow). "Tous" and "Souvenirs" are both real
    /// scopes now and flow through the normal SelectedItem binding instead; this handler does nothing
    /// for them.
    /// </summary>
    private void OnNavigationItemTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel || sender is not Control { DataContext: NavigationItemViewModel item })
        {
            return;
        }

        if (item.Kind == NavigationKind.RandomFavoritesSlideshow)
        {
            OpenRandomFavoritesSlideshow(viewModel);
            e.Handled = true;
        }
    }

    /// <summary>Souvenirs card click: scopes the photo grid to that vacation's album (see MainViewModel.SelectVacation). Same Tapped-on-the-Border convention as <see cref="OnYearTileTapped"/>.</summary>
    private void OnVacationCardTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel || sender is not Control { DataContext: VacationGroupViewModel vacation })
        {
            return;
        }

        viewModel.SelectVacation(vacation);
    }

    /// <summary>Years mode's tile click: drills down into that year's Months (see MainViewModel.DrillIntoYear). Same Tapped-on-the-Border convention as <see cref="OnNavigationItemTapped"/>.</summary>
    private void OnYearTileTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel ||
            sender is not Control { DataContext: YearGroupViewModel tile })
        {
            return;
        }

        viewModel.DrillIntoYearCommand.Execute(tile.Year);
    }

    /// <summary>
    /// Gives a <see cref="MainViewModel.SelectedViewMode"/> change (in particular a year drill-down/
    /// back) a real scale+fade rather than an instant cut, using "ModeContentHost"'s RenderTransform/
    /// Transitions declared in MainWindow.axaml. Same "set the pre-transition value, then post the
    /// post-transition one at Render priority" pattern as PhotoDetailWindow's own photo fade
    /// (OnViewModelPropertyChanged there) — without the intervening render, Avalonia's Transitions
    /// would never see the first value and nothing would animate.
    /// Caveat: this is a generic zoom/fade on the whole content area, not a per-tile "this thumbnail
    /// expands to fill the screen" transition like Apple Photos' own — and its real smoothness on
    /// screen cannot be verified in this headless/no-display environment, only that the
    /// before/after values and the Transitions declaration are wired correctly.
    ///
    /// Real user request: softened from an 8% shrink over 0.3s to a 3% shrink over 0.4s (also eased
    /// with a gentler curve, see the Transitions themselves in MainWindow.axaml) — noticeably less of
    /// a "pop" while still reading as a deliberate transition rather than an instant cut.
    /// </summary>
    private void AnimateModeTransition()
    {
        var host = this.FindControl<Control>("ModeContentHost");
        if (host?.RenderTransform is not ScaleTransform transform)
        {
            return;
        }

        host.Opacity = 0;
        transform.ScaleX = 0.97;
        transform.ScaleY = 0.97;

        Dispatcher.UIThread.Post(() =>
        {
            host.Opacity = 1;
            transform.ScaleX = 1;
            transform.ScaleY = 1;
        }, DispatcherPriority.Render);
    }

    /// <summary>
    /// (Re)writes and navigates <see cref="_locationsMapPlayer"/> to a fresh snapshot of
    /// <see cref="MainViewModel.LocationGroups"/> every time "Lieux" becomes the selected nav item —
    /// LocationGroups is fixed for the whole library load (see its own doc comment), so re-rendering is
    /// wasteful on a revisit rather than strictly necessary, but far simpler than tracking whether it's
    /// already up to date. No-op in headless/test mode (<see cref="_locationsMapPlayer"/> is null there).
    /// </summary>
    private void RenderLocationsMap(MainViewModel viewModel)
    {
        if (_locationsMapPlayer is null)
        {
            return;
        }

        try
        {
            var directory = Path.Combine(Path.GetTempPath(), "ApplePhotosViewer");
            Directory.CreateDirectory(directory);
            _locationsMapHtmlPath ??= Path.Combine(directory, $"locations-map-{Guid.NewGuid():N}.html");
            File.WriteAllText(_locationsMapHtmlPath, BuildMapHtml(viewModel.LocationGroups, viewModel.MapTilerApiKey));
            _locationsMapPlayer.Source = new Uri(_locationsMapHtmlPath, UriKind.Absolute);
        }
        catch
        {
            // Best-effort only — nothing else shows the Lieux scope if this fails, but there's no good
            // fallback UI left to fall back to (the card grid this used to sit above was removed — see
            // BuildMapHtml's own remarks), so this just leaves "Lieux" visually empty rather than crash.
        }
    }

    /// <summary>
    /// Pushes <see cref="MainViewModel.GridFocusChanged"/>'s index into the already-loaded map page via
    /// <c>focusMarker</c> (see <see cref="BuildMapHtml"/>) — the map itself renders the initial focus
    /// (index 0) when it first loads, this only needs to run for subsequent moves. Best-effort/fire-
    /// and-forget: nothing useful to do if the page isn't loaded yet or the call fails.
    /// </summary>
    private void HighlightFocusedLocationMarker(int index)
    {
        if (_locationsMapPlayer is null)
        {
            return;
        }

        _ = _locationsMapPlayer.InvokeScript($"window.focusMarker && window.focusMarker({index})")
            .ContinueWith(_ => { }, TaskScheduler.Default);
    }

    /// <summary>
    /// Real user request: pan the "Lieux" map itself with the gamepad's right stick (see
    /// XInputGamepad.RightStickChanged — otherwise unused anywhere in this app, so safe to dedicate
    /// entirely to this while the map is showing). <paramref name="dx"/>/<paramref name="dy"/> are
    /// already deadzone-applied and normalized to [-1, 1]; a no-op call (both exactly 0) is skipped so
    /// resting the stick doesn't spam InvokeScript every poll tick. Fire-and-forget, same reasoning as
    /// <see cref="HighlightFocusedLocationMarker"/> — unverified against a real controller/WebView2.
    /// </summary>
    private void PanLocationsMap(double dx, double dy)
    {
        if (_locationsMapPlayer is null || (dx == 0 && dy == 0))
        {
            return;
        }

        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        _ = _locationsMapPlayer.InvokeScript(
                $"window.panMap && window.panMap({dx.ToString(invariant)}, {dy.ToString(invariant)})")
            .ContinueWith(_ => { }, TaskScheduler.Default);
    }

    /// <summary>
    /// Real user request: zoom the "Lieux" map with LT/RT (otherwise the thumbnail density control,
    /// meaningless while this map — not a photo grid — is showing) instead of the focus-ring step size.
    /// See MainWindow's own wiring of XInputGamepad.Increase/DecreaseThumbnailDensityRequested.
    /// </summary>
    private void ZoomLocationsMap(int direction)
    {
        if (_locationsMapPlayer is null)
        {
            return;
        }

        _ = _locationsMapPlayer.InvokeScript($"window.zoomMap && window.zoomMap({direction})")
            .ContinueWith(_ => { }, TaskScheduler.Default);
    }

    /// <summary>
    /// A map pin's click (see <see cref="BuildMapHtml"/>'s marker handler) reaches here as a JSON body
    /// — <c>{"index": N}</c>, N being that location's position in <see cref="MainViewModel.LocationGroups"/>
    /// at render time — via the page→host <c>invokeCSharpAction</c> bridge. Per the Avalonia docs, this
    /// bridge's exact injection mechanism and cross-adapter (WebView2/WKWebView/WebKitGTK) consistency
    /// aren't documented/guaranteed — unverified in this sandbox (no functional WebView2 here), same
    /// caveat category as the rest of this project's WebView-dependent features.
    /// </summary>
    private void OnLocationsMapMessageReceived(object? sender, WebMessageReceivedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel || e.Body is null)
        {
            return;
        }

        try
        {
            var index = JsonDocument.Parse(e.Body).RootElement.GetProperty("index").GetInt32();
            if (index >= 0 && index < viewModel.LocationGroups.Count)
            {
                Dispatcher.UIThread.Post(() => viewModel.SelectLocationGroup(viewModel.LocationGroups[index]));
            }
        }
        catch (JsonException)
        {
            // Malformed/unexpected message body — ignored, nothing useful to recover.
        }
    }

    /// <summary>
    /// A minimal page embedding a Leaflet/OpenStreetMap map, one marker per <paramref name="locations"/>
    /// entry — requires internet access to fetch Leaflet itself and the map tiles (the user's own
    /// explicit trade-off, "ok pour openstreemap" — see decisions memory), the app's first non-offline
    /// dependency. Each marker IS the card (real user request: "les cartes sur la carte et pas en bas")
    /// — its own cover photo and photo count, drawn directly on the map rather than in a separate
    /// Avalonia-side grid below it; <see cref="EncodeThumbnailAsDataUri"/> embeds each cover as a
    /// base64 data: URI so the marker's HTML needs no second file/round-trip to load it. Each marker's
    /// click posts its index back via <c>invokeCSharpAction</c> (see
    /// <see cref="OnLocationsMapMessageReceived"/>), same as tapping a Souvenirs card does; the gamepad
    /// focus ring reaches the same markers via <c>focusMarker</c> (see
    /// <see cref="HighlightFocusedLocationMarker"/>).
    /// </summary>
    private static string BuildMapHtml(IReadOnlyList<LocationGroupViewModel> locations, string? mapTilerApiKey)
    {
        var points = JsonSerializer.Serialize(locations.Select((location, index) => new
        {
            index,
            lat = location.Latitude,
            lng = location.Longitude,
            count = location.Count,
            cover = EncodeThumbnailAsDataUri(location.Cover?.Thumbnail),
        }));

        return MapHtmlTemplate
            .Replace("__POINTS_JSON__", points)
            .Replace("__TILE_URL__", MapTileConfig.TileUrlTemplate(mapTilerApiKey))
            .Replace("__PIN_ICON__", LocationsPinIconDataUri.Value);
    }

    /// <summary>Null when there's no cover thumbnail (not yet loaded, or the cluster somehow has none) — the marker still renders, just without a photo inside it (see MapHtmlTemplate's own fallback).</summary>
    private static string? EncodeThumbnailAsDataUri(Bitmap? thumbnail)
    {
        if (thumbnail is null)
        {
            return null;
        }

        using var stream = new MemoryStream();
        thumbnail.Save(stream);
        return "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
    }

    /// <summary>
    /// The "Lieux" nav icon (see NavigationItemViewModel.IconImagePath), embedded as a data: URI for the
    /// marker badge — real user request, replacing the plain 📍 emoji there with the same custom icon
    /// used in the nav list. Loaded once (Lazy, not per-marker/per-render): the asset itself never
    /// changes at runtime, only how many markers reference it.
    /// </summary>
    private static readonly Lazy<string> LocationsPinIconDataUri = new(() => LoadAvaresAssetAsDataUri("avares://App/Assets/Icons/nav-locations.png"));

    private static string LoadAvaresAssetAsDataUri(string avaresUri)
    {
        using var stream = AssetLoader.Open(new Uri(avaresUri));
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return "data:image/png;base64," + Convert.ToBase64String(buffer.ToArray());
    }

    // Not an interpolated raw string literal — the embedded JS/CSS's own "{"/"}" would otherwise have
    // to be escaped; the points JSON is substituted into this fixed placeholder afterwards instead.
    // Falls back to a plain centered message (no map, no crash) when there are no geotagged photos at
    // all, or when Leaflet itself fails to load (e.g. no internet access right now).
    private const string MapHtmlTemplate = """
        <!doctype html>
        <html>
        <head>
        <meta charset="utf-8" />
        <link rel="stylesheet" href="https://unpkg.com/leaflet@1.9.4/dist/leaflet.css" />
        <style>
            html, body, #map { margin: 0; width: 100%; height: 100%; background: #000; }
            #empty { display: flex; align-items: center; justify-content: center; height: 100%;
                     color: #888; font: 14px sans-serif; }
            /* Each marker IS a "card" (cover photo + count), drawn right on the map — real user
               request, replacing an earlier separate card strip below it. */
            .location-marker-inner {
                width: 58px; height: 58px; box-sizing: border-box; border-radius: 10px;
                overflow: hidden; position: relative; background: #232323;
                border: 3px solid transparent;
            }
            .location-marker-inner img { width: 100%; height: 100%; object-fit: cover; display: block; }
            .location-marker-inner .badge {
                position: absolute; left: 0; right: 0; bottom: 0; padding: 2px 0;
                background: rgba(0, 0, 0, 0.7); color: #fff; font: 11px sans-serif; text-align: center;
            }
            /* Real user request: the app's own "Lieux" nav icon instead of the plain 📍 emoji. */
            .location-marker-inner .badge img { height: 10px; vertical-align: middle; margin-right: 3px; }
            /* Gamepad focus ring (see focusMarker below) — same DodgerBlue every other focusable card/
               tile in the app highlights with (see e.g. VacationGroupViewModel.FocusBorderConverter). */
            .location-marker-inner.focused { border-color: #1E90FF; }
            /* MapTiler's Free-plan terms require this logo link alongside the text attribution below —
               bottom-left so it doesn't collide with Leaflet's own attribution control (bottom-right). */
            .maptiler-logo { position: absolute; left: 8px; bottom: 8px; z-index: 1000; }
            .maptiler-logo img { height: 20px; display: block; }
        </style>
        </head>
        <body>
        <div id="map"></div>
        <a class="maptiler-logo" href="https://www.maptiler.com" target="_blank">
            <img src="https://api.maptiler.com/resources/logo.svg" alt="MapTiler logo" />
        </a>
        <script src="https://unpkg.com/leaflet@1.9.4/dist/leaflet.js"></script>
        <script>
            var points = __POINTS_JSON__;
            var mapDiv = document.getElementById('map');

            if (!points.length || typeof L === 'undefined') {
                mapDiv.outerHTML = '<div id="empty">Aucune photo géolocalisée — ou pas d\'accès internet pour charger la carte.</div>';
            } else {
                var map = L.map('map');
                // tile.openstreetmap.org (the raw OSM.org demo tile server) returned 403 for a real
                // user — its Tile Usage Policy actively rejects embedded-app traffic, especially from a
                // file:// page (no Referer header at all). CARTO's free basemap CDN worked around that,
                // but was later swapped for the user's own MapTiler account (more generous/reliable
                // quota) — see MainWindow.BuildMapHtml/MapTileConfig for the actual URL + API key.
                // MapTiler's Free-plan terms require both the text attribution below and the logo link
                // (https://www.maptiler.com/terms/#MapDataAttribution).
                L.tileLayer('__TILE_URL__', {
                    attribution: '<a href="https://www.maptiler.com/copyright/" target="_blank">&copy; MapTiler</a> <a href="https://www.openstreetmap.org/copyright" target="_blank">&copy; OpenStreetMap contributors</a>',
                    maxZoom: 20,
                }).addTo(map);

                var markers = points.map(function (p) {
                    var inner = (p.cover ? '<img src="' + p.cover + '" />' : '') +
                        '<div class="badge"><img src="__PIN_ICON__" /> ' + p.count + '</div>';
                    var icon = L.divIcon({
                        className: 'location-marker',
                        html: '<div class="location-marker-inner" id="marker-' + p.index + '">' + inner + '</div>',
                        iconSize: [58, 58],
                        iconAnchor: [29, 29],
                    });
                    var marker = L.marker([p.lat, p.lng], { icon: icon }).addTo(map);
                    marker.on('click', function () {
                        if (typeof invokeCSharpAction === 'function') {
                            invokeCSharpAction(JSON.stringify({ index: p.index }));
                        }
                    });
                    return marker;
                });

                if (markers.length === 1) {
                    map.setView([points[0].lat, points[0].lng], 10);
                } else {
                    map.fitBounds(L.featureGroup(markers).getBounds(), { padding: [40, 40] });
                }

                // Real user request: pan/zoom the map itself with the gamepad (not just move the focus
                // ring between markers) — the right stick (otherwise unused anywhere in this app) pans,
                // LT/RT (otherwise the thumbnail density control, meaningless here) zoom. See
                // MainWindow.PanLocationsMap/ZoomLocationsMap. Unverified against a real controller, like
                // the rest of the gamepad support — the pan direction/speed in particular is a guess.
                window.panMap = function (dx, dy) {
                    map.panBy([dx * 18, dy * -18], { animate: false });
                };
                window.zoomMap = function (direction) {
                    map.setZoom(map.getZoom() + direction);
                };

                // Gamepad focus ring, pushed from MainWindow.HighlightFocusedLocationMarker as the user
                // moves it with the stick; index 0 (the ViewModel's own default on entering "Lieux")
                // starts focused here directly rather than racing a separate call against page load.
                window.focusMarker = function (index) {
                    var previous = document.querySelector('.location-marker-inner.focused');
                    if (previous) { previous.classList.remove('focused'); }
                    var el = document.getElementById('marker-' + index);
                    if (el) { el.classList.add('focused'); }
                };
                window.focusMarker(0);
            }
        </script>
        </body>
        </html>
        """;

    /// <summary>Best-effort cleanup only, same reasoning as PhotoDetailWindow.DeleteVideoHtmlFile — a leftover temp file here is harmless (OS temp dir), never worth failing over.</summary>
    private void DeleteLocationsMapHtmlFile()
    {
        if (_locationsMapHtmlPath is null)
        {
            return;
        }

        try
        {
            File.Delete(_locationsMapHtmlPath);
        }
        catch
        {
            // Nothing useful to do.
        }

        _locationsMapHtmlPath = null;
    }
}

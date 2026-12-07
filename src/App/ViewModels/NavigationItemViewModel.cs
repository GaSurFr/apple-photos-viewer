using System;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;

namespace App.ViewModels;

public enum NavigationKind
{
    /// <summary>"Tous" — the flat, ungrouped grid of every photo in scope (MainViewModel.GridViewMode.AllPhotos).</summary>
    All,

    /// <summary>"Au hasard" — intercepted the same way a folder header's tap used to be (see MainWindow's OnNavigationItemTapped): not a scope change, triggers a shuffled-favorites slideshow instead. See MainViewModel.GetShuffledFavorites.</summary>
    RandomFavoritesSlideshow,

    /// <summary>
    /// "Année" — same scope as "Tous" (every photo), but viewed as the Years grid (GridViewMode.Years)
    /// instead of the flat grid. Replaced the old on-screen "Toutes les photos/Mois/Années" toggle
    /// buttons at the user's own explicit request; drilling into a year from here still works exactly
    /// as before (DrillIntoYear/ReturnToYears) — only the top-level entry point moved into the nav list.
    /// </summary>
    YearsGrid,

    /// <summary>"Souvenirs" — a real selectable scope, but one that shows MainViewModel.VacationYearGroups (a card grid, one section per year, one card per vacation album) in place of the normal photo grid, rather than a list of assets. See MainViewModel.IsShowingVacationsGrid.</summary>
    VacationsGrid,

    /// <summary>
    /// "Lieux" — a real selectable scope, but one that shows an interactive OpenStreetMap plus
    /// MainViewModel.LocationGroups (a card grid, one card per proximity cluster of geotagged photos) in
    /// place of the normal photo grid. See MainViewModel.IsShowingLocationsMap/BuildLocationGroups.
    /// </summary>
    LocationsMap,
}

/// <summary>
/// One row of the left navigation list — per the user's own explicit request, reduced to exactly 5
/// fixed entries: "Tous" (<see cref="NavigationKind.All"/>), "Année" (<see cref="NavigationKind.YearsGrid"/>),
/// "Au hasard" (<see cref="NavigationKind.RandomFavoritesSlideshow"/>), "Souvenirs"
/// (<see cref="NavigationKind.VacationsGrid"/>) and "Lieux" (<see cref="NavigationKind.LocationsMap"/>),
/// icon-only (no title text shown — see MainWindow.axaml). Browsing individual albums/folders, and a
/// "People" section (named face clusters), were both tried and then removed at the user's own later
/// request — the vacation album behind each Souvenirs card is still reachable, just via
/// <see cref="MainViewModel.VacationYearGroups"/> instead of a nav-list row.
/// </summary>
public partial class NavigationItemViewModel : ObservableObject, IGamepadFocusable
{
    public required string Title { get; init; }
    public required NavigationKind Kind { get; init; }

    /// <summary>Optional pictogram shown to the left of the title — a plain emoji, used whenever <see cref="IconImagePath"/> isn't set (not every nav item has a custom icon yet).</summary>
    public string? Icon { get; init; }

    /// <summary>
    /// Optional custom icon, replacing the plain-emoji <see cref="Icon"/> — an "avares://" URI into
    /// Assets/Icons (see <see cref="IconBitmapConverter"/>). Real user request: the emoji glyphs render
    /// inconsistently across fonts/platforms; custom icons are being rolled in one at a time as the user
    /// generates them, so this stays optional rather than replacing Icon everywhere at once.
    /// </summary>
    public string? IconImagePath { get; init; }

    /// <summary>
    /// Gamepad focus cursor (distinct from the ListBox's own selection highlight, which represents
    /// the active scope): set by <see cref="MainViewModel"/> as the user moves the focus ring with
    /// the D-pad/stick, independent of which row is actually selected as a scope.
    /// </summary>
    [ObservableProperty]
    public partial bool IsFocused { get; set; }

    /// <summary>False only for "Au hasard": a one-shot action, not a scope to select and highlight.</summary>
    public bool IsSelectable => Kind != NavigationKind.RandomFavoritesSlideshow;

    public static readonly IValueConverter FocusBorderConverter =
        new FuncValueConverter<bool, IBrush>(isFocused => isFocused ? Brushes.DodgerBlue : Brushes.Transparent);

    /// <summary>Loads <see cref="IconImagePath"/>'s "avares://" URI into a displayable Bitmap for the Image control bound to it.</summary>
    public static readonly IValueConverter IconBitmapConverter =
        new FuncValueConverter<string?, Bitmap?>(path => path is null ? null : new Bitmap(AssetLoader.Open(new Uri(path))));
}

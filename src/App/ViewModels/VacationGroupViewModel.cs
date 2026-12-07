using Avalonia.Data.Converters;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace App.ViewModels;

/// <summary>
/// One card of the "Souvenirs" grid: one of the user's own vacation albums (see MainViewModel's remarks
/// on the real folder convention this is built from), its photo count, and a cover — the photo pinned as
/// that album's own cover in Apple Photos if one is set and still in the album, else its most recent
/// favorite, else its oldest photo (MainViewModel.BuildNavigationItems). Grouped by year
/// into <see cref="VacationYearGroupViewModel"/> — <see cref="Title"/> is just the vacation's own name
/// ("Italie"), not year-prefixed, since the year is that section's own header. Clicking a card selects
/// that album as the scope, same as any other album (MainViewModel.SelectVacation).
/// </summary>
public partial class VacationGroupViewModel : ObservableObject, IGamepadFocusable
{
    public required string Title { get; init; }
    public required string AlbumUuid { get; init; }
    public required int Count { get; init; }
    public required PhotoThumbnailViewModel? Cover { get; init; }

    /// <summary>Gamepad focus cursor — same concept as <see cref="PhotoThumbnailViewModel.IsFocused"/>.</summary>
    [ObservableProperty]
    public partial bool IsFocused { get; set; }

    public static readonly IValueConverter FocusBorderConverter =
        new FuncValueConverter<bool, IBrush>(isFocused => isFocused ? Brushes.DodgerBlue : Brushes.Transparent);
}

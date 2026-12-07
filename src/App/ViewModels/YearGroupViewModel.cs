using Avalonia.Data.Converters;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace App.ViewModels;

/// <summary>
/// One tile of the Years grid: a single calendar year, how many assets of the current scope/media
/// filter fall in it, and a cover thumbnail — the most recent photo of that year, since
/// MainViewModel.DisplayedAssets is already newest-first (see MainViewModel.RebuildYearGroups).
/// Clicking a tile drills down into Months filtered to that year (MainViewModel.DrillIntoYear).
/// </summary>
public partial class YearGroupViewModel : ObservableObject, IGamepadFocusable
{
    public required int Year { get; init; }
    public required int Count { get; init; }
    public required PhotoThumbnailViewModel Cover { get; init; }

    /// <summary>Gamepad focus cursor — same concept as <see cref="PhotoThumbnailViewModel.IsFocused"/>.</summary>
    [ObservableProperty]
    public partial bool IsFocused { get; set; }

    public static readonly IValueConverter FocusBorderConverter =
        new FuncValueConverter<bool, IBrush>(isFocused => isFocused ? Brushes.DodgerBlue : Brushes.Transparent);
}

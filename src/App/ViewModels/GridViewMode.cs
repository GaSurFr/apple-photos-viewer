using Avalonia.Data.Converters;

namespace App.ViewModels;

/// <summary>
/// Which of the three Apple-Photos-style layouts the main grid currently shows: the flat grid of
/// every displayed asset ("All Photos" — unchanged from before this feature), a cover tile per year
/// (drills down into Months — see MainViewModel.DrillIntoYear), or every month grouped under its own
/// header. Same single-select pattern as <see cref="MediaTypeFilter"/>, and orthogonal to it: whichever
/// media type filter is active stays active across all three modes (see MainViewModel.ApplyFilter).
/// </summary>
public enum GridViewMode
{
    AllPhotos = 0,
    Months = 1,
    Years = 2,
}

/// <summary>Converters that highlight whichever of the three view-mode buttons is currently selected.</summary>
public static class GridViewModeConverters
{
    public static readonly IValueConverter IsAllPhotos =
        new FuncValueConverter<GridViewMode, bool>(mode => mode == GridViewMode.AllPhotos);

    public static readonly IValueConverter IsMonths =
        new FuncValueConverter<GridViewMode, bool>(mode => mode == GridViewMode.Months);

    public static readonly IValueConverter IsYears =
        new FuncValueConverter<GridViewMode, bool>(mode => mode == GridViewMode.Years);
}

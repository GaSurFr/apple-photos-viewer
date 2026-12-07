using System.Collections.Generic;
using Avalonia.Data.Converters;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace App.ViewModels;

/// <summary>
/// One "Lieux" card/map pin: every geotagged photo within roughly
/// <see cref="MainViewModel.LocationClusterRadiusKm"/> of each other, grouped together (see
/// MainViewModel.BuildLocationGroups) — a plain proximity cluster, not a named place (no reverse
/// geocoding: that would need an internet call per cluster, impractical for a library with many
/// geotagged photos, and the user only asked for grouping, not place names). <see cref="Latitude"/>/
/// <see cref="Longitude"/> are the cluster's running-average centroid, used both for its map pin and as
/// the pin's own identity when the page reports a click back (see MainWindow's WebMessageReceived
/// handling). Selecting a card or pin scopes the grid to this cluster's own photos, same as a Souvenirs
/// card (MainViewModel.SelectLocationGroup).
/// </summary>
public partial class LocationGroupViewModel : ObservableObject, IGamepadFocusable
{
    public required double Latitude { get; init; }
    public required double Longitude { get; init; }
    public required int Count { get; init; }
    public required IReadOnlyList<string> AssetUuids { get; init; }
    public required PhotoThumbnailViewModel? Cover { get; init; }

    /// <summary>Gamepad focus cursor — same concept as <see cref="PhotoThumbnailViewModel.IsFocused"/>.</summary>
    [ObservableProperty]
    public partial bool IsFocused { get; set; }

    public static readonly IValueConverter FocusBorderConverter =
        new FuncValueConverter<bool, IBrush>(isFocused => isFocused ? Brushes.DodgerBlue : Brushes.Transparent);
}

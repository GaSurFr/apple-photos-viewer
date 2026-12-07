using Avalonia.Data.Converters;

namespace App.ViewModels;

/// <summary>
/// Restricts the grid to photos only, videos only, favorites only, or everything (default). Favorites
/// is a different axis than the other two (it's about PhotoAsset.IsFavorite, not PhotoKind) but is
/// grouped into this single-select filter anyway, mirroring Apple Photos' own "Filtrer par" menu,
/// which does the same — and per the user's explicit request, replacing the separate "Favorites" row
/// that used to live in the left nav tree (redundant with this once both exist).
/// </summary>
public enum MediaTypeFilter
{
    All = 0,
    Photos = 1,
    Videos = 2,
    Favorites = 3,
}

/// <summary>Converters that highlight whichever of the four filter buttons is currently selected.</summary>
public static class MediaTypeFilterConverters
{
    public static readonly IValueConverter IsAll =
        new FuncValueConverter<MediaTypeFilter, bool>(filter => filter == MediaTypeFilter.All);

    public static readonly IValueConverter IsPhotos =
        new FuncValueConverter<MediaTypeFilter, bool>(filter => filter == MediaTypeFilter.Photos);

    public static readonly IValueConverter IsVideos =
        new FuncValueConverter<MediaTypeFilter, bool>(filter => filter == MediaTypeFilter.Videos);

    public static readonly IValueConverter IsFavorites =
        new FuncValueConverter<MediaTypeFilter, bool>(filter => filter == MediaTypeFilter.Favorites);
}

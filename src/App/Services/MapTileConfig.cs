namespace App.Services;

/// <summary>
/// The MapTiler tile URL used by the "Lieux" map (see MainWindow.BuildMapHtml) — replaced the earlier
/// CARTO free basemap tiles at the user's own request, for a more generous/reliable quota on their own
/// account. The API key itself is entered by the user in Settings (see MainViewModel.MapTilerApiKey /
/// LibrarySettings.MapTilerApiKey), not compiled into the app: a key baked into a published build is
/// trivially extractable from the binary, which would risk whoever's key it is having their free-tier
/// quota exhausted or abused once a build circulates publicly.
/// </summary>
internal static class MapTileConfig
{
    /// <summary>
    /// "dataviz-v4-dark" is MapTiler's current (non-deprecated) dark dataviz style id, confirmed against
    /// their maptiler-client-js source — matches the dark theme the map/app already use everywhere else.
    /// <paramref name="apiKey"/> empty/null just means the tiles won't load (same "no internet access"
    /// fallback already shown for that case) — nothing else in the app depends on it.
    /// </summary>
    public static string TileUrlTemplate(string? apiKey) =>
        $"https://api.maptiler.com/maps/dataviz-v4-dark/256/{{z}}/{{x}}/{{y}}.png?key={apiKey}";
}

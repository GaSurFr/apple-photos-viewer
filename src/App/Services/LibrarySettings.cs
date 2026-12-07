using System;
using System.IO;
using System.Text.Json;

namespace App.Services;

/// <summary>
/// Remembers which .photoslibrary folder the user picked last, outside the library itself —
/// same profile folder as <see cref="ThumbnailCache"/> (%LOCALAPPDATA%\ApplePhotosViewer on
/// Windows). On next launch, MainWindow tries this path first; if it's gone (drive unplugged,
/// folder moved), the user is asked to pick again rather than the app failing silently.
/// </summary>
public static class LibrarySettings
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ApplePhotosViewer", "settings.json");

    private sealed record Settings(string? LastLibraryPath, double? SlideshowIntervalSeconds = null, double? ThumbnailSize = null, bool? ShowAllMetadata = null, bool? HideVacationPhotosFromAll = null, string? MapTilerApiKey = null);

    public const double DefaultSlideshowIntervalSeconds = 5;
    public const double DefaultThumbnailSize = 220;

    public static string? LoadLastLibraryPath() => Load().LastLibraryPath;

    public static void SaveLastLibraryPath(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Load() with { LastLibraryPath = path }));
        }
        catch
        {
            // Best effort — losing the remembered path just means the user is asked to pick
            // again next launch, not a failure worth surfacing.
        }
    }

    public static double LoadSlideshowIntervalSeconds() => Load().SlideshowIntervalSeconds ?? DefaultSlideshowIntervalSeconds;

    public static void SaveSlideshowIntervalSeconds(double seconds)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Load() with { SlideshowIntervalSeconds = seconds }));
        }
        catch
        {
            // Best effort, same reasoning as SaveLastLibraryPath.
        }
    }

    public static double LoadThumbnailSize() => Load().ThumbnailSize ?? DefaultThumbnailSize;

    public static void SaveThumbnailSize(double size)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Load() with { ThumbnailSize = size }));
        }
        catch
        {
            // Best effort, same reasoning as SaveLastLibraryPath.
        }
    }

    /// <summary>Off by default — per the user's explicit request, the photo detail view now shows only the date unless this is turned on.</summary>
    public static bool LoadShowAllMetadata() => Load().ShowAllMetadata ?? false;

    public static void SaveShowAllMetadata(bool value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Load() with { ShowAllMetadata = value }));
        }
        catch
        {
            // Best effort, same reasoning as SaveLastLibraryPath.
        }
    }

    /// <summary>Off by default — per the user's explicit request, vacation photos show in "Tous"/Mois/Années same as any other photo unless this is turned on.</summary>
    public static bool LoadHideVacationPhotosFromAll() => Load().HideVacationPhotosFromAll ?? false;

    public static void SaveHideVacationPhotosFromAll(bool value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Load() with { HideVacationPhotosFromAll = value }));
        }
        catch
        {
            // Best effort, same reasoning as SaveLastLibraryPath.
        }
    }

    /// <summary>
    /// Entered by the user in Settings (see MainViewModel.MapTilerApiKey) rather than baked into the
    /// published build: a key compiled into the .exe is trivially extractable by anyone with the binary
    /// (e.g. `strings App.exe`), which risks the owner's free-tier quota once a build is shared publicly.
    /// Null until the user sets one — the "Lieux" map's tiles simply fail to load until then.
    /// </summary>
    public static string? LoadMapTilerApiKey() => Load().MapTilerApiKey;

    public static void SaveMapTilerApiKey(string? key)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Load() with { MapTilerApiKey = key }));
        }
        catch
        {
            // Best effort, same reasoning as SaveLastLibraryPath.
        }
    }

    private static Settings Load()
    {
        try
        {
            return File.Exists(SettingsPath)
                ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) ?? new Settings(null)
                : new Settings(null);
        }
        catch
        {
            return new Settings(null);
        }
    }
}

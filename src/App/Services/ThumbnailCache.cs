using System;
using System.IO;
using Avalonia.Media.Imaging;
using PhotosEngine;

namespace App.Services;

/// <summary>
/// Decodes a grid thumbnail once, resizes it down, and caches the result as
/// a small JPEG outside the .photoslibrary (architecture decided at step 1:
/// a cache stored in the user's profile, never inside the library). Repeat
/// visits to the same asset — switching albums back and forth, relaunching
/// the app — reuse the cached file instead of re-decoding a full-size HEIC
/// original every time, which is the main cost this step optimizes away.
/// </summary>
public static class ThumbnailCache
{
    /// <summary>
    /// Max width/height of a cached thumbnail: 2x the 220px grid cell this
    /// prototype displays it at, so it still looks sharp on a high-DPI (or
    /// simply large, TV-distance) display without caching full-resolution
    /// originals.
    /// </summary>
    public const int MaxDimension = 440;

    /// <summary>
    /// Where cached thumbnails live — outside the .photoslibrary, in the user's own profile, per the
    /// architecture decided at step 1. Public so it can be surfaced to the user later (e.g. a "clear
    /// thumbnail cache" setting) without duplicating the path logic.
    /// </summary>
    public static readonly string CacheDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ApplePhotosViewer", "thumbcache");

    /// <summary>
    /// Returns a decoded, cache-backed thumbnail bitmap for the asset, or
    /// null if neither its derivative thumbnail nor its original could be
    /// decoded. Safe to call from a background thread — this method does
    /// all of its work (disk I/O, decoding, resizing) off the UI thread.
    /// </summary>
    public static Bitmap? Load(PhotoAsset asset)
    {
        // Apple's own derivative thumbnail is already correctly oriented pixel-wise (confirmed by
        // users: thumbnails looked right even when the fullscreen original did not) — orientation
        // only needs applying when falling back to decoding the original ourselves.
        var usingOriginal = !asset.ThumbnailExists;
        var sourcePath = asset.ThumbnailExists ? asset.ThumbnailPath! : (asset.OriginalExists ? asset.OriginalPath : null);
        if (sourcePath is null)
        {
            return null;
        }

        string cachePath;
        try
        {
            var sourceInfo = new FileInfo(sourcePath);
            // The source's own last-write time is part of the cache key: if the library copy is ever
            // replaced by a fresher one (re-copied from the Mac), the stale cache entry is naturally
            // orphaned rather than served — cheaper than a real invalidation scheme for this prototype,
            // at the cost of leaving old files behind, which is a known limitation (see step 5 report).
            cachePath = Path.Combine(CacheDirectory, $"{asset.Uuid}_{sourceInfo.LastWriteTimeUtc.Ticks}.jpg");
        }
        catch (IOException)
        {
            return null;
        }

        if (File.Exists(cachePath))
        {
            // Already-cached JPEG was saved with orientation already applied — never re-apply it.
            return TryLoadBitmap(cachePath, orientation: 1);
        }

        var decoded = TryLoadBitmap(sourcePath, usingOriginal ? asset.Orientation : 1);
        if (decoded is null)
        {
            return null;
        }

        var resized = Resize(decoded, MaxDimension);
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            resized.Save(cachePath);
        }
        catch (IOException)
        {
            // Cache write failed (disk full, permissions, …) — the caller still gets a usable
            // bitmap this time, it will just be re-decoded next time instead of coming from cache.
        }

        return resized;
    }

    private static Bitmap? TryLoadBitmap(string path, int orientation)
    {
        try
        {
            return ImageLoader.Load(path, orientation);
        }
        catch
        {
            return null;
        }
    }

    private static Bitmap Resize(Bitmap source, int maxDimension)
    {
        var (width, height) = (source.PixelSize.Width, source.PixelSize.Height);
        var scale = Math.Min(1.0, (double)maxDimension / Math.Max(width, height));
        if (scale >= 1.0)
        {
            return source;
        }

        var targetSize = new Avalonia.PixelSize(Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale)));
        return source.CreateScaledBitmap(targetSize, BitmapInterpolationMode.HighQuality);
    }
}

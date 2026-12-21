namespace PhotosEngine;

/// <summary>
/// One media item (photo or video) read from the Photos library database.
/// Paths are resolved absolute paths on disk; they may point to a file that
/// turns out to be missing (incomplete copy of the library) — callers must
/// check <see cref="OriginalExists"/> / <see cref="ThumbnailExists"/> rather
/// than assume the path is valid.
/// </summary>
public sealed class PhotoAsset
{
    public required string Uuid { get; init; }
    public required string FileName { get; init; }
    public required DateTimeOffset DateCreated { get; init; }
    public required bool IsFavorite { get; init; }
    public required bool IsHidden { get; init; }
    public required bool IsTrashed { get; init; }
    public required PhotoKind Kind { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }

    public required string OriginalPath { get; init; }
    public required string? ThumbnailPath { get; init; }

    /// <summary>Camera/device model as recorded by Photos, or null if absent.</summary>
    public string? CameraModel { get; init; }

    /// <summary>GPS coordinates, or null if the asset has none (ZLATITUDE/ZLONGITUDE are -180 when absent).</summary>
    public (double Latitude, double Longitude)? Location { get; init; }

    /// <summary>
    /// EXIF-style orientation (1-8; 1 = normal) read from ZORIENTATION, verified against osxphotos
    /// as a direct, untransformed copy of that column. Only meaningful for the original file: the
    /// app layer applies it when decoding a JPEG/PNG original (HEIC decoding already applies its own
    /// container-level orientation, verified empirically not to need this on top).
    /// </summary>
    public int Orientation { get; init; } = 1;

    /// <summary>Video length, or null for a photo (or a video whose ZDURATION is absent/zero — see PhotoLibraryReader.ReadAssets).</summary>
    public TimeSpan? Duration { get; init; }

    public bool OriginalExists => File.Exists(OriginalPath);
    public bool ThumbnailExists => ThumbnailPath is not null && File.Exists(ThumbnailPath);
}

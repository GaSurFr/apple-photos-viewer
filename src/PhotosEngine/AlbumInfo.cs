namespace PhotosEngine;

/// <summary>A user album or folder read from ZGENERICALBUM.</summary>
public sealed class AlbumInfo
{
    public required string Uuid { get; init; }
    public required string Title { get; init; }
    public required bool IsFolder { get; init; }
    public required string? ParentUuid { get; init; }

    /// <summary>
    /// The asset the user explicitly pinned as this album's own cover in Apple Photos (ZGENERICALBUM.ZKEYASSET),
    /// if any — null if the album has none set, or if this library's schema has no such column at all (see
    /// PhotoLibraryReader.ListAlbums' defensive check: unverified against a real library, reasoned from the
    /// public ZGENERICALBUM column name, so this staying null on an older/different schema is expected, not a bug).
    /// </summary>
    public string? KeyAssetUuid { get; init; }
}

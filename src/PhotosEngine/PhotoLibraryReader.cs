using Microsoft.Data.Sqlite;

namespace PhotosEngine;

/// <summary>
/// Opens a copy of a .photoslibrary bundle strictly read-only and lists its
/// assets. Never writes to the library, never deletes or moves anything in
/// it.
/// </summary>
public sealed class PhotoLibraryReader : IDisposable
{
    private static readonly DateTimeOffset CoreDataEpoch = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly string _libraryPath;
    private readonly SqliteConnection _connection;

    public SchemaProfile SchemaProfile { get; }

    private PhotoLibraryReader(string libraryPath, SqliteConnection connection, SchemaProfile schemaProfile)
    {
        _libraryPath = libraryPath;
        _connection = connection;
        SchemaProfile = schemaProfile;
    }

    /// <summary>
    /// Validates the library layout, opens its database read-only and
    /// detects its schema version.
    /// </summary>
    /// <exception cref="IncompleteLibraryException">
    /// The folder is missing database/Photos.sqlite or the originals
    /// folder — i.e. it is not a complete .photoslibrary copy. Thrown
    /// instead of silently treating a partial copy as valid.
    /// </exception>
    /// <exception cref="UnsupportedSchemaVersionException">
    /// See <see cref="SchemaVersionDetector.Detect"/>.
    /// </exception>
    public static PhotoLibraryReader Open(string libraryPath)
    {
        if (!Directory.Exists(libraryPath))
        {
            throw new IncompleteLibraryException($"Library folder does not exist: {libraryPath}");
        }

        var databasePath = Path.Combine(libraryPath, "database", "Photos.sqlite");
        if (!File.Exists(databasePath))
        {
            throw new IncompleteLibraryException(
                $"'{libraryPath}' has no database/Photos.sqlite: this is not a complete copy of an Apple " +
                "Photos library (Photos 5 or later), or the copy is incomplete/corrupted.");
        }

        var originalsPath = Path.Combine(libraryPath, "originals");
        if (!Directory.Exists(originalsPath))
        {
            throw new IncompleteLibraryException(
                $"'{libraryPath}' has no 'originals' folder: the copy looks incomplete.");
        }

        var connection = ReadOnlySqliteOpener.Open(databasePath);
        try
        {
            var profile = SchemaVersionDetector.Detect(connection);
            return new PhotoLibraryReader(libraryPath, connection, profile);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    // ZGENERICALBUM.ZKIND values, verified in osxphotos (_constants.py):
    // normal user album = 2, user folder = 4000, root folder (not a real
    // album, always exactly one per library) = 3999.
    private const int AlbumKind = 2;
    private const int FolderKind = 4000;
    private const int RootFolderKind = 3999;

    // ZADDITIONALASSETATTRIBUTES.ZASSET is the one join column this engine has found stable
    // across every schema profile (verified against osxphotos: its combined query template
    // uses it unconditionally regardless of photos_version), so unlike the album join it is
    // not threaded through SchemaProfile. Shared by every method below that selects full asset rows.
    private const string MetadataJoin = "LEFT JOIN ZADDITIONALASSETATTRIBUTES ON ZADDITIONALASSETATTRIBUTES.ZASSET = {0}.Z_PK";
    private const string MetadataColumns = "{0}.ZLATITUDE, {0}.ZLONGITUDE, {0}.ZORIENTATION, ZADDITIONALASSETATTRIBUTES.ZCAMERACAPTUREDEVICE";

    /// <summary>
    /// Lists every non-trashed, non-hidden asset, newest first (matches what every mainstream photo
    /// app defaults to; the engine has no opinion beyond that — callers are free to re-sort). When
    /// <paramref name="albumUuid"/> is given, restricts the result to that album's members (via the
    /// asset↔album join table for the detected schema profile).
    /// </summary>
    public IReadOnlyList<PhotoAsset> ListAssets(string? albumUuid = null)
    {
        var assetTable = SchemaProfile.AssetTable;
        var hasDuration = AssetTableHasDurationColumn(assetTable);
        var metadataColumns = string.Format(MetadataColumns, assetTable) + (hasDuration ? $", {assetTable}.ZDURATION" : "");
        using var command = _connection.CreateCommand();

        if (albumUuid is null)
        {
            command.CommandText = $"""
                SELECT {assetTable}.ZUUID, {assetTable}.ZFILENAME, {assetTable}.ZDIRECTORY, {assetTable}.ZDATECREATED,
                       {assetTable}.ZFAVORITE, {assetTable}.ZHIDDEN, {assetTable}.ZTRASHEDSTATE, {assetTable}.ZKIND,
                       {assetTable}.ZWIDTH, {assetTable}.ZHEIGHT, {metadataColumns}
                FROM {assetTable}
                {string.Format(MetadataJoin, assetTable)}
                WHERE {assetTable}.ZTRASHEDSTATE = 0 AND {assetTable}.ZHIDDEN = 0
                ORDER BY {assetTable}.ZDATECREATED DESC
                """;
        }
        else
        {
            var joinTable = SchemaProfile.AlbumJoinTable;
            var assetCol = SchemaProfile.AlbumJoinAssetColumn;
            var albumCol = SchemaProfile.AlbumJoinAlbumColumn;
            command.CommandText = $"""
                SELECT {assetTable}.ZUUID, {assetTable}.ZFILENAME, {assetTable}.ZDIRECTORY, {assetTable}.ZDATECREATED,
                       {assetTable}.ZFAVORITE, {assetTable}.ZHIDDEN, {assetTable}.ZTRASHEDSTATE, {assetTable}.ZKIND,
                       {assetTable}.ZWIDTH, {assetTable}.ZHEIGHT, {metadataColumns}
                FROM {assetTable}
                JOIN {joinTable} ON {joinTable}.{assetCol} = {assetTable}.Z_PK
                JOIN ZGENERICALBUM ON ZGENERICALBUM.Z_PK = {joinTable}.{albumCol}
                {string.Format(MetadataJoin, assetTable)}
                WHERE {assetTable}.ZTRASHEDSTATE = 0 AND {assetTable}.ZHIDDEN = 0 AND ZGENERICALBUM.ZUUID = @albumUuid
                ORDER BY {assetTable}.ZDATECREATED DESC
                """;
            command.Parameters.AddWithValue("@albumUuid", albumUuid);
        }

        return ReadAssets(command, hasDuration);
    }

    /// <summary>
    /// Whether this library's asset table has a ZDURATION column (video length, in seconds) — checked
    /// defensively (PRAGMA table_info, not assumed), same reasoning and same caveat as
    /// <see cref="AlbumsHaveKeyAssetColumn"/>: reasoned from the public schema reference only, not
    /// confirmed against a real library in this sandbox. An absent column simply means
    /// <see cref="PhotoAsset.Duration"/> stays null for every video, same as if this feature didn't exist.
    /// </summary>
    private bool AssetTableHasDurationColumn(string assetTable)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({assetTable})";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), "ZDURATION", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads the asset columns selected by <see cref="MetadataColumns"/> (+ the core asset columns every caller above selects, in the same order) from an already-executed-ready command.</summary>
    private List<PhotoAsset> ReadAssets(SqliteCommand command, bool hasDuration = false)
    {
        var assets = new List<PhotoAsset>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var uuid = reader.GetString(0);
            var fileName = reader.GetString(1);
            var directory = reader.IsDBNull(2) ? "" : reader.GetString(2);
            var dateCreated = CoreDataEpoch.AddSeconds(reader.GetDouble(3));
            var isFavorite = reader.GetInt32(4) != 0;
            var isHidden = reader.GetInt32(5) != 0;
            var isTrashed = reader.GetInt32(6) != 0;
            var kind = (PhotoKind)reader.GetInt32(7);
            var width = reader.IsDBNull(8) ? 0 : reader.GetInt32(8);
            var height = reader.IsDBNull(9) ? 0 : reader.GetInt32(9);
            var latitude = reader.IsDBNull(10) ? (double?)null : reader.GetDouble(10);
            var longitude = reader.IsDBNull(11) ? (double?)null : reader.GetDouble(11);
            var orientation = reader.IsDBNull(12) ? 1 : reader.GetInt32(12);
            var cameraModel = reader.IsDBNull(13) ? null : reader.GetString(13);
            var durationSeconds = hasDuration && !reader.IsDBNull(14) ? reader.GetDouble(14) : (double?)null;

            // Verified in osxphotos: both columns are exactly -180.0 when a photo has no location.
            var location = latitude is { } lat && longitude is { } lon && !(lat == -180.0 && lon == -180.0)
                ? (lat, lon)
                : ((double, double)?)null;

            assets.Add(new PhotoAsset
            {
                Uuid = uuid,
                FileName = fileName,
                DateCreated = dateCreated,
                IsFavorite = isFavorite,
                IsHidden = isHidden,
                IsTrashed = isTrashed,
                Kind = kind,
                Width = width,
                Height = height,
                OriginalPath = ResolveOriginalPath(directory, fileName),
                ThumbnailPath = ResolveThumbnailPath(uuid),
                CameraModel = cameraModel,
                Location = location,
                Orientation = orientation is >= 1 and <= 8 ? orientation : 1,
                Duration = kind == PhotoKind.Video && durationSeconds is > 0 ? TimeSpan.FromSeconds(durationSeconds.Value) : null,
            });
        }

        return assets;
    }


    /// <summary>
    /// Lists user albums and folders (excludes the library's single root folder and the trash). Also
    /// resolves each album's explicitly-pinned cover photo (ZGENERICALBUM.ZKEYASSET), if any — see
    /// <see cref="AlbumsHaveKeyAssetColumn"/> and <see cref="AlbumInfo.KeyAssetUuid"/>'s own remarks for
    /// why that column's presence is checked defensively rather than assumed.
    /// </summary>
    public IReadOnlyList<AlbumInfo> ListAlbums()
    {
        var hasKeyAsset = AlbumsHaveKeyAssetColumn();

        using var command = _connection.CreateCommand();
        command.CommandText = hasKeyAsset
            ? """
                SELECT ZUUID, ZTITLE, ZKIND, ZPARENTFOLDER, Z_PK, ZKEYASSET
                FROM ZGENERICALBUM
                WHERE ZTRASHEDSTATE = 0 AND ZKIND IN (@albumKind, @folderKind)
                """
            : """
                SELECT ZUUID, ZTITLE, ZKIND, ZPARENTFOLDER, Z_PK
                FROM ZGENERICALBUM
                WHERE ZTRASHEDSTATE = 0 AND ZKIND IN (@albumKind, @folderKind)
                """;
        command.Parameters.AddWithValue("@albumKind", AlbumKind);
        command.Parameters.AddWithValue("@folderKind", FolderKind);

        // ZPARENTFOLDER (and ZKEYASSET) store the parent folder's/the cover photo's Z_PK, not its
        // ZUUID, so pk -> uuid maps are needed to expose stable, meaningful references to callers
        // (verified in osxphotos: _dbalbums_pk, for the parent-folder case).
        var rows = new List<(string Uuid, string Title, int Kind, long? ParentPk, long Pk, long? KeyAssetPk)>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                rows.Add((
                    reader.GetString(0),
                    reader.IsDBNull(1) ? "" : reader.GetString(1),
                    reader.GetInt32(2),
                    reader.IsDBNull(3) ? null : reader.GetInt64(3),
                    reader.GetInt64(4),
                    hasKeyAsset && !reader.IsDBNull(5) ? reader.GetInt64(5) : null));
            }
        }

        var pkToUuid = ListAllAlbumPks();
        var assetPkToUuid = hasKeyAsset ? ListAllAssetPks() : null;

        return rows
            .Select(row => new AlbumInfo
            {
                Uuid = row.Uuid,
                Title = row.Title,
                IsFolder = row.Kind == FolderKind,
                ParentUuid = row.ParentPk is { } pk && pkToUuid.TryGetValue(pk, out var parentUuid) ? parentUuid : null,
                KeyAssetUuid = row.KeyAssetPk is { } assetPk && assetPkToUuid is not null && assetPkToUuid.TryGetValue(assetPk, out var keyUuid) ? keyUuid : null,
            })
            .ToList();
    }

    private Dictionary<long, string> ListAllAlbumPks()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT Z_PK, ZUUID FROM ZGENERICALBUM WHERE ZKIND != @rootFolderKind";
        command.Parameters.AddWithValue("@rootFolderKind", RootFolderKind);

        var map = new Dictionary<long, string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            map[reader.GetInt64(0)] = reader.GetString(1);
        }

        return map;
    }

    private Dictionary<long, string> ListAllAssetPks()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT Z_PK, ZUUID FROM {SchemaProfile.AssetTable}";

        var map = new Dictionary<long, string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (!reader.IsDBNull(1))
            {
                map[reader.GetInt64(0)] = reader.GetString(1);
            }
        }

        return map;
    }

    /// <summary>
    /// Whether this library's ZGENERICALBUM table has a ZKEYASSET column — the user-pinned cover photo
    /// a Photos user can set per album, reportedly stored there. Checked defensively (PRAGMA table_info,
    /// not assumed) because this hasn't been confirmed against a real library in this sandbox (no macOS/
    /// real Photos.sqlite available here) — only reasoned from the public ZGENERICALBUM schema. An
    /// absent or differently-named column simply means <see cref="AlbumInfo.KeyAssetUuid"/> stays null
    /// for every album, same as if no cover had ever been pinned.
    /// </summary>
    private bool AlbumsHaveKeyAssetColumn()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(ZGENERICALBUM)";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), "ZKEYASSET", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private string ResolveOriginalPath(string directory, string fileName) =>
        Path.Combine(_libraryPath, "originals", directory, fileName);

    /// <summary>
    /// Path convention documented by osxphotos (photoinfo.py:
    /// "resources/derivatives/masters/{first-char-of-uuid}/{uuid}_4_5005_c.jpeg")
    /// for the common case of a non-shared, non-syndicated asset. Not
    /// guaranteed for every schema version — callers must check
    /// <see cref="PhotoAsset.ThumbnailExists"/> and fall back to decoding
    /// the original when it is missing.
    /// </summary>
    private string ResolveThumbnailPath(string uuid)
    {
        var firstChar = uuid[..1];
        return Path.Combine(_libraryPath, "resources", "derivatives", "masters", firstChar, $"{uuid}_4_5005_c.jpeg");
    }

    public void Dispose() => _connection.Dispose();
}

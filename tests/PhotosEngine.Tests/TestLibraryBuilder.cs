using Claunia.PropertyList;
using Microsoft.Data.Sqlite;

namespace PhotosEngine.Tests;

/// <summary>
/// Builds a minimal, fake .photoslibrary folder on disk for tests: just
/// enough schema and files for <see cref="PhotoLibraryReader"/> to read,
/// without pulling in image generation (unlike the FakeLibraryGenerator
/// dev tool, which also renders placeholder pictures for the UI prototype).
/// </summary>
public static class TestLibraryBuilder
{
    public sealed record AssetSpec(
        string Uuid, string FileName, string Directory, DateTimeOffset DateCreated,
        bool Favorite = false, bool Hidden = false, bool Trashed = false,
        PhotoKind Kind = PhotoKind.Photo, bool WriteThumbnail = true,
        string? CameraModel = null, (double Latitude, double Longitude)? Location = null, int Orientation = 1,
        double? DurationSeconds = null);

    public sealed record AlbumSpec(
        string Uuid, string Title, IReadOnlyList<string> MemberUuids,
        bool IsFolder = false, string? ParentUuid = null, string? KeyAssetUuid = null);

    private static readonly DateTimeOffset CoreDataEpoch = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private const int AlbumKind = 2;
    private const int FolderKind = 4000;

    private static long LastInsertRowId(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT last_insert_rowid()";
        return (long)command.ExecuteScalar()!;
    }

    /// <summary>Creates a library at <paramref name="libraryPath"/> with the given assets, albums and model version.</summary>
    public static void Build(
        string libraryPath, IEnumerable<AssetSpec> assets, IEnumerable<AlbumSpec>? albums = null,
        int modelVersion = 17120, bool writeOriginalsFolder = true, bool writeDatabase = true)
    {
        Directory.CreateDirectory(libraryPath);

        if (writeOriginalsFolder)
        {
            Directory.CreateDirectory(Path.Combine(libraryPath, "originals"));
        }

        if (!writeDatabase)
        {
            return;
        }

        // Falls back to a default table layout when modelVersion matches no known profile — tests that
        // exercise *that* case are checking PhotoLibraryReader.Open's reaction to Z_METADATA's content,
        // not this builder's choice of table names, so the fake DB still needs to be a validly-shaped
        // SQLite file for the test to reach that check at all.
        var profile = SchemaProfile.Known.FirstOrDefault(p => modelVersion >= p.MinModelVersion && modelVersion <= p.MaxModelVersion)
            ?? SchemaProfile.Photos9Sonoma;

        var databaseDir = Path.Combine(libraryPath, "database");
        Directory.CreateDirectory(databaseDir);
        var databasePath = Path.Combine(databaseDir, "Photos.sqlite");

        using var connection = new SqliteConnection($"Data Source={databasePath}");
        connection.Open();

        using (var command = connection.CreateCommand())
        {
            command.CommandText = $"""
                CREATE TABLE Z_METADATA (Z_VERSION INTEGER, Z_PLIST BLOB);
                CREATE TABLE {profile.AssetTable} (
                    Z_PK INTEGER PRIMARY KEY, ZUUID TEXT, ZFILENAME TEXT, ZDIRECTORY TEXT,
                    ZDATECREATED REAL, ZFAVORITE INTEGER, ZHIDDEN INTEGER, ZTRASHEDSTATE INTEGER,
                    ZKIND INTEGER, ZWIDTH INTEGER, ZHEIGHT INTEGER, ZLATITUDE REAL, ZLONGITUDE REAL, ZORIENTATION INTEGER,
                    ZDURATION REAL
                );
                CREATE TABLE ZADDITIONALASSETATTRIBUTES (
                    Z_PK INTEGER PRIMARY KEY, ZASSET INTEGER, ZCAMERACAPTUREDEVICE TEXT
                );
                CREATE TABLE ZGENERICALBUM (
                    Z_PK INTEGER PRIMARY KEY, ZUUID TEXT, ZTITLE TEXT, ZKIND INTEGER,
                    ZPARENTFOLDER INTEGER, ZTRASHEDSTATE INTEGER, ZKEYASSET INTEGER
                );
                CREATE TABLE {profile.AlbumJoinTable} (
                    {profile.AlbumJoinAssetColumn} INTEGER, {profile.AlbumJoinAlbumColumn} INTEGER
                );
                """;
            command.ExecuteNonQuery();
        }

        var plist = new NSDictionary { ["PLModelVersion"] = new NSNumber(modelVersion) };
        using (var memoryStream = new MemoryStream())
        {
            BinaryPropertyListWriter.Write(memoryStream, plist);
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO Z_METADATA (Z_VERSION, Z_PLIST) VALUES (1, @plist)";
            command.Parameters.AddWithValue("@plist", memoryStream.ToArray());
            command.ExecuteNonQuery();
        }

        var assetPkByUuid = new Dictionary<string, long>();

        foreach (var asset in assets)
        {
            using (var command = connection.CreateCommand())
            {
                command.CommandText = $"""
                    INSERT INTO {profile.AssetTable}
                        (ZUUID, ZFILENAME, ZDIRECTORY, ZDATECREATED, ZFAVORITE, ZHIDDEN, ZTRASHEDSTATE, ZKIND, ZWIDTH, ZHEIGHT, ZLATITUDE, ZLONGITUDE, ZORIENTATION, ZDURATION)
                    VALUES
                        (@uuid, @fileName, @directory, @dateCreated, @favorite, @hidden, @trashed, @kind, 800, 600, @latitude, @longitude, @orientation, @duration)
                    """;
                command.Parameters.AddWithValue("@uuid", asset.Uuid);
                command.Parameters.AddWithValue("@fileName", asset.FileName);
                command.Parameters.AddWithValue("@directory", asset.Directory);
                command.Parameters.AddWithValue("@dateCreated", (asset.DateCreated - CoreDataEpoch).TotalSeconds);
                command.Parameters.AddWithValue("@favorite", asset.Favorite ? 1 : 0);
                command.Parameters.AddWithValue("@hidden", asset.Hidden ? 1 : 0);
                command.Parameters.AddWithValue("@trashed", asset.Trashed ? 1 : 0);
                command.Parameters.AddWithValue("@kind", (int)asset.Kind);
                command.Parameters.AddWithValue("@latitude", asset.Location?.Latitude ?? -180.0);
                command.Parameters.AddWithValue("@longitude", asset.Location?.Longitude ?? -180.0);
                command.Parameters.AddWithValue("@orientation", asset.Orientation);
                command.Parameters.AddWithValue("@duration", (object?)asset.DurationSeconds ?? DBNull.Value);
                command.ExecuteNonQuery();
            }

            assetPkByUuid[asset.Uuid] = LastInsertRowId(connection);

            if (asset.CameraModel is not null)
            {
                using var attrCommand = connection.CreateCommand();
                attrCommand.CommandText = """
                    INSERT INTO ZADDITIONALASSETATTRIBUTES (ZASSET, ZCAMERACAPTUREDEVICE)
                    VALUES (@assetPk, @cameraModel)
                    """;
                attrCommand.Parameters.AddWithValue("@assetPk", assetPkByUuid[asset.Uuid]);
                attrCommand.Parameters.AddWithValue("@cameraModel", asset.CameraModel);
                attrCommand.ExecuteNonQuery();
            }

            if (writeOriginalsFolder)
            {
                var originalDir = Path.Combine(libraryPath, "originals", asset.Directory);
                Directory.CreateDirectory(originalDir);
                File.WriteAllBytes(Path.Combine(originalDir, asset.FileName), [0x01]); // placeholder bytes, content irrelevant for these tests

                if (asset.WriteThumbnail)
                {
                    var thumbDir = Path.Combine(libraryPath, "resources", "derivatives", "masters", asset.Uuid[..1]);
                    Directory.CreateDirectory(thumbDir);
                    File.WriteAllBytes(Path.Combine(thumbDir, $"{asset.Uuid}_4_5005_c.jpeg"), [0x01]);
                }
            }
        }

        var albumPkByUuid = new Dictionary<string, long>();
        foreach (var album in albums ?? [])
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO ZGENERICALBUM (ZUUID, ZTITLE, ZKIND, ZPARENTFOLDER, ZTRASHEDSTATE, ZKEYASSET)
                VALUES (@uuid, @title, @kind, @parentPk, 0, @keyAssetPk)
                """;
            command.Parameters.AddWithValue("@uuid", album.Uuid);
            command.Parameters.AddWithValue("@title", album.Title);
            command.Parameters.AddWithValue("@kind", album.IsFolder ? FolderKind : AlbumKind);
            command.Parameters.AddWithValue(
                "@parentPk",
                album.ParentUuid is not null && albumPkByUuid.TryGetValue(album.ParentUuid, out var parentPk)
                    ? parentPk : DBNull.Value);
            command.Parameters.AddWithValue(
                "@keyAssetPk",
                album.KeyAssetUuid is not null && assetPkByUuid.TryGetValue(album.KeyAssetUuid, out var keyAssetPk)
                    ? keyAssetPk : DBNull.Value);
            command.ExecuteNonQuery();
            albumPkByUuid[album.Uuid] = LastInsertRowId(connection);

            foreach (var memberUuid in album.MemberUuids)
            {
                using var joinCommand = connection.CreateCommand();
                joinCommand.CommandText = $"""
                    INSERT INTO {profile.AlbumJoinTable} ({profile.AlbumJoinAssetColumn}, {profile.AlbumJoinAlbumColumn})
                    VALUES (@assetPk, @albumPk)
                    """;
                joinCommand.Parameters.AddWithValue("@assetPk", assetPkByUuid[memberUuid]);
                joinCommand.Parameters.AddWithValue("@albumPk", albumPkByUuid[album.Uuid]);
                joinCommand.ExecuteNonQuery();
            }
        }
    }
}

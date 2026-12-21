using static PhotosEngine.Tests.TestLibraryBuilder;

namespace PhotosEngine.Tests;

public class PhotoLibraryReaderTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory("photos-engine-tests-").FullName;

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);

    private string LibraryPath => Path.Combine(_tempDir, "Test.photoslibrary");

    [Fact]
    public void Open_DetectsPhotos6PlusSchema_ForSonomaModelVersion()
    {
        TestLibraryBuilder.Build(LibraryPath, assets: [], modelVersion: 17120);

        using var reader = PhotoLibraryReader.Open(LibraryPath);

        Assert.Equal(SchemaProfile.Photos9Sonoma, reader.SchemaProfile);
    }

    [Fact]
    public void Open_DetectsPhotos5Schema_ForCatalinaModelVersion()
    {
        TestLibraryBuilder.Build(LibraryPath, assets: [], modelVersion: 13500);

        using var reader = PhotoLibraryReader.Open(LibraryPath);

        Assert.Equal(SchemaProfile.Photos5Catalina, reader.SchemaProfile);
    }

    [Fact]
    public void Open_Throws_WhenModelVersionIsNotRecognized()
    {
        TestLibraryBuilder.Build(LibraryPath, assets: [], modelVersion: 1);

        Assert.Throws<UnsupportedSchemaVersionException>(() => PhotoLibraryReader.Open(LibraryPath));
    }

    [Fact]
    public void Open_Throws_WhenDatabaseIsMissing()
    {
        TestLibraryBuilder.Build(LibraryPath, assets: [], writeDatabase: false);

        Assert.Throws<IncompleteLibraryException>(() => PhotoLibraryReader.Open(LibraryPath));
    }

    [Fact]
    public void Open_Throws_WhenOriginalsFolderIsMissing()
    {
        TestLibraryBuilder.Build(LibraryPath, assets: [], writeOriginalsFolder: false);

        Assert.Throws<IncompleteLibraryException>(() => PhotoLibraryReader.Open(LibraryPath));
    }

    [Fact]
    public void ListAssets_ReturnsAssets_OrderedByDateDescending_ExcludingHiddenAndTrashed()
    {
        var baseDate = new DateTimeOffset(2023, 6, 1, 10, 0, 0, TimeSpan.Zero);
        TestLibraryBuilder.Build(LibraryPath,
        [
            new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0002.jpg", "2023/06", baseDate.AddDays(2)),
            new AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_0001.jpg", "2023/06", baseDate, Favorite: true),
            new AssetSpec("33333333-0000-0000-0000-000000000003", "IMG_HIDDEN.jpg", "2023/06", baseDate.AddDays(1), Hidden: true),
            new AssetSpec("44444444-0000-0000-0000-000000000004", "IMG_TRASHED.jpg", "2023/06", baseDate.AddDays(1), Trashed: true),
            new AssetSpec("55555555-0000-0000-0000-000000000005", "MOV_0003.mov", "2023/06", baseDate.AddDays(3), Kind: PhotoKind.Video),
        ]);

        using var reader = PhotoLibraryReader.Open(LibraryPath);
        var assets = reader.ListAssets();

        Assert.Equal(3, assets.Count);
        // Newest first, matching mainstream photo apps — requested after a real user tested with a
        // large real library and found oldest-first unintuitive.
        Assert.Equal(["MOV_0003.mov", "IMG_0002.jpg", "IMG_0001.jpg"], assets.Select(a => a.FileName));
        Assert.True(assets[2].IsFavorite);
        Assert.Equal(PhotoKind.Video, assets[0].Kind);
    }

    [Fact]
    public void ListAssets_ResolvesOriginalAndThumbnailPaths_ThatActuallyExistOnDisk()
    {
        var uuid = "AAAAAAAA-0000-0000-0000-000000000001";
        TestLibraryBuilder.Build(LibraryPath,
        [
            new AssetSpec(uuid, "IMG_0001.jpg", "2023/06", DateTimeOffset.UtcNow),
        ]);

        using var reader = PhotoLibraryReader.Open(LibraryPath);
        var asset = Assert.Single(reader.ListAssets());

        Assert.True(asset.OriginalExists, $"Original attendu introuvable : {asset.OriginalPath}");
        Assert.True(asset.ThumbnailExists, $"Miniature attendue introuvable : {asset.ThumbnailPath}");
        Assert.Equal(Path.Combine(LibraryPath, "originals", "2023/06", "IMG_0001.jpg"), asset.OriginalPath);
    }

    [Fact]
    public void ListAssets_ReportsMissingThumbnail_WithoutThrowing()
    {
        var uuid = "BBBBBBBB-0000-0000-0000-000000000001";
        TestLibraryBuilder.Build(LibraryPath,
        [
            new AssetSpec(uuid, "IMG_0001.jpg", "2023/06", DateTimeOffset.UtcNow, WriteThumbnail: false),
        ]);

        using var reader = PhotoLibraryReader.Open(LibraryPath);
        var asset = Assert.Single(reader.ListAssets());

        Assert.False(asset.ThumbnailExists);
        Assert.True(asset.OriginalExists);
    }

    [Fact]
    public void ListAlbums_ReturnsAlbumsAndFolders_WithResolvedParentUuid()
    {
        TestLibraryBuilder.Build(LibraryPath,
            assets: [new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.jpg", "2023/06", DateTimeOffset.UtcNow)],
            albums:
            [
                new AlbumSpec("FOLDER-UUID", "Voyages", MemberUuids: [], IsFolder: true),
                new AlbumSpec("ALBUM-UUID", "Italie 2023", MemberUuids: [], ParentUuid: "FOLDER-UUID"),
            ]);

        using var reader = PhotoLibraryReader.Open(LibraryPath);
        var albums = reader.ListAlbums();

        Assert.Equal(2, albums.Count);
        var folder = Assert.Single(albums, a => a.Uuid == "FOLDER-UUID");
        Assert.True(folder.IsFolder);
        Assert.Null(folder.ParentUuid);

        var album = Assert.Single(albums, a => a.Uuid == "ALBUM-UUID");
        Assert.False(album.IsFolder);
        Assert.Equal("Italie 2023", album.Title);
        Assert.Equal("FOLDER-UUID", album.ParentUuid);
    }

    [Fact]
    public void ListAlbums_ResolvesKeyAssetUuid_WhenAnAlbumHasAPinnedCoverPhoto()
    {
        // Real user request: Apple Photos' per-album pinned cover photo (ZGENERICALBUM.ZKEYASSET) —
        // unverified against a real library in this sandbox, reasoned from the public schema; see
        // AlbumInfo.KeyAssetUuid's own remarks.
        var pinned = new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_PINNED.jpg", "2023/06", DateTimeOffset.UtcNow);
        var other = new AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_OTHER.jpg", "2023/06", DateTimeOffset.UtcNow);

        TestLibraryBuilder.Build(LibraryPath,
            assets: [pinned, other],
            albums:
            [
                new AlbumSpec("ALBUM-UUID", "Italie 2023", MemberUuids: [pinned.Uuid, other.Uuid], KeyAssetUuid: pinned.Uuid),
                new AlbumSpec("NO-PIN-UUID", "Sans pochette choisie", MemberUuids: [other.Uuid]),
            ]);

        using var reader = PhotoLibraryReader.Open(LibraryPath);
        var albums = reader.ListAlbums();

        Assert.Equal(pinned.Uuid, Assert.Single(albums, a => a.Uuid == "ALBUM-UUID").KeyAssetUuid);
        Assert.Null(Assert.Single(albums, a => a.Uuid == "NO-PIN-UUID").KeyAssetUuid);
    }

    [Fact]
    public void ListAssets_WithAlbumUuid_ReturnsOnlyThatAlbumsMembers_InDateOrder()
    {
        var baseDate = new DateTimeOffset(2023, 6, 1, 10, 0, 0, TimeSpan.Zero);
        var inAlbum1 = new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.jpg", "2023/06", baseDate.AddDays(1));
        var inAlbum2 = new AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_0002.jpg", "2023/06", baseDate);
        var notInAlbum = new AssetSpec("33333333-0000-0000-0000-000000000003", "IMG_0003.jpg", "2023/06", baseDate.AddDays(2));

        TestLibraryBuilder.Build(LibraryPath,
            assets: [inAlbum1, inAlbum2, notInAlbum],
            albums: [new AlbumSpec("ALBUM-UUID", "Italie 2023", MemberUuids: [inAlbum1.Uuid, inAlbum2.Uuid])]);

        using var reader = PhotoLibraryReader.Open(LibraryPath);
        var assets = reader.ListAssets(albumUuid: "ALBUM-UUID");

        Assert.Equal(["IMG_0001.jpg", "IMG_0002.jpg"], assets.Select(a => a.FileName));
    }

    [Fact]
    public void ListAssets_ReadsCameraModelAndLocation_WhenPresent()
    {
        TestLibraryBuilder.Build(LibraryPath,
        [
            new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.jpg", "2023/06", DateTimeOffset.UtcNow,
                CameraModel: "iPhone 13 Pro back triple camera 5.7mm f/1.5", Location: (48.8566, 2.3522)),
        ]);

        using var reader = PhotoLibraryReader.Open(LibraryPath);
        var asset = Assert.Single(reader.ListAssets());

        Assert.Equal("iPhone 13 Pro back triple camera 5.7mm f/1.5", asset.CameraModel);
        Assert.Equal((48.8566, 2.3522), asset.Location);
    }

    [Fact]
    public void ListAssets_LocationIsNull_WhenLatitudeAndLongitudeAreTheNoLocationSentinel()
    {
        TestLibraryBuilder.Build(LibraryPath,
        [
            new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.jpg", "2023/06", DateTimeOffset.UtcNow),
        ]);

        using var reader = PhotoLibraryReader.Open(LibraryPath);
        var asset = Assert.Single(reader.ListAssets());

        Assert.Null(asset.Location);
        Assert.Null(asset.CameraModel);
    }

    [Fact]
    public void ListAssets_ReadsOrientation_DefaultingToNormal_WhenAbsent()
    {
        TestLibraryBuilder.Build(LibraryPath,
        [
            new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.jpg", "2023/06", DateTimeOffset.UtcNow, Orientation: 6),
            new AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_0002.jpg", "2023/06", DateTimeOffset.UtcNow),
        ]);

        using var reader = PhotoLibraryReader.Open(LibraryPath);
        var assets = reader.ListAssets();

        Assert.Equal(6, assets.Single(a => a.FileName == "IMG_0001.jpg").Orientation);
        Assert.Equal(1, assets.Single(a => a.FileName == "IMG_0002.jpg").Orientation);
    }

    [Fact]
    public void ListAssets_ReadsDuration_ForVideosOnly()
    {
        TestLibraryBuilder.Build(LibraryPath,
        [
            new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.mov", "2023/06", DateTimeOffset.UtcNow,
                Kind: PhotoKind.Video, DurationSeconds: 95.4),
            new AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_0002.jpg", "2023/06", DateTimeOffset.UtcNow,
                Kind: PhotoKind.Photo, DurationSeconds: 95.4), // a photo never has a real duration — ReadAssets ignores it regardless
            new AssetSpec("33333333-0000-0000-0000-000000000003", "IMG_0003.mov", "2023/06", DateTimeOffset.UtcNow,
                Kind: PhotoKind.Video),
        ]);

        using var reader = PhotoLibraryReader.Open(LibraryPath);
        var assets = reader.ListAssets();

        Assert.Equal(TimeSpan.FromSeconds(95.4), assets.Single(a => a.FileName == "IMG_0001.mov").Duration);
        Assert.Null(assets.Single(a => a.FileName == "IMG_0002.jpg").Duration);
        Assert.Null(assets.Single(a => a.FileName == "IMG_0003.mov").Duration);
    }

}

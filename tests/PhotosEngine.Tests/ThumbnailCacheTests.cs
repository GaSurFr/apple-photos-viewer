using App.Services;
using PhotosEngine;

namespace PhotosEngine.Tests;

public class ThumbnailCacheTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory("thumbnail-cache-tests-").FullName;
    private static readonly string FixtureHeicPath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample.heic");

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);

    private PhotoAsset MakeAssetForFile(string sourcePath) => new()
    {
        Uuid = Guid.NewGuid().ToString("D").ToUpperInvariant(),
        FileName = Path.GetFileName(sourcePath),
        DateCreated = DateTimeOffset.UtcNow,
        IsFavorite = false,
        IsHidden = false,
        IsTrashed = false,
        Kind = PhotoKind.Photo,
        Width = 0,
        Height = 0,
        OriginalPath = sourcePath,
        ThumbnailPath = null, // forces the cache to decode the "original" (our fixture)
    };

    [Fact]
    public void Load_DecodesRealHeicFixture_AndReturnsABitmap()
    {
        var asset = MakeAssetForFile(FixtureHeicPath);

        var bitmap = ThumbnailCache.Load(asset);

        Assert.NotNull(bitmap);
    }

    [Fact]
    public void Load_ReturnsNull_WhenNeitherThumbnailNorOriginalExist()
    {
        var asset = MakeAssetForFile(Path.Combine(_tempDir, "does-not-exist.heic"));

        var bitmap = ThumbnailCache.Load(asset);

        Assert.Null(bitmap);
    }

    [Fact]
    public void Load_ReturnsNull_ForAnUndecodableFile()
    {
        var garbagePath = Path.Combine(_tempDir, "not-an-image.heic");
        File.WriteAllBytes(garbagePath, [0x01, 0x02, 0x03]);
        var asset = MakeAssetForFile(garbagePath);

        var bitmap = ThumbnailCache.Load(asset);

        Assert.Null(bitmap);
    }

    private static IEnumerable<string> CacheFilesFor(string uuid) =>
        Directory.Exists(ThumbnailCache.CacheDirectory)
            ? Directory.EnumerateFiles(ThumbnailCache.CacheDirectory, $"{uuid}_*.jpg")
            : [];

    [Fact]
    public void Load_WritesExactlyOneCacheFile_AndReusesIt_OnARepeatCall()
    {
        var sourcePath = Path.Combine(_tempDir, "source.heic");
        File.Copy(FixtureHeicPath, sourcePath);
        var asset = MakeAssetForFile(sourcePath);

        ThumbnailCache.Load(asset);
        var filesAfterFirstLoad = CacheFilesFor(asset.Uuid).ToList();
        Assert.Single(filesAfterFirstLoad);
        var writeTimeAfterFirstLoad = File.GetLastWriteTimeUtc(filesAfterFirstLoad[0]);

        ThumbnailCache.Load(asset);
        var filesAfterSecondLoad = CacheFilesFor(asset.Uuid).ToList();

        Assert.Single(filesAfterSecondLoad);
        Assert.Equal(filesAfterFirstLoad[0], filesAfterSecondLoad[0]);
        Assert.Equal(writeTimeAfterFirstLoad, File.GetLastWriteTimeUtc(filesAfterSecondLoad[0]));
    }

    [Fact]
    public void Load_WritesANewCacheFile_WhenTheSourceFileIsLaterModified()
    {
        var sourcePath = Path.Combine(_tempDir, "source.heic");
        File.Copy(FixtureHeicPath, sourcePath);
        var asset = MakeAssetForFile(sourcePath);

        ThumbnailCache.Load(asset);
        Assert.Single(CacheFilesFor(asset.Uuid));

        // Simulates the library being refreshed with a newer copy of the same photo.
        File.SetLastWriteTimeUtc(sourcePath, DateTime.UtcNow.AddMinutes(5));
        ThumbnailCache.Load(asset);

        // The stale entry is left behind (documented trade-off) and a second, fresh one appears.
        Assert.Equal(2, CacheFilesFor(asset.Uuid).Count());
    }
}

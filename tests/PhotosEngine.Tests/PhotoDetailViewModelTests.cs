using App.ViewModels;
using PhotosEngine;

namespace PhotosEngine.Tests;

public class PhotoDetailViewModelTests
{
    private static PhotoAsset MakeAsset(string uuid, PhotoKind kind = PhotoKind.Photo, bool withGps = false, string? camera = null, bool favorite = false) => new()
    {
        Uuid = uuid,
        FileName = $"{uuid}.jpg",
        DateCreated = new DateTimeOffset(2023, 6, 1, 10, 0, 0, TimeSpan.Zero),
        IsFavorite = favorite,
        IsHidden = false,
        IsTrashed = false,
        Kind = kind,
        Width = 800,
        Height = 600,
        OriginalPath = $"/nonexistent/{uuid}.jpg", // deliberately missing: exercises the "failed to load" path
        ThumbnailPath = null,
        CameraModel = camera,
        Location = withGps ? (48.0, 2.0) : null,
    };

    private static readonly IReadOnlyList<PhotoAsset> ThreeAssets =
    [
        MakeAsset("A", camera: "iPhone 13"),
        MakeAsset("B", kind: PhotoKind.Video),
        MakeAsset("C", withGps: true),
    ];

    [Fact]
    public void Next_WrapsAroundToFirst_FromLastAsset()
    {
        var vm = new PhotoDetailViewModel(ThreeAssets, startIndex: 2);

        vm.Next();

        Assert.Equal(0, vm.CurrentIndex);
        Assert.Equal("A", vm.CurrentAsset.Uuid);
    }

    [Fact]
    public void Previous_WrapsAroundToLast_FromFirstAsset()
    {
        var vm = new PhotoDetailViewModel(ThreeAssets, startIndex: 0);

        vm.Previous();

        Assert.Equal(2, vm.CurrentIndex);
        Assert.Equal("C", vm.CurrentAsset.Uuid);
    }

    [Fact]
    public void CurrentIsVideo_ReflectsTheAssetKind_AndClearsTheImage()
    {
        var vm = new PhotoDetailViewModel(ThreeAssets, startIndex: 0);

        vm.Next(); // -> "B", the video

        Assert.True(vm.CurrentIsVideo);
        Assert.Null(vm.CurrentImage);
    }

    [Fact]
    public void MissingOriginalFile_SetsFailedToLoad_WithoutThrowing()
    {
        var vm = new PhotoDetailViewModel(ThreeAssets, startIndex: 0);

        Assert.True(vm.CurrentImageFailedToLoad);
        Assert.Null(vm.CurrentImage);
    }

    [Fact]
    public void FileNameLabel_And_IsCurrentFavorite_ReflectTheCurrentAsset()
    {
        var assets = new List<PhotoAsset>
        {
            MakeAsset("NOTFAV"),
            MakeAsset("FAV", favorite: true),
        };
        var vm = new PhotoDetailViewModel(assets, startIndex: 0);

        Assert.Equal("NOTFAV.jpg", vm.FileNameLabel);
        Assert.False(vm.IsCurrentFavorite);

        vm.Next();

        Assert.Equal("FAV.jpg", vm.FileNameLabel);
        Assert.True(vm.IsCurrentFavorite);
    }

    [Fact]
    public void LocationLabel_And_CameraLabel_ReflectAbsentMetadata()
    {
        var vm = new PhotoDetailViewModel(ThreeAssets, startIndex: 0);

        Assert.Equal("iPhone 13", vm.CameraLabel);
        Assert.Equal("Pas de localisation", vm.LocationLabel);

        vm.Next();
        vm.Next(); // -> "C", has GPS but no camera

        Assert.Equal("Appareil inconnu", vm.CameraLabel);
        Assert.Equal("48,00000, 2,00000", vm.LocationLabel);
    }

    [Fact]
    public void ToggleSlideshow_AdvancesToNextAsset_WhenIntervalElapses()
    {
        var vm = new PhotoDetailViewModel(ThreeAssets, startIndex: 0) { SlideshowIntervalSeconds = 2 };

        vm.ToggleSlideshow();
        Assert.True(vm.IsSlideshowRunning);

        vm.Tick(2.5);

        Assert.Equal(1, vm.CurrentIndex);
    }

    [Fact]
    public void ToggleSlideshow_Twice_StopsAdvancing()
    {
        var vm = new PhotoDetailViewModel(ThreeAssets, startIndex: 0) { SlideshowIntervalSeconds = 1 };

        vm.ToggleSlideshow();
        vm.ToggleSlideshow();
        Assert.False(vm.IsSlideshowRunning);

        vm.Tick(5);

        Assert.Equal(0, vm.CurrentIndex);
    }

    [Fact]
    public void ManuallyCallingNext_WhileSlideshowIsRunning_StopsIt()
    {
        var vm = new PhotoDetailViewModel(ThreeAssets, startIndex: 0) { SlideshowIntervalSeconds = 5 };
        vm.ToggleSlideshow();
        Assert.True(vm.IsSlideshowRunning);

        vm.Next();

        Assert.False(vm.IsSlideshowRunning);
        // Ticking well past the interval must not advance again — the slideshow really stopped, it
        // isn't just reporting IsSlideshowRunning=false while still silently running underneath.
        var indexAfterManualNext = vm.CurrentIndex;
        vm.Tick(10);
        Assert.Equal(indexAfterManualNext, vm.CurrentIndex);
    }

    [Fact]
    public void ManuallyCallingPrevious_WhileSlideshowIsRunning_StopsIt()
    {
        var vm = new PhotoDetailViewModel(ThreeAssets, startIndex: 0) { SlideshowIntervalSeconds = 5 };
        vm.ToggleSlideshow();

        vm.Previous();

        Assert.False(vm.IsSlideshowRunning);
    }

    [Fact]
    public void SlideshowsOwnAutoAdvance_DoesNotStopItself()
    {
        var vm = new PhotoDetailViewModel(ThreeAssets, startIndex: 0) { SlideshowIntervalSeconds = 1 };
        vm.ToggleSlideshow();

        vm.Tick(1.5); // triggers SlideshowController.Advanced -> Next(isAutoAdvance: true)

        Assert.True(vm.IsSlideshowRunning);
        Assert.Equal(1, vm.CurrentIndex);
    }
}

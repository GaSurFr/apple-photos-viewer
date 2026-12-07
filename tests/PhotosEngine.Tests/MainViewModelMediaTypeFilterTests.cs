using App.ViewModels;

namespace PhotosEngine.Tests;

public class MainViewModelMediaTypeFilterTests : IDisposable
{
    private readonly string _libraryPath = Path.Combine(Path.GetTempPath(), $"MediaTypeFilterTests_{Guid.NewGuid():N}.photoslibrary");

    public MainViewModelMediaTypeFilterTests()
    {
        TestLibraryBuilder.Build(_libraryPath,
        [
            new TestLibraryBuilder.AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.jpg", "2023/06", DateTimeOffset.UtcNow, Kind: PhotoKind.Photo),
            new TestLibraryBuilder.AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_0002.jpg", "2023/06", DateTimeOffset.UtcNow, Kind: PhotoKind.Photo),
            new TestLibraryBuilder.AssetSpec("33333333-0000-0000-0000-000000000003", "MOV_0003.mov", "2023/06", DateTimeOffset.UtcNow, Kind: PhotoKind.Video),
        ]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_libraryPath))
        {
            Directory.Delete(_libraryPath, recursive: true);
        }
    }

    [Fact]
    public void SelectedMediaTypeFilter_RestrictsDisplayedAssets_ByKind()
    {
        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);

        Assert.Equal(3, viewModel.DisplayedAssets.Count);

        viewModel.SelectedMediaTypeFilter = MediaTypeFilter.Photos;
        Assert.Equal(2, viewModel.DisplayedAssets.Count);
        Assert.All(viewModel.DisplayedAssets, a => Assert.Equal(PhotoKind.Photo, a.Kind));

        viewModel.SelectedMediaTypeFilter = MediaTypeFilter.Videos;
        Assert.Single(viewModel.DisplayedAssets);
        Assert.All(viewModel.DisplayedAssets, a => Assert.Equal(PhotoKind.Video, a.Kind));

        viewModel.SelectedMediaTypeFilter = MediaTypeFilter.All;
        Assert.Equal(3, viewModel.DisplayedAssets.Count);
    }

    [Fact]
    public void SetMediaTypeFilterCommand_UpdatesSelectedMediaTypeFilter()
    {
        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);

        viewModel.SetMediaTypeFilterCommand.Execute(MediaTypeFilter.Videos);

        Assert.Equal(MediaTypeFilter.Videos, viewModel.SelectedMediaTypeFilter);
        Assert.Single(viewModel.DisplayedAssets);
    }

    [Fact]
    public void CycleMediaTypeFilter_StepsThroughAllPhotosVideosFavorites_AndWrapsAround()
    {
        // Gamepad Y in MainWindow — re-added at the user's own follow-up request after LB/RB (which
        // used to do this) were repurposed for JumpFocus.
        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);
        Assert.Equal(MediaTypeFilter.All, viewModel.SelectedMediaTypeFilter);

        viewModel.CycleMediaTypeFilter();
        Assert.Equal(MediaTypeFilter.Photos, viewModel.SelectedMediaTypeFilter);

        viewModel.CycleMediaTypeFilter();
        Assert.Equal(MediaTypeFilter.Videos, viewModel.SelectedMediaTypeFilter);

        viewModel.CycleMediaTypeFilter();
        Assert.Equal(MediaTypeFilter.Favorites, viewModel.SelectedMediaTypeFilter);

        viewModel.CycleMediaTypeFilter();
        Assert.Equal(MediaTypeFilter.All, viewModel.SelectedMediaTypeFilter); // wraps around
    }

    [Fact]
    public void CurrentScopeCountLabel_ReflectsTheCurrentFilter_NotTheWholeLibrary()
    {
        // Real user request: this is the current scope/filter's total (photos/videos split), not a
        // loading-progress indicator and not the whole library's count.
        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);

        Assert.Equal("2 photos, 1 vidéos", viewModel.CurrentScopeCountLabel);

        viewModel.SelectedMediaTypeFilter = MediaTypeFilter.Videos;

        Assert.Equal("0 photos, 1 vidéos", viewModel.CurrentScopeCountLabel);
    }
}

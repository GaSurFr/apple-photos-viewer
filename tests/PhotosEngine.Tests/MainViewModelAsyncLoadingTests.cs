using App.ViewModels;

namespace PhotosEngine.Tests;

public class MainViewModelAsyncLoadingTests
{
    private static string RepoRoot() =>
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");

    [Fact]
    public async Task LoadLibraryAsync_LoadsSuccessfully_ForASmallLibrary()
    {
        var libraryPath = Path.Combine(RepoRoot(), ".devdata", "TestLibrary.photoslibrary");
        if (!Directory.Exists(libraryPath))
        {
            return; // fake library not generated in this environment — see tools/FakeLibraryGenerator
        }

        var viewModel = new MainViewModel();

        await viewModel.LoadLibraryAsync(libraryPath);

        Assert.True(viewModel.IsLibraryLoaded);
        Assert.False(viewModel.IsLoading);
        Assert.False(viewModel.HasError);
        Assert.NotEmpty(viewModel.DisplayedAssets);
    }

    [Fact]
    public async Task LoadLibraryAsync_CapsInitialThumbnails_AtPageSize_ForALargeLibrary()
    {
        // Generated with: dotnet run --project tools/FakeLibraryGenerator -- <path> 20000 --fast
        // (not committed — regenerate locally if this test is skipped).
        var libraryPath = Path.Combine(RepoRoot(), ".devdata", "BigTestLibrary.photoslibrary");
        if (!Directory.Exists(libraryPath))
        {
            return;
        }

        var viewModel = new MainViewModel();

        await viewModel.LoadLibraryAsync(libraryPath);

        Assert.True(viewModel.IsLibraryLoaded);
        Assert.True(viewModel.DisplayedAssets.Count > MainViewModel.PageSize, "expected a library bigger than one page");
        Assert.Equal(MainViewModel.PageSize, viewModel.Thumbnails.Count);
        Assert.True(viewModel.HasMoreToLoad);

        viewModel.LoadMore();

        Assert.Equal(MainViewModel.PageSize * 2, viewModel.Thumbnails.Count);
        Assert.True(viewModel.HasMoreToLoad);
    }
}

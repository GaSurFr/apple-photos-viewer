using App.Services;

namespace PhotosEngine.Tests;

public class LibrarySettingsTests
{
    [Fact]
    public void SaveThenLoad_RoundTripsTheSamePath()
    {
        var path = $"/tmp/not-a-real-library-{Guid.NewGuid():N}.photoslibrary";

        LibrarySettings.SaveLastLibraryPath(path);
        var loaded = LibrarySettings.LoadLastLibraryPath();

        Assert.Equal(path, loaded);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsTheSlideshowInterval()
    {
        LibrarySettings.SaveSlideshowIntervalSeconds(12);

        Assert.Equal(12, LibrarySettings.LoadSlideshowIntervalSeconds());
    }

    [Fact]
    public void SavingOneSetting_DoesNotClobberTheOther()
    {
        var path = $"/tmp/not-a-real-library-{Guid.NewGuid():N}.photoslibrary";
        LibrarySettings.SaveLastLibraryPath(path);
        LibrarySettings.SaveSlideshowIntervalSeconds(9);

        LibrarySettings.SaveLastLibraryPath(path); // re-save the path after the interval was set

        Assert.Equal(path, LibrarySettings.LoadLastLibraryPath());
        Assert.Equal(9, LibrarySettings.LoadSlideshowIntervalSeconds());
    }
}

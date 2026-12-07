using App.Services;

namespace PhotosEngine.Tests;

public class LibraryFolderPickerTests
{
    // Not covered here: calling this with a real TopLevel/Window. Avalonia's headless platform has
    // no file-dialog backend and Window/visual-tree objects are tied to Avalonia's own dispatcher
    // thread, which made that combination awkward to drive safely from xunit (see git history for
    // what was tried). Accepted as an untested integration path, same as this project's gamepad and
    // video-playback code — real verification needs an actual Windows machine.
    [Fact]
    public async Task PickAsync_ReturnsNull_WhenGivenNoTopLevel()
    {
        var result = await LibraryFolderPicker.PickAsync(null);

        Assert.Null(result);
    }
}

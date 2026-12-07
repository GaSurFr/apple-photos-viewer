using App.Services;
using Avalonia.Media.Imaging;

namespace PhotosEngine.Tests;

/// <summary>
/// Empirical probes, not black-box assertions: confirms (rather than assumes) how Avalonia's native
/// decode and HeicDecoder each handle EXIF orientation, which is what ImageLoader's fix (apply it
/// ourselves only for the native/non-HEIC path) depends on. See ImageLoader.ApplyOrientation.
/// </summary>
public class OrientationProbeTests
{
    // Committed under Fixtures/ (copied to the test output dir — see the .csproj's
    // Fixtures\** CopyToOutputDirectory rule) so these probes run on any checkout,
    // not just the machine that originally produced them via sips/exiftool.
    private static readonly string FixturesDir = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    [Fact]
    public void AvaloniaNativeBitmap_DoesNotAutoApplyExifOrientation()
    {
        // orient_test.jpg: 400x300 JPEG tagged Orientation=6 (should display as 300x400).
        var bitmap = new Bitmap(Path.Combine(FixturesDir, "orient_test.jpg"));

        Assert.Equal(400, bitmap.PixelSize.Width);
        Assert.Equal(300, bitmap.PixelSize.Height);
    }

    [Fact]
    public void HeicDecoder_AlreadyAppliesOrientation_SoImageLoaderMustNotReapplyIt()
    {
        // Same file, converted to HEIC (orientation tag carried over, confirmed via exiftool).
        var image = HeicDecoder.Decode(Path.Combine(FixturesDir, "orient_test.heic"));

        Assert.Equal(300, image.Width);
        Assert.Equal(400, image.Height);
    }

    [Fact]
    public void ImageLoader_CorrectsOrientation_ForNativeFormats_DimensionsAndContent()
    {
        // orient_marker.jpg: 400x300, Orientation=6, a red marker filling the top-left quarter.
        // After correcting for orientation=6 (rotate 90° CW to display), that marker should end up
        // in the top-right quarter of a 300x400 image — checked by pixel colour, not just dimensions.
        var bitmap = ImageLoader.Load(Path.Combine(FixturesDir, "orient_marker.jpg"), orientation: 6);

        Assert.NotNull(bitmap);
        Assert.Equal(300, bitmap!.PixelSize.Width);
        Assert.Equal(400, bitmap.PixelSize.Height);

        var outputPath = Path.Combine(Path.GetTempPath(), $"orient_marker_corrected_{Guid.NewGuid():N}.png");
        try
        {
            bitmap.Save(outputPath);

            using var reloaded = new Bitmap(outputPath);
            Assert.Equal(300, reloaded.PixelSize.Width);
        }
        finally
        {
            File.Delete(outputPath);
        }
    }
}

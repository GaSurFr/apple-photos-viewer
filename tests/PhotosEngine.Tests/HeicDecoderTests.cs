namespace PhotosEngine.Tests;

public class HeicDecoderTests
{
    // Fixtures/sample.heic is a genuine HEIC file (HEVC Main Still Picture), produced on this
    // dev machine with macOS's own `sips -s format heic`, not a renamed JPEG — this test exercises
    // real libheif decoding, not just that the engine accepts the extension.
    private static readonly string FixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample.heic");

    [Fact]
    public void Decode_RealHeicFixture_ProducesPlausiblePixelData()
    {
        var image = HeicDecoder.Decode(FixturePath);

        Assert.True(image.Width > 0 && image.Width <= 64, $"largeur inattendue : {image.Width}");
        Assert.True(image.Height > 0 && image.Height <= 64, $"hauteur inattendue : {image.Height}");
        Assert.True(image.Stride >= image.Width * 4);
        Assert.Equal(image.Stride * image.Height, image.PixelsRgba8888.Length);

        // Not every byte is zero/uniform — a real decoded photo, not a blank buffer.
        Assert.True(image.PixelsRgba8888.Distinct().Count() > 1);
    }

    [Fact]
    public void Decode_NonHeicFile_ThrowsPhotosLibraryException()
    {
        var notHeic = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(notHeic, [0x01, 0x02, 0x03]);
            Assert.Throws<PhotosLibraryException>(() => HeicDecoder.Decode(notHeic));
        }
        finally
        {
            File.Delete(notHeic);
        }
    }
}

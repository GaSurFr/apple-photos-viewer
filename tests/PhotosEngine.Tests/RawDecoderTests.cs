namespace PhotosEngine.Tests;

/// <summary>
/// Unlike HeicDecoderTests (a genuine Fixtures/sample.heic produced via macOS's own `sips`), no real,
/// LibRaw-decodable RAW fixture is available here: there is no actual camera/ProRAW file in this repo
/// or dev environment. A hand-built synthetic DNG (following the DNG tag spec: DNGVersion,
/// PhotometricInterpretation = CFA or LinearRaw, CFAPattern, ColorMatrix1, BlackLevel/WhiteLevel,
/// SamplesPerPixel…) was rejected by LibRaw's own identify() ("Unsupported file format or not RAW
/// file"), confirmed with LibRaw 0.21.1's own `raw-identify`/`dcraw_emu` CLI tools (Homebrew, same
/// version Sdcb.LibRaw 0.21.1.7 wraps) — LibRaw's exact minimal-file acceptance rules go beyond what
/// was reverse-engineerable from the public DNG spec and LibRaw source in a reasonable effort.
///
/// So: only the invalid/missing-file robustness path is exercised here (same guarantee
/// HeicDecoderTests checks for HEIC). A real end-to-end RAW decode — and the orientation hypothesis
/// documented on ImageLoader.Load's orientation parameter — can only be confirmed with an actual RAW
/// file from the real photo library, which is not available in this sandboxed environment.
/// </summary>
public class RawDecoderTests
{
    [Fact]
    public void Decode_MissingFile_ThrowsPhotosLibraryException()
    {
        Assert.Throws<PhotosLibraryException>(() => RawDecoder.Decode("/no/such/file.dng"));
    }

    [Fact]
    public void Decode_NonRawFile_ThrowsPhotosLibraryException()
    {
        var notRaw = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(notRaw, [0x01, 0x02, 0x03]);
            Assert.Throws<PhotosLibraryException>(() => RawDecoder.Decode(notRaw));
        }
        finally
        {
            File.Delete(notRaw);
        }
    }
}

namespace PhotosEngine;

/// <summary>
/// Decoded pixel data, framework-agnostic on purpose (see the "séparer...
/// décodage... interface utilisateur" architecture from step 1): PhotosEngine
/// never references Avalonia. The App layer turns this into a Bitmap.
/// </summary>
public sealed class DecodedImage
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int Stride { get; init; }

    /// <summary>Pixel data, RGBA8888, one row every <see cref="Stride"/> bytes.</summary>
    public required byte[] PixelsRgba8888 { get; init; }
}

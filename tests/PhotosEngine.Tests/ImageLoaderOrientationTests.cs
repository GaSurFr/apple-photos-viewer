using System.Reflection;
using System.Runtime.InteropServices;
using App.Services;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace PhotosEngine.Tests;

/// <summary>
/// Geometric regression coverage for ImageLoader.ApplyOrientation's 4 mirrored EXIF orientations
/// (2, 4, 5, 7) — added after a real user hit one of these in practice (a very rare photo wrong-way-
/// round in the full viewer despite a correctly oriented thumbnail; see the method's own remarks).
/// Unlike OrientationProbeTests' real-fixture JPEGs (needing sips/exiftool to produce, only practical
/// for the plain-rotation cases this project already had fixtures for), these build a small synthetic
/// quadrant-colored bitmap in memory and call the private ApplyOrientation directly via reflection —
/// no new binary fixtures needed, and it cross-checks the exact same transform matrices the plain-
/// rotation cases (3, 6, 8) already use successfully in production.
/// </summary>
public class ImageLoaderOrientationTests
{
    private const int Width = 6;
    private const int Height = 4;

    private static readonly (byte R, byte G, byte B) TopLeft = (220, 20, 20);
    private static readonly (byte R, byte G, byte B) TopRight = (20, 220, 20);
    private static readonly (byte R, byte G, byte B) BottomLeft = (20, 20, 220);
    private static readonly (byte R, byte G, byte B) BottomRight = (220, 220, 20);

    /// <summary>A small, non-square source with each quadrant a distinct solid colour, so a transform's exact effect (flip/rotate, and which axis) is unambiguous from where each colour ends up.</summary>
    private static WriteableBitmap CreateQuadrantBitmap()
    {
        var bitmap = new WriteableBitmap(new PixelSize(Width, Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        using var buffer = bitmap.Lock();

        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var color = (x < Width / 2, y < Height / 2) switch
                {
                    (true, true) => TopLeft,
                    (false, true) => TopRight,
                    (true, false) => BottomLeft,
                    (false, false) => BottomRight,
                };

                var offset = buffer.Address + (y * buffer.RowBytes) + (x * 4);
                Marshal.WriteByte(offset, 0, color.R);
                Marshal.WriteByte(offset, 1, color.G);
                Marshal.WriteByte(offset, 2, color.B);
                Marshal.WriteByte(offset, 3, 255);
            }
        }

        return bitmap;
    }

    private static (byte R, byte G, byte B) ReadPixel(Bitmap bitmap, int x, int y)
    {
        var buffer = Marshal.AllocHGlobal(4);
        try
        {
            bitmap.CopyPixels(new PixelRect(x, y, 1, 1), buffer, 4, 4);
            var raw = new byte[4];
            Marshal.Copy(buffer, raw, 0, 4);

            // CopyPixels returns the bitmap's own native format, which isn't guaranteed to be the
            // Rgba8888 the source was created with (a RenderTargetBitmap's native surface format is
            // platform/backend-dependent) — read channel order from the bitmap itself rather than assume.
            return bitmap.Format == PixelFormat.Bgra8888
                ? (raw[2], raw[1], raw[0])
                : (raw[0], raw[1], raw[2]);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static Bitmap ApplyOrientation(Bitmap source, int orientation)
    {
        var method = typeof(ImageLoader).GetMethod("ApplyOrientation", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (Bitmap)method.Invoke(null, [source, orientation])!;
    }

    /// <summary>Samples well inside each quadrant (not at the edges) so anti-aliasing from the transform's drawing pass can't bleed a neighbouring colour into the sample.</summary>
    private static (byte R, byte G, byte B) TopLeftOf(Bitmap b) => ReadPixel(b, b.PixelSize.Width / 4, b.PixelSize.Height / 4);
    private static (byte R, byte G, byte B) TopRightOf(Bitmap b) => ReadPixel(b, b.PixelSize.Width * 3 / 4, b.PixelSize.Height / 4);
    private static (byte R, byte G, byte B) BottomLeftOf(Bitmap b) => ReadPixel(b, b.PixelSize.Width / 4, b.PixelSize.Height * 3 / 4);
    private static (byte R, byte G, byte B) BottomRightOf(Bitmap b) => ReadPixel(b, b.PixelSize.Width * 3 / 4, b.PixelSize.Height * 3 / 4);

    [Fact]
    public void Orientation2_MirrorsHorizontally_SameDimensions()
    {
        using var source = CreateQuadrantBitmap();
        using var result = ApplyOrientation(source, 2);

        Assert.Equal(new PixelSize(Width, Height), result.PixelSize);
        Assert.Equal(TopRight, TopLeftOf(result));
        Assert.Equal(TopLeft, TopRightOf(result));
        Assert.Equal(BottomRight, BottomLeftOf(result));
        Assert.Equal(BottomLeft, BottomRightOf(result));
    }

    [Fact]
    public void Orientation4_MirrorsVertically_SameDimensions()
    {
        using var source = CreateQuadrantBitmap();
        using var result = ApplyOrientation(source, 4);

        Assert.Equal(new PixelSize(Width, Height), result.PixelSize);
        Assert.Equal(BottomLeft, TopLeftOf(result));
        Assert.Equal(BottomRight, TopRightOf(result));
        Assert.Equal(TopLeft, BottomLeftOf(result));
        Assert.Equal(TopRight, BottomRightOf(result));
    }

    [Fact]
    public void Orientation5_Transposes_SwapsDimensions()
    {
        using var source = CreateQuadrantBitmap();
        using var result = ApplyOrientation(source, 5);

        Assert.Equal(new PixelSize(Height, Width), result.PixelSize);
        Assert.Equal(TopLeft, TopLeftOf(result));
        Assert.Equal(BottomLeft, TopRightOf(result));
        Assert.Equal(TopRight, BottomLeftOf(result));
        Assert.Equal(BottomRight, BottomRightOf(result));
    }

    [Fact]
    public void Orientation7_Transverses_SwapsDimensions()
    {
        using var source = CreateQuadrantBitmap();
        using var result = ApplyOrientation(source, 7);

        Assert.Equal(new PixelSize(Height, Width), result.PixelSize);
        Assert.Equal(BottomRight, TopLeftOf(result));
        Assert.Equal(TopRight, TopRightOf(result));
        Assert.Equal(BottomLeft, BottomLeftOf(result));
        Assert.Equal(TopLeft, BottomRightOf(result));
    }

    [Fact]
    public void Orientation1_LeavesTheBitmapUntouched()
    {
        using var source = CreateQuadrantBitmap();
        var result = ApplyOrientation(source, 1);

        Assert.Same(source, result); // no-op — returns the very same instance, doesn't even allocate
    }
}

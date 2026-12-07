using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using PhotosEngine;

namespace App.Services;

/// <summary>Turns a PhotosEngine <see cref="DecodedImage"/> or a natively-supported file into an Avalonia <see cref="Bitmap"/>.</summary>
public static class ImageLoader
{
    /// <summary>
    /// RAW extensions LibRaw (via Sdcb.LibRaw) is built to recognise, taken from libkdcraw's
    /// LibRaw-oriented rawfiles.h reference list (digiKam/KDE; version 5, 2024) rather than invented —
    /// see https://invent.kde.org/graphics/libkdcraw/-/blob/master/src/rawfiles.h. Not camera-model
    /// gated here: an unreadable/unsupported file for a given model still fails gracefully in
    /// RawDecoder.Decode (caught below), same as any other undecodable file.
    /// </summary>
    private static readonly HashSet<string> RawExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".3fr", ".arw", ".bay", ".bmq", ".cap", ".cine", ".cr2", ".crw", ".cs1", ".dc2", ".dcr", ".dng",
        ".drf", ".dsc", ".erf", ".fff", ".hdr", ".ia", ".iiq", ".k25", ".kc2", ".kdc", ".mdc", ".mef",
        ".mos", ".mrw", ".nef", ".nrw", ".orf", ".pef", ".ptx", ".pxn", ".qtk", ".raf", ".raw", ".rdc",
        ".rw2", ".rwl", ".rwz", ".sr2", ".srf", ".srw", ".sti", ".x3f",
    };

    /// <param name="path">Image file to decode.</param>
    /// <param name="orientation">
    /// EXIF-style orientation (1-8; <see cref="PhotoAsset.Orientation"/>). Only applied for the
    /// natively-decoded (JPEG/PNG/…) path: empirically verified that Avalonia's Skia-backed decode
    /// does NOT auto-rotate (a 400x300 JPEG tagged orientation=6 still decodes as 400x300), while
    /// HeicDecoder/libheif already applies it during decode (the same file converted to HEIC decoded
    /// as 300x400) — applying it again here for HEIC would rotate it twice. RAW files go through the
    /// same no-reapply path as HEIC, but on a documented-only basis (NOT empirically re-verified the
    /// same way — see RawDecoder's remarks and the project report): LibRaw's output_params.user_flip
    /// defaults to -1, documented by LibRaw itself as "use [the] corresponding value from RAW" i.e.
    /// apply the embedded orientation during processing, and RawDecoder never overrides it.
    /// </param>
    public static Bitmap? Load(string path, int orientation = 1) => Load(path, orientation, out _);

    /// <param name="failureReason">
    /// Null on success. On failure, the decoder's own exception message (HeicDecoder/RawDecoder already
    /// wrap theirs in a <see cref="PhotosLibraryException"/> naming the file and the underlying error) —
    /// surfaced by PhotoDetailViewModel.LowResolutionFallbackLabel so a real "still happening" report can
    /// come with an actual reason instead of just "some photos are still low-res", which was previously
    /// the only thing swallowing every exception here left to go on.
    /// </param>
    public static Bitmap? Load(string path, int orientation, out string? failureReason)
    {
        failureReason = null;
        try
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is ".heic" or ".heif")
            {
                return ToBitmap(HeicDecoder.Decode(path));
            }
            if (RawExtensions.Contains(extension))
            {
                return ToBitmap(RawDecoder.Decode(path));
            }
            return ApplyOrientation(new Bitmap(path), orientation); // JPEG/PNG: decoded natively by Avalonia's Skia backend
        }
        catch (Exception ex)
        {
            // A missing/corrupt/unsupported file should not crash the viewer — callers show a
            // placeholder (or the thumbnail, see IsLowResolutionFallback) instead.
            failureReason = ex.Message;
            return null;
        }
    }

    private static WriteableBitmap ToBitmap(DecodedImage image)
    {
        var bitmap = new WriteableBitmap(
            new PixelSize(image.Width, image.Height),
            new Vector(96, 96),
            PixelFormat.Rgba8888,
            AlphaFormat.Unpremul);

        using var buffer = bitmap.Lock();
        var sourceRowBytes = image.Width * 4;
        for (var y = 0; y < image.Height; y++)
        {
            Marshal.Copy(
                image.PixelsRgba8888, y * image.Stride,
                buffer.Address + (y * buffer.RowBytes),
                sourceRowBytes);
        }

        return bitmap;
    }

    /// <summary>
    /// Applies all 8 EXIF orientations. The 4 plain rotations (1 = normal, 3 = 180°, 6 = 90° CW,
    /// 8 = 90° CCW) cover ordinary phone-camera photos/screenshots; the 4 mirrored variants (2, 4, 5, 7
    /// — rare outside scanners/some front-camera setups) used to be left unrotated here on purpose (a
    /// wrong mirror seemed like a worse bug than a photo that's still just sideways) — a real user later
    /// hit exactly that gap (very rare photos wrong-way-round in the full viewer despite a correctly
    /// oriented thumbnail, which Apple Photos renders with its own baked-in orientation regardless of
    /// this code). The matrices below are the standard EXIF-orientation transform table (same one this
    /// method's 3/6/8 cases already used, extended to 2/4/5/7 the same way — cross-checked against the
    /// commonly published canvas-transform reference table for all 8 values, not just reasoned from
    /// scratch), so there's no more guessing involved than the other 4 already in production here.
    /// </summary>
    private static Bitmap ApplyOrientation(Bitmap source, int orientation)
    {
        if (orientation is 1 or < 1 or > 8)
        {
            return source;
        }

        var size = source.PixelSize;
        var swapped = orientation is 5 or 6 or 7 or 8;
        var targetSize = swapped ? new PixelSize(size.Height, size.Width) : size;

        var target = new RenderTargetBitmap(targetSize, new Vector(96, 96));
        using (var context = target.CreateDrawingContext())
        {
            var transform = orientation switch
            {
                2 => new Matrix(-1, 0, 0, 1, size.Width, 0),
                3 => new Matrix(-1, 0, 0, -1, size.Width, size.Height),
                4 => new Matrix(1, 0, 0, -1, 0, size.Height),
                5 => new Matrix(0, 1, 1, 0, 0, 0),
                6 => new Matrix(0, 1, -1, 0, size.Height, 0),
                7 => new Matrix(0, -1, -1, 0, size.Height, size.Width),
                8 => new Matrix(0, -1, 1, 0, 0, size.Width),
                _ => Matrix.Identity,
            };

            using (context.PushTransform(transform))
            {
                context.DrawImage(source, new Rect(0, 0, size.Width, size.Height));
            }
        }

        source.Dispose();
        return target;
    }
}

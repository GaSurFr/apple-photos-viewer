using System.Reflection;
using System.Runtime.InteropServices;
using LibHeifSharp;

namespace PhotosEngine;

/// <summary>
/// Decodes HEIC/HEIF files via libheif (through the LibHeifSharp bindings,
/// LGPL-3.0). Needs the native libheif shared library to be present on the
/// machine running the app. On Windows this will need a libheif.dll bundled
/// next to the app (step 6 packaging, not done yet — default .NET P/Invoke
/// resolution will find it there once it exists). On this macOS development
/// machine, .NET's default resolver does not search Homebrew's install
/// paths, so a small resolver below points it at the Homebrew-installed
/// libheif — dev-time convenience only, irrelevant on Windows.
/// </summary>
public static class HeicDecoder
{
    static HeicDecoder()
    {
        NativeLibrary.SetDllImportResolver(typeof(HeifContext).Assembly, ResolveLibHeifOnMacOsDevMachine);
    }

    private static readonly string[] MacOsHomebrewCandidates =
    [
        "/opt/homebrew/lib/libheif.dylib", // Apple Silicon Homebrew
        "/usr/local/lib/libheif.dylib",    // Intel Homebrew
    ];

    private static IntPtr ResolveLibHeifOnMacOsDevMachine(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != "libheif" || !OperatingSystem.IsMacOS())
        {
            return IntPtr.Zero; // defer to the runtime's normal resolution
        }

        foreach (var candidate in MacOsHomebrewCandidates)
        {
            if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var handle))
            {
                return handle;
            }
        }

        return IntPtr.Zero;
    }

    /// <exception cref="PhotosLibraryException">The file could not be decoded as HEIC/HEIF.</exception>
    public static DecodedImage Decode(string path)
    {
        try
        {
            using var context = new HeifContext(path);
            using var handle = context.GetPrimaryImageHandle();
            using var image = handle.Decode(HeifColorspace.Rgb, HeifChroma.InterleavedRgba32);
            var plane = image.GetPlane(HeifChannel.Interleaved);

            var pixels = new byte[plane.Stride * plane.Height];
            Marshal.Copy(plane.Scan0, pixels, 0, pixels.Length);

            return new DecodedImage
            {
                Width = plane.Width,
                Height = plane.Height,
                Stride = plane.Stride,
                PixelsRgba8888 = pixels,
            };
        }
        catch (Exception ex) when (ex is HeifException or DllNotFoundException)
        {
            throw new PhotosLibraryException($"Could not decode HEIC file '{path}': {ex.Message}");
        }
    }
}

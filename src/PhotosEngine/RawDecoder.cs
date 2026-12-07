using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Sdcb.LibRaw;

namespace PhotosEngine;

/// <summary>
/// Decodes RAW photo files (CR2/NEF/ARW/DNG/RAF/RW2/ORF/...) via LibRaw (through the Sdcb.LibRaw
/// bindings, MIT; the native libraw it wraps is LGPL-2.1/CDDL-1.0). Needs the native libraw shared
/// library to be present on the machine running the app. On Windows this will need a libraw DLL
/// bundled next to the app (step 6 packaging, not done yet — the Sdcb.LibRaw.runtime.win64 NuGet
/// package referenced from App.csproj provides it; default .NET P/Invoke resolution will find it there
/// once it exists, same as LibHeif.Native.Runtime for HEIC).
///
/// On this macOS development machine, Sdcb.LibRaw already registers its own
/// NativeLibrary.SetDllImportResolver for its assembly (confirmed empirically: calling
/// SetDllImportResolver a second time for that assembly, as HeicDecoder does for LibHeifSharp's, throws
/// "A resolver is already set for the assembly"). That resolver computes the right platform-specific
/// name (observed: "libraw.23.dylib" on macOS, matching Homebrew's SONAME-versioned install) but only
/// looks in the default OS search paths, which do not include Homebrew's prefix — so we hook the
/// lower-level AssemblyLoadContext.ResolvingUnmanagedDll event instead (empirically confirmed to still
/// fire, and to resolve successfully, after Sdcb.LibRaw's own per-assembly resolver defers) and point it
/// at the Homebrew-installed libraw. Dev-time convenience only, irrelevant on Windows.
/// </summary>
public static class RawDecoder
{
    static RawDecoder()
    {
        AssemblyLoadContext.Default.ResolvingUnmanagedDll += ResolveLibRawOnMacOsDevMachine;
    }

    private static readonly string[] MacOsHomebrewLibDirs =
    [
        "/opt/homebrew/lib", // Apple Silicon Homebrew
        "/usr/local/lib",    // Intel Homebrew
    ];

    private static IntPtr ResolveLibRawOnMacOsDevMachine(Assembly assembly, string libraryName)
    {
        if (assembly != typeof(RawContext).Assembly
            || !OperatingSystem.IsMacOS()
            || !libraryName.StartsWith("libraw", StringComparison.Ordinal))
        {
            return IntPtr.Zero; // defer to the rest of the resolution chain
        }

        foreach (var dir in MacOsHomebrewLibDirs)
        {
            var candidate = Path.Combine(dir, libraryName);
            if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var handle))
            {
                return handle;
            }
        }

        return IntPtr.Zero;
    }

    /// <exception cref="PhotosLibraryException">The file could not be decoded as a RAW photo.</exception>
    public static DecodedImage Decode(string path)
    {
        try
        {
            using var context = RawContext.OpenFile(path);
            context.Unpack();
            context.DcrawProcess();
            using var processed = context.MakeDcrawMemoryImage();

            return ToDecodedImage(processed, path);
        }
        catch (Exception ex) when (ex is LibRawException or DllNotFoundException)
        {
            throw new PhotosLibraryException($"Could not decode RAW file '{path}': {ex.Message}");
        }
    }

    private static DecodedImage ToDecodedImage(ProcessedImage image, string path)
    {
        // DcrawProcess()/MakeDcrawMemoryImage() with default settings (we never touch OutputBps)
        // produce 8-bit, 3-channel (RGB) interleaved data — see Sdcb.LibRaw's README conversion sample,
        // which reads this same layout before an optional SwapRGB() (RGB->BGR, only needed for Windows
        // GDI interop, which we don't use since we hand back RGBA8888 for Avalonia). Reject anything
        // else rather than misinterpret the byte layout.
        if (image.Channels != 3 || image.Bits != 8)
        {
            throw new PhotosLibraryException(
                $"Could not decode RAW file '{path}': unexpected processed pixel format " +
                $"({image.Channels} channels, {image.Bits} bits per channel)");
        }

        var width = image.Width;
        var height = image.Height;
        var source = image.AsSpan<byte>();
        var pixels = new byte[width * height * 4];

        for (var i = 0; i < width * height; i++)
        {
            pixels[i * 4 + 0] = source[i * 3 + 0];
            pixels[i * 4 + 1] = source[i * 3 + 1];
            pixels[i * 4 + 2] = source[i * 3 + 2];
            pixels[i * 4 + 3] = 255;
        }

        return new DecodedImage
        {
            Width = width,
            Height = height,
            Stride = width * 4,
            PixelsRgba8888 = pixels,
        };
    }
}

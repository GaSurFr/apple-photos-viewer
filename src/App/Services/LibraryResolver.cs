using System;
using System.Threading;
using System.Threading.Tasks;

namespace App.Services;

/// <summary>
/// Pure decision logic for "which library path should MainWindow try on startup" — split out from
/// MainWindow itself so it can be unit-tested without creating any Avalonia Window (constructing a
/// real Window requires Avalonia's UI/dispatcher thread, which makes this kind of logic awkward and
/// fragile to test once it's entangled with one).
/// </summary>
public static class LibraryResolver
{
    public readonly record struct Result(string? PathToLoad, string? UnavailableRememberedPath);

    /// <param name="overridePath">A path given explicitly (command line) — always wins.</param>
    /// <param name="rememberedPath">The last path saved via <see cref="LibrarySettings"/>, if any.</param>
    /// <param name="directoryExists">Injected so this stays a pure function of its inputs in tests.</param>
    public static Result Resolve(string? overridePath, string? rememberedPath, Func<string, bool> directoryExists)
    {
        if (overridePath is not null)
        {
            return new Result(overridePath, null);
        }

        if (rememberedPath is not null)
        {
            return directoryExists(rememberedPath)
                ? new Result(rememberedPath, null)
                : new Result(null, rememberedPath);
        }

        return new Result(null, null);
    }

    /// <summary>
    /// Polls <paramref name="directoryExists"/> for <paramref name="path"/> indefinitely, until it
    /// returns true or <paramref name="cancellationToken"/> is cancelled. Real-world reason this
    /// exists: the remembered library typically lives on an external drive that can take a while to
    /// finish mounting after the PC/TV powers on — treating the very first failed check as permanent
    /// made a perfectly normal startup show a "library not found" error. There is deliberately no
    /// timeout: the user explicitly asked for an overlay that keeps searching until the drive shows up
    /// or they act (change library / quit) — <paramref name="cancellationToken"/> is how the caller's
    /// UI wires those two buttons to stop the wait. <paramref name="delay"/> is injected (like
    /// <paramref name="directoryExists"/>) so this stays deterministically testable without a real
    /// clock or Task.Delay.
    /// </summary>
    public static async Task<bool> WaitForPathAsync(
        string path, Func<string, bool> directoryExists, TimeSpan pollInterval,
        Func<TimeSpan, CancellationToken, Task> delay, CancellationToken cancellationToken)
    {
        while (!directoryExists(path))
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            try
            {
                await delay(pollInterval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        return true;
    }
}

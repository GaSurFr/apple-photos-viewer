using System.Threading;
using App.Services;

namespace PhotosEngine.Tests;

public class LibraryResolverTests
{
    [Fact]
    public void Resolve_PrefersOverride_EvenWhenRememberedPathExists()
    {
        var result = LibraryResolver.Resolve("/override", "/remembered", _ => true);

        Assert.Equal("/override", result.PathToLoad);
        Assert.Null(result.UnavailableRememberedPath);
    }

    [Fact]
    public void Resolve_UsesRememberedPath_WhenItStillExists()
    {
        var result = LibraryResolver.Resolve(null, "/remembered", path => path == "/remembered");

        Assert.Equal("/remembered", result.PathToLoad);
        Assert.Null(result.UnavailableRememberedPath);
    }

    [Fact]
    public void Resolve_FlagsRememberedPathAsUnavailable_WhenItNoLongerExists()
    {
        var result = LibraryResolver.Resolve(null, "/remembered", _ => false);

        Assert.Null(result.PathToLoad);
        Assert.Equal("/remembered", result.UnavailableRememberedPath);
    }

    [Fact]
    public void Resolve_ReturnsNothing_WhenNeitherOverrideNorRememberedPathIsGiven()
    {
        var result = LibraryResolver.Resolve(null, null, _ => true);

        Assert.Null(result.PathToLoad);
        Assert.Null(result.UnavailableRememberedPath);
    }

    [Fact]
    public async Task WaitForPathAsync_ReturnsImmediately_WhenPathAlreadyExists()
    {
        var delayCalls = 0;
        var result = await LibraryResolver.WaitForPathAsync(
            "/drive", _ => true, TimeSpan.FromSeconds(1),
            (_, _) => { delayCalls++; return Task.CompletedTask; }, CancellationToken.None);

        Assert.True(result);
        Assert.Equal(0, delayCalls);
    }

    [Fact]
    public async Task WaitForPathAsync_ReturnsTrue_WhenPathEventuallyAppears_NoMatterHowManyPolls()
    {
        var pollsBeforeAppearing = 50;
        var attempt = 0;

        var result = await LibraryResolver.WaitForPathAsync(
            "/drive", _ => ++attempt > pollsBeforeAppearing, TimeSpan.FromSeconds(1),
            (_, _) => Task.CompletedTask, CancellationToken.None);

        Assert.True(result);
    }

    [Fact]
    public async Task WaitForPathAsync_ReturnsFalse_WhenCancelled_WithoutWaitingForThePathToAppear()
    {
        var delayCalls = 0;
        using var cts = new CancellationTokenSource();

        var result = await LibraryResolver.WaitForPathAsync(
            "/drive", _ => false, TimeSpan.FromSeconds(1),
            (_, _) => { delayCalls++; cts.Cancel(); return Task.CompletedTask; }, cts.Token);

        Assert.False(result);
        Assert.Equal(1, delayCalls);
    }

    [Fact]
    public async Task WaitForPathAsync_StopsImmediately_WhenAlreadyCancelledBeforeThePathAppears()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var delayCalls = 0;

        var result = await LibraryResolver.WaitForPathAsync(
            "/drive", _ => false, TimeSpan.FromSeconds(1),
            (_, _) => { delayCalls++; return Task.CompletedTask; }, cts.Token);

        Assert.False(result);
        Assert.Equal(0, delayCalls);
    }
}

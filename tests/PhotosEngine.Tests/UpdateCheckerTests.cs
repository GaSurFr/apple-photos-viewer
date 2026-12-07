using App.Services;

namespace PhotosEngine.Tests;

/// <summary>
/// Covers only <see cref="UpdateChecker.IsNewerVersion"/> — the pure, testable half of
/// <see cref="UpdateChecker"/>. The actual GitHub API call is out of scope here (no real network access
/// in this sandbox/CI, and it must never be exercised by the test suite anyway).
/// </summary>
public class UpdateCheckerTests
{
    [Fact]
    public void IsNewerVersion_True_WhenTheTagsMinorVersionIsHigher()
    {
        Assert.True(UpdateChecker.IsNewerVersion("0.27", "v0.28"));
    }

    [Fact]
    public void IsNewerVersion_False_WhenTheTagMatchesTheCurrentVersion()
    {
        Assert.False(UpdateChecker.IsNewerVersion("0.27", "v0.27"));
    }

    [Fact]
    public void IsNewerVersion_False_WhenTheTagIsOlder()
    {
        Assert.False(UpdateChecker.IsNewerVersion("0.27", "v0.26"));
    }

    [Fact]
    public void IsNewerVersion_IgnoresTheTagsLeading_v()
    {
        Assert.True(UpdateChecker.IsNewerVersion("0.9", "V0.10"));
    }

    [Fact]
    public void IsNewerVersion_False_WhenTheTagIsUnparseable()
    {
        Assert.False(UpdateChecker.IsNewerVersion("0.27", "not-a-version"));
    }
}

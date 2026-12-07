using App.ViewModels;
using static PhotosEngine.Tests.TestLibraryBuilder;

namespace PhotosEngine.Tests;

/// <summary>
/// Covers BuildLocationGroups' proximity clustering, which populates
/// <see cref="MainViewModel.LocationGroups"/> — the user's own request ("une carte interactif avec un
/// regroupement par lieu"), confirmed for the internet-dependent OpenStreetMap approach ("ok pour
/// openstreemap" — see decisions memory). Every geotagged photo in the whole library joins the first
/// existing cluster within ~25km of it (growing that cluster's running-average centroid), or starts a
/// new one; ungeotagged photos never appear in any cluster at all.
/// </summary>
public class MainViewModelLocationGroupTests : IDisposable
{
    private readonly string _libraryPath = Path.Combine(Path.GetTempPath(), $"LocationGroupTests_{Guid.NewGuid():N}.photoslibrary");

    public void Dispose()
    {
        if (Directory.Exists(_libraryPath))
        {
            Directory.Delete(_libraryPath, recursive: true);
        }
    }

    [Fact]
    public void NavigationItems_IncludesLieux_AsAFixedEntry()
    {
        TestLibraryBuilder.Build(_libraryPath, assets: []);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath); // empty library — still has the fixed nav list

        var lieux = Assert.Single(viewModel.NavigationItems, i => i.Kind == NavigationKind.LocationsMap);
        Assert.Equal("Lieux", lieux.Title);
    }

    [Fact]
    public void NearbyGeotaggedPhotos_BecomeOneCluster_FarAwayOnesBecomeASeparateOne()
    {
        // Paris (2 photos, a few hundred meters apart) vs. Brest (1 photo) — ~500km apart, well over
        // the ~25km cluster radius.
        var paris1 = new AssetSpec("10000000-0000-0000-0000-000000000001", "IMG_PARIS1.jpg", "2023/07", DateTimeOffset.UtcNow, Location: (48.8566, 2.3522));
        var paris2 = new AssetSpec("20000000-0000-0000-0000-000000000002", "IMG_PARIS2.jpg", "2023/07", DateTimeOffset.UtcNow, Location: (48.8600, 2.3500));
        var brest = new AssetSpec("30000000-0000-0000-0000-000000000003", "IMG_BREST.jpg", "2023/07", DateTimeOffset.UtcNow, Location: (48.3904, -4.4861));
        var noGps = new AssetSpec("40000000-0000-0000-0000-000000000004", "IMG_NOGPS.jpg", "2023/07", DateTimeOffset.UtcNow);

        TestLibraryBuilder.Build(_libraryPath, assets: [paris1, paris2, brest, noGps]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);

        Assert.Equal(2, viewModel.LocationGroups.Count);

        var parisCluster = Assert.Single(viewModel.LocationGroups, g => g.Count == 2);
        Assert.Equal([paris1.Uuid, paris2.Uuid], parisCluster.AssetUuids.OrderBy(u => u));

        var brestCluster = Assert.Single(viewModel.LocationGroups, g => g.Count == 1);
        Assert.Equal(brest.Uuid, Assert.Single(brestCluster.AssetUuids));

        // The ungeotagged photo never joins any cluster.
        Assert.DoesNotContain(viewModel.LocationGroups, g => g.AssetUuids.Contains(noGps.Uuid));
    }

    [Fact]
    public void ClusterCover_IsTheMostRecentFavorite_OrElseTheMostRecentPhoto()
    {
        var oldest = new AssetSpec("10000000-0000-0000-0000-000000000001", "IMG_OLD.jpg", "2023/07",
            new DateTimeOffset(2023, 7, 1, 10, 0, 0, TimeSpan.Zero), Location: (48.8566, 2.3522));
        var middleFavorite = new AssetSpec("20000000-0000-0000-0000-000000000002", "IMG_FAV.jpg", "2023/07",
            new DateTimeOffset(2023, 7, 2, 10, 0, 0, TimeSpan.Zero), Favorite: true, Location: (48.8566, 2.3522));
        var newestNonFavorite = new AssetSpec("30000000-0000-0000-0000-000000000003", "IMG_NEW.jpg", "2023/07",
            new DateTimeOffset(2023, 7, 3, 10, 0, 0, TimeSpan.Zero), Location: (48.8566, 2.3522));

        TestLibraryBuilder.Build(_libraryPath, assets: [oldest, middleFavorite, newestNonFavorite]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);

        var cluster = Assert.Single(viewModel.LocationGroups);
        Assert.Equal(middleFavorite.Uuid, cluster.Cover?.Uuid);
    }

    [Fact]
    public void SelectLocationGroup_ScopesTheGridToThatClustersPhotos_AndSetsTheBreadcrumb()
    {
        var paris = new AssetSpec("10000000-0000-0000-0000-000000000001", "IMG_PARIS.jpg", "2023/07", DateTimeOffset.UtcNow, Location: (48.8566, 2.3522));
        var brest = new AssetSpec("20000000-0000-0000-0000-000000000002", "IMG_BREST.jpg", "2023/07", DateTimeOffset.UtcNow, Location: (48.3904, -4.4861));

        TestLibraryBuilder.Build(_libraryPath, assets: [paris, brest]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);
        viewModel.SelectedNavigationItem = viewModel.NavigationItems.Single(i => i.Kind == NavigationKind.LocationsMap);

        Assert.True(viewModel.IsShowingLocationsMap);
        Assert.False(viewModel.IsViewingSingleLocation);

        var parisCluster = Assert.Single(viewModel.LocationGroups, g => g.AssetUuids.Contains(paris.Uuid));
        viewModel.SelectLocationGroup(parisCluster);

        Assert.False(viewModel.IsShowingLocationsMap);
        Assert.True(viewModel.IsViewingSingleLocation);
        Assert.Equal(["IMG_PARIS.jpg"], viewModel.DisplayedAssets.Select(a => a.FileName));

        viewModel.ReturnToLocationsCommand.Execute(null);
        Assert.True(viewModel.IsShowingLocationsMap);
        Assert.False(viewModel.IsViewingSingleLocation);
    }

    [Fact]
    public void IsViewingSingleLocation_ClearsWhenAnyOtherNavigationItemIsSelected()
    {
        var paris = new AssetSpec("10000000-0000-0000-0000-000000000001", "IMG_PARIS.jpg", "2023/07", DateTimeOffset.UtcNow, Location: (48.8566, 2.3522));

        TestLibraryBuilder.Build(_libraryPath, assets: [paris]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);

        // Navigate to "Lieux" first — it's already the default-selected nav item otherwise ("Tous"),
        // and re-selecting the same item wouldn't actually change it/raise the property-changed
        // notification below.
        viewModel.SelectedNavigationItem = viewModel.NavigationItems.Single(i => i.Kind == NavigationKind.LocationsMap);

        var cluster = Assert.Single(viewModel.LocationGroups);
        viewModel.SelectLocationGroup(cluster);
        Assert.True(viewModel.IsViewingSingleLocation);

        viewModel.SelectedNavigationItem = viewModel.NavigationItems.Single(i => i.Kind == NavigationKind.All);
        Assert.False(viewModel.IsViewingSingleLocation);
    }
}

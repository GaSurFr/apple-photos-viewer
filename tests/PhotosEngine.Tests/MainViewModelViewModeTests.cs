using App.ViewModels;

namespace PhotosEngine.Tests;

/// <summary>
/// Covers the pure, testable half of the 3 grid view modes (see GridViewMode.cs and MainViewModel's
/// RebuildYearGroups/RebuildMonthGroupShells/RefreshVisibleMonthGroups): grouping by year/month,
/// correct counts, interaction with the existing media-type filter, and the year drill-down/breadcrumb
/// round trip. Rendering/layout (does a year tile actually look right on screen) is out of scope here —
/// see tools/HeadlessPreview for that.
/// </summary>
public class MainViewModelViewModeTests : IDisposable
{
    private readonly string _libraryPath = Path.Combine(Path.GetTempPath(), $"ViewModeTests_{Guid.NewGuid():N}.photoslibrary");

    // Spans 3 distinct months across 2 distinct years: 2023-06 (3 assets, one a video, one a
    // favorite), 2023-07 (1 asset), 2024-01 (1 asset) — enough to exercise grouping, ordering and the
    // media-type filter together without needing a huge fixture.
    public MainViewModelViewModeTests()
    {
        TestLibraryBuilder.Build(_libraryPath,
        [
            new TestLibraryBuilder.AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.jpg", "2023/06", new DateTimeOffset(2023, 6, 1, 9, 0, 0, TimeSpan.Zero)),
            new TestLibraryBuilder.AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_0002.jpg", "2023/06", new DateTimeOffset(2023, 6, 15, 9, 0, 0, TimeSpan.Zero), Favorite: true),
            new TestLibraryBuilder.AssetSpec("33333333-0000-0000-0000-000000000003", "MOV_0003.mov", "2023/06", new DateTimeOffset(2023, 6, 20, 9, 0, 0, TimeSpan.Zero), Kind: PhotoKind.Video),
            new TestLibraryBuilder.AssetSpec("44444444-0000-0000-0000-000000000004", "IMG_0004.jpg", "2023/07", new DateTimeOffset(2023, 7, 1, 9, 0, 0, TimeSpan.Zero)),
            new TestLibraryBuilder.AssetSpec("55555555-0000-0000-0000-000000000005", "IMG_0005.jpg", "2024/01", new DateTimeOffset(2024, 1, 1, 9, 0, 0, TimeSpan.Zero)),
        ]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_libraryPath))
        {
            Directory.Delete(_libraryPath, recursive: true);
        }
    }

    private MainViewModel LoadViewModel()
    {
        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);
        return viewModel;
    }

    [Fact]
    public void DefaultViewMode_IsAllPhotos_UnchangedFlatGrid()
    {
        var viewModel = LoadViewModel();

        Assert.Equal(GridViewMode.AllPhotos, viewModel.SelectedViewMode);
        Assert.Equal(5, viewModel.Thumbnails.Count);
    }

    [Fact]
    public void SelectingAnneeNavItem_SwitchesToYearsMode_OverTheSameScopeAsTous()
    {
        // Real user request: the old on-screen "Toutes les photos/Mois/Années" toggle buttons were
        // removed — "Année" in the nav list is now the only way to reach the Years grid as a top-level
        // mode (Mois stays reachable only by drilling into one of its years, unchanged).
        var viewModel = LoadViewModel();

        viewModel.SelectedNavigationItem = viewModel.NavigationItems.Single(i => i.Kind == NavigationKind.YearsGrid);

        Assert.Equal(GridViewMode.Years, viewModel.SelectedViewMode);
        Assert.Equal(5, viewModel.DisplayedAssets.Count); // same scope as "Tous" — every asset

        viewModel.SelectedNavigationItem = viewModel.NavigationItems.Single(i => i.Kind == NavigationKind.All);
        Assert.Equal(GridViewMode.AllPhotos, viewModel.SelectedViewMode);
    }

    [Fact]
    public void YearGroups_OneTilePerDistinctYear_NewestFirst_WithCorrectCounts()
    {
        var viewModel = LoadViewModel();

        Assert.Equal(2, viewModel.YearGroups.Count);
        Assert.Equal(2024, viewModel.YearGroups[0].Year);
        Assert.Equal(1, viewModel.YearGroups[0].Count);
        Assert.Equal(2023, viewModel.YearGroups[1].Year);
        Assert.Equal(4, viewModel.YearGroups[1].Count);
    }

    [Fact]
    public void YearGroups_CoverIsAFavorite_EvenWhenANewerNonFavoriteExists()
    {
        var viewModel = LoadViewModel();

        // 2023's most recent asset overall is 2023/07/01 (IMG_0004.jpg, not a favorite) — but the
        // user's own explicit request prefers a favorite as the cover regardless of recency, so 2023's
        // only favorite (IMG_0002.jpg, June 15) wins instead.
        var year2023 = viewModel.YearGroups.Single(g => g.Year == 2023);
        Assert.Equal("IMG_0002.jpg", viewModel.DisplayedAssets.First(a => a.Uuid == year2023.Cover.Uuid).FileName);
    }

    [Fact]
    public void YearGroups_CoverFallsBackToTheMostRecentPhoto_WhenTheYearHasNoFavorite()
    {
        var viewModel = LoadViewModel();

        // 2024 has a single asset and no favorite at all — falls back to the year's most recent photo.
        var year2024 = viewModel.YearGroups.Single(g => g.Year == 2024);
        Assert.Equal("IMG_0005.jpg", viewModel.DisplayedAssets.First(a => a.Uuid == year2024.Cover.Uuid).FileName);
    }

    [Fact]
    public void YearGroups_CoverIsOneOfTheFavorites_WhenAYearHasSeveral()
    {
        // Real user request: a random favorite each time, not always the same one — so this only
        // checks membership (not a specific favorite), unlike the single-favorite tests above/below.
        var libraryPath = Path.Combine(Path.GetTempPath(), $"ViewModeTests_SeveralFavorites_{Guid.NewGuid():N}.photoslibrary");
        try
        {
            TestLibraryBuilder.Build(libraryPath,
            [
                new TestLibraryBuilder.AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_OLD_FAV.jpg", "2023/01", new DateTimeOffset(2023, 1, 1, 9, 0, 0, TimeSpan.Zero), Favorite: true),
                new TestLibraryBuilder.AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_NEW_FAV.jpg", "2023/11", new DateTimeOffset(2023, 11, 1, 9, 0, 0, TimeSpan.Zero), Favorite: true),
            ]);

            var viewModel = new MainViewModel();
            viewModel.LoadLibrary(libraryPath);

            var year2023 = viewModel.YearGroups.Single(g => g.Year == 2023);
            var coverFileName = viewModel.DisplayedAssets.First(a => a.Uuid == year2023.Cover.Uuid).FileName;
            Assert.Contains(coverFileName, new[] { "IMG_OLD_FAV.jpg", "IMG_NEW_FAV.jpg" });
        }
        finally
        {
            if (Directory.Exists(libraryPath))
            {
                Directory.Delete(libraryPath, recursive: true);
            }
        }
    }

    [Fact]
    public void YearTile_FocusBorder_IsCleared_WhenLeavingYearsModeAndComingBack_WithNoScopeChangeBetween()
    {
        // Real user report: after switching away and back ("je change de filtre ou en souvenir... je
        // retrouve ma sélection + toujours sélectionné la photo d'avant"), an old tile kept its blue
        // focus border alongside the newly-focused one. YearGroups isn't rebuilt by a plain view-mode
        // switch (only ApplyFilter rebuilds it) — its tiles are the same persistent instances the whole
        // time — so clearing the old focus purely by re-using a numeric index into whatever
        // CurrentFocusItems happens to be right now (the bug: ResetFocusForCurrentMode used to set the
        // index to -1 first, skipping the clear entirely) left this exact tile's flag stuck forever.
        var viewModel = LoadViewModel();
        viewModel.SelectedViewMode = GridViewMode.Years;

        viewModel.MoveFocusRight(); // -> YearGroups[1]
        Assert.True(viewModel.YearGroups[1].IsFocused);

        viewModel.SelectedViewMode = GridViewMode.AllPhotos;
        viewModel.SelectedViewMode = GridViewMode.Years; // resets focus back to YearGroups[0]

        Assert.True(viewModel.YearGroups[0].IsFocused);
        Assert.False(viewModel.YearGroups[1].IsFocused);
    }

    [Fact]
    public void JumpFocus_InMonthsMode_JumpsToTheFirstThumbnailOfTheAdjacentMonth()
    {
        // Real user request: LB/RB (JumpFocusBackward/Forward) should move a whole month at a time in
        // Mois, faster than stepping one row at a time with the stick. Months here, newest first: 2024/01
        // (1 asset), 2023/07 (1 asset), 2023/06 (3 assets) — enough to jump across more than one boundary.
        var viewModel = LoadViewModel();
        viewModel.SelectedViewMode = GridViewMode.Months;

        Assert.True(viewModel.MonthGroups[0].Thumbnails[0].IsFocused); // starts on 2024/01's only thumbnail

        viewModel.JumpFocusForward();
        Assert.True(viewModel.MonthGroups[1].Thumbnails[0].IsFocused); // 2023/07's only thumbnail

        viewModel.JumpFocusForward();
        Assert.True(viewModel.MonthGroups[2].Thumbnails[0].IsFocused); // 2023/06's first thumbnail

        viewModel.JumpFocusBackward();
        Assert.True(viewModel.MonthGroups[1].Thumbnails[0].IsFocused);
    }

    [Fact]
    public void CurrentMonthBannerText_StartsSetToTheFirstVisibleMonth_BeforeAnyScrolling()
    {
        // Real user request: a sticky reminder of which month/year you're looking at, correct even
        // before the user has scrolled at all — MainWindow's OnGridScrollChanged keeps it in sync with
        // the real scroll position from then on (not exercised here: no real layout in this test).
        var viewModel = LoadViewModel();
        viewModel.SelectedViewMode = GridViewMode.Months;

        Assert.Equal(viewModel.MonthGroups[0].Header, viewModel.CurrentMonthBannerText);

        viewModel.DrillIntoYearCommand.Execute(2023);
        Assert.Equal(viewModel.MonthGroups[0].Header, viewModel.CurrentMonthBannerText);
    }

    [Fact]
    public void MonthGroups_OneSectionPerDistinctMonth_NewestFirst_WithCorrectTotals()
    {
        var viewModel = LoadViewModel();
        viewModel.SetViewModeCommand.Execute(GridViewMode.Months);

        Assert.Equal(3, viewModel.MonthGroups.Count);
        Assert.Equal((2024, 1), (viewModel.MonthGroups[0].Year, viewModel.MonthGroups[0].Month));
        Assert.Equal(1, viewModel.MonthGroups[0].Count);
        Assert.Equal((2023, 7), (viewModel.MonthGroups[1].Year, viewModel.MonthGroups[1].Month));
        Assert.Equal((2023, 6), (viewModel.MonthGroups[2].Year, viewModel.MonthGroups[2].Month));
        Assert.Equal(3, viewModel.MonthGroups[2].Count);
    }

    [Fact]
    public void MonthGroups_HeaderIsLocalized()
    {
        var viewModel = LoadViewModel();
        viewModel.SetViewModeCommand.Execute(GridViewMode.Months);

        var january = viewModel.MonthGroups.Single(g => g is { Year: 2024, Month: 1 });

        // Culture-independent: whichever language, the year must appear and the header must not be
        // the raw, un-capitalized CultureInfo month name (fr-FR's own "janvier" is lowercase).
        Assert.Contains("2024", january.Header);
        Assert.False(char.IsLower(january.Header[0]));
    }

    [Fact]
    public void MonthGroups_ThumbnailsAreRealizedAsLoadMoreProgresses_AndShareTheSameInstanceAsTheFlatGrid()
    {
        var viewModel = LoadViewModel();
        viewModel.SetViewModeCommand.Execute(GridViewMode.Months);

        var juneGroup = viewModel.MonthGroups.Single(g => g is { Year: 2023, Month: 6 });
        Assert.Equal(3, juneGroup.Count);
        Assert.Equal(3, juneGroup.Thumbnails.Count); // the whole (small) fixture fits in one page

        var flatThumbnail = viewModel.Thumbnails.Single(t => t.Uuid == "11111111-0000-0000-0000-000000000001");
        var groupedThumbnail = juneGroup.Thumbnails.Single(t => t.Uuid == "11111111-0000-0000-0000-000000000001");
        Assert.Same(flatThumbnail, groupedThumbnail);
    }

    [Fact]
    public void SelectedMediaTypeFilter_RecomputesYearAndMonthGroups_Consistently()
    {
        var viewModel = LoadViewModel();
        viewModel.SetViewModeCommand.Execute(GridViewMode.Months);

        viewModel.SelectedMediaTypeFilter = MediaTypeFilter.Videos;

        Assert.Single(viewModel.YearGroups);
        Assert.Equal(2023, viewModel.YearGroups[0].Year);
        Assert.Equal(1, viewModel.YearGroups[0].Count);

        Assert.Single(viewModel.MonthGroups);
        Assert.Equal(1, viewModel.MonthGroups[0].Count);
        Assert.Equal("MOV_0003.mov", viewModel.DisplayedAssets.Single().FileName);
    }

    [Fact]
    public void DrillIntoYear_SwitchesToMonths_FilteredToThatYear_AndSetsTheBreadcrumb()
    {
        var viewModel = LoadViewModel();

        viewModel.DrillIntoYearCommand.Execute(2023);

        Assert.Equal(GridViewMode.Months, viewModel.SelectedViewMode);
        Assert.Equal(2023, viewModel.SelectedYearFilter);
        Assert.Equal(2, viewModel.MonthGroups.Count);
        Assert.All(viewModel.MonthGroups, g => Assert.Equal(2023, g.Year));

        // Real user request: within a drilled-into year, calendar order (January first) rather than the
        // newest-first convention used everywhere else — June before July here, not July before June.
        Assert.Equal([6, 7], viewModel.MonthGroups.Select(g => g.Month));
    }

    [Fact]
    public void ChangingMediaTypeFilter_WhileDrilledIntoAnOlderYear_KeepsItsThumbnailsRealized()
    {
        // Real user report: drilled into an older year (e.g. via Years -> a year tile), then switching
        // the Tout/Photos/Vidéos/Favoris filter showed the right month headers/counts again but most
        // months empty — ApplyFilter's RebuildMonthGroupShells always starts every bucket empty, and
        // LoadMore's cursor is global/newest-first over the NEW filtered set, which for an older year
        // doesn't reach back there on its own either. Same root cause the year-drill-down fix already
        // covered, for a different trigger.
        var libraryPath = Path.Combine(Path.GetTempPath(), $"ViewModeTests_FilterWhileDrilled_{Guid.NewGuid():N}.photoslibrary");
        try
        {
            var assets = new List<TestLibraryBuilder.AssetSpec>();
            for (var i = 0; i < 310; i++)
            {
                assets.Add(new TestLibraryBuilder.AssetSpec(
                    $"recent{i:D4}0000-0000-0000-0000-000000000000", $"RECENT_{i:D4}.jpg", "2024/06",
                    new DateTimeOffset(2024, 6, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(i)));
            }

            var oldVideo = new TestLibraryBuilder.AssetSpec(
                "oldvideo0-0000-0000-0000-000000000000", "OLD_VIDEO.mov", "2020/03",
                new DateTimeOffset(2020, 3, 1, 0, 0, 0, TimeSpan.Zero), Kind: PhotoKind.Video);
            var oldPhoto1 = new TestLibraryBuilder.AssetSpec(
                "oldphoto1-0000-0000-0000-000000000000", "OLD_PHOTO_1.jpg", "2020/03",
                new DateTimeOffset(2020, 3, 1, 0, 1, 0, TimeSpan.Zero));
            var oldPhoto2 = new TestLibraryBuilder.AssetSpec(
                "oldphoto2-0000-0000-0000-000000000000", "OLD_PHOTO_2.jpg", "2020/03",
                new DateTimeOffset(2020, 3, 1, 0, 2, 0, TimeSpan.Zero));
            assets.Add(oldVideo);
            assets.Add(oldPhoto1);
            assets.Add(oldPhoto2);

            TestLibraryBuilder.Build(libraryPath, assets);

            var viewModel = new MainViewModel();
            viewModel.LoadLibrary(libraryPath);
            viewModel.DrillIntoYearCommand.Execute(2020);

            viewModel.SelectedMediaTypeFilter = MediaTypeFilter.Videos;
            var videoGroup = viewModel.MonthGroups.Single(g => g is { Year: 2020, Month: 3 });
            Assert.Equal(1, videoGroup.Count);
            Assert.Equal(1, videoGroup.Thumbnails.Count);

            viewModel.SelectedMediaTypeFilter = MediaTypeFilter.Photos;
            var photoGroup = viewModel.MonthGroups.Single(g => g is { Year: 2020, Month: 3 });
            Assert.Equal(2, photoGroup.Count);
            Assert.Equal(2, photoGroup.Thumbnails.Count);
        }
        finally
        {
            if (Directory.Exists(libraryPath))
            {
                Directory.Delete(libraryPath, recursive: true);
            }
        }
    }

    [Fact]
    public void DrillIntoYear_RealizesThatYearsThumbnails_EvenWhenLoadMoresGlobalCursorHasntReachedThemYet()
    {
        // Real user report: drilling straight into an older year showed the right month headers and
        // counts but "0 photos de chargé" — LoadMore's global, newest-first cursor (PageSize = 300)
        // hadn't gotten anywhere near that year yet. Needs its own library: the other tests' 5-asset
        // fixture always fits in a single page, so it could never have caught this.
        var libraryPath = Path.Combine(Path.GetTempPath(), $"ViewModeTests_OldYear_{Guid.NewGuid():N}.photoslibrary");
        try
        {
            var assets = new List<TestLibraryBuilder.AssetSpec>();
            for (var i = 0; i < 310; i++)
            {
                assets.Add(new TestLibraryBuilder.AssetSpec(
                    $"recent{i:D4}0000-0000-0000-0000-000000000000", $"RECENT_{i:D4}.jpg", "2024/06",
                    new DateTimeOffset(2024, 6, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(i)));
            }

            for (var i = 0; i < 3; i++)
            {
                assets.Add(new TestLibraryBuilder.AssetSpec(
                    $"old0000{i:D4}-0000-0000-0000-000000000000", $"OLD_{i:D4}.jpg", "2020/03",
                    new DateTimeOffset(2020, 3, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(i)));
            }

            TestLibraryBuilder.Build(libraryPath, assets);

            var viewModel = new MainViewModel();
            viewModel.LoadLibrary(libraryPath);

            // Sanity check this fixture actually exercises the gap: the first automatic LoadMore() page
            // (triggered by ApplyFilter on load) covers only the 300 most recent (all 2024) assets.
            Assert.True(viewModel.HasMoreToLoad);
            Assert.DoesNotContain(viewModel.Thumbnails, t => t.Uuid.StartsWith("old", StringComparison.Ordinal));

            viewModel.DrillIntoYearCommand.Execute(2020);

            var oldGroup = viewModel.MonthGroups.Single(g => g is { Year: 2020, Month: 3 });
            Assert.Equal(3, oldGroup.Count);
            Assert.Equal(3, oldGroup.Thumbnails.Count);
        }
        finally
        {
            if (Directory.Exists(libraryPath))
            {
                Directory.Delete(libraryPath, recursive: true);
            }
        }
    }

    [Fact]
    public void ReturnToYears_ClearsTheYearFilter_AndSwitchesBackToYears()
    {
        var viewModel = LoadViewModel();
        viewModel.DrillIntoYearCommand.Execute(2023);

        viewModel.ReturnToYearsCommand.Execute(null);

        Assert.Equal(GridViewMode.Years, viewModel.SelectedViewMode);
        Assert.Null(viewModel.SelectedYearFilter);
    }

    [Fact]
    public void SetViewMode_ToMonths_Directly_ClearsAnyPriorYearFilter()
    {
        var viewModel = LoadViewModel();
        viewModel.DrillIntoYearCommand.Execute(2023);

        viewModel.SetViewModeCommand.Execute(GridViewMode.Months);

        Assert.Null(viewModel.SelectedYearFilter);
        Assert.Equal(3, viewModel.MonthGroups.Count); // every month again, not just 2023's
    }

    [Fact]
    public void GamepadFocus_InYearsMode_MovesAcrossYearTiles_AndConfirmDrillsIntoThatYear()
    {
        var viewModel = LoadViewModel();
        viewModel.SetViewModeCommand.Execute(GridViewMode.Years);

        Assert.True(viewModel.YearGroups[0].IsFocused);

        viewModel.MoveFocusRight();
        Assert.True(viewModel.YearGroups[1].IsFocused);
        Assert.False(viewModel.YearGroups[0].IsFocused);

        viewModel.ActivateFocusedItem();

        Assert.Equal(GridViewMode.Months, viewModel.SelectedViewMode);
        Assert.Equal(2023, viewModel.SelectedYearFilter);
    }

    [Fact]
    public void GamepadFocus_InMonthsMode_MovesAcrossTheFlattenedSequence_AndConfirmOpensTheRightAsset()
    {
        var viewModel = LoadViewModel();
        viewModel.SetViewModeCommand.Execute(GridViewMode.Months);

        // Newest-first: 2024/01 (1 item) then 2023/07 (1 item) then 2023/06 (3 items) — so index 2 is
        // the first (most recent) photo of June 2023.
        viewModel.MoveFocusRight();
        viewModel.MoveFocusRight();

        int? raisedIndex = null;
        viewModel.ActivateFocusedThumbnailRequested += i => raisedIndex = i;
        viewModel.ActivateFocusedItem();

        Assert.NotNull(raisedIndex);
        Assert.Equal("MOV_0003.mov", viewModel.DisplayedAssets[raisedIndex!.Value].FileName);
    }

    [Fact]
    public void ChangingViewMode_ResetsGridFocus_ToTheFirstItemOfTheNewMode()
    {
        var viewModel = LoadViewModel();
        viewModel.MoveFocusRight();
        viewModel.MoveFocusRight(); // focus now on Thumbnails[2]

        viewModel.SetViewModeCommand.Execute(GridViewMode.Years);

        Assert.True(viewModel.YearGroups[0].IsFocused);
        Assert.All(viewModel.YearGroups.Skip(1), g => Assert.False(g.IsFocused));
    }
}

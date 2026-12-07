using App.ViewModels;
using static PhotosEngine.Tests.TestLibraryBuilder;

namespace PhotosEngine.Tests;

/// <summary>
/// Covers BuildNavigationItems' "vacation folder" detection, which populates
/// <see cref="MainViewModel.VacationYearGroups"/> — the user's own convention, changed on 2026-11-14 to
/// this simpler shape (see git history for the earlier, more nested one): a year folder ("2019",
/// "2020"...) directly contains one album per vacation/trip, named after it — no vacation sub-folder, no
/// "Toutes (&lt;nom&gt;)" album, just the vacation's own album right there. A year folder may still carry
/// a couple of unreadable smart albums alongside the real ones (named after the year itself, or
/// "Favorites"/"Favoris (year)"), excluded by name since nothing in the schema distinguishes a smart
/// album from a regular one. Per the user's own later request, <see cref="MainViewModel.NavigationItems"/>
/// itself never shows any of this — it stays exactly 5 fixed entries ("Tous", "Années", "Au hasard",
/// "Souvenirs", "Lieux") regardless of the library's actual album/folder structure; only
/// <see cref="MainViewModel.VacationYearGroups"/> (the "Souvenirs" card grid, one section per year)
/// reflects it, one card per vacation, titled by its own name (the year is that section's header).
/// </summary>
public class MainViewModelVacationFolderTests : IDisposable
{
    private readonly string _libraryPath = Path.Combine(Path.GetTempPath(), $"VacationFolderTests_{Guid.NewGuid():N}.photoslibrary");

    public void Dispose()
    {
        if (Directory.Exists(_libraryPath))
        {
            Directory.Delete(_libraryPath, recursive: true);
        }
    }

    [Fact]
    public void VacationAlbums_BecomeOneCardEach_GroupedByYear_SortedNewestYearFirst()
    {
        var photo2019 = new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_2019.jpg", "2019/07", DateTimeOffset.UtcNow);
        var photo2021 = new AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_2021.jpg", "2021/08", DateTimeOffset.UtcNow);

        TestLibraryBuilder.Build(_libraryPath,
            assets: [photo2019, photo2021],
            albums:
            [
                new AlbumSpec("YEAR-2019", "2019", [], IsFolder: true),
                new AlbumSpec("SMART-2019", "2019", [photo2019.Uuid], ParentUuid: "YEAR-2019"), // unreadable smart album, same name as its year folder
                new AlbumSpec("FAVS-2019", "Favorites (2019)", [], ParentUuid: "YEAR-2019"),
                new AlbumSpec("BRETAGNE", "Bretagne", [photo2019.Uuid], ParentUuid: "YEAR-2019"),

                new AlbumSpec("YEAR-2021", "2021", [], IsFolder: true),
                new AlbumSpec("ITALIE", "Italie", [photo2021.Uuid], ParentUuid: "YEAR-2021"),
            ]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);

        // Nothing of the underlying album/folder structure leaks into the nav list itself — exactly
        // the 4 fixed entries, whatever the library looks like.
        Assert.Equal(["Tous", "Années", "Au hasard", "Souvenirs", "Lieux"], viewModel.NavigationItems.Select(i => i.Title));

        // One year-section each, newest year first.
        Assert.Equal([2021, 2019], viewModel.VacationYearGroups.Select(g => g.Year));

        // Real user request: a sticky reminder of which year section you're looking at, correct even
        // before any scrolling — MainWindow's OnVacationsScrollChanged keeps it in sync from then on.
        Assert.Equal("2021", viewModel.CurrentVacationYearBannerText);

        var year2021 = Assert.Single(viewModel.VacationYearGroups, g => g.Year == 2021);
        var italie = Assert.Single(year2021.Vacations, v => v.Title == "Italie");
        Assert.Equal("ITALIE", italie.AlbumUuid);

        var year2019 = Assert.Single(viewModel.VacationYearGroups, g => g.Year == 2019);
        var bretagne = Assert.Single(year2019.Vacations, v => v.Title == "Bretagne");
        Assert.Equal("BRETAGNE", bretagne.AlbumUuid);

        // The year's own unreadable smart albums ("2019", "Favorites (2019)") never became cards.
        Assert.DoesNotContain(year2019.Vacations, v => v.Title is "2019" or "Favorites (2019)");

        // Selecting the card shows that vacation's own album.
        viewModel.SelectVacation(italie);
        Assert.Equal(["IMG_2021.jpg"], viewModel.DisplayedAssets.Select(a => a.FileName));
    }

    [Fact]
    public void AlbumUnderANonYearFolder_NeverBecomesAVacationCard()
    {
        var photo = new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.jpg", "2019/07", DateTimeOffset.UtcNow);

        TestLibraryBuilder.Build(_libraryPath,
            assets: [photo],
            albums:
            [
                new AlbumSpec("OTHER-FOLDER", "Divers", [], IsFolder: true),
                new AlbumSpec("OTHER-ALBUM", "Photos diverses", [photo.Uuid], ParentUuid: "OTHER-FOLDER"),
            ]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);

        Assert.Empty(viewModel.VacationYearGroups);
        Assert.Equal(["Tous", "Années", "Au hasard", "Souvenirs", "Lieux"], viewModel.NavigationItems.Select(i => i.Title));
    }

    [Fact]
    public void VacationCard_Cover_IsThePinnedKeyPhoto_WhenOneIsSetAndStillInTheAlbum()
    {
        // Real user request: Apple Photos lets you manually pin a cover photo per album
        // (ZGENERICALBUM.ZKEYASSET) — that one wins over the favorite/oldest fallback.
        var pinned = new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_PINNED.jpg", "2019/07", new DateTimeOffset(2019, 7, 1, 10, 0, 0, TimeSpan.Zero));
        var favorite = new AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_FAV.jpg", "2019/07", new DateTimeOffset(2019, 7, 2, 10, 0, 0, TimeSpan.Zero), Favorite: true);

        TestLibraryBuilder.Build(_libraryPath,
            assets: [pinned, favorite],
            albums:
            [
                new AlbumSpec("YEAR-2019", "2019", [], IsFolder: true),
                new AlbumSpec("BRETAGNE", "Bretagne", [pinned.Uuid, favorite.Uuid], ParentUuid: "YEAR-2019", KeyAssetUuid: pinned.Uuid),
            ]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);

        var bretagne = Assert.Single(Assert.Single(viewModel.VacationYearGroups).Vacations);
        Assert.Equal(pinned.Uuid, bretagne.Cover?.Uuid);
    }

    [Fact]
    public void VacationCard_Cover_FallsBackToFavorite_WhenThePinnedPhotoIsNoLongerInTheAlbum()
    {
        // The album's ZKEYASSET can point at a photo that's since been removed from it — only use the
        // pin if it's still actually one of this album's own assets.
        var removedPin = new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_REMOVED.jpg", "2019/07", new DateTimeOffset(2019, 7, 1, 10, 0, 0, TimeSpan.Zero));
        var favorite = new AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_FAV.jpg", "2019/07", new DateTimeOffset(2019, 7, 2, 10, 0, 0, TimeSpan.Zero), Favorite: true);

        TestLibraryBuilder.Build(_libraryPath,
            assets: [removedPin, favorite],
            albums:
            [
                new AlbumSpec("YEAR-2019", "2019", [], IsFolder: true),
                // KeyAssetUuid references removedPin, but it's not in MemberUuids — not in this album.
                new AlbumSpec("BRETAGNE", "Bretagne", [favorite.Uuid], ParentUuid: "YEAR-2019", KeyAssetUuid: removedPin.Uuid),
            ]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);

        var bretagne = Assert.Single(Assert.Single(viewModel.VacationYearGroups).Vacations);
        Assert.Equal(favorite.Uuid, bretagne.Cover?.Uuid);
    }

    [Fact]
    public void VacationCard_Cover_IsAFavoritePhoto_OrElseTheOldestOne()
    {
        var oldestPhoto = new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.jpg", "2019/07", new DateTimeOffset(2019, 7, 1, 10, 0, 0, TimeSpan.Zero));
        var favoritePhoto = new AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_0002.jpg", "2019/07", new DateTimeOffset(2019, 7, 2, 10, 0, 0, TimeSpan.Zero), Favorite: true);

        TestLibraryBuilder.Build(_libraryPath,
            assets: [oldestPhoto, favoritePhoto],
            albums:
            [
                new AlbumSpec("YEAR-2019", "2019", [], IsFolder: true),
                new AlbumSpec("BRETAGNE", "Bretagne", [oldestPhoto.Uuid, favoritePhoto.Uuid], ParentUuid: "YEAR-2019"),
            ]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);

        var bretagne = Assert.Single(Assert.Single(viewModel.VacationYearGroups).Vacations);
        Assert.Equal(favoritePhoto.Uuid, bretagne.Cover?.Uuid);
    }

    [Fact]
    public void VacationCard_Cover_IsTheOldestPhoto_WhenNoneAreFavorite()
    {
        var oldestPhoto = new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.jpg", "2019/07", new DateTimeOffset(2019, 7, 1, 10, 0, 0, TimeSpan.Zero));
        var newestPhoto = new AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_0002.jpg", "2019/07", new DateTimeOffset(2019, 7, 2, 10, 0, 0, TimeSpan.Zero));

        TestLibraryBuilder.Build(_libraryPath,
            assets: [oldestPhoto, newestPhoto],
            albums:
            [
                new AlbumSpec("YEAR-2019", "2019", [], IsFolder: true),
                new AlbumSpec("BRETAGNE", "Bretagne", [oldestPhoto.Uuid, newestPhoto.Uuid], ParentUuid: "YEAR-2019"),
            ]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);

        var bretagne = Assert.Single(Assert.Single(viewModel.VacationYearGroups).Vacations);
        Assert.Equal(oldestPhoto.Uuid, bretagne.Cover?.Uuid);
    }

    [Fact]
    public void HideVacationPhotosFromAll_WhenOn_RemovesVacationPhotosFromTous_ButNotFromSouvenirs()
    {
        var vacationPhoto = new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_VAC.jpg", "2019/07", new DateTimeOffset(2019, 7, 1, 10, 0, 0, TimeSpan.Zero));
        var otherPhoto = new AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_OTHER.jpg", "2020/01", new DateTimeOffset(2020, 1, 1, 10, 0, 0, TimeSpan.Zero));

        TestLibraryBuilder.Build(_libraryPath,
            assets: [vacationPhoto, otherPhoto],
            albums:
            [
                new AlbumSpec("YEAR-2019", "2019", [], IsFolder: true),
                new AlbumSpec("BRETAGNE", "Bretagne", [vacationPhoto.Uuid], ParentUuid: "YEAR-2019"),
            ]);

        var viewModel = new MainViewModel();
        try
        {
            viewModel.LoadLibrary(_libraryPath);
            viewModel.HideVacationPhotosFromAll = false; // off regardless of whatever a previous test persisted

            Assert.Contains(viewModel.DisplayedAssets, a => a.FileName == "IMG_VAC.jpg");
            Assert.Contains(viewModel.DisplayedAssets, a => a.FileName == "IMG_OTHER.jpg");

            viewModel.HideVacationPhotosFromAll = true;

            Assert.DoesNotContain(viewModel.DisplayedAssets, a => a.FileName == "IMG_VAC.jpg");
            Assert.Contains(viewModel.DisplayedAssets, a => a.FileName == "IMG_OTHER.jpg");

            // Still reachable via "Souvenirs" — only hidden from "Tous".
            var bretagne = Assert.Single(Assert.Single(viewModel.VacationYearGroups).Vacations);
            viewModel.SelectVacation(bretagne);
            Assert.Equal(["IMG_VAC.jpg"], viewModel.DisplayedAssets.Select(a => a.FileName));
        }
        finally
        {
            viewModel.HideVacationPhotosFromAll = false; // don't leak this persisted setting into other tests
        }
    }

    [Fact]
    public void MoveFocusDown_InSouvenirs_UsesEachYearSectionsOwnRowBoundaries_NotAFlatColumnJump()
    {
        // Real user report: with a short year section (fewer cards than the column count), moving the
        // gamepad focus down skipped a whole row — because each year section wraps independently (its
        // own WrapPanel, always starting a fresh row — see MainWindow.axaml), so a flat "index +
        // columns" jump (correct when the whole sequence really is one rectangular grid, as in every
        // other mode) walks into the wrong card once a section's count isn't a multiple of the column
        // count. 2020 has 2 albums (a full row of 2), 2019 has just 1 (its own, shorter row), 2018 has 2
        // again — reproduces exactly that shape.
        var p2020A = new AssetSpec("10000000-0000-0000-0000-000000000001", "IMG_2020A.jpg", "2020/07", DateTimeOffset.UtcNow);
        var p2020B = new AssetSpec("20000000-0000-0000-0000-000000000002", "IMG_2020B.jpg", "2020/08", DateTimeOffset.UtcNow);
        var p2019 = new AssetSpec("30000000-0000-0000-0000-000000000003", "IMG_2019.jpg", "2019/07", DateTimeOffset.UtcNow);
        var p2018A = new AssetSpec("40000000-0000-0000-0000-000000000004", "IMG_2018A.jpg", "2018/07", DateTimeOffset.UtcNow);
        var p2018B = new AssetSpec("50000000-0000-0000-0000-000000000005", "IMG_2018B.jpg", "2018/08", DateTimeOffset.UtcNow);

        TestLibraryBuilder.Build(_libraryPath,
            assets: [p2020A, p2020B, p2019, p2018A, p2018B],
            albums:
            [
                new AlbumSpec("YEAR-2020", "2020", [], IsFolder: true),
                new AlbumSpec("BETA", "Beta", [p2020A.Uuid], ParentUuid: "YEAR-2020"),
                new AlbumSpec("ALPHA", "Alpha", [p2020B.Uuid], ParentUuid: "YEAR-2020"),

                new AlbumSpec("YEAR-2019", "2019", [], IsFolder: true),
                new AlbumSpec("SOLO", "Solo", [p2019.Uuid], ParentUuid: "YEAR-2019"),

                new AlbumSpec("YEAR-2018", "2018", [], IsFolder: true),
                new AlbumSpec("DELTA", "Delta", [p2018A.Uuid], ParentUuid: "YEAR-2018"),
                new AlbumSpec("CHARLIE", "Charlie", [p2018B.Uuid], ParentUuid: "YEAR-2018"),
            ]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);
        viewModel.GridColumnsEstimate = 2;
        viewModel.SelectedNavigationItem = viewModel.NavigationItems.Single(i => i.Kind == NavigationKind.VacationsGrid);

        // Row 0 (2020): "Beta" (desc-sorted first), "Alpha". Row 1 (2019): "Solo" alone. Row 2 (2018): "Delta", "Charlie".
        var year2020 = viewModel.VacationYearGroups.Single(g => g.Year == 2020).Vacations;
        var year2019 = viewModel.VacationYearGroups.Single(g => g.Year == 2019).Vacations;
        var year2018 = viewModel.VacationYearGroups.Single(g => g.Year == 2018).Vacations;
        Assert.Equal(["Beta", "Alpha"], year2020.Select(v => v.Title));
        Assert.Equal(["Solo"], year2019.Select(v => v.Title));
        Assert.Equal(["Delta", "Charlie"], year2018.Select(v => v.Title));

        Assert.True(year2020[0].IsFocused); // starts on "Beta"

        viewModel.MoveFocusRight(); // -> "Alpha" (row 0, column 1)
        Assert.True(year2020[1].IsFocused);

        viewModel.MoveFocusDown(); // short row 1 has only column 0 — clamps there, doesn't skip past it
        Assert.True(year2019[0].IsFocused);

        viewModel.MoveFocusDown(); // back to a full row — column 0 again, not "Charlie"
        Assert.True(year2018[0].IsFocused);
        Assert.False(year2018[1].IsFocused);

        viewModel.MoveFocusUp(); // and back up the same way
        Assert.True(year2019[0].IsFocused);
    }

    [Fact]
    public void JumpFocus_InSouvenirs_MovesToTheFirstCardOfTheAdjacentYearSection()
    {
        // Real user request: LB/RB (JumpFocusBackward/Forward) should move a whole year section at a
        // time in Souvenirs, same idea as the Mois jump. Same fixture shape as the row-navigation test
        // above: 2020 (Beta, Alpha), 2019 (Solo alone), 2018 (Delta, Charlie).
        var p2020A = new AssetSpec("10000000-0000-0000-0000-000000000001", "IMG_2020A.jpg", "2020/07", DateTimeOffset.UtcNow);
        var p2020B = new AssetSpec("20000000-0000-0000-0000-000000000002", "IMG_2020B.jpg", "2020/08", DateTimeOffset.UtcNow);
        var p2019 = new AssetSpec("30000000-0000-0000-0000-000000000003", "IMG_2019.jpg", "2019/07", DateTimeOffset.UtcNow);
        var p2018A = new AssetSpec("40000000-0000-0000-0000-000000000004", "IMG_2018A.jpg", "2018/07", DateTimeOffset.UtcNow);
        var p2018B = new AssetSpec("50000000-0000-0000-0000-000000000005", "IMG_2018B.jpg", "2018/08", DateTimeOffset.UtcNow);

        TestLibraryBuilder.Build(_libraryPath,
            assets: [p2020A, p2020B, p2019, p2018A, p2018B],
            albums:
            [
                new AlbumSpec("YEAR-2020", "2020", [], IsFolder: true),
                new AlbumSpec("BETA", "Beta", [p2020A.Uuid], ParentUuid: "YEAR-2020"),
                new AlbumSpec("ALPHA", "Alpha", [p2020B.Uuid], ParentUuid: "YEAR-2020"),

                new AlbumSpec("YEAR-2019", "2019", [], IsFolder: true),
                new AlbumSpec("SOLO", "Solo", [p2019.Uuid], ParentUuid: "YEAR-2019"),

                new AlbumSpec("YEAR-2018", "2018", [], IsFolder: true),
                new AlbumSpec("DELTA", "Delta", [p2018A.Uuid], ParentUuid: "YEAR-2018"),
                new AlbumSpec("CHARLIE", "Charlie", [p2018B.Uuid], ParentUuid: "YEAR-2018"),
            ]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);
        viewModel.GridColumnsEstimate = 2;
        viewModel.SelectedNavigationItem = viewModel.NavigationItems.Single(i => i.Kind == NavigationKind.VacationsGrid);

        var year2020 = viewModel.VacationYearGroups.Single(g => g.Year == 2020).Vacations;
        var year2019 = viewModel.VacationYearGroups.Single(g => g.Year == 2019).Vacations;
        var year2018 = viewModel.VacationYearGroups.Single(g => g.Year == 2018).Vacations;

        Assert.True(year2020[0].IsFocused); // starts on "Beta"

        viewModel.JumpFocusForward();
        Assert.True(year2019[0].IsFocused); // "Solo" — 2019's only card

        viewModel.JumpFocusForward();
        Assert.True(year2018[0].IsFocused); // "Delta" — 2018's first card

        viewModel.JumpFocusBackward();
        Assert.True(year2019[0].IsFocused);
    }

    [Fact]
    public void SelectVacation_SetsAVacationTitleBreadcrumb_ClearedByReturningToSouvenirsOrAnyOtherScope()
    {
        var photo = new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_0001.jpg", "2019/07", DateTimeOffset.UtcNow);

        TestLibraryBuilder.Build(_libraryPath,
            assets: [photo],
            albums:
            [
                new AlbumSpec("YEAR-2019", "2019", [], IsFolder: true),
                new AlbumSpec("BRETAGNE", "Bretagne", [photo.Uuid], ParentUuid: "YEAR-2019"),
            ]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);
        viewModel.SelectedNavigationItem = viewModel.NavigationItems.Single(i => i.Kind == NavigationKind.VacationsGrid);

        Assert.Null(viewModel.SelectedVacationTitle);

        var bretagne = Assert.Single(Assert.Single(viewModel.VacationYearGroups).Vacations);
        viewModel.SelectVacation(bretagne);
        Assert.Equal("Bretagne", viewModel.SelectedVacationTitle);

        viewModel.ReturnToSouvenirsCommand.Execute(null);
        Assert.Null(viewModel.SelectedVacationTitle);
        Assert.True(viewModel.IsShowingVacationsGrid);

        viewModel.SelectVacation(bretagne);
        Assert.Equal("Bretagne", viewModel.SelectedVacationTitle);

        viewModel.SelectedNavigationItem = viewModel.NavigationItems.Single(i => i.Kind == NavigationKind.All);
        Assert.Null(viewModel.SelectedVacationTitle);
    }

    [Fact]
    public void SelectVacation_GoesStraightToTheFlatPhotoGrid_InChronologicalOrder()
    {
        // Real user request: no Années/Mois detour (straight to the photos, flat), and — unlike every
        // other scope in the app, which is newest-first — this one chronological (oldest first), since
        // reliving a trip reads more naturally "day 1 to the last day".
        var oldest = new AssetSpec("11111111-0000-0000-0000-000000000001", "IMG_DAY1.jpg", "2019/07", new DateTimeOffset(2019, 7, 1, 10, 0, 0, TimeSpan.Zero));
        var middle = new AssetSpec("22222222-0000-0000-0000-000000000002", "IMG_DAY2.jpg", "2019/07", new DateTimeOffset(2019, 7, 2, 10, 0, 0, TimeSpan.Zero));
        var newest = new AssetSpec("33333333-0000-0000-0000-000000000003", "IMG_DAY3.jpg", "2019/07", new DateTimeOffset(2019, 7, 3, 10, 0, 0, TimeSpan.Zero));

        TestLibraryBuilder.Build(_libraryPath,
            assets: [oldest, middle, newest],
            albums:
            [
                new AlbumSpec("YEAR-2019", "2019", [], IsFolder: true),
                new AlbumSpec("BRETAGNE", "Bretagne", [oldest.Uuid, middle.Uuid, newest.Uuid], ParentUuid: "YEAR-2019"),
            ]);

        var viewModel = new MainViewModel();
        viewModel.LoadLibrary(_libraryPath);
        viewModel.SelectedViewMode = GridViewMode.Years; // simulates having been in Années beforehand

        var bretagne = Assert.Single(Assert.Single(viewModel.VacationYearGroups).Vacations);
        viewModel.SelectVacation(bretagne);

        Assert.Equal(GridViewMode.AllPhotos, viewModel.SelectedViewMode);
        Assert.Equal(["IMG_DAY1.jpg", "IMG_DAY2.jpg", "IMG_DAY3.jpg"], viewModel.DisplayedAssets.Select(a => a.FileName));
    }
}

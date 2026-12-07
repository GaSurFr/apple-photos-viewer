using System.Globalization;

namespace App.Localization;

/// <summary>
/// UI text in English (default) and French (used when the system's UI culture is French).
/// PhotosEngine's own messages (errors, mostly) stay English-only — this project's internal
/// "engine language", independent of whatever the UI is localized into; see decisions memory
/// entry 2026-11-11 for the reasoning.
///
/// Chosen once per process from <see cref="CultureInfo.CurrentUICulture"/>: this app does not
/// support switching language without a restart.
/// </summary>
public static class Strings
{
    public static bool IsFrench(CultureInfo culture) => culture.TwoLetterISOLanguageName == "fr";

    private static readonly bool French = IsFrench(CultureInfo.CurrentUICulture);

    public static string All => French ? "Tous" : "All";
    public static string Favorites => French ? "Favoris" : "Favorites";
    public static string RandomFavoritesSlideshow => French ? "Au hasard" : "Random";
    public static string Vacations => French ? "Souvenirs" : "Memories";
    public static string Locations => French ? "Lieux" : "Places";
    public static string MediaTypeFilterAll => French ? "Tout" : "All";
    public static string MediaTypeFilterPhotos => French ? "Photos" : "Photos";
    public static string MediaTypeFilterVideos => French ? "Vidéos" : "Videos";

    // "Année" nav item's label (icon-only in the sidebar itself — see MainWindow.axaml — but still used
    // as its ToolTip and in BuildNavigationItems). See GridViewMode.cs/NavigationKind.YearsGrid.
    public static string ViewModeYears => French ? "Années" : "Years";
    public static string BackToYears => French ? "‹ Retour aux années" : "‹ Back to years";
    public static string BackToSouvenirs => French ? "‹ Retour aux souvenirs" : "‹ Back to memories";
    public static string BackToLocations => French ? "‹ Retour aux lieux" : "‹ Back to places";

    /// <summary>
    /// A Months-mode section header, e.g. "Août 2026"/"August 2026". Built from CultureInfo's own
    /// month names rather than hand-written tables (so it correctly follows the system's French
    /// variant), with the first letter forced to uppercase: fr-FR's own casing for "MMMM" is
    /// lowercase ("août"), unlike Apple Photos' own capitalized headers.
    /// </summary>
    public static string MonthYearHeader(int year, int month)
    {
        var culture = French ? CultureInfo.GetCultureInfo("fr-FR") : CultureInfo.InvariantCulture;
        var monthName = culture.DateTimeFormat.GetMonthName(month);
        var capitalized = monthName.Length > 0
            ? char.ToUpper(monthName[0], culture) + monthName[1..]
            : monthName;
        return $"{capitalized} {year}";
    }
    public static string ChangeLibrary => French ? "Changer de photothèque…" : "Change library…";
    public static string ConfirmQuitTitle => French ? "Voulez-vous vraiment quitter ?" : "Do you really want to quit?";
    public static string Yes => French ? "Oui" : "Yes";
    public static string Cancel => French ? "Annuler" : "Cancel";
    public static string Settings => French ? "Réglages" : "Settings";
    public static string SlideshowDurationLabel => French ? "Durée du diaporama" : "Slideshow duration";
    public static string ShowAllMetadataLabel => French ? "Voir toutes les métadonnées" : "Show all metadata";
    public static string HideVacationPhotosFromAllLabel => French ? "Cacher Vacances dans les années" : "Hide Vacations from Years";
    public static string ThumbnailSizeLabel => French ? "Taille des vignettes" : "Thumbnail size";

    public static string MapApiKeyLabel => French ? "Clé API carte (MapTiler)" : "Map API key (MapTiler)";
    public static string MapApiKeyWatermark => "cloud.maptiler.com/account/keys";

    public static string NoLibrarySelected => French
        ? "Aucune photothèque sélectionnée."
        : "No library selected.";

    public static string ChooseLibraryDialogTitle => French
        ? "Choisissez un dossier .photoslibrary"
        : "Choose a .photoslibrary folder";

    public static string WaitingForDriveTitle => French
        ? "Recherche du disque externe…"
        : "Looking for the external drive…";

    public static string WaitingForDrivePathReminder(string path) => French
        ? $"Dernière photothèque utilisée :\n{path}"
        : $"Last library used:\n{path}";

    public static string Quit => French ? "Quitter" : "Quit";

    public static string PhotoVideoCount(int photoCount, int videoCount) => French
        ? $"{photoCount} photos, {videoCount} vidéos"
        : $"{photoCount} photos, {videoCount} videos";

    public static string LibraryLoaded(int photoCount, int videoCount, string schemaName, string path) =>
        $"{PhotoVideoCount(photoCount, videoCount)} — {schemaName} — {path}";

    public static string Loading => French ? "Chargement…" : "Loading…";

    public static string UpdateAvailable(string version) => French
        ? $"Nouvelle version {version} disponible"
        : $"New version {version} available";

    public static string UpdateDownload => French ? "Télécharger" : "Download";

    // PhotoDetailWindow — shown while ShowVideoFallback is true, which covers both the brief moment the
    // embedded player is still loading AND a genuine permanent failure (see PhotoDetailViewModel's
    // remarks); "loading" rather than "unavailable" since the former is now the common case, and the
    // system-player button stays visible/working regardless if it does turn out to be the latter.
    public static string VideoPlaybackUnavailable => French
        ? "Chargement de la vidéo…"
        : "Loading the video…";
    public static string OpenInSystemPlayer => French ? "Ouvrir avec le lecteur du système" : "Open in system player";
    public static string ImageFailedToLoad => French
        ? "Impossible d'afficher cette image (format non décodable)."
        : "Could not display this image (undecodable format).";
    // Includes the file extension and, when known, the decoder's own failure reason — a real user kept
    // reporting this happening with no further detail to diagnose it by; showing it directly means they
    // can just read it (or relay it) off the screen themselves instead of it being silently swallowed.
    public static string LowResolutionFallbackWithExtension(string extension, string? reason) => (French, reason) switch
    {
        (true, null) => $"Aperçu basse résolution ({extension}) — l'original n'a pas pu être décodé.",
        (true, _) => $"Aperçu basse résolution ({extension}) — {reason}",
        (false, null) => $"Low-resolution preview ({extension}) — the original could not be decoded.",
        (false, _) => $"Low-resolution preview ({extension}) — {reason}",
    };
    public static string UnknownDimensions => French ? "Dimensions inconnues" : "Unknown dimensions";
    public static string UnknownCamera => French ? "Appareil inconnu" : "Unknown camera";
    public static string NoLocation => French ? "Pas de localisation" : "No location";

    // On-screen gamepad hints (MainWindow and PhotoDetailWindow) — shown only while the gamepad is
    // the active input device, see MainViewModel/PhotoDetailViewModel.IsGamepadHintsVisible.
    public static string GamepadHintMove => French ? "Se déplacer" : "Move";
    public static string GamepadHintConfirm => French ? "Valider" : "Confirm";
    public static string GamepadHintJump => French ? "Saut rapide" : "Fast jump";
    public static string GamepadHintZoom => French ? "Taille des vignettes" : "Thumbnail size";
    public static string GamepadHintCycleFilter => French ? "Filtre (Tout/Photos/Vidéos/Favoris)" : "Filter (All/Photos/Videos/Favorites)";
    public static string GamepadHintNavigatePhotos => French ? "Photo suivante/précédente" : "Next/previous photo";
    public static string GamepadHintClose => French ? "Fermer" : "Close";
    public static string GamepadHintOpenVideoPlayer => French ? "Lecteur vidéo" : "Video player";
    public static string GamepadHintHoldForSlideshow => French ? "Maintenir : diaporama" : "Hold: slideshow";
    public static string GamepadHintPlayVideo => French ? "Lancer la vidéo" : "Play video";
}

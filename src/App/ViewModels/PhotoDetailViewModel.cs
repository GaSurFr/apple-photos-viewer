using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia.Media.Imaging;
using App.Localization;
using App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using PhotosEngine;

namespace App.ViewModels;

public partial class PhotoDetailViewModel : ViewModelBase
{
    private readonly IReadOnlyList<PhotoAsset> _assets;

    [ObservableProperty]
    public partial int CurrentIndex { get; set; }

    [ObservableProperty]
    public partial Bitmap? CurrentImage { get; set; }

    [ObservableProperty]
    public partial bool CurrentImageFailedToLoad { get; set; }

    /// <summary>
    /// True when <see cref="CurrentImage"/> is actually the derivative thumbnail, upscaled to fill the
    /// screen, because the full-resolution original couldn't be decoded (see <see cref="LoadCurrentImage"/>).
    /// A real user reported "some photos look blurry" — this was that fallback happening silently;
    /// flagging it visibly turns a confusing symptom into a diagnosable one, without claiming to have
    /// fixed the underlying decode failure. RAW files (CR2/NEF/ARW/DNG/RAF/...) now go through
    /// RawDecoder (LibRaw) rather than falling back here, so a remaining case is likely a corrupt file,
    /// an unsupported camera model/RAW variant LibRaw itself can't decode, or another format none of
    /// the native/HEIC/RAW decoders support — unverifiable without the actual failing file.
    /// </summary>
    [ObservableProperty]
    public partial bool IsLowResolutionFallback { get; set; }

    [ObservableProperty]
    public partial bool IsSlideshowRunning { get; set; }

    /// <summary>True once the gamepad has been touched in this window; false again once the keyboard or mouse is used. Drives the on-screen button hints — see MainViewModel.IsGamepadHintsVisible for the same concept.</summary>
    [ObservableProperty]
    public partial bool IsGamepadHintsVisible { get; set; }

    /// <summary>
    /// True once the view's guarded attempt to open the current video in the embedded NativeWebView-based
    /// player has actually succeeded (see PhotoDetailWindow.OnCurrentAssetChanged/TryOpenEmbeddedVideoAsync
    /// for the timeout-guarded attempt itself, and OpenVideoInSystemPlayer's doc comment for why this is
    /// guarded at all, and for a gap this doesn't cover — a page that loads fine but a video that can't
    /// actually decode). Reset to false by <see cref="LoadCurrentImage"/> on every navigation. Drives
    /// which of the embedded control or the "Lecture intégrée non disponible" fallback is shown;
    /// <see cref="ShowVideoFallback"/> is the inverse used by the view.
    /// </summary>
    [ObservableProperty]
    public partial bool IsEmbeddedVideoActive { get; set; }

    /// <summary>
    /// True once the gamepad's confirm button has been pressed for the current video — real user
    /// report: autoplay (even muted-then-unmuted) stopped actually starting the video, so playback now
    /// starts only on a real press of A instead (see PhotoDetailWindow.OnConfirmPressed), which also
    /// sidesteps the browser's autoplay-with-sound restriction more reliably than a script-triggered
    /// play() ever could. Reset to false by <see cref="LoadCurrentImage"/> on every navigation. Drives
    /// <see cref="ShowVideoPlayPrompt"/> (the inverse, shown until this becomes true).
    /// </summary>
    [ObservableProperty]
    public partial bool IsVideoPlaybackStarted { get; set; }

    /// <summary>0 (not held) to 1 (about to fire) while the gamepad's X button is held to start the slideshow — see XInputGamepad.SlideshowHoldProgressChanged. Drives a filling-circle indicator around the X hint.</summary>
    [ObservableProperty]
    public partial double SlideshowHoldProgress { get; set; }

    // Starting value comes from LibrarySettings (persisted from the main screen's settings panel or
    // from a previous use of the slider below) rather than a hardcoded default, so a duration set once
    // sticks across restarts and across opening different photos.
    [ObservableProperty]
    public partial double SlideshowIntervalSeconds { get; set; } = LibrarySettings.LoadSlideshowIntervalSeconds();

    /// <summary>Read once at construction from the main settings panel's checkbox (see MainViewModel.ShowAllMetadata) — off by default, the detail view then only shows the date.</summary>
    public bool ShowAllMetadata { get; } = LibrarySettings.LoadShowAllMetadata();

    public SlideshowController Slideshow { get; } = new();

    public PhotoAsset CurrentAsset => _assets[CurrentIndex];
    public bool CurrentIsVideo => CurrentAsset.Kind == PhotoKind.Video;

    /// <summary>True while a video is current but the embedded player hasn't (yet, or ever) succeeded — see <see cref="IsEmbeddedVideoActive"/>.</summary>
    public bool ShowVideoFallback => CurrentIsVideo && !IsEmbeddedVideoActive;

    /// <summary>True while the embedded player is showing a video that hasn't been told to play yet — see <see cref="IsVideoPlaybackStarted"/>.</summary>
    public bool ShowVideoPlayPrompt => CurrentIsVideo && IsEmbeddedVideoActive && !IsVideoPlaybackStarted;

    public string DateLabel => CurrentAsset.DateCreated.ToString("d MMMM yyyy", CultureInfo.CurrentCulture);
    public string DimensionsLabel => CurrentAsset.Width > 0 && CurrentAsset.Height > 0
        ? $"{CurrentAsset.Width} × {CurrentAsset.Height}"
        : Strings.UnknownDimensions;
    public string CameraLabel => CurrentAsset.CameraModel ?? Strings.UnknownCamera;
    public string LocationLabel => CurrentAsset.Location is { } loc
        ? $"{loc.Latitude:F5}, {loc.Longitude:F5}"
        : Strings.NoLocation;
    public string PositionLabel => $"{CurrentIndex + 1} / {_assets.Count}";
    public string FileNameLabel => CurrentAsset.FileName;
    public bool IsCurrentFavorite => CurrentAsset.IsFavorite;
    public string LowResolutionFallbackLabel => Strings.LowResolutionFallbackWithExtension(
        Path.GetExtension(CurrentAsset.OriginalPath).ToLowerInvariant(), _originalDecodeFailureReason);

    public PhotoDetailViewModel(IReadOnlyList<PhotoAsset> assets, int startIndex)
    {
        _assets = assets;
        CurrentIndex = startIndex;
        Slideshow.Advanced += () => Next(isAutoAdvance: true);
        LoadCurrentImage();
    }

    /// <param name="isAutoAdvance">
    /// True only when the slideshow's own timer calls this (see the constructor's subscription to
    /// <see cref="SlideshowController.Advanced"/>) — stopping the slideshow on every one of its own
    /// advances would be nonsensical. Any other caller (keyboard, gamepad, mouse) leaves this false,
    /// which stops the slideshow if it's running: a real user report was that manually navigating
    /// during a running slideshow didn't stop it, which felt like the input was being ignored.
    /// </param>
    public void Next(bool isAutoAdvance = false)
    {
        if (_assets.Count == 0)
        {
            return;
        }

        if (!isAutoAdvance)
        {
            StopSlideshowIfRunning();
        }

        CurrentIndex = (CurrentIndex + 1) % _assets.Count;
        LoadCurrentImage();
    }

    /// <summary>Never called by the slideshow itself (it only ever advances forward) — always stops it if running, same reasoning as <see cref="Next"/>.</summary>
    public void Previous()
    {
        if (_assets.Count == 0)
        {
            return;
        }

        StopSlideshowIfRunning();
        CurrentIndex = (CurrentIndex - 1 + _assets.Count) % _assets.Count;
        LoadCurrentImage();
    }

    /// <summary>
    /// Public so PhotoDetailWindow.OnConfirmPressed can call it directly when a video starts playing —
    /// real user request: starting a video during a running slideshow should reliably stop it, not
    /// depend on whatever the gamepad's A-hold gesture happens to do at that moment.
    /// </summary>
    public void StopSlideshowIfRunning()
    {
        if (Slideshow.IsRunning)
        {
            Slideshow.Stop();
            IsSlideshowRunning = false;
        }
    }

    public void ToggleSlideshow()
    {
        Slideshow.IntervalSeconds = SlideshowIntervalSeconds;
        Slideshow.Toggle();
        IsSlideshowRunning = Slideshow.IsRunning;
    }

    partial void OnSlideshowIntervalSecondsChanged(double value)
    {
        Slideshow.IntervalSeconds = value;
        LibrarySettings.SaveSlideshowIntervalSeconds(value);
    }

    partial void OnIsEmbeddedVideoActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowVideoFallback));
        OnPropertyChanged(nameof(ShowVideoPlayPrompt));
    }

    partial void OnIsVideoPlaybackStartedChanged(bool value) => OnPropertyChanged(nameof(ShowVideoPlayPrompt));

    /// <summary>Called by the view's DispatcherTimer with the real elapsed time.</summary>
    public void Tick(double deltaSeconds) => Slideshow.Tick(deltaSeconds);

    /// <summary>
    /// Opens the current video in the OS's own registered player. Always available regardless of whether
    /// the embedded player (see <see cref="IsEmbeddedVideoActive"/>) is showing or not — kept as the
    /// guaranteed fallback.
    ///
    /// History, 3 attempts so far: an embedded LibVLCSharp VideoView was tried first and removed
    /// outright — it hung this project's headless Avalonia render with no way, on this development
    /// machine, to tell a sandbox artifact from a real bug (a real native video surface, which is as
    /// structural a requirement on Windows as it is here). FFMediaElement.Avalonia (software
    /// WriteableBitmap rendering, no native surface) was tried next — this sandbox showed
    /// <c>MediaElement.Open(uri)</c> itself never completing, failing, or throwing, but the user then
    /// confirmed on real Windows hardware, with real .mov (HEVC/H.265, iPhone) videos, that it still
    /// never actually opens them either — always falls back — so it was removed rather than kept
    /// alongside a 3rd attempt that would only add complexity with no working path.
    ///
    /// That 3rd attempt, now wired in PhotoDetailWindow: Avalonia.Controls.WebView's NativeWebView
    /// control, navigated to a tiny generated HTML page with a &lt;video src="file://..."&gt; tag —
    /// delegating decoding to the platform's own browser engine (WebView2 on Windows) instead of FFmpeg or
    /// VLC. Like VideoView, this is a real native control-host surface, so it is never constructed at all
    /// under <see cref="App.IsHeadlessForTesting"/> (see that flag's doc comment), and like the FFME
    /// attempt, it's only ever shown behind a short external timeout (see
    /// PhotoDetailWindow.TryOpenEmbeddedVideoAsync), with this system-player path as the automatic and
    /// permanent fallback whenever that attempt doesn't clearly succeed — though that guard only covers a
    /// failed/slow page navigation, not a page that loads but whose video can't decode (see that method's
    /// doc comment). Whether it actually plays the user's real HEVC/.mov files on their Windows machine —
    /// which also needs the WebView2 Runtime installed, and Windows' own HEVC support, to be present —
    /// could not be verified here; it is just as plausible this fails for the same underlying codec
    /// reason as FFME, by a different technical path.
    /// </summary>
    public void OpenVideoInSystemPlayer()
    {
        if (!CurrentIsVideo)
        {
            return;
        }

        StopSlideshowIfRunning();

        try
        {
            Process.Start(new ProcessStartInfo(CurrentAsset.OriginalPath) { UseShellExecute = true });
        }
        catch
        {
            // No registered player, missing file, etc. — nothing useful to do beyond not crashing.
        }
    }

    private void LoadCurrentImage()
    {
        OnPropertyChanged(nameof(CurrentAsset));
        OnPropertyChanged(nameof(CurrentIsVideo));
        OnPropertyChanged(nameof(DateLabel));
        OnPropertyChanged(nameof(DimensionsLabel));
        OnPropertyChanged(nameof(CameraLabel));
        OnPropertyChanged(nameof(LocationLabel));
        OnPropertyChanged(nameof(PositionLabel));
        OnPropertyChanged(nameof(FileNameLabel));
        OnPropertyChanged(nameof(IsCurrentFavorite));

        // Every navigation starts the embedded-video state over: the view's TryOpenEmbeddedVideoAsync
        // re-attempts Open() for the new asset (if it's a video) and will set this back to true itself
        // if that attempt actually succeeds within its timeout.
        IsEmbeddedVideoActive = false;
        IsVideoPlaybackStarted = false;
        OnPropertyChanged(nameof(ShowVideoFallback));
        OnPropertyChanged(nameof(ShowVideoPlayPrompt));

        if (CurrentIsVideo)
        {
            CurrentImage = null;
            CurrentImageFailedToLoad = false;
            IsLowResolutionFallback = false;
            return;
        }

        // Fall back to the already-working derivative thumbnail (upscaled to fill the screen as well
        // as a low-res image can) rather than showing a bare error when the original itself can't be
        // decoded — e.g. a RAW file, or a format this prototype doesn't handle. Reported by a real
        // user: thumbnails displayed fine, the fullscreen original sometimes didn't.
        var originalBitmap = ImageLoader.Load(CurrentAsset.OriginalPath, CurrentAsset.Orientation, out _originalDecodeFailureReason);
        var bitmap = originalBitmap
            ?? (CurrentAsset.ThumbnailExists ? ImageLoader.Load(CurrentAsset.ThumbnailPath!) : null);
        IsLowResolutionFallback = originalBitmap is null && bitmap is not null;
        CurrentImage = bitmap;
        CurrentImageFailedToLoad = bitmap is null;
        OnPropertyChanged(nameof(LowResolutionFallbackLabel));
    }

    private string? _originalDecodeFailureReason;
}

using System;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using App.Services;
using App.ViewModels;

namespace App.Views;

public partial class PhotoDetailWindow : Window
{
    /// <summary>
    /// How long <see cref="TryOpenEmbeddedVideoAsync"/> gives the embedded NativeWebView's navigation to
    /// the generated HTML page before giving up and falling back — see that method's doc comment. A
    /// local-file navigation is normally near-instant; this mostly exists to cover the case where the
    /// platform adapter itself (WebView2/WKWebView/WebKitGTK) is slow to initialize, missing, or never
    /// raises NavigationCompleted at all (e.g. the WebView2 Runtime not being installed — see
    /// PhotoDetailViewModel.OpenVideoInSystemPlayer's doc comment).
    /// </summary>
    private static readonly TimeSpan VideoOpenTimeout = TimeSpan.FromSeconds(5);

    // Right-stick photo zoom (real user request) — Y axis only, no pan yet: zooming in just magnifies
    // around the image's own center (RenderTransformOrigin="0.5,0.5" in the .axaml). Speed is per poll
    // tick (~100ms, same as the rest of this window's gamepad handling), scaled by the stick's own
    // deadzone-applied magnitude (see XInputGamepad.RightStickChanged) rather than a fixed step, so a
    // fuller push zooms faster. Unverified against a real controller, like the rest of this app's
    // gamepad support.
    private const double MinPhotoZoom = 1.0;
    private const double MaxPhotoZoom = 4.0;
    private const double PhotoZoomSpeedPerTick = 0.05;
    private double _photoZoom = 1.0;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    /// <summary>Real user request — same mechanism as MainWindow's own copy: hides the on-screen gamepad hints again 3s after the last gamepad action, instead of them staying up indefinitely.</summary>
    private readonly DispatcherTimer _gamepadHintsHideTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly XInputGamepad _gamepad = new();

    private readonly Image _photoImage;

    /// <summary>
    /// Null whenever <see cref="App.IsHeadlessForTesting"/> is set — see that flag's doc comment for why
    /// this is built in code rather than declared in PhotoDetailWindow.axaml: a NativeWebView is a real
    /// native control-host surface, and a XAML-declared control is always constructed regardless of any
    /// check made afterwards, which would defeat the point of the flag.
    /// </summary>
    private readonly NativeWebView? _videoPlayer;

    /// <summary>
    /// Folder holding the local HTML file(s) that embed a &lt;video&gt; tag pointing at the current
    /// asset's own file — see <see cref="BuildVideoHtml"/>. Null in the same cases <see cref="_videoPlayer"/> is.
    /// </summary>
    private readonly string? _videoHtmlDirectory;

    /// <summary>
    /// The HTML file <see cref="_videoPlayer"/>'s Source currently points at (or last did) — tracked so
    /// it can be deleted once superseded or on <see cref="Closed"/>. A fresh, uniquely-named file per
    /// video rather than one path reused for the window's whole lifetime (the original design): real
    /// user report — navigating Next/Previous quickly sometimes rewound to an earlier video instead of
    /// the one actually current. Root cause: a shared path let an older, already-superseded attempt's
    /// own write land after a newer one's, corrupting what the newer attempt's navigation would then
    /// load regardless of <see cref="TryOpenEmbeddedVideoAsync"/>'s own cancellation check (which only
    /// ever ran once *that* attempt's own await had resolved, by which point its write/navigate had
    /// already happened). Giving each attempt its own file makes that corruption impossible rather than
    /// just racing to catch it.
    /// </summary>
    private string? _currentVideoHtmlPath;

    private DateTime _lastTick = DateTime.UtcNow;

    /// <summary>Cancels a still-pending <see cref="TryOpenEmbeddedVideoAsync"/> wait (not the underlying navigation itself — see that method) once a newer asset supersedes it, or the window closes.</summary>
    private CancellationTokenSource? _videoOpenCts;

    /// <summary>Tracks whether <see cref="_videoPlayer"/> is currently showing a video, so navigating away only resets it when there is actually something to reset.</summary>
    private bool _videoIsOpen;

    /// <summary>Same fix as MainWindow's own copy, needed here too: real user report — the cursor reappeared on its own while watching an embedded video, same cause (a position-identical synthetic PointerMoved raised around the embedded NativeWebView's own focus/navigation changes).</summary>
    private Point? _lastPointerPosition;

    public PhotoDetailWindow()
    {
        InitializeComponent();
        _photoImage = this.FindControl<Image>("PhotoImage")!;

        if (!App.IsHeadlessForTesting)
        {
            // Background="Black" avoids a flash of the control's own default (white) background before
            // the generated page's own black body style ever takes effect — same reasoning as this
            // Window's own Background="Black".
            //
            // Focusable/IsTabStop = false: on Windows, NativeWebView (WebView2) is hosted as a real
            // native child HWND (Avalonia.Controls.NativeWebViewControlHost, confirmed via its
            // CreateNativeControlCore(IPlatformHandle) override — the official docs state native views
            // always render on top of Avalonia content and are exposed as a raw HWND via
            // TryGetPlatformHandle()). NativeWebView bridges Avalonia's own logical focus to real Win32
            // keyboard focus on that HWND (its OnAttached/OnGotFocus/OnLostFocus overrides exist
            // specifically for this — WithFocusOnGotFocus hands real OS focus to the web content once
            // this control gets Avalonia focus). Once that HWND holds Win32 keyboard focus, Avalonia's
            // routed KeyDown never reaches this Window at all — Windows delivers WM_KEYDOWN straight to
            // whichever HWND owns focus, bypassing Avalonia's event pipeline entirely — which is exactly
            // what the user reported ("aucun moyen de revenir"): Escape/arrows/B stop reaching this
            // window's handlers. InputElement.Focus() is a no-op when Focusable is false (checked first
            // thing inside it), so this stops Avalonia from ever handing this control logical focus in
            // the first place, which in turn stops the native bridge from ever moving real OS focus onto
            // it. (The gamepad itself polls XInputGetState directly — independent of any of this — but
            // the window regaining real OS focus/activation matters for Escape and for the OS cleanly
            // handing activation back to MainWindow once this window closes; see also the explicit
            // Focus() calls below.)
            _videoPlayer = new NativeWebView { IsVisible = false, Background = Brushes.Black, Focusable = false, IsTabStop = false };
            if (Content is Panel rootPanel)
            {
                // Same position a XAML declaration would occupy: right after PhotoImage, below every
                // other overlay (fallback text, badges, buttons) — see PhotoDetailWindow.axaml's comment.
                rootPanel.Children.Insert(1, _videoPlayer);
            }

            _videoHtmlDirectory = Path.Combine(Path.GetTempPath(), "ApplePhotosViewer");
        }

        _gamepad.NextRequested += () => OnGamepadAction(vm => vm.Next());
        _gamepad.PreviousRequested += () => OnGamepadAction(vm => vm.Previous());
        _gamepad.ToggleSlideshowRequested += () => OnGamepadAction(vm => vm.ToggleSlideshow());
        // Focus() before Close(): belt-and-braces alongside the Focusable=false guard above — reclaims
        // real OS keyboard focus/activation for this window before tearing it down, so Windows hands
        // activation back to MainWindow cleanly rather than leaving it with whatever the embedded
        // NativeWebView's native HWND last held.
        _gamepad.CloseRequested += () => Dispatcher.UIThread.Post(() =>
        {
            Focus();
            Close();
        });
        _gamepad.OpenInSystemPlayerRequested += () => OnGamepadAction(vm => vm.OpenVideoInSystemPlayer());
        _gamepad.ConfirmRequested += OnConfirmPressed;
        _gamepad.SlideshowHoldProgressChanged += OnSlideshowHoldProgressChanged;
        _gamepad.RightStickChanged += OnRightStickChanged;

        _timer.Tick += OnTimerTick;
        Opened += (_, _) => _timer.Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            _gamepadHintsHideTimer.Stop();
            _videoOpenCts?.Cancel();
            _videoOpenCts?.Dispose();
            CloseVideoIfOpen();
            DeleteVideoHtmlFile();
        };

        _gamepadHintsHideTimer.Tick += (_, _) =>
        {
            _gamepadHintsHideTimer.Stop();
            HideGamepadHints();
        };

        KeyDown += OnKeyDown;
        KeyDown += (_, _) => HideGamepadHints();
        PointerMoved += (_, _) => HideGamepadHints();
        PointerPressed += (_, _) => HideGamepadHints();

        // Real user request — same mechanism as MainWindow's own copy: hides the mouse cursor while
        // the gamepad is the active input device, shown again only once the pointer actually moves (not
        // tied to _gamepadHintsHideTimer — see MainWindow.SetGamepadCursorHidden's remarks). Compares
        // against the last reported position first — same fix as MainWindow's own copy, needed here too:
        // a plain PointerMoved re-shows the cursor on ANY event, including a position-identical synthetic
        // one the OS can raise with no real physical movement (e.g. around the embedded video player's
        // own native HWND focus/navigation changes).
        PointerMoved += (_, e) =>
        {
            var position = e.GetPosition(this);
            if (_lastPointerPosition == position)
            {
                return;
            }

            _lastPointerPosition = position;
            SetGamepadCursorHidden(false);
        };

        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>Runs a gamepad-triggered action and marks the gamepad as the active input device (shows the on-screen hints — see MainWindow's own copy of this pattern).</summary>
    private void OnGamepadAction(Action<PhotoDetailViewModel> action)
    {
        if (DataContext is not PhotoDetailViewModel viewModel)
        {
            return;
        }

        viewModel.IsGamepadHintsVisible = true;
        _gamepadHintsHideTimer.Stop();
        _gamepadHintsHideTimer.Start();
        SetGamepadCursorHidden(true);
        action(viewModel);
    }

    /// <summary>
    /// Real user report: the cursor stayed visible specifically over the embedded video, even after the
    /// position-comparison fix above — root cause is a different one: NativeWebView hosts a real native
    /// child HWND (WebView2/WKWebView/WebKitGTK — see this class's constructor comment), and that HWND
    /// handles its own cursor independently of this Window's own Cursor property (Windows only consults
    /// a child HWND's own WM_SETCURSOR handling, not its parent's), so setting Cursor here never reached
    /// the area the video actually occupies. Pushing the hidden/shown state into the page itself (same
    /// host→page bridge pattern as MainWindow's focusMarker) fixes it at the source instead.
    /// </summary>
    private bool _cursorHidden;

    private void SetGamepadCursorHidden(bool hidden)
    {
        _cursorHidden = hidden;
        Cursor = hidden ? new Cursor(StandardCursorType.None) : Cursor.Default;
        PushCursorHiddenToVideoPage();
    }

    /// <summary>
    /// Also called right after a fresh video page finishes loading (see TryOpenEmbeddedVideoAsync): a
    /// brand new page always starts with its own default (visible) cursor, regardless of whatever state
    /// <see cref="_cursorHidden"/> already was for the previous video.
    /// </summary>
    private void PushCursorHiddenToVideoPage()
    {
        if (_videoPlayer is null)
        {
            return;
        }

        _ = _videoPlayer.InvokeScript($"window.setCursorHidden && window.setCursorHidden({(_cursorHidden ? "true" : "false")})")
            .ContinueWith(_ => { }, TaskScheduler.Default);
    }

    /// <summary>
    /// Continuous (not a discrete action), so handled directly rather than via <see cref="OnGamepadAction"/>:
    /// fires every poll tick while X is held, driving the filling-circle indicator.
    /// </summary>
    private void OnSlideshowHoldProgressChanged(double progress)
    {
        if (DataContext is not PhotoDetailViewModel viewModel)
        {
            return;
        }

        viewModel.SlideshowHoldProgress = progress;
        if (progress > 0)
        {
            viewModel.IsGamepadHintsVisible = true;
            _gamepadHintsHideTimer.Stop();
            _gamepadHintsHideTimer.Start();
            SetGamepadCursorHidden(true);
        }
    }

    /// <summary>
    /// Real user request: zoom into the current photo with the gamepad's right stick (otherwise unused
    /// in this window — MainWindow's own copy of this event instead pans the "Lieux" map, a different
    /// context, so no conflict). Only the Y axis drives zoom (push up to zoom in, down to zoom out); no
    /// pan yet, so zooming only ever magnifies around the image's own center. No-op on a video (nothing
    /// to zoom into) and while the stick merely rests in its own deadzone (dy == 0) — same reasoning as
    /// MainWindow.PanLocationsMap for not spamming the gamepad-hints timer on every idle poll tick.
    /// </summary>
    private void OnRightStickChanged(double dx, double dy)
    {
        if (DataContext is not PhotoDetailViewModel viewModel || viewModel.CurrentIsVideo || dy == 0)
        {
            return;
        }

        viewModel.IsGamepadHintsVisible = true;
        _gamepadHintsHideTimer.Stop();
        _gamepadHintsHideTimer.Start();
        SetGamepadCursorHidden(true);

        _photoZoom = Math.Clamp(_photoZoom + (dy * PhotoZoomSpeedPerTick), MinPhotoZoom, MaxPhotoZoom);
        _photoImage.RenderTransform = new ScaleTransform(_photoZoom, _photoZoom);
    }

    /// <summary>
    /// Gamepad A, short press: starts the current video's embedded playback (unmuted) — see
    /// VideoHtmlTemplate's remarks on why this replaced autoplay. A long press of the same button still
    /// starts the slideshow (handled separately by <see cref="OnSlideshowHoldProgressChanged"/>/
    /// HandleSlideshowHoldButton); the two never conflict since one fires once on press and the other
    /// only once the hold threshold is reached.
    /// </summary>
    private void OnConfirmPressed()
    {
        if (DataContext is not PhotoDetailViewModel viewModel)
        {
            return;
        }

        viewModel.IsGamepadHintsVisible = true;
        _gamepadHintsHideTimer.Stop();
        _gamepadHintsHideTimer.Start();
        SetGamepadCursorHidden(true);

        if (viewModel.CurrentIsVideo && viewModel.IsEmbeddedVideoActive && _videoPlayer is not null)
        {
            // Real user request: starting a video should reliably stop a running slideshow (watching a
            // video while it auto-advances to the next photo underneath doesn't make sense).
            viewModel.StopSlideshowIfRunning();
            viewModel.IsVideoPlaybackStarted = true;
            _ = PlayEmbeddedVideoAsync(_videoPlayer);
        }
    }

    /// <summary>Best-effort: a script-injected call has no normal failure path worth surfacing beyond leaving the fallback "open in system player" button available, same as every other video gap here.</summary>
    private static async Task PlayEmbeddedVideoAsync(NativeWebView player)
    {
        try
        {
            await player.InvokeScript("var v = document.getElementById('v'); if (v) { v.muted = false; v.play(); }").ConfigureAwait(true);
        }
        catch
        {
            // Ignored — see doc comment.
        }
    }

    private void HideGamepadHints()
    {
        _gamepadHintsHideTimer.Stop();
        if (DataContext is PhotoDetailViewModel viewModel)
        {
            viewModel.IsGamepadHintsVisible = false;
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is PhotoDetailViewModel viewModel)
        {
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            // The constructor's initial LoadCurrentImage() ran before this subscription existed, so the
            // first asset (if it's a video) needs its own embedded-playback attempt kicked off here.
            OnCurrentAssetChanged(viewModel);
        }
    }

    /// <summary>
    /// Fades the new photo in instead of the previous hard cut, requested as a "modern" slideshow
    /// transition. Setting Opacity to 0 then immediately back to 1 in the same call wouldn't animate
    /// anything — Avalonia's Transitions capture the value in effect at the time of each change, and
    /// without a render in between, the second assignment would just overwrite the first before either
    /// is ever painted. Posting the fade-back-in at Render priority forces that render to happen first.
    /// A two-layer crossfade (old photo staying opaque while the new one fades in on top, no gap at all)
    /// was tried here instead at one point, to fix this version's one-frame flash — reverted back to
    /// this simpler fade at the user's own request after trying it on real hardware.
    /// </summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PhotoDetailViewModel.CurrentAsset) && sender is PhotoDetailViewModel viewModel)
        {
            OnCurrentAssetChanged(viewModel);
        }

        if (e.PropertyName != nameof(PhotoDetailViewModel.CurrentImage))
        {
            return;
        }

        _photoImage.Opacity = 0;
        Dispatcher.UIThread.Post(() => _photoImage.Opacity = 1, DispatcherPriority.Render);
    }

    /// <summary>
    /// Fires on every navigation (including the first asset, via <see cref="OnDataContextChanged"/>).
    /// Closes whatever the embedded player previously had open, then — only if the new asset is a video —
    /// kicks off a fresh guarded attempt to open it. Never awaited directly: navigation must not wait on it.
    /// </summary>
    private void OnCurrentAssetChanged(PhotoDetailViewModel viewModel)
    {
        // See XInputGamepad.DisableSlideshowHold's remarks — A's long-press slideshow toggle must not
        // fire while A's short press instead means "play this video".
        _gamepad.DisableSlideshowHold = viewModel.CurrentIsVideo;

        // Every navigation starts the photo zoom back at 1x — zooming in on one photo then moving to
        // the next shouldn't carry the zoom level over.
        _photoZoom = MinPhotoZoom;
        _photoImage.RenderTransform = null;

        _videoOpenCts?.Cancel();
        _videoOpenCts?.Dispose();
        _videoOpenCts = null;
        CloseVideoIfOpen();
        DeleteVideoHtmlFile(); // this asset's own file, not shared with whatever comes next — see _currentVideoHtmlPath's remarks

        if (!viewModel.CurrentIsVideo || _videoPlayer is null || _videoHtmlDirectory is null)
        {
            return;
        }

        _currentVideoHtmlPath = Path.Combine(_videoHtmlDirectory, $"embedded-video-{Guid.NewGuid():N}.html");
        _ = TryOpenEmbeddedVideoAsync(viewModel, _videoPlayer, _currentVideoHtmlPath, viewModel.CurrentAsset.OriginalPath);
    }

    /// <summary>
    /// The guard described at the top of this app's video-playback story (see
    /// PhotoDetailViewModel.OpenVideoInSystemPlayer's doc comment): nothing here guarantees the
    /// NativeWebView adapter (WebView2/WKWebView/WebKitGTK) initializes promptly, or at all — e.g. a
    /// missing WebView2 Runtime on Windows — so this races the navigation against a plain timeout and
    /// simply stops waiting on it if it loses, leaving whatever it eventually does (if anything)
    /// unobserved and ignored. The fallback (system player button, already always visible while a video
    /// is current) is the safe default the whole time this is in flight.
    ///
    /// Known gap, unlike FFME's own MediaFailed: this only detects a failed/missing/slow *navigation* to
    /// the generated HTML page (effectively instant for a local file, so in practice this mostly covers
    /// the adapter itself being unavailable or slow). If the page loads fine but the &lt;video&gt; tag
    /// itself can't decode the file (e.g. HEVC/.mov without Windows' HEVC extension — see that same doc
    /// comment), nothing here detects it: the embedded player stays shown, silently not playing, rather
    /// than auto-falling-back. The system player button remains visible and working regardless.
    /// </summary>
    private async Task TryOpenEmbeddedVideoAsync(PhotoDetailViewModel viewModel, NativeWebView player, string htmlPath, string videoPath)
    {
        var cts = new CancellationTokenSource();
        _videoOpenCts = cts;

        var openTask = OpenWebViewVideoAsync(player, htmlPath, videoPath, cts.Token);
        var timeoutTask = Task.Delay(VideoOpenTimeout, cts.Token);
        var completed = await Task.WhenAny(openTask, timeoutTask).ConfigureAwait(true);

        if (cts.IsCancellationRequested)
        {
            // A newer asset (or the window closing) superseded this attempt; whatever the navigation
            // eventually does now belongs to nobody — never let it flip the UI back for a photo we've
            // moved past.
            return;
        }

        var opened = completed == openTask && openTask.Result;
        _videoIsOpen = opened;
        player.IsVisible = opened;
        viewModel.IsEmbeddedVideoActive = opened;

        if (opened)
        {
            // A fresh page always starts with its own default (visible) cursor — see
            // PushCursorHiddenToVideoPage's remarks.
            PushCursorHiddenToVideoPage();

            // Defense in depth alongside player.Focusable = false (see the constructor's comment):
            // reclaims this window's own focus right as the native player becomes visible, in case
            // anything (the adapter's own native init, or a future Avalonia/package change) grabs OS
            // focus independently of Avalonia's Focusable check.
            Focus();
        }
    }

    /// <summary>
    /// Writes <paramref name="videoPath"/> into a minimal HTML page (see <see cref="BuildVideoHtml"/>) at
    /// <paramref name="htmlPath"/> and navigates the player there, resolving to whether that navigation
    /// itself succeeded (see <see cref="TryOpenEmbeddedVideoAsync"/>'s doc comment for what this does and
    /// doesn't catch). Never throws: a write or navigation failure resolves to <c>false</c> instead of
    /// throwing or hanging the caller's <c>await</c>.
    ///
    /// Real user report: navigating Next/Previous quickly sometimes rewound to an earlier video instead
    /// of showing the one actually current. Root cause: <paramref name="htmlPath"/> is the same file for
    /// every video (see its own field doc comment), reused rather than one-per-asset — so an older,
    /// already-superseded call reaching its own write or its own Source assignment after a newer one
    /// already did could overwrite the newer video's HTML on disk, or re-navigate the player back to it,
    /// with nothing to stop it: <see cref="TryOpenEmbeddedVideoAsync"/>'s own cancellation check only ran
    /// once *this* method's whole await had already resolved, by which point the write/navigate had
    /// already happened regardless. Checking <paramref name="cancellationToken"/> right before each one
    /// — not just once at the end — means a superseded call bails out before it can touch either.
    /// </summary>
    private static async Task<bool> OpenWebViewVideoAsync(NativeWebView player, string htmlPath, string videoPath, CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(htmlPath)!);
            await File.WriteAllTextAsync(htmlPath, BuildVideoHtml(videoPath), cancellationToken).ConfigureAwait(true);

            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e) => tcs.TrySetResult(e.IsSuccess);

            player.NavigationCompleted += OnNavigationCompleted;
            try
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return false;
                }

                player.Source = new Uri(htmlPath, UriKind.Absolute);
                return await tcs.Task.ConfigureAwait(true);
            }
            finally
            {
                player.NavigationCompleted -= OnNavigationCompleted;
            }
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// A minimal page embedding a fullscreen &lt;video&gt; tag pointing at <paramref name="videoPath"/>
    /// via a file:// URI. <see cref="Uri.AbsoluteUri"/> already percent-encodes everything that would
    /// otherwise be invalid inside the src attribute's quotes (spaces, '"', …) except '&amp;', which is
    /// a legal URI character but not a legal bare attribute character — hence the extra HtmlEncode on
    /// top of it.
    /// </summary>
    // Not an interpolated raw string literal (the CSS block's own "{"/"}" would otherwise have to be
    // escaped) — the video URI is substituted into this fixed placeholder afterwards instead.
    // overflow: hidden + display: block on <video> — without them, a real user reported a scrollbar
    // showing up even though the video itself fills the page: a <video> is inline by default, which
    // leaves a few pixels of baseline whitespace below it that overflow:visible (the default) then
    // turns into a scrollbar even at height:100%.
    //
    // Deliberately NOT autoplay, muted or not: a first real report ("Could not decode... pas le son")
    // led to a muted-autoplay-then-unmute-on-"playing" script, which a later real report said stopped
    // autoplaying at all. Rather than keep chasing Chromium's autoplay heuristics blind (no functional
    // WebView2 in this sandbox to verify against), playback now starts only on an explicit gamepad A
    // press — see PhotoDetailWindow.OnConfirmPressed/PlayEmbeddedVideoAsync — the user's own suggested
    // fallback, and more robust regardless: a real, explicit play() call is never subject to the
    // autoplay-specifically policy the way a page load or a muted-to-unmuted toggle can be.
    private const string VideoHtmlTemplate = """
        <!doctype html>
        <html>
        <head>
        <meta charset="utf-8" />
        <style>
            html, body { margin: 0; width: 100%; height: 100%; overflow: hidden; background: #000; }
            video { display: block; width: 100%; height: 100%; object-fit: contain; background: #000; }
        </style>
        </head>
        <body>
            <video id="v" controls src="__VIDEO_SRC__"></video>
            <script>
                // Pushed from PhotoDetailWindow.PushCursorHiddenToVideoPage — see its remarks on why the
                // Window's own Cursor property alone never reached this native child HWND's own content.
                window.setCursorHidden = function (hidden) {
                    document.body.style.cursor = hidden ? 'none' : '';
                };
            </script>
        </body>
        </html>
        """;

    private static string BuildVideoHtml(string videoPath)
    {
        var videoUri = WebUtility.HtmlEncode(new Uri(videoPath, UriKind.Absolute).AbsoluteUri);
        return VideoHtmlTemplate.Replace("__VIDEO_SRC__", videoUri);
    }

    /// <summary>Best-effort cleanup only — errors here would only ever be about media that's already going away.</summary>
    private void CloseVideoIfOpen()
    {
        if (!_videoIsOpen || _videoPlayer is null)
        {
            return;
        }

        _videoIsOpen = false;
        _videoPlayer.IsVisible = false;
        try
        {
            // Stops playback/audio immediately rather than leaving the previous video's page (and its
            // autoplaying <video>) loaded, just hidden, until the next one overwrites it. NativeWebView
            // exposes no explicit Close()/Dispose(), unlike FFME's MediaElement — this is the equivalent
            // "nothing is playing anymore" reset for it.
            _videoPlayer.Source = new Uri("about:blank", UriKind.Absolute);
        }
        catch
        {
            // Nothing useful to do — the asset is being abandoned either way.
        }
    }

    /// <summary>Best-effort cleanup of whichever file <see cref="_currentVideoHtmlPath"/> currently names — called both on every asset change (its own file is about to be superseded, or there's no next video to write one for) and once more from Closed. A leftover temp file here is harmless (OS temp dir), never worth failing over.</summary>
    private void DeleteVideoHtmlFile()
    {
        if (_currentVideoHtmlPath is null)
        {
            return;
        }

        try
        {
            File.Delete(_currentVideoHtmlPath);
        }
        catch
        {
            // Ignored — see doc comment.
        }

        _currentVideoHtmlPath = null;
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        var delta = (now - _lastTick).TotalSeconds;
        _lastTick = now;

        (DataContext as PhotoDetailViewModel)?.Tick(delta);
        _gamepad.Poll();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not PhotoDetailViewModel vm)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Left:
                vm.Previous();
                break;
            case Key.Right:
                vm.Next();
                break;
            case Key.Space:
                vm.ToggleSlideshow();
                break;
            case Key.Escape:
                Close();
                break;
        }
    }

    private void OnOpenInSystemPlayerClick(object? sender, RoutedEventArgs e) =>
        (DataContext as PhotoDetailViewModel)?.OpenVideoInSystemPlayer();
}

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace App.Services;

/// <summary>
/// Minimal XInput polling for an Xbox One controller (added to the project
/// scope on 2026-11-10 — see memory decisions_perimetre.md). Windows-only;
/// a safe no-op everywhere else, never attempting the P/Invoke call off
/// Windows so it cannot throw DllNotFoundException there.
///
/// IMPORTANT: written from the public XInput API reference only. This
/// development machine is macOS and has neither a Windows XInput DLL nor a
/// physical Xbox controller attached, so none of this has been exercised at
/// runtime — only that it compiles. It must be validated against real
/// hardware before being relied on.
///
/// 2026-11-11: user reported "la manette ne fonctionne pas" on real Windows hardware, with no further
/// detail (no error message, unclear whether the controller was detected at all). Two plausible causes
/// were addressed without being able to confirm either is the actual one: (1) xinput1_4.dll may not be
/// present on every Windows install — now falls back to xinput1_3.dll then xinput9_1_0.dll; (2) only
/// the D-pad was read, and the Xbox One D-pad is small/stiff enough that a user may push the left
/// thumbstick instead expecting the same result — the stick now triggers the same four directions.
/// Still unverified on real hardware; if the report persists after this, it needs actual Windows+
/// controller debugging (e.g. a temporary on-screen readout of the raw XInputGetState result), which
/// cannot be done from this sandbox.
///
/// 2026-11-11: added more shortcuts at the user's request: RT/LT as an alternative to D-pad
/// right/left for Next/Previous, and Y to open the current video in the system player (mirrors the
/// on-screen button). X is left unbound — there is no obvious action for it in this read-only viewer.
///
/// 2026-11-11: added auto-repeat for the directional/Next/Previous signals — holding a direction
/// down (D-pad, stick, or RT/LT) now keeps moving instead of only moving once per press, per the
/// user's request ("quand je descends, qu'il comprenne que je veux continuer à descendre"). Also
/// applied to the shoulder buttons (LB/RB, pane switch) at the user's follow-up request — safe to
/// repeat because switching to a pane is an idempotent "set" (SwitchToNavigationPane/SwitchToGridPane),
/// not a toggle, so repeat calls while held are harmless no-ops past the first. Kept deliberately off
/// for confirm, close, open-video-player and toggle-slideshow: those really do have a different effect
/// on every call, so repeating them while held would misfire (e.g. rapidly re-toggling the slideshow,
/// or trying to close the window several times).
///
/// 2026-11-11: A starts the slideshow via a ~1s hold (<see cref="SlideshowHoldProgressChanged"/> drives
/// a filling-circle indicator in the UI around the A hint) — a deliberate, hard-to-trigger-by-accident
/// gesture instead of an instant press. (First tried as a separate ~2.5s hold on X, kept alongside A's
/// instant press; the user then asked to merge both onto A alone and shorten the hold to ~1s, which is
/// what this is now — A no longer toggles the slideshow instantly on a quick tap.)
///
/// 2026-11-11: LT/RT repurposed in MainWindow to change the thumbnail grid's density (more/fewer
/// columns) instead of nudging the grid cursor, at the user's request — see
/// <see cref="IncreaseThumbnailDensityRequested"/>/<see cref="DecreaseThumbnailDensityRequested"/> and
/// the new <see cref="DirectionLeftRequested"/>/<see cref="DirectionRightRequested"/> (D-pad-only) that
/// take over the grid cursor's left/right movement there. PhotoDetailWindow is unaffected: it still
/// gets D-pad- and trigger-driven next/previous via the existing NextRequested/PreviousRequested.
///
/// 2026-11-12: B repurposed in MainWindow from "ask to quit" to "go back" (year drill-down/single
/// Souvenirs album, or cancel the quit confirmation) — quitting moved to its own dedicated button,
/// Start (<see cref="StartRequested"/>), per the user's own explicit request. LB/RB
/// (<see cref="PaneLeftRequested"/>/<see cref="PaneRightRequested"/>) repurposed again, from cycling the
/// media-type filter to a faster way to move through the current grid (month-to-month in Mois, the
/// Souvenirs grid's year-to-year, or a multi-row jump on a flat list) — see MainViewModel.JumpFocus. The
/// right stick's old "Toutes les photos/Mois/Années" view-mode cycle was removed outright: that top-level
/// choice now lives in the nav list itself ("Tous"/"Année"), and a separate gesture that could silently
/// desync the nav list's own selection highlight from what the grid is actually showing would be a
/// regression, not a convenience.
/// </summary>
public sealed class XInputGamepad
{
    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepadState
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLx;
        public short ThumbLy;
        public short ThumbRx;
        public short ThumbRy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepadState Gamepad;
    }

    // Three DLL names across Windows versions/configurations export XInputGetState: 1_4 (built into
    // Windows 8+), 1_3 (needs the legacy DirectX redistributable), and 9_1_0 (present on every Windows
    // since Vista, no redistributable needed, but otherwise feature-limited). Which one is actually
    // present cannot be predicted from here (no Windows machine in this dev environment) — trying all
    // three, newest first, is cheap and avoids a hard failure on a machine missing the newer ones.
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern int XInputGetState14(uint dwUserIndex, out XInputState state);

    [DllImport("xinput1_3.dll", EntryPoint = "XInputGetState")]
    private static extern int XInputGetState13(uint dwUserIndex, out XInputState state);

    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
    private static extern int XInputGetState910(uint dwUserIndex, out XInputState state);

    private const int ErrorSuccess = 0;
    private const ushort DPadUp = 0x0001;
    private const ushort DPadDown = 0x0002;
    private const ushort DPadLeft = 0x0004;
    private const ushort DPadRight = 0x0008;
    private const ushort ButtonA = 0x1000;
    private const ushort ButtonB = 0x2000;
    private const ushort ButtonY = 0x8000;
    private const ushort ShoulderLeft = 0x0100;
    private const ushort ShoulderRight = 0x0200;
    private const ushort ButtonStart = 0x0010;

    // How long A must be held before it starts the slideshow, in poll ticks (~100ms each — see
    // RepeatInitialDelayTicks above for the same assumption). A hold rather than a single press, per
    // the user's explicit request, to avoid starting the slideshow by brushing the button. Originally
    // a separate ~2.5s hold on X on top of an instant A press; the user then asked to merge both onto
    // A alone, shortened to ~1s.
    private const int SlideshowHoldTicks = 10; // ~1s

    // Official XINPUT_GAMEPAD_TRIGGER_THRESHOLD constant (out of a 0-255 range): below this, a
    // trigger's resting pressure/noise must not register as a press.
    private const byte TriggerThreshold = 30;

    // Official XINPUT_GAMEPAD_LEFT_THUMB_DEADZONE constant: below this magnitude, stick drift/noise
    // must not register as input. Treated as a second way to trigger the same four directions as the
    // D-pad, since the D-pad on an Xbox One controller is small and stiff enough that a user reaching
    // for "left/right" instinctively pushes the stick instead — covered here even though it could not
    // be confirmed as the actual cause of the user's report (no physical controller available to test).
    private const short LeftThumbDeadzone = 7849;

    // Official XINPUT_GAMEPAD_RIGHT_THUMB_DEADZONE constant — same reasoning as LeftThumbDeadzone, for
    // RightStickChanged below. The right stick had no action bound to it at all until the real user
    // request to pan the "Lieux" map with it (the left stick/D-pad already means "move the grid/nav
    // focus" everywhere else, so repurposing it for panning would conflict there).
    private const short RightThumbDeadzone = 8689;

    // Signed short's range (±32767) — RightStickChanged below reports a magnitude already past the
    // deadzone as a fraction of this, so MainWindow never needs XInput's own raw units.
    private const double ThumbstickMaxMagnitude = 32767.0;

    // Auto-repeat timing, in poll ticks (Poll() is called every ~100ms by MainWindow/PhotoDetailWindow's
    // own DispatcherTimer — see each window's constructor): how long a direction must be held before it
    // starts repeating, and how often it re-fires after that. Tick-counted rather than wall-clock-timed
    // since the poll interval is already fixed and known, which keeps this deterministically testable.
    private const int RepeatInitialDelayTicks = 4; // ~400ms
    private const int RepeatIntervalTicks = 2; // ~200ms

    private bool _available = OperatingSystem.IsWindows();
    private int _dllIndex;
    private ushort _previousButtons;
    private readonly Dictionary<ushort, int> _heldTicks = new();
    private int _rightTriggerHeldTicks = -1;
    private int _leftTriggerHeldTicks = -1;
    private int _slideshowHoldTicks = -1; // -1 = not held; -2 = held long enough it already fired, ignore until released

    public event Action? NextRequested;
    public event Action? PreviousRequested;
    public event Action? ToggleSlideshowRequested;

    /// <summary>
    /// B. In MainWindow this is "back" (returns from a year drill-down or a single Souvenirs album to
    /// whatever was above it) rather than quitting the app — the user's own explicit request: B used to
    /// ask to quit, which was confusing to reach for from a "go back one level" instinct. Quitting now
    /// has its own dedicated button — see <see cref="StartRequested"/>. In PhotoDetailWindow, unchanged:
    /// closes the viewer directly.
    /// </summary>
    public event Action? CloseRequested;

    public event Action? OpenInSystemPlayerRequested;

    /// <summary>Start — MainWindow's quit-confirmation trigger, moved off B (see <see cref="CloseRequested"/>'s remarks) at the user's own explicit request.</summary>
    public event Action? StartRequested;

    // Generic directional/activation events, added for MainWindow's grid/nav-list focus navigation
    // (2026-11-11) — distinct from the above, which were named for the fullscreen viewer's specific
    // actions and can't tell D-pad up from down. Fired alongside the events above, not instead of
    // them: both a PhotoDetailWindow and a MainWindow could each hold their own XInputGamepad instance
    // and only subscribe to the events meaningful to them.
    public event Action? DirectionUpRequested;
    public event Action? DirectionDownRequested;
    public event Action? ConfirmRequested;
    public event Action? PaneLeftRequested;
    public event Action? PaneRightRequested;

    // D-pad-only counterparts to NextRequested/PreviousRequested (2026-11-11) — MainWindow needs the
    // triggers (LT/RT) to do something else entirely (see IncreaseThumbnailDensityRequested below)
    // instead of also nudging the grid cursor, but PhotoDetailWindow still needs both the D-pad *and*
    // the triggers to mean "next/previous photo" (its whole point, added earlier at the user's
    // request). Fired alongside NextRequested/PreviousRequested from the D-pad only, never from the
    // triggers, so MainWindow can subscribe to these instead of the ambiguous pair.
    public event Action? DirectionLeftRequested;
    public event Action? DirectionRightRequested;

    // Trigger-only: lets MainWindow use LT/RT to change the thumbnail grid's density (more/fewer,
    // smaller/bigger thumbnails — see MainViewModel.IncreaseThumbnailDensity/DecreaseThumbnailDensity)
    // instead of moving the grid cursor, per the user's request ("les gachettes pourrait augmenter ou
    // diminuer le nombre de colonne"). Fired alongside NextRequested/PreviousRequested from the
    // triggers only, so PhotoDetailWindow's existing trigger-based next/previous keeps working unchanged.
    public event Action? IncreaseThumbnailDensityRequested;
    public event Action? DecreaseThumbnailDensityRequested;

    /// <summary>
    /// Fires every poll tick with the right stick's deflection, each axis normalized to [-1, 1] (0 once
    /// inside <see cref="RightThumbDeadzone"/>) — real user request, to pan the "Lieux" map around
    /// (MainWindow only acts on this while that map is showing; unlike the D-pad/left-stick directions
    /// above, this fires unconditionally rather than being gated by mode here, since XInputGamepad has
    /// no notion of what's currently on screen). X/Y match XInput's own axis convention (right = positive
    /// X, up = positive Y) — MainWindow's own pan direction is unverified against a real controller, like
    /// the rest of this class.
    /// </summary>
    public event Action<double, double>? RightStickChanged;

    /// <summary>
    /// Fires every poll tick while A is held, with the hold progress from 0 (just pressed) to 1
    /// (slideshow about to start) — 0 again as soon as A is released. Lets the UI draw a filling
    /// circle around the A hint so holding it reads as "charging up" an action rather than doing
    /// nothing, per the user's explicit request.
    /// </summary>
    public event Action<double>? SlideshowHoldProgressChanged;

    /// <summary>
    /// When true, A's long-press slideshow toggle (see <see cref="HandleSlideshowHoldButton"/>) is
    /// disabled entirely — real bug report: starting a video during a running slideshow (a plain A
    /// press) could also stop the slideshow, because A's long-press gesture keeps counting for as long
    /// as the button stays down, regardless of what the short press already did (confirming/playing the
    /// video). PhotoDetailWindow sets this while the current asset is a video, since A already has a
    /// different, more frequent meaning there ("play this video") — D-pad up/down
    /// (<see cref="ToggleSlideshowRequested"/>'s other firing site) still starts/stops the slideshow
    /// deliberately in that case. Unverified against a real controller, like the rest of this class —
    /// reasoned from the code rather than reproduced on real hardware.
    /// </summary>
    public bool DisableSlideshowHold { get; set; }

    /// <summary>Call periodically (e.g. every 100ms) from a UI timer while the viewer is open.</summary>
    public void Poll()
    {
        while (_available)
        {
            try
            {
                if (CallXInputGetState((uint)0, out var state) != ErrorSuccess)
                {
                    _previousButtons = 0; // controller 0 not connected
                    return;
                }

                var buttons = state.Gamepad.Buttons;
                buttons |= DirectionsFromLeftThumbstick(state.Gamepad);

                FireOnPressOrRepeat(buttons, DPadRight, () => { NextRequested?.Invoke(); DirectionRightRequested?.Invoke(); });
                FireOnPressOrRepeat(buttons, DPadLeft, () => { PreviousRequested?.Invoke(); DirectionLeftRequested?.Invoke(); });
                FireOnPress(buttons, DPadUp, ToggleSlideshowRequested);
                FireOnPress(buttons, DPadDown, ToggleSlideshowRequested);
                FireOnPress(buttons, ButtonB, CloseRequested);
                FireOnPress(buttons, ButtonStart, StartRequested);
                FireOnPress(buttons, ButtonY, OpenInSystemPlayerRequested);
                FireOnPressOrRepeat(buttons, DPadUp, DirectionUpRequested);
                FireOnPressOrRepeat(buttons, DPadDown, DirectionDownRequested);
                FireOnPress(buttons, ButtonA, ConfirmRequested);
                FireOnPressOrRepeat(buttons, ShoulderLeft, PaneLeftRequested);
                FireOnPressOrRepeat(buttons, ShoulderRight, PaneRightRequested);
                HandleSlideshowHoldButton(buttons);
                _previousButtons = buttons;

                // Inverted from the first try at the user's explicit follow-up request: RT now
                // decreases density (fewer, bigger thumbnails), LT increases it (more, smaller).
                _rightTriggerHeldTicks = FireOnTriggerPressOrRepeat(state.Gamepad.RightTrigger, _rightTriggerHeldTicks,
                    () => { NextRequested?.Invoke(); DecreaseThumbnailDensityRequested?.Invoke(); });
                _leftTriggerHeldTicks = FireOnTriggerPressOrRepeat(state.Gamepad.LeftTrigger, _leftTriggerHeldTicks,
                    () => { PreviousRequested?.Invoke(); IncreaseThumbnailDensityRequested?.Invoke(); });

                var (rightStickX, rightStickY) = NormalizeRightThumbstick(state.Gamepad);
                RightStickChanged?.Invoke(rightStickX, rightStickY);

                return;
            }
            catch (DllNotFoundException)
            {
                _dllIndex++;
                if (_dllIndex > 2)
                {
                    _available = false;
                }
            }
            catch (EntryPointNotFoundException)
            {
                _available = false;
            }
        }
    }

    private int CallXInputGetState(uint dwUserIndex, out XInputState state) => _dllIndex switch
    {
        0 => XInputGetState14(dwUserIndex, out state),
        1 => XInputGetState13(dwUserIndex, out state),
        _ => XInputGetState910(dwUserIndex, out state),
    };

    /// <summary>Deadzone-applied, normalized to [-1, 1] on each axis — see <see cref="RightStickChanged"/>.</summary>
    private static (double X, double Y) NormalizeRightThumbstick(XInputGamepadState gamepad)
    {
        var x = Math.Abs(gamepad.ThumbRx) > RightThumbDeadzone ? gamepad.ThumbRx / ThumbstickMaxMagnitude : 0;
        var y = Math.Abs(gamepad.ThumbRy) > RightThumbDeadzone ? gamepad.ThumbRy / ThumbstickMaxMagnitude : 0;
        return (Math.Clamp(x, -1.0, 1.0), Math.Clamp(y, -1.0, 1.0));
    }

    private static ushort DirectionsFromLeftThumbstick(XInputGamepadState gamepad)
    {
        ushort directions = 0;
        if (gamepad.ThumbLx > LeftThumbDeadzone) directions |= DPadRight;
        if (gamepad.ThumbLx < -LeftThumbDeadzone) directions |= DPadLeft;
        if (gamepad.ThumbLy > LeftThumbDeadzone) directions |= DPadUp;
        if (gamepad.ThumbLy < -LeftThumbDeadzone) directions |= DPadDown;
        return directions;
    }

    private void FireOnPress(ushort current, ushort mask, Action? handler)
    {
        var wasDown = (_previousButtons & mask) != 0;
        var isDown = (current & mask) != 0;
        if (isDown && !wasDown)
        {
            handler?.Invoke();
        }
    }

    /// <summary>Like <see cref="FireOnPress"/>, but keeps firing at <see cref="RepeatIntervalTicks"/> while the button stays held, after an initial <see cref="RepeatInitialDelayTicks"/> delay.</summary>
    private void FireOnPressOrRepeat(ushort current, ushort mask, Action? handler)
    {
        var isDown = (current & mask) != 0;
        if (!isDown)
        {
            _heldTicks.Remove(mask);
            return;
        }

        var ticks = _heldTicks.GetValueOrDefault(mask, -1) + 1;
        _heldTicks[mask] = ticks;

        if (ShouldFireAtTick(ticks))
        {
            handler?.Invoke();
        }
    }

    /// <summary>Trigger equivalent of <see cref="FireOnPressOrRepeat"/> — triggers are an analog byte, not a bitmask, so the held/not-held state is tracked separately per trigger via the returned tick count (-1 = not held) rather than through <see cref="_heldTicks"/>.</summary>
    private static int FireOnTriggerPressOrRepeat(byte current, int previousHeldTicks, Action? handler)
    {
        if (current <= TriggerThreshold)
        {
            return -1;
        }

        var ticks = previousHeldTicks + 1;
        if (ShouldFireAtTick(ticks))
        {
            handler?.Invoke();
        }

        return ticks;
    }

    private static bool ShouldFireAtTick(int ticks) =>
        ticks == 0 || (ticks >= RepeatInitialDelayTicks && (ticks - RepeatInitialDelayTicks) % RepeatIntervalTicks == 0);

    private void HandleSlideshowHoldButton(ushort current)
    {
        if (DisableSlideshowHold)
        {
            if (_slideshowHoldTicks != -1)
            {
                _slideshowHoldTicks = -1;
                SlideshowHoldProgressChanged?.Invoke(0);
            }

            return;
        }

        var isDown = (current & ButtonA) != 0;
        if (!isDown)
        {
            if (_slideshowHoldTicks != -1)
            {
                _slideshowHoldTicks = -1;
                SlideshowHoldProgressChanged?.Invoke(0);
            }

            return;
        }

        if (_slideshowHoldTicks == -2)
        {
            return; // already fired this press — wait for release before arming again
        }

        _slideshowHoldTicks++;
        SlideshowHoldProgressChanged?.Invoke(Math.Min(1.0, (double)_slideshowHoldTicks / SlideshowHoldTicks));

        if (_slideshowHoldTicks >= SlideshowHoldTicks)
        {
            ToggleSlideshowRequested?.Invoke();
            _slideshowHoldTicks = -2;
        }
    }
}

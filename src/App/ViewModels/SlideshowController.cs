using System;

namespace App.ViewModels;

/// <summary>
/// Pure timing logic for the slideshow: advances every <see cref="IntervalSeconds"/>
/// of elapsed time. Driven by <see cref="Tick"/> rather than a real timer so it can
/// be unit-tested deterministically (no need to wait on a wall clock); the UI layer
/// wires a DispatcherTimer that calls Tick with the real elapsed time.
/// </summary>
public sealed class SlideshowController
{
    public double IntervalSeconds { get; set; } = 5;
    public bool IsRunning { get; private set; }

    public event Action? Advanced;

    private double _elapsedSeconds;

    public void Start()
    {
        IsRunning = true;
        _elapsedSeconds = 0;
    }

    public void Stop()
    {
        IsRunning = false;
        _elapsedSeconds = 0;
    }

    public void Toggle()
    {
        if (IsRunning)
        {
            Stop();
        }
        else
        {
            Start();
        }
    }

    /// <summary>Call with the real elapsed time since the previous tick; fires <see cref="Advanced"/> at most once per call.</summary>
    public void Tick(double deltaSeconds)
    {
        if (!IsRunning)
        {
            return;
        }

        _elapsedSeconds += deltaSeconds;
        if (_elapsedSeconds < IntervalSeconds)
        {
            return;
        }

        _elapsedSeconds = 0;
        Advanced?.Invoke();
    }
}

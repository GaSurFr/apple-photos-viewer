using System;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace App.ViewModels;

public static class PhotoDetailConverters
{
    // Geometry for the "hold X to start the slideshow" filling-circle indicator (see
    // XInputGamepad.SlideshowHoldProgressChanged) — a ring drawn around the X hint badge, swept
    // clockwise from 12 o'clock as the hold progresses from 0 to 1.
    private const double ArcRadius = 15;
    private const double ArcCenter = 16;

    public static readonly IValueConverter SlideshowHoldArc = new FuncValueConverter<double, Geometry?>(progress =>
    {
        var pathData = SlideshowHoldArcPathData(progress);
        return pathData is null ? null : Geometry.Parse(pathData);
    });

    private static string? SlideshowHoldArcPathData(double progress)
    {
        if (progress <= 0)
        {
            return null;
        }

        // An SVG/WPF-style arc segment can't describe a full 360° sweep in one command (start and end
        // point would coincide, which is degenerate) — capped just under a full circle; by the time
        // progress reaches 1 the slideshow has already started and this resets to 0 anyway.
        var clamped = Math.Min(progress, 0.9999);
        var startAngle = -Math.PI / 2;
        var endAngle = startAngle + (clamped * 2 * Math.PI);

        var startX = ArcCenter + (ArcRadius * Math.Cos(startAngle));
        var startY = ArcCenter + (ArcRadius * Math.Sin(startAngle));
        var endX = ArcCenter + (ArcRadius * Math.Cos(endAngle));
        var endY = ArcCenter + (ArcRadius * Math.Sin(endAngle));
        var isLargeArc = clamped > 0.5 ? 1 : 0;

        return FormattableString.Invariant(
            $"M {startX:F2},{startY:F2} A {ArcRadius:F2},{ArcRadius:F2} 0 {isLargeArc} 1 {endX:F2},{endY:F2}");
    }
}

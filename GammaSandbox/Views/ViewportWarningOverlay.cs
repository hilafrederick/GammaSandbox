using System;
using System.Globalization;
using Avalonia;
using Avalonia.Media;

namespace GammaSandbox.Views;

internal static class ViewportWarningOverlay
{
    internal static readonly Color AlertRed = Color.Parse("#EF4444");
    internal static readonly Color AlertRedLight = Color.Parse("#DC2626");

    private static readonly Typeface s_boldFace = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
    private static readonly Typeface s_regularFace = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);

    internal static Rect DrawBanner(
        DrawingContext context,
        double anchorX,
        double topY,
        bool alignRight,
        double maxWidth,
        string summaryMessage,
        int issueCount,
        bool isLight)
    {
        if (maxWidth < 160.0 || string.IsNullOrWhiteSpace(summaryMessage))
            return default;

        const double padX = 10.0;
        const double padY = 7.0;
        const double gapY = 2.0;

        string title = issueCount > 1
            ? $"⚠ GEOMETRY CLASH ({issueCount})"
            : "⚠ GEOMETRY CLASH";

        Color bgColor = isLight
            ? Color.FromArgb(242, 254, 242, 242)
            : Color.FromArgb(236, 42, 11, 18);
        Color borderColor = isLight ? Color.Parse("#DC2626") : Color.Parse("#EF4444");
        Color titleColor = isLight ? Color.Parse("#991B1B") : Color.Parse("#FCA5A5");
        Color detailColor = isLight ? Color.Parse("#B91C1C") : Color.Parse("#FECACA");

        double maxTextW = Math.Max(120.0, maxWidth - padX * 2.0);
        var titleFmt = new FormattedText(title, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            s_boldFace, 10.5, new SolidColorBrush(titleColor));
        if (titleFmt.Width > maxTextW)
            titleFmt.MaxTextWidth = maxTextW;

        var detailFmt = new FormattedText(summaryMessage, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            s_regularFace, 10.0, new SolidColorBrush(detailColor))
        {
            MaxTextWidth = maxTextW,
            MaxLineCount = 2,
            Trimming = TextTrimming.CharacterEllipsis
        };

        double contentW = Math.Max(titleFmt.Width, detailFmt.Width);
        double boxW = Math.Min(maxWidth, contentW + padX * 2.0);
        double boxH = padY * 2.0 + titleFmt.Height + gapY + detailFmt.Height;
        double left = alignRight ? anchorX - boxW : anchorX;

        var rect = new Rect(left, topY, boxW, boxH);
        context.DrawRectangle(new SolidColorBrush(bgColor), new Pen(new SolidColorBrush(borderColor), 1.3), rect, 6, 6);
        context.DrawText(titleFmt, new Point(left + padX, topY + padY));
        context.DrawText(detailFmt, new Point(left + padX, topY + padY + titleFmt.Height + gapY));
        return rect;
    }
}

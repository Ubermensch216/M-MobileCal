using DeskCal.Core;
using Microsoft.Maui.Graphics;
using MobileCal.App.Pages;
using MobileCal.Services;
using Font = Microsoft.Maui.Graphics.Font;

namespace MobileCal.App.Controls;

/// <summary>
/// Draws the month grid directly (one GraphicsView instead of ~42 × n child views): date, lunar date, holiday/term, event bars and
/// to-do lines per cell. Hit testing maps a touch to a date.
/// </summary>
public sealed class MonthDrawable : IDrawable
{
    public CalendarMonth? Month { get; set; }
    public bool Dark { get; set; }
    public bool Compact { get; set; }
    public DateOnly? Selected { get; set; }
    public float RowHeight { get; set; } = 96;
    /// <summary>The settings' text size (a canvas does not follow the activity's font scale).</summary>
    public float TextScale { get; set; } = 1;

    private float _lastRowHeight = 96;

    // ICanvas.Font/FontSize can only be set, not read: remember what was set to measure text
    private Font _font = Font.Default;
    private float _fontSize = 12;

    private const float Pad = 3;
    private const float Fit = 0.94f;      // drawn text can come out a little wider than measured, and would wrap
    private float DateSize => 13 * TextScale;
    private float SmallSize => 9.5f * TextScale;
    private float LineSize => 10.5f * TextScale;
    private float LineHeight => 14 * TextScale;

    private static readonly Color Red = Ui.Red, Blue = Ui.Blue, Green = Ui.Green, Accent = Ui.Accent;

    private Color Text => Dark ? Color.FromArgb("#E5E7EB") : Color.FromArgb("#111827");
    private Color Muted => Dark ? Color.FromArgb("#6B7280") : Color.FromArgb("#9CA3AF");
    private Color Grid => Dark ? Color.FromArgb("#374151") : Color.FromArgb("#E5E7EB");

    public void Draw(ICanvas canvas, RectF rect)
    {
        if (Month is not { } m || m.Rows <= 0) return;
        float w = rect.Width / 7;
        float rowH = rect.Height > 0 ? rect.Height / m.Rows : RowHeight;
        _lastRowHeight = rowH;
        canvas.Antialias = true;
        for (int i = 0; i < m.Cells.Count; i++)
        {
            var cell = m.Cells[i];
            var r = new RectF(rect.X + (i % 7) * w, rect.Y + (i / 7) * rowH, w, rowH);
            canvas.SaveState();
            canvas.ClipRectangle(r);
            if (Compact) DrawCompactCell(canvas, r, cell);
            else DrawCell(canvas, r, cell);
            canvas.RestoreState();
        }
        if (!Compact)
        {
            canvas.StrokeColor = Grid;
            canvas.StrokeSize = 0.5f;
            for (int row = 0; row <= m.Rows; row++) canvas.DrawLine(rect.X, rect.Y + row * rowH, rect.Right, rect.Y + row * rowH);
        }
    }

    private void DrawCompactCell(ICanvas c, RectF r, DayCell cell)
    {
        float alpha = cell.InMonth ? 1f : 0.32f;
        bool isSelected = Selected == cell.Date;
        if (Ui.ParseColor(cell.Background) is { } background)
        {
            c.FillColor = background.WithAlpha(0.25f * alpha);
            c.FillRectangle(r);
        }

        Color dateColor = cell.IsRedDay ? Red : cell.Date.DayOfWeek == DayOfWeek.Saturday ? Blue : Text;
        float circleSize = Math.Min(Math.Min(r.Width - 6, r.Height * 0.58f), 28 * TextScale);
        float cx = r.Center.X;
        float cy = r.Y + Math.Max(circleSize / 2 + 2, r.Height * 0.36f);
        var dateRect = new RectF(cx - circleSize / 2, cy - circleSize / 2, circleSize, circleSize);

        if (cell.IsToday)
        {
            c.FillColor = Red;
            c.FillEllipse(dateRect);
            dateColor = Colors.White;
            if (isSelected)
            {
                c.StrokeColor = Accent;
                c.StrokeSize = 2f;
                c.DrawEllipse(dateRect.X - 2, dateRect.Y - 2, dateRect.Width + 4, dateRect.Height + 4);
            }
        }
        else if (isSelected)
        {
            c.FillColor = Accent.WithAlpha(0.18f);
            c.FillEllipse(dateRect);
            c.StrokeColor = Accent;
            c.StrokeSize = 1.4f;
            c.DrawEllipse(dateRect);
        }

        c.Font = _font = new Font("OpenSansSemibold");
        c.FontSize = _fontSize = Math.Min(DateSize, circleSize * 0.56f);
        c.FontColor = dateColor.WithAlpha(alpha);
        c.DrawString(cell.Date.Day.ToString(System.Globalization.CultureInfo.InvariantCulture), dateRect, HorizontalAlignment.Center, VerticalAlignment.Center);

        // colored dots for events and to-dos below the date number
        var dots = new List<Color>();
        foreach (var e in cell.Events)
        {
            var col = Ui.ParseColor(cell.ColorOf(e.Event)) ?? Accent;
            dots.Add(e.Event.Done ? col.WithAlpha(0.4f) : col);
            if (dots.Count == 4) break;
        }
        if (dots.Count < 4)
        {
            foreach (var it in cell.Items.Where(i => !i.IsJournal))
            {
                var col = Ui.ParseColor(it.TextColor) ?? Muted;
                dots.Add(it.Done ? col.WithAlpha(0.4f) : col);
                if (dots.Count == 4) break;
            }
        }
        if (dots.Count > 0)
        {
            float dotR = Math.Min(2.4f * TextScale, 3.2f);
            float spacing = dotR * 2.8f;
            float totalW = (dots.Count - 1) * spacing;
            float startX = cx - totalW / 2;
            float dotY = Math.Min(r.Bottom - dotR - 2, dateRect.Bottom + dotR + 4);
            for (int i = 0; i < dots.Count; i++)
            {
                c.FillColor = dots[i].WithAlpha(alpha);
                c.FillCircle(startX + i * spacing, dotY, dotR);
            }
        }
    }

    private void DrawCell(ICanvas c, RectF r, DayCell cell)
    {
        float alpha = cell.InMonth ? 1f : 0.35f;
        if (Ui.ParseColor(cell.Background) is { } background)
        {
            c.FillColor = background.WithAlpha(0.35f * alpha);      // light enough for the text in both themes
            c.FillRectangle(r);
        }
        if (Selected == cell.Date)
        {
            c.FillColor = Accent.WithAlpha(0.12f);
            c.FillRectangle(r);
        }

        // date number (today in a filled circle)
        Color dateColor = cell.IsRedDay ? Red : cell.Date.DayOfWeek == DayOfWeek.Saturday ? Blue : Text;
        float dateHeight = 18 * TextScale;
        var dateRect = new RectF(r.X + Pad, r.Y + Pad, 22 + 8 * (TextScale - 1), dateHeight);
        if (cell.IsToday)
        {
            c.FillColor = Accent;
            c.FillRoundedRectangle(dateRect, dateHeight / 2);
            dateColor = Colors.White;
        }
        c.Font = _font = new Font("OpenSansSemibold");
        c.FontSize = _fontSize = DateSize;
        c.FontColor = dateColor.WithAlpha(alpha);
        c.DrawString(cell.Date.Day.ToString(System.Globalization.CultureInfo.InvariantCulture), dateRect, HorizontalAlignment.Center, VerticalAlignment.Center);

        // lunar date at the right of the date line
        c.Font = _font = Font.Default;
        if (cell.LunarText is { } lunar)
        {
            var room = new RectF(dateRect.Right - 1, r.Y + Pad, r.Right - dateRect.Right, dateHeight);
            // the narrow space beside a large date: shrink the lunar date rather than cut it to "1…"
            float needed = c.GetStringSize(lunar, _font, SmallSize).Width;
            c.FontSize = _fontSize = needed > room.Width * Fit ? SmallSize * room.Width * 0.85f / needed : SmallSize;
            c.FontColor = Muted.WithAlpha(alpha);
            DrawLine(c, lunar, room, HorizontalAlignment.Right);
        }

        float y = r.Y + Pad + dateHeight + 1;
        if (cell.Annotation is { } note)
        {
            c.FontSize = _fontSize = SmallSize;
            c.FontColor = (cell.Info.HolidayName is not null ? Red : cell.Info.FestivalName is not null ? Ui.Orange : Green).WithAlpha(alpha);
            DrawLine(c, note, new RectF(r.X + Pad, y, r.Width - 2 * Pad, 12 * TextScale));
            y += 12 * TextScale;
        }

        // events as coloured bars, then open/done to-dos; "+n" when they do not fit
        var lines = new List<(string Text, Color? Bar, bool Done, Color? TextColor)>();
        foreach (var e in cell.Events)
            lines.Add(((e.StartTime is { } t && e.Date == cell.Date ? Texts.Time(t) + " " : "") + e.Event.Title, Ui.ParseColor(cell.ColorOf(e.Event)) ?? Accent, e.Event.Done, null));
        foreach (var it in cell.Items.Where(i => !i.IsJournal))
            lines.Add((it.Content.Split('\n')[0], null, it.Done, Ui.ParseColor(it.TextColor)));

        int fit = Math.Max(0, (int)((r.Bottom - y - 2) / LineHeight));
        int shown = lines.Count > fit ? Math.Max(0, fit - 1) : lines.Count;
        c.FontSize = _fontSize = LineSize;
        for (int i = 0; i < shown; i++)
        {
            var (text, bar, done, textColor) = lines[i];
            var lr = new RectF(r.X + 2, y, r.Width - 4, LineHeight - 1);
            if (bar is not null)
            {
                c.FillColor = bar.WithAlpha((done ? 0.35f : 0.85f) * alpha);
                c.FillRoundedRectangle(lr, 3);
                c.FontColor = Colors.White.WithAlpha(alpha);
            }
            else c.FontColor = (done ? Muted : textColor ?? Text).WithAlpha(alpha);
            var tr = new RectF(lr.X + 2, lr.Y, lr.Width - 3, lr.Height);
            DrawLine(c, bar is null ? (done ? "✓" : "•") + text : text, tr);
            if (done && bar is null)
            {
                c.StrokeColor = Muted.WithAlpha(alpha);
                c.StrokeSize = 0.8f;
                c.DrawLine(tr.X + 8, tr.Center.Y, Math.Min(tr.Right, tr.X + 8 + c.GetStringSize(text, _font, _fontSize).Width), tr.Center.Y);
            }
            y += LineHeight;
        }
        if (shown < lines.Count)
        {
            c.FontColor = Muted.WithAlpha(alpha);
            c.FontSize = _fontSize = SmallSize;
            c.DrawString($"+{lines.Count - shown}", new RectF(r.X + Pad, y, r.Width - 2 * Pad, LineHeight), HorizontalAlignment.Left, VerticalAlignment.Center);
        }
    }

    /// <summary>Draw one line, cut with an ellipsis where it would leave the rectangle (DrawString would wrap it onto more lines).</summary>
    private void DrawLine(ICanvas c, string text, RectF r, HorizontalAlignment h = HorizontalAlignment.Left)
    {
        text = text.Replace('\n', ' ').Replace(' ', '\u00A0');      // no wrapping at spaces
        float limit = r.Width * Fit;
        if (c.GetStringSize(text, _font, _fontSize).Width > limit)
        {
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (c.GetStringSize(text[..mid] + "…", _font, _fontSize).Width <= limit) lo = mid; else hi = mid - 1;
            }
            text = lo == 0 ? "" : text[..lo] + "…";
        }
        c.DrawString(text, new RectF(r.X, r.Y + 1, r.Width, r.Height), h, VerticalAlignment.Top, TextFlow.ClipBounds);
    }

    public DateOnly? HitTest(PointF p, float width, float height = 0)
    {
        if (Month is not { } m || width <= 0 || m.Rows <= 0) return null;
        float rowH = height > 0 ? height / m.Rows : _lastRowHeight;
        if (rowH <= 0) return null;
        int col = (int)(p.X / (width / 7)), row = (int)(p.Y / rowH);
        int i = row * 7 + col;
        return col is >= 0 and < 7 && row >= 0 && i < m.Cells.Count ? m.Cells[i].Date : null;
    }
}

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
    public DateOnly? Selected { get; set; }
    public float RowHeight { get; set; } = 96;

    // ICanvas.Font/FontSize can only be set, not read: remember what was set to measure text
    private Font _font = Font.Default;
    private float _fontSize = 12;

    private const float DateSize = 13, SmallSize = 9.5f, LineSize = 10.5f, LineHeight = 14, Pad = 3;

    private static readonly Color Red = Ui.Red, Blue = Ui.Blue, Green = Ui.Green, Accent = Ui.Accent;

    private Color Text => Dark ? Color.FromArgb("#E5E7EB") : Color.FromArgb("#111827");
    private Color Muted => Dark ? Color.FromArgb("#6B7280") : Color.FromArgb("#9CA3AF");
    private Color Grid => Dark ? Color.FromArgb("#374151") : Color.FromArgb("#E5E7EB");

    public void Draw(ICanvas canvas, RectF rect)
    {
        if (Month is not { } m) return;
        float w = rect.Width / 7;
        canvas.Antialias = true;
        for (int i = 0; i < m.Cells.Count; i++)
        {
            var cell = m.Cells[i];
            var r = new RectF(rect.X + (i % 7) * w, rect.Y + (i / 7) * RowHeight, w, RowHeight);
            canvas.SaveState();
            canvas.ClipRectangle(r);
            DrawCell(canvas, r, cell);
            canvas.RestoreState();
        }
        canvas.StrokeColor = Grid;
        canvas.StrokeSize = 0.5f;
        for (int row = 0; row <= m.Rows; row++) canvas.DrawLine(rect.X, rect.Y + row * RowHeight, rect.Right, rect.Y + row * RowHeight);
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
        var dateRect = new RectF(r.X + Pad, r.Y + Pad, 22, 18);
        if (cell.IsToday)
        {
            c.FillColor = Accent;
            c.FillRoundedRectangle(dateRect, 9);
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
            c.FontSize = _fontSize = SmallSize;
            c.FontColor = Muted.WithAlpha(alpha);
            DrawLine(c, lunar, new RectF(r.X + 26, r.Y + Pad, r.Width - 28, 18), HorizontalAlignment.Right);
        }

        float y = r.Y + Pad + 19;
        if (cell.Annotation is { } note)
        {
            c.FontSize = _fontSize = SmallSize;
            c.FontColor = (cell.Info.HolidayName is not null ? Red : cell.Info.FestivalName is not null ? Ui.Orange : Green).WithAlpha(alpha);
            DrawLine(c, note, new RectF(r.X + Pad, y, r.Width - 2 * Pad, 12));
            y += 12;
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
        text = text.Replace('\n', ' ');
        if (c.GetStringSize(text, _font, _fontSize).Width > r.Width)
        {
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (c.GetStringSize(text[..mid] + "…", _font, _fontSize).Width <= r.Width) lo = mid; else hi = mid - 1;
            }
            text = lo == 0 ? "" : text[..lo] + "…";
        }
        c.DrawString(text, new RectF(r.X, r.Y + 1, r.Width, r.Height), h, VerticalAlignment.Top, TextFlow.ClipBounds);
    }

    public DateOnly? HitTest(PointF p, float width)
    {
        if (Month is not { } m || width <= 0) return null;
        int col = (int)(p.X / (width / 7)), row = (int)(p.Y / RowHeight);
        int i = row * 7 + col;
        return col is >= 0 and < 7 && row >= 0 && i < m.Cells.Count ? m.Cells[i].Date : null;
    }
}

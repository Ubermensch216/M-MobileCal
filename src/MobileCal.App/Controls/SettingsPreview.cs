using DeskCal.Core;
using MobileCal.App.Pages;
using MobileCal.Services;
using Font = Microsoft.Maui.Graphics.Font;

namespace MobileCal.App.Controls;

/// <summary>
/// The sample at the top of the settings screen: the month widget on a wallpaper, in the chosen theme, text size and background
/// opacity. Two weeks around today with made-up events (never the user's own), drawn by the same code as the month screen.
/// </summary>
public sealed class SettingsPreview : IDrawable
{
    private readonly MonthDrawable _weeks = new();

    public bool Dark { get; set; }
    public float TextScale { get; set; } = 1;
    /// <summary>Opacity of the widget background, 0..1.</summary>
    public float Opacity { get; set; } = 1;

    public SettingsPreview(AppServices app, DayOfWeek firstDay)
    {
        var today = app.Today;
        var start = BoardLayout.StartOfWeek(today, firstDay);
        var samples = new[]
        {
            Sample(today, "회의", "#2F54EB"),
            Sample(today, "장보기", "#0B8A00"),
            Sample(today.AddDays(2), "약속", "#FB8C00"),
            Sample(start.AddDays(8), "여행", "#8B5CF6"),
        };
        var cells = Enumerable.Range(0, 14).Select(i =>
        {
            var date = start.AddDays(i);
            return new DayCell(date, true, date == today, app.Days.Get(date), samples.Where(s => s.CoversDay(date)).ToList(), []);
        }).ToList();
        _weeks.Month = new CalendarMonth(today.Year, today.Month, firstDay, cells);
    }

    private static EventOccurrence Sample(DateOnly date, string title, string color)
    {
        var entry = new EventEntry("preview-" + title, title, "", CalendarMonth.Day(date), null, true, null, null, null, 0, color, 0, 0);
        return new EventOccurrence(entry, date, date, null, null);
    }

    public void Draw(ICanvas canvas, RectF rect)
    {
        if (_weeks.Month is not { } month) return;
        canvas.Antialias = true;

        // a busy "wallpaper", so that transparency is visible
        canvas.SaveState();
        var clip = new PathF();
        clip.AppendRoundedRectangle(rect, 16);
        canvas.ClipPath(clip);
        canvas.SaveState();
        canvas.SetFillPaint(new LinearGradientPaint
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
            GradientStops = [new PaintGradientStop(0, Color.FromArgb("#1E3A8A")), new PaintGradientStop(0.55f, Color.FromArgb("#7C3AED")), new PaintGradientStop(1, Color.FromArgb("#F59E0B"))],
        }, rect);
        canvas.FillRectangle(rect);
        canvas.RestoreState();
        canvas.FillColor = Colors.White.WithAlpha(0.28f);
        canvas.FillCircle(rect.X + rect.Width * 0.18f, rect.Y + rect.Height * 0.72f, rect.Height * 0.3f);
        canvas.FillCircle(rect.X + rect.Width * 0.82f, rect.Y + rect.Height * 0.2f, rect.Height * 0.22f);
        canvas.RestoreState();

        var card = rect.Inflate(-10, -10);
        canvas.FillColor = Color.FromArgb(Dark ? "#1F2937" : "#FFFFFF").WithAlpha(Opacity);
        canvas.FillRoundedRectangle(card, 14);

        var text = Color.FromArgb(Dark ? "#E5E7EB" : "#111827");
        var muted = Color.FromArgb(Dark ? "#8B93A1" : "#9CA3AF");
        float header = 28 * TextScale, weekdays = 16 * TextScale;
        canvas.Font = new Font("OpenSansSemibold");
        canvas.FontSize = 16 * TextScale;
        canvas.FontColor = text;
        canvas.DrawString($"{month.Month}월", new RectF(card.X + 12, card.Y + 2, card.Width / 2, header), HorizontalAlignment.Left, VerticalAlignment.Center);
        canvas.FontColor = Ui.Accent;
        canvas.DrawString("‹   ›   +", new RectF(card.Center.X, card.Y + 2, card.Width / 2 - 12, header), HorizontalAlignment.Right, VerticalAlignment.Center);

        var grid = new RectF(card.X + 4, card.Y + header + weekdays, card.Width - 8, card.Height - header - weekdays - 6);
        canvas.Font = Font.Default;
        canvas.FontSize = 11 * TextScale;
        for (int i = 0; i < 7; i++)
        {
            var day = (DayOfWeek)(((int)month.FirstDay + i) % 7);
            canvas.FontColor = day == DayOfWeek.Sunday ? Ui.Red : day == DayOfWeek.Saturday ? Ui.Blue : muted;
            canvas.DrawString(Texts.Weekday(day), new RectF(grid.X + i * grid.Width / 7, card.Y + header, grid.Width / 7, weekdays), HorizontalAlignment.Center, VerticalAlignment.Center);
        }

        _weeks.Dark = Dark;
        _weeks.TextScale = TextScale;
        _weeks.RowHeight = grid.Height / month.Rows;
        _weeks.Draw(canvas, grid);
    }
}

using Microsoft.Maui.Graphics;
using Font = Microsoft.Maui.Graphics.Font;

namespace MobileCal.App.Controls;

/// <summary>
/// A smooth 5-row vertical wheel picker drawn with GraphicsView: supports vertical drag with momentum,
/// snap-to-center animation, tap-to-step on visible rows, and optional wrap-around (e.g., months 1..12).
/// </summary>
public sealed class WheelPicker : GraphicsView
{
    private const float RowHeight = 42f;
    private const int VisibleRows = 5;

    private readonly WheelDrawable _drawable;
    private double _offset;
    private double _dragStartOffset;
    private double _lastTotalY;
    private long _lastTicks;
    private double _velocity;      // items per second
    private bool _dragging;

    public WheelPicker(IReadOnlyList<string> items, int initialIndex, bool wrap = false)
    {
        Items = items;
        Wrap = wrap;
        _offset = ClampOrWrap(initialIndex);
        _drawable = new WheelDrawable(this);
        Drawable = _drawable;
        HeightRequest = RowHeight * VisibleRows;
        HorizontalOptions = LayoutOptions.Fill;
        VerticalOptions = LayoutOptions.Center;

        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnPanUpdated;
        GestureRecognizers.Add(pan);

        var tap = new TapGestureRecognizer();
        tap.Tapped += OnTapped;
        GestureRecognizers.Add(tap);
    }

    public IReadOnlyList<string> Items { get; }
    public bool Wrap { get; }

    public bool Dark
    {
        get => _drawable.Dark;
        set { _drawable.Dark = value; Invalidate(); }
    }

    public float TextScale
    {
        get => _drawable.TextScale;
        set { _drawable.TextScale = value; Invalidate(); }
    }

    public int SelectedIndex
    {
        get => NormalizeIndex((int)Math.Round(_offset));
        set
        {
            this.AbortAnimation("WheelSnap");
            _offset = ClampOrWrap(value);
            Invalidate();
        }
    }

    internal double Offset => _offset;

    private double ClampOrWrap(double v) =>
        Wrap ? v : Math.Clamp(v, 0, Math.Max(0, Items.Count - 1));

    internal int NormalizeIndex(int index)
    {
        int n = Items.Count;
        if (n == 0) return 0;
        if (!Wrap) return Math.Clamp(index, 0, n - 1);
        int m = index % n;
        return m < 0 ? m + n : m;
    }

    private void OnPanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                this.AbortAnimation("WheelSnap");
                _dragging = true;
                _dragStartOffset = _offset;
                _lastTotalY = 0;
                _lastTicks = Environment.TickCount64;
                _velocity = 0;
                break;

            case GestureStatus.Running:
                if (!_dragging) return;
                long now = Environment.TickCount64;
                double dt = (now - _lastTicks) / 1000.0;
                if (dt > 0.004)
                {
                    double dy = e.TotalY - _lastTotalY;
                    double instVel = -(dy / RowHeight) / dt;
                    _velocity = _velocity * 0.4 + instVel * 0.6;
                    _lastTotalY = e.TotalY;
                    _lastTicks = now;
                }
                _offset = ClampOrWrap(_dragStartOffset - e.TotalY / RowHeight);
                Invalidate();
                break;

            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                if (!_dragging) return;
                _dragging = false;
                double glide = Math.Clamp(_velocity * 0.14, -7, 7);
                double target = Math.Round(ClampOrWrap(_offset + glide));
                AnimateTo(target);
                break;
        }
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (_dragging || e.GetPosition(this) is not { } p) return;
        int delta = (int)Math.Floor(p.Y / RowHeight) - (VisibleRows / 2);
        if (delta == 0) return;
        double target = Math.Round(ClampOrWrap(_offset + delta));
        AnimateTo(target);
    }

    private void AnimateTo(double target)
    {
        double start = _offset;
        if (Math.Abs(target - start) < 0.001)
        {
            _offset = Wrap ? NormalizeIndex((int)Math.Round(target)) : target;
            Invalidate();
            return;
        }
        uint duration = (uint)Math.Clamp(120 + Math.Abs(target - start) * 35, 130, 300);
        var anim = new Animation(v =>
        {
            _offset = start + (target - start) * v;
            Invalidate();
        });
        anim.Commit(this, "WheelSnap", 16, duration, Easing.CubicOut, (_, cancelled) =>
        {
            if (!cancelled)
            {
                _offset = Wrap ? NormalizeIndex((int)Math.Round(target)) : ClampOrWrap(Math.Round(target));
                Invalidate();
            }
        });
    }

    private sealed class WheelDrawable(WheelPicker owner) : IDrawable
    {
        public bool Dark { get; set; }
        public float TextScale { get; set; } = 1f;

        public void Draw(ICanvas canvas, RectF rect)
        {
            if (owner.Items.Count == 0) return;
            canvas.Antialias = true;
            float centerY = rect.Height / 2f;
            int baseIdx = (int)Math.Floor(owner.Offset);
            double frac = owner.Offset - baseIdx;
            Color fg = Dark ? Color.FromArgb("#F3F4F6") : Color.FromArgb("#111827");

            for (int d = -3; d <= 3; d++)
            {
                int raw = baseIdx + d;
                if (!owner.Wrap && (raw < 0 || raw >= owner.Items.Count)) continue;

                float dist = (float)(d - frac);
                float y = centerY + dist * RowHeight;
                if (y < -RowHeight || y > rect.Height + RowHeight) continue;

                float absDist = Math.Abs(dist);
                float alpha = absDist < 0.5f ? 1f : absDist < 1.5f ? 0.45f : 0.24f;
                bool isCenter = absDist < 0.45f;

                canvas.Font = isCenter ? new Font("OpenSansSemibold") : Font.Default;
                canvas.FontSize = (isCenter ? 19f : 17f) * Math.Min(TextScale, 1.15f);
                canvas.FontColor = fg.WithAlpha(alpha);

                string label = owner.Items[owner.NormalizeIndex(raw)];
                canvas.DrawString(label, new RectF(rect.X, y - RowHeight / 2f, rect.Width, RowHeight),
                    HorizontalAlignment.Center, VerticalAlignment.Center);
            }
        }
    }
}

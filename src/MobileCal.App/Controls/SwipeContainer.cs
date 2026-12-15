using Android.Content;
using Android.Views;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using View = Microsoft.Maui.Controls.View;

namespace MobileCal.App.Controls;

public enum SwipeAxis
{
    Horizontal,
    VerticalDown,
}

/// <summary>
/// A Grid container with Android-level touch interception so horizontal swipes (left/right)
/// and downward dismiss swipes (when the inner ScrollView is at its top, or started outside it)
/// work seamlessly over scrollable and clickable child views.
/// </summary>
public sealed class SwipeContainer : Grid
{
    public Func<bool>? CanStartGesture { get; set; }

    /// <summary>Optional inner ScrollView: downward drags starting inside it only dismiss when scrolled to top.</summary>
    public ScrollView? ScrollableChild { get; set; }

    /// <summary>Optional text input view: horizontal drags starting inside it while focused are left to text editing.</summary>
    public View? InputChild { get; set; }

    public event Action<SwipeAxis, double>? SwipeMoved;
    public event Action<SwipeAxis, double, double, bool>? SwipeEnded;

    internal void RaiseSwipeMoved(SwipeAxis axis, double deltaDp) => SwipeMoved?.Invoke(axis, deltaDp);
    internal void RaiseSwipeEnded(SwipeAxis axis, double deltaDp, double velocityDpPerSec, bool canceled) =>
        SwipeEnded?.Invoke(axis, deltaDp, velocityDpPerSec, canceled);
}

public sealed class SwipeContainerHandler : LayoutHandler
{
    protected override LayoutViewGroup CreatePlatformView()
    {
        if (VirtualView is null)
            throw new InvalidOperationException($"{nameof(VirtualView)} must be set to create a {nameof(SwipeLayoutViewGroup)}.");

        var viewGroup = new SwipeLayoutViewGroup(Context!)
        {
            CrossPlatformLayout = VirtualView,
            Owner = VirtualView as SwipeContainer,
        };
        return viewGroup;
    }

    protected override void ConnectHandler(LayoutViewGroup platformView)
    {
        base.ConnectHandler(platformView);
        if (platformView is SwipeLayoutViewGroup swipe)
            swipe.Owner = VirtualView as SwipeContainer;
    }

    protected override void DisconnectHandler(LayoutViewGroup platformView)
    {
        if (platformView is SwipeLayoutViewGroup swipe)
            swipe.Owner = null;
        base.DisconnectHandler(platformView);
    }

    private sealed class SwipeLayoutViewGroup : LayoutViewGroup
    {
        private enum DragMode { None, Horizontal, VerticalDown, PassThrough }

        private readonly int _touchSlop;
        private readonly float _density;

        private DragMode _mode;
        private int _activePointerId = -1;
        private float _downRawX, _downRawY;
        private float _lastRawX, _lastRawY;
        private long _lastTicks;
        private double _velocityDpPerSec;
        private bool _startedInScroll;
        private bool _startedInFocusedInput;

        public SwipeLayoutViewGroup(Context context) : base(context)
        {
            _touchSlop = ViewConfiguration.Get(context)?.ScaledTouchSlop ?? 24;
            _density = context.Resources?.DisplayMetrics?.Density is > 0f and var d ? d : 1f;
        }

        public SwipeContainer? Owner { get; set; }

        public override bool OnInterceptTouchEvent(MotionEvent? e)
        {
            if (e is null) return base.OnInterceptTouchEvent(e);

            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    BeginTouch(e);
                    return false;

                case MotionEventActions.Move:
                    if (_mode == DragMode.PassThrough) return false;
                    if (_mode is DragMode.Horizontal or DragMode.VerticalDown) return true;
                    if (e.PointerCount > 1 || e.GetPointerId(0) != _activePointerId) return false;
                    if (TryLockDrag(e))
                    {
                        Parent?.RequestDisallowInterceptTouchEvent(true);
                        EmitMove(e);
                        return true;
                    }
                    return false;

                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    ResetTouch();
                    return false;
            }

            return base.OnInterceptTouchEvent(e);
        }

        public override bool OnTouchEvent(MotionEvent? e)
        {
            if (e is null) return base.OnTouchEvent(e);

            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    if (Owner?.CanStartGesture is { } canStart && !canStart())
                        return false;
                    BeginTouch(e);
                    return true;

                case MotionEventActions.Move:
                    if (_mode == DragMode.PassThrough) return false;
                    if (_mode == DragMode.None)
                    {
                        if (e.PointerCount > 1 || e.GetPointerId(0) != _activePointerId) return true;
                        if (TryLockDrag(e))
                        {
                            Parent?.RequestDisallowInterceptTouchEvent(true);
                            EmitMove(e);
                        }
                        return true;
                    }
                    if (e.PointerCount > 0 && e.GetPointerId(0) == _activePointerId)
                        EmitMove(e);
                    return true;

                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    if (_mode is DragMode.Horizontal or DragMode.VerticalDown)
                        EmitEnd(e, e.ActionMasked == MotionEventActions.Cancel);
                    ResetTouch();
                    return true;
            }

            return base.OnTouchEvent(e);
        }

        private void BeginTouch(MotionEvent e)
        {
            _mode = DragMode.None;
            _activePointerId = e.GetPointerId(0);
            _downRawX = _lastRawX = e.RawX;
            _downRawY = _lastRawY = e.RawY;
            _lastTicks = Environment.TickCount64;
            _velocityDpPerSec = 0;
            _startedInScroll = IsPointInsideView(Owner?.ScrollableChild, e.RawX, e.RawY);
            _startedInFocusedInput = Owner?.InputChild is { IsFocused: true } input
                && IsPointInsideView(input, e.RawX, e.RawY);
        }

        private bool TryLockDrag(MotionEvent e)
        {
            if (Owner is not { } owner) return false;
            if (owner.CanStartGesture is { } canStart && !canStart())
            {
                _mode = DragMode.PassThrough;
                return false;
            }

            float dx = e.RawX - _downRawX;
            float dy = e.RawY - _downRawY;
            float absDx = Math.Abs(dx);
            float absDy = Math.Abs(dy);

            if (absDx < _touchSlop && absDy < _touchSlop)
                return false;

            if (absDx > absDy * 1.15f)
            {
                if (_startedInFocusedInput)
                {
                    _mode = DragMode.PassThrough;
                    return false;
                }
                _mode = DragMode.Horizontal;
                return true;
            }

            if (dy > 0 && absDy > absDx * 1.15f)
            {
                if (_startedInScroll && ScrollViewCanScrollUp())
                {
                    _mode = DragMode.PassThrough;
                    return false;
                }
                _mode = DragMode.VerticalDown;
                return true;
            }

            _mode = DragMode.PassThrough;
            return false;
        }

        private void EmitMove(MotionEvent e)
        {
            long now = Environment.TickCount64;
            double dt = (now - _lastTicks) / 1000.0;
            float rawX = e.RawX;
            float rawY = e.RawY;

            if (dt > 0.004)
            {
                float step = _mode == DragMode.Horizontal ? (rawX - _lastRawX) : (rawY - _lastRawY);
                double instVel = (step / _density) / dt;
                _velocityDpPerSec = _velocityDpPerSec * 0.4 + instVel * 0.6;
                _lastRawX = rawX;
                _lastRawY = rawY;
                _lastTicks = now;
            }

            if (_mode == DragMode.Horizontal)
            {
                double deltaDp = (rawX - _downRawX) / _density;
                Owner?.RaiseSwipeMoved(SwipeAxis.Horizontal, deltaDp);
            }
            else if (_mode == DragMode.VerticalDown)
            {
                double deltaDp = (rawY - _downRawY) / _density;
                Owner?.RaiseSwipeMoved(SwipeAxis.VerticalDown, deltaDp);
            }
        }

        private void EmitEnd(MotionEvent e, bool canceled)
        {
            bool samePointer = e.PointerCount > 0 && e.GetPointerId(0) == _activePointerId;
            float endRawX = samePointer ? e.RawX : _lastRawX;
            float endRawY = samePointer ? e.RawY : _lastRawY;

            long now = Environment.TickCount64;
            double dt = (now - _lastTicks) / 1000.0;
            if (samePointer && dt > 0.004 && dt < 0.15)
            {
                float step = _mode == DragMode.Horizontal ? (endRawX - _lastRawX) : (endRawY - _lastRawY);
                double instVel = (step / _density) / dt;
                _velocityDpPerSec = _velocityDpPerSec * 0.4 + instVel * 0.6;
            }
            else if (dt >= 0.15)
            {
                // Finger paused before lifting: decay velocity so a paused drag does not register as a flick
                _velocityDpPerSec = 0;
            }

            if (_mode == DragMode.Horizontal)
                Owner?.RaiseSwipeEnded(SwipeAxis.Horizontal, (endRawX - _downRawX) / _density, _velocityDpPerSec, canceled);
            else if (_mode == DragMode.VerticalDown)
                Owner?.RaiseSwipeEnded(SwipeAxis.VerticalDown, (endRawY - _downRawY) / _density, _velocityDpPerSec, canceled);
        }

        private void ResetTouch()
        {
            _mode = DragMode.None;
            _activePointerId = -1;
            _velocityDpPerSec = 0;
        }

        private bool ScrollViewCanScrollUp()
        {
            if (Owner?.ScrollableChild is not { } scroll) return false;
            if (scroll.ScrollY > 0.5) return true;
            return scroll.Handler?.PlatformView is Android.Views.View native && native.CanScrollVertically(-1);
        }

        private static bool IsPointInsideView(View? mauiView, float rawX, float rawY)
        {
            if (mauiView?.Handler?.PlatformView is not Android.Views.View native || native.Visibility != ViewStates.Visible)
                return false;
            int[] loc = new int[2];
            native.GetLocationOnScreen(loc);
            return rawX >= loc[0] && rawX <= loc[0] + native.Width
                && rawY >= loc[1] && rawY <= loc[1] + native.Height;
        }
    }
}

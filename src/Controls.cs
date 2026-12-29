using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PreviewLite
{
    public abstract class HoverElement : FrameworkElement
    {
        protected bool Hover;
        protected bool Pressed;
        protected bool IsButtonEnabled = true;
        protected double ButtonW = 32;
        protected double ButtonH = 30;

        public event EventHandler Click;

        protected HoverElement()
        {
            Focusable = false;
            SnapsToDevicePixels = true;
            Cursor = Cursors.Hand;
        }

        // 自绘控件默认只有画了像素的地方才能命中，这里让整个按钮布局区域都可点击 / 悬停。
        protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return null;
            Point pt = hitTestParameters.HitPoint;
            if (pt.X < 0 || pt.Y < 0 || pt.X > w || pt.Y > h) return null;
            return new PointHitTestResult(this, pt);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            // 显式 Width/Height 必须参与期望尺寸计算，否则会在父容器槽位处被裁切（例如小三角悬停圆角背景右侧被截断）。
            double w = double.IsNaN(Width) ? ButtonW : Width;
            double h = double.IsNaN(Height) ? ButtonH : Height;
            return new Size(w, h);
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            Hover = true;
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            Hover = false;
            if (!IsMouseCaptured) Pressed = false;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (!IsButtonEnabled) return;
            Pressed = true;
            CaptureMouse();
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!IsButtonEnabled) { Pressed = false; return; }
            bool fire = Pressed && IsMouseOver;
            Pressed = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            InvalidateVisual();
            e.Handled = true;
            if (fire) RaiseClick();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            Pressed = false;
            InvalidateVisual();
        }

        protected void RaiseClick()
        {
            EventHandler h = Click;
            if (h != null) h(this, EventArgs.Empty);
        }

        public void SetButtonEnabled(bool enabled)
        {
            if (IsButtonEnabled == enabled) return;
            IsButtonEnabled = enabled;
            if (!enabled) { Pressed = false; Hover = false; }
            Cursor = enabled ? Cursors.Hand : Cursors.Arrow;
            Opacity = enabled ? 1.0 : 0.32;
            InvalidateVisual();
        }
    }

    public sealed class IconButton : HoverElement
    {
        private IconKind _kind;
        private bool _active;
        private bool _danger;

        public IconButton(IconKind kind, string tooltip)
        {
            _kind = kind;
            ButtonW = 32;
            ButtonH = 30;
            if (!string.IsNullOrEmpty(tooltip)) ToolTipService.SetToolTip(this, tooltip);
        }

        public IconKind Kind
        {
            get { return _kind; }
            set { if (_kind != value) { _kind = value; InvalidateVisual(); } }
        }

        public bool Active
        {
            get { return _active; }
            set { if (_active != value) { _active = value; InvalidateVisual(); } }
        }

        public bool Danger
        {
            get { return _danger; }
            set { if (_danger != value) { _danger = value; InvalidateVisual(); } }
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            Brush bg = null;
            if (IsButtonEnabled)
            {
                if (Pressed)
                {
                    bg = _danger ? Ui.Frozen(Color.FromArgb(220, 214, 68, 58)) : Ui.Frozen(Color.FromArgb(64, 255, 255, 255));
                }
                else if (Hover)
                {
                    bg = _danger ? Ui.Frozen(Color.FromArgb(200, 232, 76, 64)) : Ui.Frozen(Color.FromArgb(30, 255, 255, 255));
                }
                else if (_active)
                {
                    bg = Ui.Frozen(Color.FromArgb(36, 255, 178, 38));
                }
            }
            if (bg != null)
            {
                // 内缩半像素描边，避免圆角矩形抗锯齿边缘恰好贴到控件边界时被裁掉一列像素。
                dc.DrawRoundedRectangle(bg, null, new Rect(0.5, 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1)), 8.5, 8.5);
            }
            Brush fg;
            if (!IsButtonEnabled) fg = Ui.BrText3;
            else if (_danger && (Hover || Pressed)) fg = Ui.BrWhite;
            else if (_active) fg = Ui.BrAccent;
            else if (Hover || Pressed) fg = Ui.BrWhite;
            else fg = Ui.BrText2;

            double iconSize = _kind == IconKind.Actual ? 18.0 : (_kind == IconKind.ChevronDown ? 18.0 : 17.0);
            double sc = iconSize / 24.0;
            dc.PushTransform(new TranslateTransform((w - iconSize) / 2.0, (h - iconSize) / 2.0));
            dc.PushTransform(new ScaleTransform(sc, sc));
            IconPainter.Draw(dc, _kind, fg, Properties.SettingsThickness(_kind), this);
            dc.Pop();
            dc.Pop();
        }

        // 小尺寸下线条略细一点，视觉更轻
        private static class Properties
        {
            public static double SettingsThickness(IconKind k)
            {
                if (k == IconKind.Minimize || k == IconKind.Close || k == IconKind.Maximize || k == IconKind.Restore) return 1.55;
                if (k == IconKind.Plus || k == IconKind.Minus) return 1.9;
                if (k == IconKind.ChevronDown) return 1.95;
                return 1.72;
            }
        }
    }

    public sealed class PillButton : HoverElement
    {
        private IconKind _icon;
        private string _caption;
        private bool _active;
        private bool _compact;

        public PillButton(IconKind icon, string caption, string tooltip)
        {
            _icon = icon;
            _caption = caption ?? "";
            ButtonH = 30;
            if (!string.IsNullOrEmpty(tooltip)) ToolTipService.SetToolTip(this, tooltip);
            RecalcWidth();
        }

        public bool Active
        {
            get { return _active; }
            set { if (_active != value) { _active = value; InvalidateVisual(); } }
        }

        public bool Compact
        {
            get { return _compact; }
            set
            {
                if (_compact == value) return;
                _compact = value;
                RecalcWidth();
                InvalidateMeasure();
                InvalidateVisual();
            }
        }

        public string Caption { get { return _caption; } }

        public void SetContent(IconKind icon, string caption, string tooltip)
        {
            bool changed = _icon != icon || _caption != caption;
            _icon = icon;
            _caption = caption ?? "";
            if (!string.IsNullOrEmpty(tooltip)) ToolTipService.SetToolTip(this, tooltip);
            if (changed)
            {
                RecalcWidth();
                InvalidateMeasure();
                InvalidateVisual();
            }
        }

        private void RecalcWidth()
        {
            if (_compact)
            {
                ButtonW = 32;
                return;
            }
            FormattedText ft = Ui.MakeText(this, _caption, 11.5, Ui.BrText, Ui.Medium);
            ButtonW = Math.Ceiling(ft.Width + 8 + 16 + 6 + 9);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            Brush bg = null;
            Pen border = null;
            if (IsButtonEnabled)
            {
                if (Pressed)
                {
                    bg = Ui.Frozen(Color.FromArgb(50, 255, 255, 255));
                    if (_active) border = new Pen(Ui.Frozen(Color.FromArgb(130, 255, 178, 38)), 1);
                }
                else if (_active)
                {
                    bg = Ui.Frozen(Color.FromArgb(32, 255, 178, 38));
                    border = new Pen(Ui.Frozen(Color.FromArgb(104, 255, 178, 38)), 1);
                }
                else if (Hover)
                {
                    bg = Ui.Frozen(Color.FromArgb(24, 255, 255, 255));
                }
            }
            Rect r = new Rect(0.5, 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1));
            dc.DrawRoundedRectangle(bg, border, r, 9, 9);

            Brush fg = !IsButtonEnabled ? Ui.BrText3 : (_active ? Ui.BrAccent : (Hover || Pressed ? Ui.BrWhite : Ui.BrText2));
            if (_compact)
            {
                double iconSize = _icon == IconKind.Actual ? 18.0 : 17.0;
                double sc = iconSize / 24.0;
                dc.PushTransform(new TranslateTransform((w - iconSize) / 2.0, (h - iconSize) / 2.0));
                dc.PushTransform(new ScaleTransform(sc, sc));
                IconPainter.Draw(dc, _icon, fg, _icon == IconKind.Actual ? 1.5 : 1.72, this);
                dc.Pop();
                dc.Pop();
                return;
            }

            double isz = 16.0;
            double sc2 = isz / 24.0;
            dc.PushTransform(new TranslateTransform(8, (h - isz) / 2.0));
            dc.PushTransform(new ScaleTransform(sc2, sc2));
            IconPainter.Draw(dc, _icon, fg, _icon == IconKind.Actual ? 1.55 : 1.78, this);
            dc.Pop();
            dc.Pop();

            FormattedText ft = Ui.MakeText(this, _caption, 11.5, fg, Ui.Medium);
            dc.DrawText(ft, new Point(30, (h - ft.Height) / 2.0 + 0.2));
        }
    }

    public sealed class MenuRow : HoverElement
    {
        private readonly IconKind _icon;
        private readonly string _caption;

        public MenuRow(IconKind icon, string caption, string tooltip)
            : this(icon, caption, tooltip, 208)
        {
        }

        public MenuRow(IconKind icon, string caption, string tooltip, double width)
        {
            _icon = icon;
            _caption = caption ?? "";
            ButtonW = width;
            ButtonH = 34;
            if (!string.IsNullOrEmpty(tooltip)) ToolTipService.SetToolTip(this, tooltip);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            Brush bg = null;
            if (IsButtonEnabled)
            {
                if (Pressed) bg = Ui.Frozen(Color.FromArgb(46, 255, 255, 255));
                else if (Hover) bg = Ui.Frozen(Color.FromArgb(26, 255, 255, 255));
            }
            if (bg != null) dc.DrawRoundedRectangle(bg, null, new Rect(0.5, 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1)), 8, 8);
            Brush fg = !IsButtonEnabled ? Ui.BrText3 : (Hover || Pressed ? Ui.BrWhite : Ui.BrText);
            double isz = 15.0;
            double sc = isz / 24.0;
            dc.PushTransform(new TranslateTransform(9, (h - isz) / 2.0));
            dc.PushTransform(new ScaleTransform(sc, sc));
            IconPainter.Draw(dc, _icon, fg, 1.8, this);
            dc.Pop();
            dc.Pop();
            FormattedText ft = Ui.MakeText(this, _caption, 12, fg, Ui.Medium);
            dc.DrawText(ft, new Point(32, (h - ft.Height) / 2.0 + 0.2));
        }
    }

    // 区域涂鸦调色板：圆形色块按钮。
    public sealed class ColorDotButton : HoverElement
    {
        private Color _swatch;
        private bool _selected;

        public ColorDotButton(Color swatch, string tooltip)
        {
            _swatch = swatch;
            ButtonW = 28;
            ButtonH = 26;
            if (!string.IsNullOrEmpty(tooltip)) ToolTipService.SetToolTip(this, tooltip);
        }

        public Color Swatch { get { return _swatch; } }

        public bool Selected
        {
            get { return _selected; }
            set { if (_selected != value) { _selected = value; InvalidateVisual(); } }
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            double cx = w / 2.0, cy = h / 2.0;
            if (_selected)
            {
                dc.DrawEllipse(Ui.Frozen(Color.FromArgb(34, 255, 255, 255)), null, new Point(cx, cy), 12.2, 12.2);
            }
            if (Pressed || Hover)
            {
                dc.DrawEllipse(Ui.Frozen(Color.FromArgb((byte)(Pressed ? 46 : 26), 255, 255, 255)), null, new Point(cx, cy), 11.4, 11.4);
            }
            double r = 7.6;
            dc.DrawEllipse(Ui.Frozen(_swatch), null, new Point(cx, cy), r, r);
            if (_selected)
            {
                dc.DrawEllipse(null, new Pen(Ui.BrWhite, 1.8), new Point(cx, cy), r + 2.3, r + 2.3);
            }
            else
            {
                dc.DrawEllipse(null, new Pen(Ui.Frozen(Color.FromArgb(78, 0, 0, 0)), 1.0), new Point(cx, cy), r + 0.2, r + 0.2);
            }
        }
    }

    // 区域涂鸦线宽选项：左侧线宽预览 + 右侧文字。
    public sealed class StrokeWidthButton : HoverElement
    {
        private readonly double _strokeWidth;
        private readonly string _caption;
        private bool _selected;

        public StrokeWidthButton(double strokeWidth, string caption, string tooltip)
        {
            _strokeWidth = strokeWidth;
            _caption = caption ?? "";
            ButtonW = 59;
            ButtonH = 28;
            if (!string.IsNullOrEmpty(tooltip)) ToolTipService.SetToolTip(this, tooltip);
        }

        public double StrokeWidth { get { return _strokeWidth; } }

        public bool Selected
        {
            get { return _selected; }
            set { if (_selected != value) { _selected = value; InvalidateVisual(); } }
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            Brush bg = null;
            Pen border = null;
            if (_selected)
            {
                bg = Ui.Frozen(Color.FromArgb(36, 255, 178, 38));
                border = new Pen(Ui.Frozen(Color.FromArgb(112, 255, 178, 38)), 1.0);
            }
            else if (Pressed) bg = Ui.Frozen(Color.FromArgb(46, 255, 255, 255));
            else if (Hover) bg = Ui.Frozen(Color.FromArgb(26, 255, 255, 255));
            if (bg != null)
            {
                dc.DrawRoundedRectangle(bg, border, new Rect(0.5, 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1)), 8, 8);
            }
            Brush fg = _selected ? Ui.BrAccent : (Hover || Pressed ? Ui.BrWhite : Ui.BrText2);
            double cy = h / 2.0;
            Pen line = new Pen(fg, Math.Max(1.3, Math.Min(6.2, _strokeWidth * 0.86)));
            line.StartLineCap = PenLineCap.Round;
            line.EndLineCap = PenLineCap.Round;
            dc.DrawLine(line, new Point(9, cy), new Point(27, cy));
            FormattedText ft = Ui.MakeText(this, _caption, 11.0, fg, _selected ? Ui.SemiBold : Ui.Medium);
            dc.DrawText(ft, new Point(33, (h - ft.Height) / 2.0 + 0.3));
        }
    }

    // 全屏缩放模式下画面两侧浮现的半透明前后翻页按钮。
    public sealed class SideNavButton : HoverElement
    {
        private readonly bool _left;

        public SideNavButton(bool left, string tooltip)
        {
            _left = left;
            ButtonW = 46;
            ButtonH = 74;
            if (!string.IsNullOrEmpty(tooltip)) ToolTipService.SetToolTip(this, tooltip);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            byte bgA = Pressed ? (byte)206 : (Hover ? (byte)190 : (byte)116);
            byte bdA = Pressed ? (byte)96 : (Hover ? (byte)86 : (byte)44);
            Brush bg = Ui.Frozen(Color.FromArgb(bgA, 18, 21, 27));
            Pen border = new Pen(Ui.Frozen(Color.FromArgb(bdA, 255, 255, 255)), 1.0);
            dc.DrawRoundedRectangle(bg, border, new Rect(0.5, 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1)), 20, 20);

            double cx = w / 2.0, cy = h / 2.0;
            Pen arrow = new Pen(Ui.Frozen(Color.FromArgb(Hover || Pressed ? (byte)255 : (byte)232, 255, 255, 255)), 2.9);
            arrow.StartLineCap = PenLineCap.Round;
            arrow.EndLineCap = PenLineCap.Round;
            arrow.LineJoin = PenLineJoin.Round;
            double dx = _left ? 5.0 : -5.0;
            PathGeometry pg = new PathGeometry();
            PathFigure fig = new PathFigure();
            fig.StartPoint = new Point(cx + dx, cy - 10.5);
            fig.Segments.Add(new LineSegment(new Point(cx - dx, cy), true));
            fig.Segments.Add(new LineSegment(new Point(cx + dx, cy + 10.5), true));
            fig.IsClosed = false;
            fig.IsFilled = false;
            pg.Figures.Add(fig);
            pg.Freeze();
            dc.DrawGeometry(null, arrow, pg);
        }
    }

    public sealed class AccentButton : HoverElement
    {
        private string _caption;
        private IconKind _icon;

        public AccentButton(string caption, IconKind icon, string tooltip)
        {
            _caption = caption ?? "";
            _icon = icon;
            ButtonW = 176;
            ButtonH = 44;
            if (!string.IsNullOrEmpty(tooltip)) ToolTipService.SetToolTip(this, tooltip);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            double y = Pressed ? 1 : 0;
            Rect r = new Rect(0, y, w, h - 1);
            Brush bg;
            if (Pressed) bg = Ui.AlphaBrush(Ui.ColAccent2, 255);
            else if (Hover) bg = Ui.AccentGradientHover();
            else bg = Ui.AccentGradient();
            // 底部轻微投影，让按钮有层次但不过度
            dc.DrawRoundedRectangle(Ui.Frozen(Color.FromArgb(50, 0, 0, 0)), null, new Rect(0, 3 + y, w, h - 2), (h - 1) / 2.0, (h - 1) / 2.0);
            dc.DrawRoundedRectangle(bg, null, r, (h - 1) / 2.0, (h - 1) / 2.0);
            dc.DrawRoundedRectangle(null, new Pen(Ui.AlphaBrush(Colors.White, 60), 1),
                new Rect(1, y + 1, w - 2, h - 3), (h - 3) / 2.0, (h - 3) / 2.0);

            Brush ink = Ui.Frozen(Color.FromRgb(31, 23, 8));
            FormattedText ft = Ui.MakeText(this, _caption, 13.5, ink, Ui.SemiBold);
            double iconSize = 18;
            double gap = 8;
            double total = iconSize + gap + ft.Width;
            double x0 = (w - total) / 2.0;
            double sc = iconSize / 24.0;
            dc.PushTransform(new TranslateTransform(x0, y + (h - iconSize) / 2.0));
            dc.PushTransform(new ScaleTransform(sc, sc));
            IconPainter.Draw(dc, _icon, ink, 1.9, this);
            dc.Pop();
            dc.Pop();
            dc.DrawText(ft, new Point(x0 + iconSize + gap, y + (h - ft.Height) / 2.0 + 0.3));
        }
    }

    public sealed class ZoomSlider : FrameworkElement
    {
        public const double MinPercent = 0.5;
        public const double MaxPercent = 1600.0;

        private double _percent = 100.0;
        private bool _dragging;
        private bool _enabled = true;

        public event EventHandler PercentChangedByUser;

        public ZoomSlider()
        {
            Height = 26;
            Focusable = false;
            SnapsToDevicePixels = false;
            Cursor = Cursors.Hand;
        }

        protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return null;
            Point pt = hitTestParameters.HitPoint;
            if (pt.X < 0 || pt.Y < 0 || pt.X > w || pt.Y > h) return null;
            return new PointHitTestResult(this, pt);
        }

        public bool ButtonEnabled { get { return _enabled; } }

        public void SetButtonEnabled(bool enabled)
        {
            if (_enabled == enabled) return;
            _enabled = enabled;
            Cursor = enabled ? Cursors.Hand : Cursors.Arrow;
            Opacity = enabled ? 1.0 : 0.35;
            InvalidateVisual();
        }

        public double Percent
        {
            get { return _percent; }
        }

        public void SetPercentSilent(double percent)
        {
            double v = Clamp(percent, MinPercent, MaxPercent);
            if (Math.Abs(v - _percent) < 0.0005) return;
            _percent = v;
            InvalidateVisual();
        }

        private static double Clamp(double v, double lo, double hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }

        private double TrackLeft { get { return 8.0; } }
        private double TrackRight { get { return Math.Max(9.0, ActualWidth - 8.0); } }

        private double PosFromPercent(double pct)
        {
            double lnMin = Math.Log(MinPercent), lnMax = Math.Log(MaxPercent);
            double t = (Math.Log(Clamp(pct, MinPercent, MaxPercent)) - lnMin) / (lnMax - lnMin);
            return TrackLeft + t * (TrackRight - TrackLeft);
        }

        private double PercentFromPos(double x)
        {
            double l = TrackLeft, r = TrackRight;
            double t = (x - l) / Math.Max(1.0, r - l);
            t = Clamp(t, 0, 1);
            double lnMin = Math.Log(MinPercent), lnMax = Math.Log(MaxPercent);
            return Math.Exp(lnMin + t * (lnMax - lnMin));
        }

        private void UpdateFromMouse(Point p)
        {
            double v = PercentFromPos(p.X);
            if (Math.Abs(v - _percent) < 0.0001) return;
            _percent = v;
            InvalidateVisual();
            EventHandler h = PercentChangedByUser;
            if (h != null) h(this, EventArgs.Empty);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 2 || h <= 2) return;
            double cy = h / 2.0;
            double x0 = TrackLeft, x1 = TrackRight;
            double px = PosFromPercent(_percent);
            Pen trackPen = new Pen(Ui.Frozen(Color.FromArgb(58, 255, 255, 255)), 4.0);
            trackPen.StartLineCap = PenLineCap.Round;
            trackPen.EndLineCap = PenLineCap.Round;
            dc.DrawLine(trackPen, new Point(x0, cy), new Point(x1, cy));
            Pen fillPen = new Pen(Ui.BrAccent, 4.0);
            fillPen.StartLineCap = PenLineCap.Round;
            fillPen.EndLineCap = PenLineCap.Round;
            if (px > x0 + 0.3) dc.DrawLine(fillPen, new Point(x0, cy), new Point(px, cy));

            // 滑块圆点
            dc.DrawEllipse(Ui.Frozen(Color.FromArgb(50, 0, 0, 0)), null, new Point(px + 0.4, cy + 1.2), 7.6, 7.6);
            dc.DrawEllipse(Ui.BrWhite, null, new Point(px, cy), _dragging ? 7.3 : 6.5, _dragging ? 7.3 : 6.5);
            dc.DrawEllipse(Ui.BrAccent, null, new Point(px, cy), 2.2, 2.2);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (!_enabled) return;
            _dragging = true;
            CaptureMouse();
            UpdateFromMouse(e.GetPosition(this));
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging) return;
            if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
            UpdateFromMouse(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!_dragging) return;
            UpdateFromMouse(e.GetPosition(this));
            EndDrag();
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            _dragging = false;
            InvalidateVisual();
        }

        private void EndDrag()
        {
            _dragging = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            InvalidateVisual();
        }
    }

    public sealed class AppMark : FrameworkElement
    {
        public AppMark()
        {
            Focusable = false;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            double s = Math.Min(w, h);
            double ox = (w - s) / 2.0, oy = (h - s) / 2.0;
            Rect box = new Rect(ox, oy, s, s);
            double rad = s * 0.275;
            LinearGradientBrush bg = Ui.MakeLinear(0.12, 0, 0.88, 1,
                new GradientStop(Color.FromRgb(255, 197, 66), 0),
                new GradientStop(Color.FromRgb(255, 142, 30), 1));
            dc.DrawRoundedRectangle(bg, null, box, rad, rad);
            // 顶部柔和高光
            LinearGradientBrush sheen = Ui.MakeLinear(0.5, 0, 0.5, 1,
                new GradientStop(Color.FromArgb(52, 255, 255, 255), 0),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.55));
            dc.DrawRoundedRectangle(sheen, null, new Rect(ox + s * 0.04, oy + s * 0.04, s * 0.92, s * 0.56), rad * 0.82, rad * 0.82);

            // 白色相片卡片 + 橙色山峰与太阳
            double sc = s / 24.0;
            dc.PushTransform(new TranslateTransform(ox, oy));
            dc.PushTransform(new ScaleTransform(sc, sc));
            Rect card = new Rect(4.2, 5.7, 15.6, 12.6);
            dc.DrawRoundedRectangle(Ui.BrWhite, null, card, 2.8, 2.8);
            dc.PushClip(new RectangleGeometry(new Rect(5.2, 6.7, 13.6, 10.6), 2.0, 2.0));
            Brush sun = Ui.Frozen(Color.FromRgb(255, 164, 36));
            dc.DrawEllipse(sun, null, new Point(9.1, 9.5), 1.65, 1.65);
            Brush m1 = Ui.Frozen(Color.FromRgb(255, 147, 32));
            Brush m2 = Ui.Frozen(Color.FromRgb(243, 112, 22));
            StreamGeometry mountainBack = new StreamGeometry();
            using (StreamGeometryContext gc = mountainBack.Open())
            {
                gc.BeginFigure(new Point(7.2, 17.3), true, true);
                gc.LineTo(new Point(12.7, 11.7), true, true);
                gc.LineTo(new Point(16.0, 15.0), true, true);
                gc.LineTo(new Point(18.9, 12.3), true, true);
                gc.LineTo(new Point(21.5, 17.3), true, true);
            }
            mountainBack.Freeze();
            dc.DrawGeometry(m1, null, mountainBack);
            StreamGeometry mountainFront = new StreamGeometry();
            using (StreamGeometryContext gc = mountainFront.Open())
            {
                gc.BeginFigure(new Point(3.5, 17.3), true, true);
                gc.LineTo(new Point(9.2, 11.6), true, true);
                gc.LineTo(new Point(12.5, 15.2), true, true);
                gc.LineTo(new Point(16.3, 17.3), true, true);
            }
            mountainFront.Freeze();
            dc.DrawGeometry(m2, null, mountainFront);
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }
    }

    public sealed class IconView : FrameworkElement
    {
        private IconKind _kind;
        private Brush _brush;

        public IconView(IconKind kind, Brush brush, double size)
        {
            _kind = kind;
            _brush = brush ?? Ui.BrText;
            Width = size;
            Height = size;
            IsHitTestVisible = false;
            Focusable = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double s = Math.Min(ActualWidth, ActualHeight);
            if (s <= 0) return;
            double sc = s / 24.0;
            dc.PushTransform(new TranslateTransform((ActualWidth - s) / 2.0, (ActualHeight - s) / 2.0));
            dc.PushTransform(new ScaleTransform(sc, sc));
            IconPainter.Draw(dc, _kind, _brush, 1.75, this);
            dc.Pop();
            dc.Pop();
        }
    }

    public sealed class DragOverlayView : FrameworkElement
    {
        public DragOverlayView()
        {
            IsHitTestVisible = false;
            Focusable = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            dc.DrawRectangle(Ui.Frozen(Color.FromArgb(146, 4, 6, 10)), null, new Rect(0, 0, w, h));

            Pen dash = new Pen(Ui.BrAccent, 1.8);
            dash.DashStyle = new DashStyle(new double[] { 5.5, 4.2 }, 0);
            dash.DashCap = PenLineCap.Round;
            dash.StartLineCap = PenLineCap.Round;
            dash.EndLineCap = PenLineCap.Round;
            Rect frame = new Rect(15, 15, Math.Max(0, w - 30), Math.Max(0, h - 30));
            dc.DrawRoundedRectangle(Ui.Frozen(Color.FromArgb(18, 255, 178, 38)), dash, frame, 16, 16);

            double cw = Math.Min(390, Math.Max(260, w - 80));
            double ch = 88;
            Rect card = new Rect((w - cw) / 2.0, (h - ch) / 2.0 + 4, cw, ch);
            dc.DrawRoundedRectangle(Ui.Frozen(Color.FromArgb(70, 0, 0, 0)), null, new Rect(card.X, card.Y + 5, card.Width, card.Height), 22, 22);
            dc.DrawRoundedRectangle(Ui.Frozen(Color.FromArgb(214, 20, 24, 32)), new Pen(Ui.Frozen(Color.FromArgb(110, 255, 178, 38)), 1.2), card, 22, 22);

            double iconBox = 46;
            Rect ib = new Rect(card.X + 22, card.Y + (ch - iconBox) / 2.0, iconBox, iconBox);
            dc.DrawEllipse(Ui.Frozen(Color.FromArgb(40, 255, 178, 38)), null, new Point(ib.X + iconBox / 2, ib.Y + iconBox / 2), iconBox / 2.0, iconBox / 2.0);
            double isz = 22;
            double sc = isz / 24.0;
            dc.PushTransform(new TranslateTransform(ib.X + (iconBox - isz) / 2.0, ib.Y + (iconBox - isz) / 2.0));
            dc.PushTransform(new ScaleTransform(sc, sc));
            IconPainter.Draw(dc, IconKind.Folder, Ui.BrAccent, 1.8, this);
            dc.Pop();
            dc.Pop();

            FormattedText t1 = Ui.MakeText(this, "松开鼠标，打开图片", 16, Ui.BrText, Ui.SemiBold);
            FormattedText t2 = Ui.MakeText(this, "只查看，不修改原图", 11.5, Ui.BrText2, Ui.Regular);
            double tx = card.X + 22 + iconBox + 16;
            dc.DrawText(t1, new Point(tx, card.Y + 22));
            dc.DrawText(t2, new Point(tx, card.Y + 49));
        }
    }
}
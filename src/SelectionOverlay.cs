using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace PreviewLite
{
    // 覆盖在图片上方、Chrome 下方的只读绘制层：文字选区高亮 / 区域框选与涂鸦。
    public sealed class SelectionOverlay : FrameworkElement
    {
        public sealed class StrokeView
        {
            public readonly List<Point> Points = new List<Point>();
            public double Width = 3.0; // DIP
            public Color Color;
            public StrokeView() { Color = SelectionOverlay.PenColor; }
        }

        private readonly List<Rect> _wordRects = new List<Rect>();
        private Rect? _hoverRect;
        private Rect? _regionRect;
        private bool _regionDim;
        private bool _regionHandles;
        private readonly List<StrokeView> _strokes = new List<StrokeView>();

        public static readonly Color PenColor = Color.FromRgb(255, 59, 48);

        public SelectionOverlay()
        {
            IsHitTestVisible = false;
            Focusable = false;
            ClipToBounds = true;
        }

        public void ClearAll()
        {
            bool had = _wordRects.Count > 0 || _hoverRect.HasValue || _regionRect.HasValue || _strokes.Count > 0;
            _wordRects.Clear();
            _hoverRect = null;
            _regionRect = null;
            _regionDim = false;
            _regionHandles = false;
            _strokes.Clear();
            if (had) InvalidateVisual();
        }

        public void SetText(List<Rect> selected, Rect? hover)
        {
            _wordRects.Clear();
            if (selected != null) _wordRects.AddRange(selected);
            _hoverRect = hover;
            _regionRect = null;
            _regionDim = false;
            _regionHandles = false;
            _strokes.Clear();
            InvalidateVisual();
        }

        public void SetRegion(Rect? region, bool dimOutside, bool showHandles, List<StrokeView> strokes)
        {
            _regionRect = region;
            _regionDim = dimOutside && region.HasValue;
            _regionHandles = showHandles && region.HasValue;
            _strokes.Clear();
            if (strokes != null)
            {
                for (int i = 0; i < strokes.Count; i++)
                {
                    StrokeView sv = strokes[i];
                    if (sv != null && sv.Points.Count >= 2) _strokes.Add(sv);
                }
            }
            _wordRects.Clear();
            _hoverRect = null;
            InvalidateVisual();
        }

        public void ClearRegion()
        {
            if (!_regionRect.HasValue && !_regionDim && _strokes.Count == 0) return;
            _regionRect = null;
            _regionDim = false;
            _regionHandles = false;
            _strokes.Clear();
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            if (_regionRect.HasValue)
            {
                Rect r = _regionRect.Value;
                if (_regionDim)
                {
                    SolidColorBrush dim = Ui.Frozen(Color.FromArgb(88, 2, 4, 8));
                    if (r.Top > 0) dc.DrawRectangle(dim, null, new Rect(0, 0, w, r.Top));
                    if (r.Bottom < h) dc.DrawRectangle(dim, null, new Rect(0, r.Bottom, w, h - r.Bottom));
                    if (r.Left > 0) dc.DrawRectangle(dim, null, new Rect(0, r.Top, r.Left, r.Height));
                    if (r.Right < w) dc.DrawRectangle(dim, null, new Rect(r.Right, r.Top, w - r.Right, r.Height));
                }
                dc.DrawRoundedRectangle(Ui.AlphaBrush(Ui.ColAccent, 34), null, r, 3, 3);

                // 涂鸦限制在选区内
                if (_strokes.Count > 0 && r.Width > 0 && r.Height > 0)
                {
                    dc.PushClip(new RectangleGeometry(r));
                    for (int i = 0; i < _strokes.Count; i++)
                    {
                        StrokeView sv = _strokes[i];
                        if (sv.Points.Count < 2) continue;
                        Pen pen = new Pen(Ui.Frozen(sv.Color), Math.Max(1.0, sv.Width));
                        pen.StartLineCap = PenLineCap.Round;
                        pen.EndLineCap = PenLineCap.Round;
                        pen.LineJoin = PenLineJoin.Round;
                        StreamGeometry g = new StreamGeometry();
                        using (StreamGeometryContext gc = g.Open())
                        {
                            gc.BeginFigure(sv.Points[0], false, false);
                            for (int k = 1; k < sv.Points.Count; k++) gc.LineTo(sv.Points[k], true, true);
                        }
                        g.Freeze();
                        dc.DrawGeometry(null, pen, g);
                    }
                    dc.Pop();
                }

                Pen border = new Pen(Ui.AlphaBrush(Ui.ColAccent, 235), 1.6);
                dc.DrawRoundedRectangle(null, border, r, 3, 3);

                if (_regionHandles)
                {
                    // 四角 + 四边中点手柄：白底橙边，便于识别可拖拽调整的位置
                    Brush hFill = Ui.Frozen(Colors.White);
                    Pen hPen = new Pen(Ui.Frozen(Ui.ColAccent), 1.4);
                    double cx = r.Left + r.Width / 2.0, cy = r.Top + r.Height / 2.0;
                    // 边中点（略小）
                    DrawHandle(dc, hFill, hPen, new Point(cx, r.Top), 5.2);
                    DrawHandle(dc, hFill, hPen, new Point(cx, r.Bottom), 5.2);
                    DrawHandle(dc, hFill, hPen, new Point(r.Left, cy), 5.2);
                    DrawHandle(dc, hFill, hPen, new Point(r.Right, cy), 5.2);
                    // 四角（略大）
                    DrawHandle(dc, hFill, hPen, new Point(r.Left, r.Top), 6.4);
                    DrawHandle(dc, hFill, hPen, new Point(r.Right, r.Top), 6.4);
                    DrawHandle(dc, hFill, hPen, new Point(r.Left, r.Bottom), 6.4);
                    DrawHandle(dc, hFill, hPen, new Point(r.Right, r.Bottom), 6.4);
                }
                return;
            }

            if (_hoverRect.HasValue)
            {
                Rect hr = _hoverRect.Value;
                if (!ContainsSimilar(hr))
                {
                    dc.DrawRoundedRectangle(Ui.AlphaBrush(Ui.ColAccent, 20), new Pen(Ui.AlphaBrush(Ui.ColAccent, 90), 1.0), hr, 2.5, 2.5);
                }
            }

            if (_wordRects.Count > 0)
            {
                SolidColorBrush fill = Ui.AlphaBrush(Ui.ColAccent, 66);
                Pen line = new Pen(Ui.AlphaBrush(Ui.ColAccent, 190), 1.0);
                for (int i = 0; i < _wordRects.Count; i++)
                {
                    dc.DrawRoundedRectangle(fill, line, _wordRects[i], 2.5, 2.5);
                }
            }
        }

        private static void DrawHandle(DrawingContext dc, Brush fill, Pen pen, Point center, double size)
        {
            double half = size / 2.0;
            Rect hr = new Rect(center.X - half, center.Y - half, size, size);
            dc.DrawRoundedRectangle(fill, pen, hr, 1.6, 1.6);
        }

        private bool ContainsSimilar(Rect r)
        {
            for (int i = 0; i < _wordRects.Count; i++)
            {
                Rect q = _wordRects[i];
                if (Math.Abs(q.X - r.X) < 0.8 && Math.Abs(q.Y - r.Y) < 0.8 && Math.Abs(q.Width - r.Width) < 0.8 && Math.Abs(q.Height - r.Height) < 0.8)
                    return true;
            }
            return false;
        }
    }
}
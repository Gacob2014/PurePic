using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PreviewLite
{
    public sealed class ImageCanvas : FrameworkElement
    {
        public const double MinZoom = 0.005;
        public const double MaxZoom = 16.0;
        private const double CheckerSize = 13.0;

        private BitmapSource _bitmap;
        private int _baseW;      // 已按 EXIF 方向摆正后的原始像素宽
        private int _baseH;
        private int _rotation;   // 仅当前查看的顺时针旋转：0/90/180/270
        private double _zoom = 1.0;
        private bool _fitMode = true;
        private double _panX, _panY;
        private bool _showChecker;

        private static readonly SolidColorBrush CheckerDark = Ui.Frozen(Color.FromRgb(14, 17, 23));
        private static readonly SolidColorBrush CheckerLight = Ui.Frozen(Color.FromRgb(24, 28, 36));

        public event EventHandler ViewChanged;

        public ImageCanvas()
        {
            ClipToBounds = true;
            Focusable = false;
            SnapsToDevicePixels = false;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        }

        public bool HasImage { get { return _bitmap != null; } }
        public int Rotation { get { return _rotation; } }
        public bool IsFitMode { get { return _fitMode; } }
        public double FitZoom { get; private set; }
        public double Zoom { get { return _fitMode ? FitZoom : _zoom; } }
        public bool IsAtActual { get { return !_fitMode && Math.Abs(_zoom - 1.0) < 0.0008; } }
        public bool IsOverflowing
        {
            get
            {
                if (!HasImage) return false;
                // 整页适应是“不溢出”的基准状态：ComputeFitZoom 为避免短边露出 1px 细线，
                // 允许最多 2 物理像素的铺满修正；这不能被误判成溢出，否则整页适应下按方向键会变成滚动。
                if (_fitMode) return false;
                double vw = ActualWidth, vh = ActualHeight;
                if (vw <= 0 || vh <= 0) return false;
                double z = _zoom;
                double scaledW = OrientedPixelWidth * z / DpiScaleX();
                double scaledH = OrientedPixelHeight * z / DpiScaleY();
                return scaledW > vw + 0.6 || scaledH > vh + 0.6;
            }
        }

        public int OrientedPixelWidth { get { return (_rotation == 90 || _rotation == 270) ? _baseH : _baseW; } }
        public int OrientedPixelHeight { get { return (_rotation == 90 || _rotation == 270) ? _baseW : _baseH; } }
        public double AspectRatio { get { return OrientedPixelHeight > 0 ? (double)OrientedPixelWidth / (double)OrientedPixelHeight : 1.0; } }
        public double PanX { get { return _panX; } }
        public double PanY { get { return _panY; } }

        public double DpiScaleX()
        {
            try { double s = VisualTreeHelper.GetDpi(this).DpiScaleX; return s > 0.05 ? s : 1.0; }
            catch { return 1.0; }
        }

        public double DpiScaleY()
        {
            try { double s = VisualTreeHelper.GetDpi(this).DpiScaleY; return s > 0.05 ? s : 1.0; }
            catch { return 1.0; }
        }

        public void SetImage(BitmapSource bitmap, int pixelWidth, int pixelHeight, bool hasAlpha)
        {
            _bitmap = bitmap;
            _baseW = pixelWidth;
            _baseH = pixelHeight;
            _rotation = 0;
            _showChecker = hasAlpha;
            _fitMode = true;
            _panX = 0;
            _panY = 0;
            FitZoom = ComputeFitZoom();
            _zoom = FitZoom;
            InvalidateVisual();
            RaiseViewChanged();
        }

        public void Clear()
        {
            if (_bitmap == null && !HasImage) return;
            _bitmap = null;
            _baseW = 0;
            _baseH = 0;
            _rotation = 0;
            _fitMode = true;
            _zoom = 1.0;
            FitZoom = 1.0;
            _panX = 0;
            _panY = 0;
            _showChecker = false;
            InvalidateVisual();
        }

        private double ComputeFitZoom()
        {
            if (!HasImage) return 1.0;
            double vw = ActualWidth, vh = ActualHeight;
            if (vw <= 1 || vh <= 1) return 1.0;
            double bw = OrientedPixelWidth / DpiScaleX();
            double bh = OrientedPixelHeight / DpiScaleY();
            double fit = Math.Min(vw / bw, vh / bh);
            if (double.IsInfinity(fit) || double.IsNaN(fit) || fit <= 0) return 1.0;
            // 窗口按图片比例调整后，因物理像素取整可能留下不足 1 像素的缝隙（表现为短边 1px 深色细线）。
            // 若铺满所需的额外放大在 2 个物理像素以内，直接让图片铺满视口，避免边缘露出背景。
            double cover = Math.Max(vw / bw, vh / bh);
            if (cover > fit && !double.IsInfinity(cover) && !double.IsNaN(cover))
            {
                double extraPx = (cover - fit) * Math.Max(bw * DpiScaleX(), bh * DpiScaleY());
                if (extraPx <= 2.0) fit = cover;
            }
            return fit;
        }

        public void NotifyViewportChanged()
        {
            if (!HasImage) return;
            if (_fitMode)
            {
                FitZoom = ComputeFitZoom();
                _zoom = FitZoom;
                _panX = 0;
                _panY = 0;
            }
            else
            {
                FitZoom = ComputeFitZoom();
                ClampPan();
            }
            InvalidateVisual();
            RaiseViewChanged();
        }

        public void NotifyDpiChanged()
        {
            NotifyViewportChanged();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            NotifyViewportChanged();
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            NotifyViewportChanged();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            double w = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
            double h = double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height;
            return new Size(w, h);
        }

        private void ClampPan()
        {
            if (!HasImage) { _panX = 0; _panY = 0; return; }
            double vw = ActualWidth, vh = ActualHeight;
            if (vw <= 0 || vh <= 0) return;
            double z = _fitMode ? FitZoom : _zoom;
            double scaledW = OrientedPixelWidth * z / DpiScaleX();
            double scaledH = OrientedPixelHeight * z / DpiScaleY();
            double maxX = Math.Max(0, (scaledW - vw) / 2.0);
            double maxY = Math.Max(0, (scaledH - vh) / 2.0);
            _panX = Math.Max(-maxX, Math.Min(maxX, _panX));
            _panY = Math.Max(-maxY, Math.Min(maxY, _panY));
        }

        public void SetFitMode()
        {
            if (!HasImage) return;
            _fitMode = true;
            FitZoom = ComputeFitZoom();
            _zoom = FitZoom;
            _panX = 0;
            _panY = 0;
            InvalidateVisual();
            RaiseViewChanged();
        }

        public void SetActualSize()
        {
            if (!HasImage) return;
            _fitMode = false;
            _zoom = 1.0;
            _panX = 0;
            _panY = 0;
            ClampPan();
            InvalidateVisual();
            RaiseViewChanged();
        }

        public void SetZoom(double newZoom, Point? anchor)
        {
            if (!HasImage) return;
            if (double.IsNaN(newZoom) || double.IsInfinity(newZoom)) return;
            double clamped = Math.Max(MinZoom, Math.Min(MaxZoom, newZoom));
            double oldZoom = Zoom;
            double vw = ActualWidth, vh = ActualHeight;
            if (Math.Abs(clamped - oldZoom) < 0.00001) return;
            Point anc = anchor.HasValue ? anchor.Value : new Point(vw / 2.0, vh / 2.0);
            double oldCx = vw / 2.0 + _panX;
            double oldCy = vh / 2.0 + _panY;
            double localX = oldZoom > 0 ? (anc.X - oldCx) / oldZoom : 0;
            double localY = oldZoom > 0 ? (anc.Y - oldCy) / oldZoom : 0;
            _fitMode = false;
            _zoom = clamped;
            _panX = anc.X - vw / 2.0 - localX * clamped;
            _panY = anc.Y - vh / 2.0 - localY * clamped;
            ClampPan();
            InvalidateVisual();
            RaiseViewChanged();
        }

        public void ZoomStep(int direction)
        {
            if (!HasImage) return;
            double factor = direction > 0 ? 1.25 : 0.8;
            SetZoom(Zoom * factor, new Point(ActualWidth / 2.0, ActualHeight / 2.0));
        }

        public void RotateCW()
        {
            if (!HasImage) return;
            _rotation = (_rotation + 90) % 360;
            _panX = 0;
            _panY = 0;
            if (_fitMode)
            {
                FitZoom = ComputeFitZoom();
                _zoom = FitZoom;
            }
            else
            {
                FitZoom = ComputeFitZoom();
                ClampPan();
            }
            InvalidateVisual();
            RaiseViewChanged();
        }

        public void PanBy(double dx, double dy)
        {
            if (!HasImage) return;
            double ox = _panX, oy = _panY;
            _panX += dx;
            _panY += dy;
            ClampPan();
            if (Math.Abs(ox - _panX) > 0.001 || Math.Abs(oy - _panY) > 0.001) InvalidateVisual();
        }

        // dirX/dirY：+1 表示向右/向下看（画面向左/上移动）
        public void ScrollByViewport(double dirX, double dirY)
        {
            if (!HasImage) return;
            double vw = ActualWidth, vh = ActualHeight;
            double stepX = Math.Max(72.0, vw * 0.14);
            double stepY = Math.Max(72.0, vh * 0.14);
            PanBy(-dirX * stepX, -dirY * stepY);
        }

        // 当前“旋转后原图像素坐标”到画布视图（DIP）的映射；用于 OCR 高亮与区域框选。
        public Rect OrientedToViewRect(double x, double y, double w, double h)
        {
            double vw = ActualWidth, vh = ActualHeight;
            if (!HasImage || vw <= 0 || vh <= 0) return Rect.Empty;
            double sx = DpiScaleX(), sy = DpiScaleY();
            double z = Zoom;
            double scaledW = OrientedPixelWidth * z / sx;
            double scaledH = OrientedPixelHeight * z / sy;
            double left = vw / 2.0 + _panX - scaledW / 2.0;
            double top = vh / 2.0 + _panY - scaledH / 2.0;
            return new Rect(left + x * z / sx, top + y * z / sy, w * z / sx, h * z / sy);
        }

        public Rect GetImageRectInView()
        {
            return OrientedToViewRect(0, 0, OrientedPixelWidth, OrientedPixelHeight);
        }

        // 视图坐标（DIP）→ 旋转后原图像素坐标；返回点是否落在图片范围内。
        // 旋转后原图像素坐标 → 画布视图单点（DIP）
        public Point OrientedToViewPoint(double x, double y)
        {
            double vw = ActualWidth, vh = ActualHeight;
            if (!HasImage || vw <= 0 || vh <= 0) return new Point(0, 0);
            double sx = DpiScaleX(), sy = DpiScaleY();
            double z = Zoom;
            double scaledW = OrientedPixelWidth * z / sx;
            double scaledH = OrientedPixelHeight * z / sy;
            double left = vw / 2.0 + _panX - scaledW / 2.0;
            double top = vh / 2.0 + _panY - scaledH / 2.0;
            return new Point(left + x * z / sx, top + y * z / sy);
        }

        public bool ViewToOriented(Point p, out double ox, out double oy)
        {
            ox = 0; oy = 0;
            double vw = ActualWidth, vh = ActualHeight;
            if (!HasImage || vw <= 0 || vh <= 0) return false;
            double sx = DpiScaleX(), sy = DpiScaleY();
            double z = Zoom;
            if (z <= 0.00001) return false;
            double scaledW = OrientedPixelWidth * z / sx;
            double scaledH = OrientedPixelHeight * z / sy;
            double left = vw / 2.0 + _panX - scaledW / 2.0;
            double top = vh / 2.0 + _panY - scaledH / 2.0;
            ox = (p.X - left) * sx / z;
            oy = (p.Y - top) * sy / z;
            return ox >= 0 && oy >= 0 && ox <= OrientedPixelWidth && oy <= OrientedPixelHeight;
        }

        private void RaiseViewChanged()
        {
            EventHandler h = ViewChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double vw = ActualWidth, vh = ActualHeight;
            if (vw <= 0 || vh <= 0) return;
            dc.DrawRectangle(Ui.BrBg, null, new Rect(0, 0, vw, vh));
            if (!HasImage) return;

            dc.PushClip(new RectangleGeometry(new Rect(0, 0, vw, vh)));
            double sx = DpiScaleX(), sy = DpiScaleY();
            double z = _fitMode ? FitZoom : _zoom;
            double baseDipW = _baseW / sx;
            double baseDipH = _baseH / sy;
            double cx = vw / 2.0 + _panX;
            double cy = vh / 2.0 + _panY;

            // 旋转后的显示矩形（用于透明棋盘格背景）
            bool swap = _rotation == 90 || _rotation == 270;
            double scaledW = (swap ? baseDipH : baseDipW) * z;
            double scaledH = (swap ? baseDipW : baseDipH) * z;
            double left = cx - scaledW / 2.0;
            double top = cy - scaledH / 2.0;
            Rect dest = new Rect(left, top, scaledW, scaledH);

            if (_showChecker)
            {
                dc.PushClip(new RectangleGeometry(dest));
                dc.DrawRectangle(CheckerDark, null, dest);
                Rect vis = Rect.Intersect(dest, new Rect(0, 0, vw, vh));
                if (!vis.IsEmpty)
                {
                    int i0 = (int)Math.Floor((vis.Left - dest.Left) / CheckerSize);
                    int i1 = (int)Math.Ceiling((vis.Right - dest.Left) / CheckerSize);
                    int j0 = (int)Math.Floor((vis.Top - dest.Top) / CheckerSize);
                    int j1 = (int)Math.Ceiling((vis.Bottom - dest.Top) / CheckerSize);
                    for (int j = j0; j < j1; j++)
                    {
                        for (int i = i0; i < i1; i++)
                        {
                            if (((i + j) & 1) != 0) continue;
                            double x = dest.Left + i * CheckerSize;
                            double y = dest.Top + j * CheckerSize;
                            dc.DrawRectangle(CheckerLight, null, new Rect(x, y, CheckerSize + 0.3, CheckerSize + 0.3));
                        }
                    }
                }
                dc.Pop();
            }

            // 实际大小且未旋转时，对齐到物理像素，保证 1:1 锐利
            bool snap = _rotation == 0 && Math.Abs(z - 1.0) < 0.0008;
            if (snap)
            {
                double drawW = _bitmap.PixelWidth / sx;
                double drawH = _bitmap.PixelHeight / sy;
                double dx = Math.Round((cx - drawW / 2.0) * sx) / sx;
                double dy = Math.Round((cy - drawH / 2.0) * sy) / sy;
                Rect oneToOne = new Rect(dx, dy, drawW, drawH);
                dc.DrawImage(_bitmap, oneToOne);
                dc.Pop();
                return;
            }

            double uw = baseDipW * z;
            double uh = baseDipH * z;
            dc.PushTransform(new TranslateTransform(cx, cy));
            if (_rotation != 0) dc.PushTransform(new RotateTransform(_rotation));
            dc.DrawImage(_bitmap, new Rect(-uw / 2.0, -uh / 2.0, uw, uh));
            if (_rotation != 0) dc.Pop();
            dc.Pop();
            dc.Pop();
        }
    }
}
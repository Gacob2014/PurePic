using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace PreviewLite
{
    public sealed partial class PreviewWindow
    {
        private static double NowMs()
        {
            return DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerMillisecond;
        }

        private void WireEvents()
        {
            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closing += OnClosing;
            Activated += OnActivated;
            Deactivated += OnDeactivated;
            PreviewKeyDown += OnPreviewKeyDown;
            SizeChanged += OnWindowSizeChanged;

            _root.PreviewMouseMove += OnRootPreviewMouseMove;
            _root.PreviewMouseDown += OnRootPreviewMouseDown;
            DragEnter += OnDragEnter;
            DragOver += OnDragOver;
            DragLeave += OnDragLeave;
            Drop += OnDrop;

            _canvas.MouseDown += OnCanvasMouseDown;
            _canvas.MouseMove += OnCanvasMouseMove;
            _canvas.MouseUp += OnCanvasMouseUp;
            _canvas.MouseRightButtonDown += OnCanvasRightButtonDown;
            _canvas.MouseRightButtonUp += OnCanvasRightButtonUp;
            _canvas.LostMouseCapture += OnCanvasLostCapture;
            _canvas.PreviewMouseWheel += OnCanvasWheel;
            _canvas.MouseLeave += OnCanvasMouseLeave;

            _minBtn.Click += delegate { NoteMouseActivity(); WindowState = WindowState.Minimized; };
            _maxBtn.Click += delegate { ToggleMaximize(); };
            _closeBtn.Click += delegate { Close(); };
            _fullBtn.Click += delegate { ToggleFullscreen(); };

            _rotateBtn.Click += delegate { RotateCurrent(); };
            _infoBtn.Click += delegate { ToggleInfoPanel(); };
            _mouseModeBtn.Click += delegate { ToggleMouseMode(); };
            _fitBtn.Click += delegate { ToggleFitActual(); };
            _textBtn.Click += delegate { ToggleTextMode(); };
            _copyBtn.Click += delegate { CopyFullImage(); };
            _copyMenuBtn.Click += delegate { ToggleCopyMenu(); };
            _copyRegionItem.Click += delegate { CloseCopyMenu(); EnterRegionMode(); };
            _textCopyItem.Click += delegate { CloseTextMenu(); CopySelectedText(); };
            _regionCopyItem.Click += delegate { CloseRegionMenu(); CopyRegionFromSelection(); };
            _regionClearItem.Click += delegate { CloseRegionMenu(); ClearRegionStrokes(true); };
            _regionExitItem.Click += delegate { CloseRegionMenu(); ExitRegionMode(); ShowHud("已取消区域选择", 1000); };
            _zoomOutBtn.Click += delegate { ZoomStepBy(-1); };
            _zoomInBtn.Click += delegate { ZoomStepBy(1); };
            _slider.PercentChangedByUser += delegate { OnSliderUserChanged(); };
            _infoCloseBtn.Click += delegate { CloseInfoPanel(); };
            _pickBtn.Click += delegate { OpenDialog(); };

            _titlePill.MouseLeftButtonDown += OnTitleBarMouseDown;
            _winPill.MouseLeftButtonDown += OnTitleBarMouseDown;
            _emptyView.MouseDown += OnEmptyOrErrorMouseDown;
            _errorView.MouseDown += OnEmptyOrErrorMouseDown;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.ApplyWindowChromeLook(_hwnd, true);
            UpdateRoundRegion();
            try
            {
                HwndSource src = HwndSource.FromHwnd(_hwnd);
                if (src != null) src.AddHook(WndProc);
            }
            catch { }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_hwnd == IntPtr.Zero)
                {
                    _hwnd = new WindowInteropHelper(this).Handle;
                    if (_hwnd != IntPtr.Zero)
                    {
                        Native.ApplyWindowChromeLook(_hwnd, true);
                    }
                }
                UpdateRoundRegion();
                UpdateRootClip();
                UpdateResponsiveLayout();
                UpdateWindowButtonStates();
            }
            catch { }
            _lastAnimMs = NowMs();

            if (!string.IsNullOrEmpty(_pendingStartupPath))
            {
                string p = _pendingStartupPath;
                _pendingStartupPath = null;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate { OpenStartupPath(p); }));
            }
            Diag.Log("READY hwnd={0} left={1:0} top={2:0} w={3:0} h={4:0} dpi={5:0.##}",
                _hwnd, Left, Top, Width, Height, DpiX());
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                _animTimer.Stop();
                _idleTimer.Stop();
                _hudHoldTimer.Stop();
                _dragHideTimer.Stop();
                _zoomAnimTimer.Stop();
                Mouse.OverrideCursor = null;
            }
            catch { }
            Diag.Log("CLOSE");
        }

        private void OnActivated(object sender, EventArgs e)
        {
            if (!_viewing) { Mouse.OverrideCursor = null; return; }
            if (_chromeTarget)
            {
                Mouse.OverrideCursor = null;
                RestartIdle();
            }
        }

        private void OnDeactivated(object sender, EventArgs e)
        {
            Mouse.OverrideCursor = null;
        }

        private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateRoundRegion();
            UpdateRootClip();
            UpdateResponsiveLayout();
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            try
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
                {
                    ApplyDwmLook();
                    UpdateResponsiveLayout();
                    _canvas.NotifyDpiChanged();
                    Diag.Log("DPI {0:0.##}->{1:0.##}", oldDpi.DpiScaleX, newDpi.DpiScaleX);
                }));
            }
            catch { }
        }

        // ============================================================ 窗口消息
        private const int WM_SIZING = 0x0214;
        private const int WMSZ_LEFT = 1, WMSZ_RIGHT = 2, WMSZ_TOP = 3, WMSZ_TOPLEFT = 4, WMSZ_TOPRIGHT = 5, WMSZ_BOTTOM = 6, WMSZ_BOTTOMLEFT = 7, WMSZ_BOTTOMRIGHT = 8;

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_SIZING && _viewing && _canvas != null && _canvas.HasImage && _canvas.IsFitMode
                && !_isFullscreen && !_isMaximized && lParam != IntPtr.Zero)
            {
                try
                {
                    Native.RECT r = (Native.RECT)Marshal.PtrToStructure(lParam, typeof(Native.RECT));
                    int edge = wParam.ToInt32();
                    double aspect = _canvas.AspectRatio;
                    if (aspect <= 0.01) return IntPtr.Zero;
                    double sx = DpiX(), sy = DpiY();
                    if (sx <= 0.1) sx = 1.0;
                    if (sy <= 0.1) sy = 1.0;
                    int minW = (int)Math.Round(MinWidth * sx), minH = (int)Math.Round(MinHeight * sy);
                    int w = r.Width, h = r.Height;
                    bool corner = edge == WMSZ_TOPLEFT || edge == WMSZ_TOPRIGHT || edge == WMSZ_BOTTOMLEFT || edge == WMSZ_BOTTOMRIGHT;
                    if (corner)
                    {
                        // 拖角：在鼠标拖出的矩形内做等比适应，取宽/高约束后较小的结果
                        int rawW = Math.Max(1, w), rawH = Math.Max(1, h);
                        if ((double)rawW / (double)rawH > aspect)
                        {
                            h = rawH;
                            w = (int)Math.Round(h * aspect);
                        }
                        else
                        {
                            w = rawW;
                            h = (int)Math.Round(w / aspect);
                        }
                        if (w < minW) { w = minW; h = (int)Math.Round(w / aspect); }
                        if (h < minH) { h = minH; w = (int)Math.Round(h * aspect); }
                        if (w < 1) w = 1;
                        if (h < 1) h = 1;
                    }
                    else if (edge == WMSZ_LEFT || edge == WMSZ_RIGHT)
                    {
                        // 拖左右边：以拖拽边的宽度为准，高度按比例跟随
                        if (w < minW) w = minW;
                        h = (int)Math.Round(w / aspect);
                        if (h < minH) { h = minH; w = (int)Math.Round(h * aspect); }
                    }
                    else
                    {
                        // 拖上下边：以拖拽边的高度为准，宽度按比例跟随
                        if (h < minH) h = minH;
                        w = (int)Math.Round(h * aspect);
                        if (w < minW) { w = minW; h = (int)Math.Round(w / aspect); }
                    }
                    switch (edge)
                    {
                        case WMSZ_LEFT:
                            r.Left = r.Right - w;
                            { int cy = (r.Top + r.Bottom) / 2; r.Top = cy - h / 2; }
                            r.Bottom = r.Top + h;
                            break;
                        case WMSZ_RIGHT:
                            r.Right = r.Left + w;
                            { int cy = (r.Top + r.Bottom) / 2; r.Top = cy - h / 2; }
                            r.Bottom = r.Top + h;
                            break;
                        case WMSZ_TOP:
                            r.Top = r.Bottom - h;
                            { int cx = (r.Left + r.Right) / 2; r.Left = cx - w / 2; }
                            r.Right = r.Left + w;
                            break;
                        case WMSZ_BOTTOM:
                            r.Bottom = r.Top + h;
                            { int cx = (r.Left + r.Right) / 2; r.Left = cx - w / 2; }
                            r.Right = r.Left + w;
                            break;
                        case WMSZ_TOPLEFT:
                            r.Left = r.Right - w;
                            r.Top = r.Bottom - h;
                            break;
                        case WMSZ_TOPRIGHT:
                            r.Right = r.Left + w;
                            r.Top = r.Bottom - h;
                            break;
                        case WMSZ_BOTTOMLEFT:
                            r.Left = r.Right - w;
                            r.Bottom = r.Top + h;
                            break;
                        case WMSZ_BOTTOMRIGHT:
                            r.Right = r.Left + w;
                            r.Bottom = r.Top + h;
                            break;
                    }
                    Marshal.StructureToPtr(r, lParam, false);
                    handled = true;
                    return new IntPtr(1);
                }
                catch { }
            }
            return IntPtr.Zero;
        }

        // ============================================================ 圆角、DWM 与窗口状态
        private double DpiX()
        {
            try { double s = VisualTreeHelper.GetDpi(this).DpiScaleX; return s > 0.1 ? s : 1.0; }
            catch { return 1.0; }
        }

        private double DpiY()
        {
            try { double s = VisualTreeHelper.GetDpi(this).DpiScaleY; return s > 0.1 ? s : 1.0; }
            catch { return 1.0; }
        }

        private bool IsRoundedState
        {
            get { return !_isFullscreen && !_isMaximized && WindowState != WindowState.Minimized; }
        }

        private void UpdateRoundRegion()
        {
            if (_hwnd == IntPtr.Zero) { return; }
            try
            {
                // 圆角态让 DWM 也按圆角绘制系统投影；全屏/最大化时关闭系统圆角，避免投影和直角屏幕边缘出现圆角缺口。
                Native.SetDwmCornerRounded(_hwnd, IsRoundedState);
                if (!IsRoundedState)
                {
                    Native.SetRoundRegion(_hwnd, 0, 0, 0, false);
                    return;
                }
                Native.RECT wr;
                if (!Native.TryGetWindowRect(_hwnd, out wr)) return;
                double s = DpiX();
                int rPx = (int)Math.Round(WindowCornerRadius * s);
                Native.SetRoundRegion(_hwnd, wr.Width, wr.Height, rPx, true);
            }
            catch { }
        }

        private void UpdateRootClip()
        {
            try
            {
                double w = _root.ActualWidth, h = _root.ActualHeight;
                if (w <= 0 || h <= 0) return;
                double r = IsRoundedState ? WindowCornerRadius : 0.0;
                _root.Clip = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
            }
            catch { }
        }

        private void ApplyDwmLook()
        {
            if (_hwnd != IntPtr.Zero) Native.ApplyWindowChromeLook(_hwnd, true);
            UpdateRoundRegion();
            UpdateRootClip();
            UpdateWindowButtonStates();
        }

        private void UpdateWindowButtonStates()
        {
            _fullBtn.Kind = _isFullscreen ? IconKind.ExitFullscreen : IconKind.Fullscreen;
            ToolTipService.SetToolTip(_fullBtn, _isFullscreen ? "退出全屏 (Esc)" : "全屏 (Ctrl+L / 单击鼠标中键)");
            bool restoreGlyph = _isMaximized || _isFullscreen;
            _maxBtn.Kind = restoreGlyph ? IconKind.Restore : IconKind.Maximize;
            ToolTipService.SetToolTip(_maxBtn, restoreGlyph ? "还原" : "最大化");
        }

        private Rect GetMonitorRectDip(bool workArea)
        {
            Native.RECT r;
            if (_hwnd != IntPtr.Zero)
            {
                Native.TryGetMonitorRect(_hwnd, workArea, out r);
                if (r.Width > 0 && r.Height > 0)
                {
                    double sx = DpiX(), sy = DpiY();
                    return new Rect(r.Left / sx, r.Top / sy, r.Width / sx, r.Height / sy);
                }
            }
            if (workArea) return SystemParameters.WorkArea;
            return new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        }

        private Rect GetWorkAreaDip()
        {
            return GetMonitorRectDip(true);
        }

        private Point ClampPositionToWorkArea(Rect wa, double left, double top, double w, double h)
        {
            double l = left, t = top;
            if (w <= wa.Width) l = Math.Max(wa.Left, Math.Min(wa.Right - w, l)); else l = wa.Left;
            if (h <= wa.Height) t = Math.Max(wa.Top, Math.Min(wa.Bottom - h, t)); else t = wa.Top;
            return new Point(l, t);
        }

        private void SetWindowBoundsDip(double left, double top, double w, double h)
        {
            if (w < MinWidth) w = MinWidth;
            if (h < MinHeight) h = MinHeight;
            Left = left;
            Top = top;
            Width = w;
            Height = h;
        }

        private void ApplyMaximizedBounds()
        {
            Rect wa = GetWorkAreaDip();
            SetWindowBoundsDip(wa.Left, wa.Top, wa.Width, wa.Height);
        }

        // 打开新图片 / 旋转后：普通状态下调整窗口到图片宽高比；最大化 / 全屏时只更新还原尺寸的宽高比。
        private void ResizeWindowToAspect(bool initial)
        {
            if (!_viewing) return;
            double aspect = _canvas.AspectRatio;
            if (aspect <= 0.01) return;
            if (_isFullscreen || _isMaximized)
            {
                AdjustStoredNormalBoundsForAspect();
                return;
            }
            Rect wa = GetWorkAreaDip();
            double maxW = Math.Max(320, wa.Width * 0.92);
            double maxH = Math.Max(180, wa.Height * 0.92);
            double w, h;
            if (initial)
            {
                double maxInitW = Math.Min(wa.Width * 0.84, 1400);
                double maxInitH = Math.Min(wa.Height * 0.86, 960);
                double natW = _canvas.OrientedPixelWidth / DpiX();
                w = Math.Max(620, natW);
                h = w / aspect;
                if (w > maxInitW) { w = maxInitW; h = w / aspect; }
                if (h > maxInitH) { h = maxInitH; w = h * aspect; }
                if (w < MinWidth) { w = MinWidth; h = w / aspect; }
                if (h < MinHeight) { h = MinHeight; w = h * aspect; }
                if (w > maxW) { w = maxW; h = w / aspect; }
                if (h > maxH) { h = maxH; w = h * aspect; }
            }
            else
            {
                double area = Math.Max(1.0, Width * Height);
                w = Math.Sqrt(area * aspect);
                h = w / aspect;
                if (w > maxW) { w = maxW; h = w / aspect; }
                if (h > maxH) { h = maxH; w = h * aspect; }
                if (w < MinWidth) { w = MinWidth; h = w / aspect; }
                if (h < MinHeight) { h = MinHeight; w = h * aspect; }
                if (w > wa.Width) { w = wa.Width; h = w / aspect; }
                if (h > wa.Height) { h = wa.Height; w = h * aspect; }
            }
            double cx = Left + Width / 2.0, cy = Top + Height / 2.0;
            double nl = cx - w / 2.0, nt = cy - h / 2.0;
            Point pos = ClampPositionToWorkArea(wa, nl, nt, w, h);
            SetWindowBoundsDip(pos.X, pos.Y, w, h);
            _normalLeft = Left; _normalTop = Top; _normalWidth = Width; _normalHeight = Height;
        }

        private void AdjustStoredNormalBoundsForAspect()
        {
            double aspect = _canvas.AspectRatio;
            if (aspect <= 0.01) return;
            Rect wa = GetWorkAreaDip();
            double w0 = _normalWidth > 10 ? _normalWidth : 1080;
            double h0 = _normalHeight > 10 ? _normalHeight : 700;
            double area = w0 * h0;
            double w = Math.Sqrt(area * aspect);
            double h = w / aspect;
            double maxW = Math.Max(320, wa.Width * 0.92), maxH = Math.Max(180, wa.Height * 0.92);
            if (w > maxW) { w = maxW; h = w / aspect; }
            if (h > maxH) { h = maxH; w = h * aspect; }
            if (w < MinWidth && aspect >= 1.0) { w = Math.Min(MinWidth, maxW); h = w / aspect; }
            if (h < MinHeight) { h = Math.Min(MinHeight, maxH); w = h * aspect; }
            double cx = _normalLeft + _normalWidth / 2.0, cy = _normalTop + _normalHeight / 2.0;
            Point pos = ClampPositionToWorkArea(wa, cx - w / 2.0, cy - h / 2.0, w, h);
            _normalLeft = pos.X; _normalTop = pos.Y; _normalWidth = w; _normalHeight = h;
        }

        private void ToggleMaximize()
        {
            NoteMouseActivity();
            if (_isFullscreen) { ExitFullscreen(); return; }
            if (WindowState == WindowState.Minimized) return;
            if (_isMaximized)
            {
                _isMaximized = false;
                SetWindowBoundsDip(_normalLeft, _normalTop, _normalWidth, _normalHeight);
                ApplyDwmLook();
                Diag.Log("MAX off {0:0},{1:0} {2:0}x{3:0}", Left, Top, Width, Height);
            }
            else
            {
                _normalLeft = Left; _normalTop = Top; _normalWidth = Width; _normalHeight = Height;
                _isMaximized = true;
                ApplyMaximizedBounds();
                ApplyDwmLook();
                Diag.Log("MAX on");
            }
            RevealChrome(false);
        }

        private void ToggleFullscreen()
        {
            if (!_isFullscreen) EnterFullscreen();
            else ExitFullscreen();
        }

        private void EnterFullscreen()
        {
            if (_isFullscreen) return;
            if (_isMaximized)
            {
                _wasMaximizedBeforeFs = true;
                _isMaximized = false;
            }
            else
            {
                _wasMaximizedBeforeFs = false;
                _normalLeft = Left; _normalTop = Top; _normalWidth = Width; _normalHeight = Height;
            }
            _isFullscreen = true;
            HideSideNav(true);
            WindowState = WindowState.Normal;
            Topmost = true;
            _wc.ResizeBorderThickness = new Thickness(0);
            Rect mon = GetMonitorRectDip(false);
            SetWindowBoundsDip(mon.Left, mon.Top, mon.Width, mon.Height);
            ApplyDwmLook();
            RevealChrome(false);
            NoteMouseActivity();
            Diag.Log("FULL on {0:0},{1:0} {2:0}x{3:0}", Left, Top, Width, Height);
        }

        private void ExitFullscreen()
        {
            if (!_isFullscreen) return;
            HideSideNav(true);
            _isFullscreen = false;
            Topmost = false;
            _wc.ResizeBorderThickness = new Thickness(12);
            WindowState = WindowState.Normal;
            if (_wasMaximizedBeforeFs)
            {
                _wasMaximizedBeforeFs = false;
                ApplyMaximizedBounds();
                _isMaximized = true;
            }
            else
            {
                _isMaximized = false;
                SetWindowBoundsDip(_normalLeft, _normalTop, _normalWidth, _normalHeight);
            }
            ApplyDwmLook();
            RevealChrome(false);
            NoteMouseActivity();
            Diag.Log("FULL off");
        }

        // ============================================================ 窗口拖动
        private void OnTitleBarMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                e.Handled = true;
                return;
            }
            if (e.ButtonState != MouseButtonState.Pressed) return;
            StartWindowMoveFromDrag();
            e.Handled = true;
        }

        private void OnEmptyOrErrorMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_viewing) return;
            if (e.ChangedButton == MouseButton.Middle)
            {
                // 未载入图片时空态欢迎页也支持中键单击进入/退出全屏
                ToggleFullscreen();
                e.Handled = true;
                return;
            }
            if (e.ChangedButton != MouseButton.Left) return;
            if (e.ClickCount == 2)
            {
                // 空态双击直接弹出打开图片对话框（不再切换最大化）
                OpenDialog();
                e.Handled = true;
                return;
            }
            if (e.ButtonState != MouseButtonState.Pressed) return;
            StartWindowMoveFromDrag();
            e.Handled = true;
        }

        private void StartWindowMoveFromDrag()
        {
            if (_isFullscreen) return;
            if (WindowState == WindowState.Minimized) return;
            bool wasMax = _isMaximized;
            Native.POINT cp;
            Native.TryGetCursorPos(out cp);
            Native.RECT r0;
            Native.TryGetWindowRect(_hwnd, out r0);
            double ratio = 0.5;
            if (wasMax)
            {
                Rect wa = GetWorkAreaDip();
                double sx = DpiX();
                if (wa.Width > 1)
                {
                    ratio = (cp.X / sx - wa.Left) / wa.Width;
                    ratio = Math.Max(0.06, Math.Min(0.94, ratio));
                }
            }
            Native.BeginSystemMove(_hwnd);
            Native.RECT r1;
            bool moved = Native.TryGetWindowRect(_hwnd, out r1)
                && (r1.Left != r0.Left || r1.Top != r0.Top || r1.Width != r0.Width || r1.Height != r0.Height);
            if (wasMax && moved)
            {
                Native.POINT cp2;
                Native.TryGetCursorPos(out cp2);
                double sx = DpiX(), sy = DpiY();
                _isMaximized = false;
                double w = Math.Max(MinWidth, _normalWidth), h = Math.Max(MinHeight, _normalHeight);
                Rect wa = GetWorkAreaDip();
                Point pos = ClampPositionToWorkArea(wa, cp2.X / sx - w * ratio, cp2.Y / sy - 16, w, h);
                Left = pos.X; Top = pos.Y; Width = w; Height = h;
                ApplyDwmLook();
                Diag.Log("MAX drag-restore {0:0},{1:0} {2:0}x{3:0}", Left, Top, Width, Height);
            }
        }

        // ============================================================ 响应式布局
        private void UpdateResponsiveLayout()
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            bool compact = w < 840;
            bool narrow = w < 580;
            _mouseModeBtn.Compact = compact;
            _fitBtn.Compact = compact;
            _textBtn.Compact = compact;
            _copyBtn.Compact = compact;
            Visibility sepVis = narrow ? Visibility.Collapsed : Visibility.Visible;
            for (int i = 0; i < _seps.Count; i++) _seps[i].Visibility = sepVis;
            _copyMenuBtn.Width = narrow ? 22 : 26;
            double sw = compact ? (narrow ? 50 : 88) : 140;
            if (Math.Abs(_slider.Width - sw) > 0.1) _slider.Width = sw;
            _zoomText.Width = narrow ? 39 : 46;
            _hintText.Visibility = w < 1000 ? Visibility.Collapsed : Visibility.Visible;
            _titleText.MaxWidth = Math.Max(140, Math.Min(360, w * 0.46));
            _statusText.MaxWidth = Math.Max(190, Math.Min(430, w - 70));
            if (_infoPanel != null)
            {
                _infoPanel.Width = Math.Min(372, Math.Max(300, w - 24));
                _infoPanel.MaxHeight = Math.Max(140, h - 56 - 108);
            }
        }

        // ============================================================ 控件自动隐藏 / HUD 动画
        private void EnsureAnim()
        {
            if (!_animTimer.IsEnabled)
            {
                _lastAnimMs = NowMs();
                _animTimer.Start();
            }
        }

        private void NoteMouseActivity()
        {
            if (_viewing) RestartIdle();
        }

        private void RestartIdle()
        {
            _idleTimer.Stop();
            if (!_viewing || _infoOpen) return;
            _idleTimer.Interval = TimeSpan.FromMilliseconds(ChromeIdleMs);
            _idleTimer.Start();
        }

        private void OnIdleTick(object sender, EventArgs e)
        {
            _idleTimer.Stop();
            if (_viewing && _chromeTarget && !_infoOpen)
            {
                Diag.Log("CHROME hide");
                HideChrome();
            }
        }

        private void RevealChrome(bool immediate)
        {
            if (!_viewing)
            {
                ForceChromeVisible();
                return;
            }
            if (_chromeLayer.Visibility != Visibility.Visible)
            {
                _chromeLayer.Visibility = Visibility.Visible;
                _chromeLayer.Opacity = immediate ? 1.0 : _chromeOpacity;
            }
            if (!_chromeTarget) Diag.Log("CHROME reveal");
            _chromeTarget = true;
            _chromeLayer.IsHitTestVisible = true;
            if (immediate)
            {
                _chromeOpacity = 1.0;
                _chromeLayer.Opacity = 1.0;
            }
            if (Mouse.OverrideCursor != null) Mouse.OverrideCursor = null;
            EnsureAnim();
            RestartIdle();
        }

        private void HideChrome()
        {
            _chromeTarget = false;
            _chromeLayer.IsHitTestVisible = false;
            _idleTimer.Stop();
            EnsureAnim();
        }

        private void ForceChromeVisible()
        {
            _chromeOpacity = 1.0;
            _chromeTarget = true;
            _chromeLayer.Visibility = Visibility.Visible;
            _chromeLayer.Opacity = 1.0;
            _chromeLayer.IsHitTestVisible = true;
            _idleTimer.Stop();
            if (Mouse.OverrideCursor != null) Mouse.OverrideCursor = null;
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            double now = NowMs();
            double dt = (now - _lastAnimMs) / 1000.0;
            _lastAnimMs = now;
            if (dt < 0) dt = 0;
            if (dt > 0.09) dt = 0.09;

            if (_chromeTarget)
            {
                if (_chromeOpacity < 1.0)
                {
                    _chromeOpacity = Math.Min(1.0, _chromeOpacity + dt / ChromeFadeInSeconds);
                    _chromeLayer.Opacity = _chromeOpacity;
                    if (_chromeOpacity >= 0.999) { _chromeOpacity = 1.0; _chromeLayer.Opacity = 1.0; }
                }
            }
            else
            {
                if (_chromeOpacity > 0.0)
                {
                    _chromeOpacity = Math.Max(0.0, _chromeOpacity - dt / ChromeFadeOutSeconds);
                    _chromeLayer.Opacity = _chromeOpacity;
                }
                if (_chromeOpacity <= 0.001)
                {
                    _chromeOpacity = 0.0;
                    _chromeLayer.Opacity = 0.0;
                    _chromeLayer.Visibility = Visibility.Collapsed;
                    _chromeLayer.IsHitTestVisible = false;
                }
            }

            if (_viewing && !_chromeTarget && _chromeOpacity <= 0.001 && IsActive && !_infoOpen && !_textMode && !_regionMode)
            {
                if (Mouse.OverrideCursor != Cursors.None) Mouse.OverrideCursor = Cursors.None;
            }
            else if (_chromeTarget || !_viewing || !IsActive || _textMode || _regionMode)
            {
                if (Mouse.OverrideCursor != null) Mouse.OverrideCursor = null;
            }

            double hudTarget = now < _hudUntilMs ? 1.0 : 0.0;
            if (hudTarget > 0.5)
            {
                if (_hud.Visibility != Visibility.Visible) _hud.Visibility = Visibility.Visible;
                if (_hudOpacity < 1.0)
                {
                    _hudOpacity = Math.Min(1.0, _hudOpacity + dt / 0.12);
                    _hud.Opacity = _hudOpacity;
                    if (_hudOpacity >= 0.999) { _hudOpacity = 1.0; _hud.Opacity = 1.0; }
                }
            }
            else
            {
                if (_hudOpacity > 0.0)
                {
                    _hudOpacity = Math.Max(0.0, _hudOpacity - dt / 0.20);
                    _hud.Opacity = _hudOpacity;
                }
                if (_hudOpacity <= 0.001)
                {
                    _hudOpacity = 0.0;
                    _hud.Opacity = 0.0;
                    _hud.Visibility = Visibility.Collapsed;
                }
            }

            double sideNavTarget = _sideNavTarget ? 1.0 : 0.0;
            if (_sideNavOpacity < sideNavTarget)
            {
                _sideNavOpacity = Math.Min(1.0, _sideNavOpacity + dt / 0.14);
                if (_sideNavLayer.Visibility != Visibility.Visible) _sideNavLayer.Visibility = Visibility.Visible;
                _sideNavLayer.Opacity = _sideNavOpacity;
            }
            else if (_sideNavOpacity > sideNavTarget)
            {
                _sideNavOpacity = Math.Max(0.0, _sideNavOpacity - dt / 0.12);
                _sideNavLayer.Opacity = _sideNavOpacity;
                if (_sideNavOpacity <= 0.001)
                {
                    _sideNavOpacity = 0.0;
                    _sideNavLayer.Opacity = 0.0;
                    _sideNavLayer.Visibility = Visibility.Collapsed;
                    _sideNavLayer.IsHitTestVisible = false;
                }
            }

            bool chromeDone = (_chromeTarget && _chromeOpacity >= 0.999) || (!_chromeTarget && _chromeOpacity <= 0.001);
            bool hudDone = (hudTarget > 0.5 && _hudOpacity >= 0.999) || (hudTarget <= 0.5 && _hudOpacity <= 0.001);
            bool sideNavDone = (_sideNavTarget && _sideNavOpacity >= 0.999) || (!_sideNavTarget && _sideNavOpacity <= 0.001);
            if (chromeDone && hudDone && sideNavDone) _animTimer.Stop();
        }

        private void ShowHud(string text, int durationMs)
        {
            _hudText.Text = text ?? "";
            double dur = Math.Max(0, durationMs);
            if (dur <= 0)
            {
                _hudUntilMs = NowMs() + 3600000.0; // 常驻，直到下一次 ShowHud
                _hudHoldTimer.Stop();
            }
            else
            {
                _hudUntilMs = NowMs() + dur;
                _hudHoldTimer.Stop();
                _hudHoldTimer.Interval = TimeSpan.FromMilliseconds(dur + 15);
                _hudHoldTimer.Start();
            }
            if (_hud.Visibility != Visibility.Visible) _hud.Visibility = Visibility.Visible;
            EnsureAnim();
        }

        // ============================================================ 根元素鼠标与快捷键
        private void OnRootPreviewMouseMove(object sender, MouseEventArgs e)
        {
            // 用屏幕绝对坐标判断“鼠标是否真的滑过”：翻页重排窗口、切换光标或控件显隐时 WPF 可能补发
            // 相对坐标已变化的 MouseMove，不能把它当作鼠标活动而重新唤出控件。
            Point cursor = e.GetPosition(_root);
            Native.POINT cp;
            if (Native.TryGetCursorPos(out cp)) cursor = new Point(cp.X, cp.Y);
            bool moved = !_hasLastMousePos || Math.Abs(cursor.X - _lastMousePos.X) + Math.Abs(cursor.Y - _lastMousePos.Y) > 0.5;
            if (!moved) return;
            _hasLastMousePos = true;
            _lastMousePos = cursor;
            if (_viewing) RevealChrome(false);
            else if (Mouse.OverrideCursor != null) Mouse.OverrideCursor = null;
        }

        private void OnRootPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!IsActive) { try { Activate(); } catch { } }
            // 点击全屏两侧的翻页按钮属于纯看图操作，不唤醒顶部/底部控件。
            if (_sideNavLayer != null && _sideNavLayer.Visibility == Visibility.Visible && IsInsideVisualTree(e.OriginalSource as DependencyObject, _sideNavLayer)) return;
            if (_viewing) RevealChrome(false);
        }

        private static bool IsInsideVisualTree(DependencyObject source, DependencyObject ancestor)
        {
            DependencyObject cur = source;
            int guard = 0;
            while (cur != null && guard++ < 128)
            {
                if (ReferenceEquals(cur, ancestor)) return true;
                DependencyObject parent = null;
                try { parent = VisualTreeHelper.GetParent(cur); } catch { }
                if (parent == null && cur is FrameworkElement) parent = (cur as FrameworkElement).Parent;
                cur = parent;
            }
            return false;
        }

        private void HandleArrow(int dx, int dy)
        {
            if (_hasSession == false || _files.Count == 0) return;
            bool overflow = _viewing && _canvas.IsOverflowing;
            if (overflow)
            {
                _canvas.ScrollByViewport(dx, dy);
                Diag.Log("ARROW scroll dx={0} dy={1} pan={2:0.#},{3:0.#}", dx, dy, _canvas.PanX, _canvas.PanY);
            }
            else
            {
                int step = (dx + dy) > 0 ? 1 : -1;
                Navigate(step);
            }
        }

        private void HandleEscape()
        {
            if (_textMenuPopup != null && _textMenuPopup.IsOpen) { CloseTextMenu(); return; }
            if (_regionMenuPopup != null && _regionMenuPopup.IsOpen) { CloseRegionMenu(); return; }
            if (_copyMenuPopup != null && _copyMenuPopup.IsOpen) { CloseCopyMenu(); return; }
            if (_regionMode) { ExitRegionMode(); ShowHud("已取消区域选择", 1000); return; }
            if (_textMode || _ocrBusy) { ExitTextMode(); ShowHud("已退出文字选择", 1000); return; }
            if (_infoOpen) { CloseInfoPanel(); return; }
            // 没有待取消的菜单/选区/信息面板时，Esc 直接关闭程序（窗口与全屏状态均生效）。
            Close();
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_printing) return;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            ModifierKeys mods = Keyboard.Modifiers;
            bool ctrl = (mods & ModifierKeys.Control) != 0;
            bool alt = (mods & ModifierKeys.Alt) != 0;

            if (ctrl && !alt)
            {
                switch (key)
                {
                    case Key.C:
                        if (_textMode && _textAnchor >= 0 && _textEnd >= 0)
                        {
                            e.Handled = true;
                            CopySelectedText();
                            return;
                        }
                        break;
                    case Key.P:
                        e.Handled = true;
                        RequestPrint();
                        return;
                    case Key.O:
                        e.Handled = true;
                        OpenDialog();
                        return;
                    case Key.OemPlus:
                    case Key.Add:
                        e.Handled = true;
                        ZoomStepBy(1);
                        return;
                    case Key.OemMinus:
                    case Key.Subtract:
                        e.Handled = true;
                        ZoomStepBy(-1);
                        return;
                    case Key.D0:
                    case Key.NumPad0:
                        e.Handled = true;
                        SetFit();
                        return;
                    case Key.D9:
                    case Key.NumPad9:
                        e.Handled = true;
                        SetActual();
                        return;
                    case Key.L:
                        e.Handled = true;
                        ToggleFullscreen();
                        return;
                }
            }

            if (alt && !ctrl)
            {
                if (key == Key.R)
                {
                    e.Handled = true;
                    RotateCurrent();
                    return;
                }
                if (key == Key.F)
                {
                    e.Handled = true;
                    ToggleMouseMode();
                    return;
                }
                if (key == Key.F4)
                {
                    e.Handled = true;
                    Close();
                    return;
                }
            }

            if (!ctrl && !alt)
            {
                switch (key)
                {
                    case Key.Left:
                        e.Handled = true;
                        HandleArrow(-1, 0);
                        return;
                    case Key.Right:
                        e.Handled = true;
                        HandleArrow(1, 0);
                        return;
                    case Key.Up:
                        e.Handled = true;
                        HandleArrow(0, -1);
                        return;
                    case Key.Down:
                        e.Handled = true;
                        HandleArrow(0, 1);
                        return;
                    case Key.Escape:
                        e.Handled = true;
                        HandleEscape();
                        return;
                    case Key.Enter:
                        if (_regionMode && _regionRectPx.HasValue)
                        {
                            e.Handled = true;
                            CopyRegionFromSelection();
                            return;
                        }
                        break;
                    case Key.F11:
                        e.Handled = true;
                        ToggleFullscreen();
                        return;
                }
            }
        }
    }
}
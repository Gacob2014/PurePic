using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PreviewLite
{
    public sealed partial class PreviewWindow
    {
        // ============================================================ 打开与翻页
        private static int FindIndexIgnoreCase(List<string> list, string fullPath)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], fullPath, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private void OpenDialog()
        {
            if (_printing) return;
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Title = "选择要查看的图片";
            dlg.Filter = ImageFormats.BuildOpenFilter();
            dlg.Multiselect = false;
            dlg.CheckFileExists = true;
            dlg.RestoreDirectory = true;
            try
            {
                string initDir = null;
                if (_info != null && !string.IsNullOrEmpty(_info.FilePath))
                {
                    initDir = Path.GetDirectoryName(_info.FilePath);
                    if (string.IsNullOrEmpty(initDir) || !Directory.Exists(initDir)) initDir = null;
                }
                if (initDir == null)
                {
                    // 每次启动程序后的首次打开（或错误/空态）默认定位到系统“图片”文件夹
                    try { initDir = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures); } catch { initDir = null; }
                    if (string.IsNullOrEmpty(initDir) || !Directory.Exists(initDir)) initDir = null;
                }
                if (initDir != null) dlg.InitialDirectory = initDir;
            }
            catch { }
            bool? ok = dlg.ShowDialog(this);
            if (ok == true && !string.IsNullOrEmpty(dlg.FileName))
            {
                OpenSinglePath(dlg.FileName, false);
            }
        }

        private void OpenStartupPath(string path)
        {
            if (string.IsNullOrEmpty(path)) { ApplyEmptyState(); return; }
            if (Directory.Exists(path))
            {
                List<string> imgs = ImageFormats.ScanFolder(path, null);
                if (imgs.Count == 0)
                {
                    ApplyEmptyState();
                    ShowHud("文件夹内没有可查看的图片", 1800);
                    return;
                }
                OpenSinglePath(imgs[0], true);
                return;
            }
            OpenSinglePath(path, true);
        }

        private void OpenSinglePath(string path, bool fromStartup)
        {
            string full;
            try { full = ImageFormats.SafeFullPath(path); }
            catch { full = path ?? ""; }
            if (string.IsNullOrEmpty(full)) return;

            if (Directory.Exists(full))
            {
                List<string> imgs = ImageFormats.ScanFolder(full, null);
                if (imgs.Count == 0)
                {
                    if (fromStartup) { ApplyEmptyState(); ShowHud("文件夹内没有可查看的图片", 1800); }
                    else ShowHud("文件夹内没有可查看的图片", 1700);
                    return;
                }
                full = imgs[0];
            }

            if (!File.Exists(full))
            {
                if (fromStartup) ShowFailedSession(full, "文件不存在或已被移动");
                else ShowHud("文件不存在或已被移动", 1700);
                return;
            }
            if (!ImageFormats.IsSupportedExt(Path.GetExtension(full)))
            {
                if (fromStartup) ShowFailedSession(full, "这不是受支持的图片格式");
                else ShowHud("仅支持图片文件", 1700);
                return;
            }

            string dir = null;
            try { dir = Path.GetDirectoryName(full); } catch { }
            List<string> list = ImageFormats.ScanFolder(dir, full);
            if (list.Count == 0) list.Add(full);
            int idx = FindIndexIgnoreCase(list, full);
            if (idx < 0) { list.Insert(0, full); idx = 0; }
            _files.Clear();
            _files.AddRange(list);
            _index = idx;
            _hasSession = true;
            LoadIndex(idx, false);
        }

        private void ShowFailedSession(string full, string message)
        {
            _files.Clear();
            _files.Add(full);
            _index = 0;
            _hasSession = true;
            ShowErrorView(0, message);
        }

        private void ApplyEmptyState()
        {
            StopZoomAnimation();
            CloseInfoPanel();
            ResetInteractionModes();
            ReleaseCurrentImage();
            _files.Clear();
            _index = -1;
            _hasSession = false;
            _emptyView.Visibility = Visibility.Visible;
            _errorView.Visibility = Visibility.Collapsed;
            _bottomPanel.Visibility = Visibility.Collapsed;
            _titleText.Text = "PurePic";
            ToolTipService.SetToolTip(_titlePill, null);
            _indexChip.Visibility = Visibility.Collapsed;
            Title = "PurePic";
            _lockAspect = 0;
            _wheelAccum = 0;
            _zoomText.Text = "—";
            _slider.SetPercentSilent(100);
            _statusText.Text = "";
            DisableImageControls();
            HideSideNav(true);
            ForceChromeVisible();
            UpdateCanvasCursor();
            Diag.Log("STATE empty");
        }

        private void ReleaseCurrentImage()
        {
            _canvas.Clear();
            _info = null;
            _viewing = false;
        }

        private void LoadIndex(int idx, bool keepChromeState)
        {
            if (idx < 0 || idx >= _files.Count) return;
            StopZoomAnimation();
            CloseInfoPanel();
            ResetInteractionModes();
            // 翻页前先记住：此前是否已经在看图、控件是否处于自动隐藏状态。
            // ReleaseCurrentImage 会把 _viewing 置 false，不能据此误判成首次打开而重新唤出控件。
            bool wasViewing = _viewing;
            bool keepChromeHidden = keepChromeState && !_chromeTarget;
            ReleaseCurrentImage();
            _index = idx;
            string file = _files[idx];
            try
            {
                ImageInfo loaded;
                _root.Cursor = Cursors.Wait;
                try { loaded = ImageLoader.Load(file); }
                finally { _root.Cursor = null; }
                ApplyImage(loaded, wasViewing, keepChromeState, keepChromeHidden);
            }
            catch (ImageLoadException ex)
            {
                ShowErrorView(idx, ex.Message, keepChromeHidden);
            }
            catch (Exception ex)
            {
                Diag.Log("LOAD exception idx={0} \"{1}\" {2}: {3}", idx + 1, file, ex.GetType().Name, ex.Message);
                ShowErrorView(idx, "无法解码这张图片，文件可能已损坏或格式不受支持", keepChromeHidden);
            }
        }

        private void ApplyImage(ImageInfo info, bool wasViewing, bool keepChromeState, bool keepChromeHidden)
        {
            _info = info;
            _viewing = true;
            _errorView.Visibility = Visibility.Collapsed;
            _emptyView.Visibility = Visibility.Collapsed;

            _canvas.SetImage(info.Bitmap, info.PixelWidth, info.PixelHeight, info.HasAlpha);
            _lockAspect = info.AspectRatio;
            UpdateTitleForImage();
            UpdateStatus();
            _bottomPanel.Visibility = Visibility.Visible;
            _wheelAccum = 0;
            _lastPageNavMs = 0;

            ResizeWindowToAspect(!wasViewing);
            UpdateZoomUi();
            UpdateCanvasCursor();

            if (keepChromeHidden)
            {
                // 翻页前控件已自动隐藏：保持隐藏与隐藏光标，直到鼠标真正滑过。
                if (Mouse.OverrideCursor != Cursors.None) Mouse.OverrideCursor = Cursors.None;
                Diag.Log("CHROME keep hidden");
            }
            else if (!wasViewing)
            {
                RevealChrome(true);
            }
            else if (_chromeTarget)
            {
                if (Mouse.OverrideCursor != null) Mouse.OverrideCursor = null;
                RestartIdle();
            }
            else if (!keepChromeState)
            {
                // 用户主动重新选择图片（Ctrl+O / 拖入）时唤出控件。
                RevealChrome(false);
            }

            Diag.Log("OPEN ok idx={0}/{1} file=\"{2}\" fmt={3} view={4}x{5} zoom={6:0.####} fit={7} win={8:0},{9:0} {10:0}x{11:0}",
                _index + 1, _files.Count, info.FilePath, info.FormatLabel, info.PixelWidth, info.PixelHeight,
                _canvas.Zoom, _canvas.IsFitMode, Left, Top, Width, Height);
        }

        private void ShowErrorView(int idx, string message, bool keepChromeHidden = false)
        {
            StopZoomAnimation();
            ResetInteractionModes();
            _viewing = false;
            _info = null;
            _infoOpen = false;
            _infoBtn.Active = false;
            _infoPanel.Visibility = Visibility.Collapsed;
            _canvas.Clear();

            string file = (idx >= 0 && idx < _files.Count) ? _files[idx] : "";
            string name = "";
            try { name = Path.GetFileName(file); } catch { }
            if (string.IsNullOrEmpty(name)) name = file;

            _emptyView.Visibility = Visibility.Collapsed;
            _errorView.Visibility = Visibility.Visible;
            _bottomPanel.Visibility = Visibility.Visible;
            _titleText.Text = name;
            ToolTipService.SetToolTip(_titlePill, string.IsNullOrEmpty(file) ? null : file);
            _indexChip.Visibility = _files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _indexText.Text = (idx + 1) + " / " + _files.Count;
            Title = name + " - PurePic";

            _errName.Text = name;
            _errMsg.Text = message ?? "无法解码这张图片";
            HideSideNav(true);
            _errHint.Text = _files.Count > 1
                ? "按方向键 ← → 浏览同文件夹的其他图片，或按 Ctrl+O 重新选择"
                : "按 Ctrl+O 选择其他图片";

            _lockAspect = 0;
            _wheelAccum = 0;
            long len = 0;
            try { if (File.Exists(file)) len = new FileInfo(file).Length; } catch { }
            _statusText.Text = "读取失败  ·  " + (len > 0 ? FormatUtil.Bytes(len) : "无法读取文件");
            _zoomText.Text = "—";
            _slider.SetPercentSilent(100);
            DisableImageControls();
            if (keepChromeHidden)
            {
                _chromeTarget = false;
                _chromeOpacity = 0.0;
                _chromeLayer.Opacity = 0.0;
                _chromeLayer.Visibility = Visibility.Collapsed;
                _chromeLayer.IsHitTestVisible = false;
                _idleTimer.Stop();
                Mouse.OverrideCursor = Cursors.None;
                Diag.Log("CHROME keep hidden");
            }
            else
            {
                ForceChromeVisible();
            }
            UpdateCanvasCursor();
            Diag.Log("OPEN fail idx={0}/{1} file=\"{2}\" msg={3}", idx + 1, _files.Count, file, message);
        }

        private void DisableImageControls()
        {
            _rotateBtn.SetButtonEnabled(false);
            _infoBtn.SetButtonEnabled(false);
            _fitBtn.SetButtonEnabled(false);
            _mouseModeBtn.SetButtonEnabled(false);
            _textBtn.SetButtonEnabled(false);
            _copyBtn.SetButtonEnabled(false);
            _copyMenuBtn.SetButtonEnabled(false);
            _slider.SetButtonEnabled(false);
            _zoomOutBtn.SetButtonEnabled(false);
            _zoomInBtn.SetButtonEnabled(false);
            _fitBtn.Active = false;
            _textBtn.Active = false;
            _copyBtn.Active = false;
            _copyMenuBtn.Active = false;
            _fullBtn.SetButtonEnabled(true);
        }

        private void UpdateTitleForImage()
        {
            if (_info == null) return;
            _titleText.Text = _info.FileName;
            ToolTipService.SetToolTip(_titlePill, _info.FilePath);
            _indexChip.Visibility = Visibility.Visible;
            _indexText.Text = (_index + 1) + " / " + _files.Count;
            Title = _info.FileName + " - PurePic";
        }

        private void UpdateStatus()
        {
            if (_info == null) { _statusText.Text = ""; return; }
            int dw = _info.IsDownscaled ? _info.OriginalPixelWidth : _info.PixelWidth;
            int dh = _info.IsDownscaled ? _info.OriginalPixelHeight : _info.PixelHeight;
            _statusText.Text = _info.FormatLabel + "  ·  " + dw + " × " + dh + "  ·  " + FormatUtil.Bytes(_info.FileSize);
            string tip = _info.FormatFriendly + " · " + dw + " × " + dh + " 像素 · " + FormatUtil.Number(_info.FileSize, "N0") + " 字节";
            if (_info.IsDownscaled) tip += " · 超大图已等比缩小为 " + _info.PixelWidth + " × " + _info.PixelHeight + " 解码查看";
            ToolTipService.SetToolTip(_statusText, tip);
        }

        private void Navigate(int step)
        {
            if (_files.Count == 0) return;
            int n = _files.Count;
            if (n <= 1)
            {
                ShowHud("文件夹内只有这一张图片", 1400);
                return;
            }
            int ni = _index + step;
            if (ni < 0) ni = n - 1;
            if (ni >= n) ni = 0;
            if (ni == _index) return;
            Diag.Log("NAV from={0} step={1} to={2}", _index + 1, step, ni + 1);
            LoadIndex(ni, true);
        }

        // ============================================================ 缩放 / 旋转 / 鼠标模式
        private void UpdateZoomUi()
        {
            bool v = _viewing && _info != null;
            _rotateBtn.SetButtonEnabled(v);
            _infoBtn.SetButtonEnabled(v);
            _fitBtn.SetButtonEnabled(v);
            _textBtn.SetButtonEnabled(v);
            _copyBtn.SetButtonEnabled(v);
            _copyMenuBtn.SetButtonEnabled(v);
            _mouseModeBtn.SetButtonEnabled(v);
            _slider.SetButtonEnabled(v);
            if (!v)
            {
                _zoomText.Text = "—";
                _fitBtn.Active = false;
                _fitBtn.SetContent(IconKind.Fit, "整页", "整页适应 / 实际大小切换 (Ctrl+0 整页，Ctrl+9 实际)");
                _zoomOutBtn.SetButtonEnabled(false);
                _zoomInBtn.SetButtonEnabled(false);
                return;
            }
            double pct = _canvas.Zoom * 100.0;
            _slider.SetPercentSilent(pct);
            _zoomText.Text = FormatUtil.Percent(pct);
            if (_canvas.IsFitMode)
            {
                _fitBtn.SetContent(IconKind.Fit, "整页", "当前：整页适应 · 再次点击切换到实际大小 (Ctrl+9)");
                _fitBtn.Active = true;
            }
            else if (_canvas.IsAtActual)
            {
                _fitBtn.SetContent(IconKind.Actual, "实际", "当前：实际大小 100% · 再次点击切换到整页适应 (Ctrl+0)");
                _fitBtn.Active = true;
            }
            else
            {
                _fitBtn.SetContent(IconKind.Fit, "整页", "整页适应 (Ctrl+0) · 再次点击切换到实际大小");
                _fitBtn.Active = false;
            }
            _zoomOutBtn.SetButtonEnabled(pct > ZoomSlider.MinPercent * 1.004);
            _zoomInBtn.SetButtonEnabled(pct < ZoomSlider.MaxPercent * 0.996);
        }

        private void UpdateCanvasCursor()
        {
            if (!_viewing) { _canvas.Cursor = null; return; }
            if (_regionMode)
            {
                if (_regionSelecting) { _canvas.Cursor = Cursors.Cross; return; }
                if (_regionRectPx.HasValue)
                {
                    int z = _regionAdjustZone != RegionZoneNone ? _regionAdjustZone : _regionHoverZone;
                    _canvas.Cursor = RegionCursorForZone(z);
                    return;
                }
                _canvas.Cursor = Cursors.Cross; return;
            }
            if (_textMode || _ocrBusy) { _canvas.Cursor = Cursors.IBeam; return; }
            if (_leftPanning || _middleDown) { _canvas.Cursor = Cursors.SizeAll; return; }
            _canvas.Cursor = (_canvas.IsOverflowing && !_infoOpen) ? Cursors.SizeAll : null;
        }

        private void ToggleFitActual()
        {
            if (!_viewing) return;
            if (_canvas.IsFitMode) SetActual();
            else SetFit();
        }

        private void SetFit()
        {
            if (!_viewing) return;
            StopZoomAnimation();
            _canvas.SetFitMode();
            // 只有“整页适应”状态才把窗口恢复并锁定到图片比例
            ResizeWindowToAspect(false);
            UpdateZoomUi();
            UpdateCanvasCursor();
            ShowHud("整页适应 · " + FormatUtil.Percent(_canvas.Zoom * 100.0), 1200);
            Diag.Log("FIT zoom={0:0.####} win={1:0}x{2:0}", _canvas.Zoom, Width, Height);
        }

        private void SetActual()
        {
            if (!_viewing) return;
            StopZoomAnimation();
            _canvas.SetActualSize();
            UpdateZoomUi();
            UpdateCanvasCursor();
            ShowHud("实际大小 · 100%", 1200);
            Diag.Log("ACTUAL zoom={0:0.####}", _canvas.Zoom);
        }

        // 双击画面：在“整页适应”与“实际大小 100%”之间平滑缩放切换。
        // 从整页切到实际以双击点为缩放锚点；切回整页时把变形后的窗口先恢复到图片比例，再让缩放动画收敛到适应比例。
        private void ToggleFitActualSmooth(Point? anchor)
        {
            if (!_viewing) return;
            bool currentlyFit = _canvas.IsFitMode || (_zoomAnimOn && _zoomAnimSettleFit);
            if (currentlyFit)
            {
                double from = _canvas.Zoom;
                if (Math.Abs(from - 1.0) < 0.0008)
                {
                    SetActual();
                    return;
                }
                StartZoomAnimation(1.0, anchor, false);
                ShowHud("实际大小 · 100%", 1200);
                Diag.Log("SMOOTH actual from={0:0.####} anchor={1} win={2:0}x{3:0}",
                    from, anchor.HasValue ? "mouse" : "center", Width, Height);
                return;
            }
            // 实际大小状态下若用户自由拉伸过窗口，回到整页前先恢复窗口宽高比；本来就匹配的窗口不做任何移动。
            if (WindowAspectNeedsRestore())
            {
                ResizeWindowToAspect(false);
                UpdateLayout();
            }
            double cur = _canvas.Zoom;
            double target = _canvas.FitZoom;
            if (Math.Abs(target - cur) < 0.00002)
            {
                SetFit();
                return;
            }
            StartZoomAnimation(target, null, true);
            ShowHud("整页适应 · " + FormatUtil.Percent(target * 100.0), 1200);
            Diag.Log("SMOOTH fit from={0:0.####} target={1:0.####} win={2:0}x{3:0}",
                cur, target, Width, Height);
        }

        private bool WindowAspectNeedsRestore()
        {
            if (_isFullscreen || _isMaximized) return false;
            double aspect = _canvas.AspectRatio;
            if (aspect <= 0.01) return false;
            double vw = _canvas.ActualWidth, vh = _canvas.ActualHeight;
            if (vw <= 1 || vh <= 1) return false;
            // 仅当窗口与图片比例相差明显（>0.6%）才恢复；取整导致的微小比例差由整页铺满修正吸收。
            return Math.Abs(vw / vh - aspect) / aspect > 0.006;
        }

        private void ZoomStepBy(int dir)
        {
            if (!_viewing) return;
            double baseZoom = _zoomAnimOn ? _zoomAnimTarget : _canvas.Zoom;
            double target = ClampZoom(baseZoom * (dir > 0 ? 1.25 : 0.8));
            if (Math.Abs(target - baseZoom) < 0.00002) return;
            Point center = new Point(_canvas.ActualWidth / 2.0, _canvas.ActualHeight / 2.0);
            StartZoomAnimation(target, center);
            ShowHud("缩放 " + FormatUtil.Percent(target * 100.0), 800);
            Diag.Log("ZOOM dir={0} target={1:0.####} zoom={2:0.####}", dir, target, _canvas.Zoom);
        }

        private void OnSliderUserChanged()
        {
            if (!_viewing) return;
            StopZoomAnimation();
            double target = _slider.Percent / 100.0;
            _canvas.SetZoom(target, null);
            UpdateZoomUi();
            UpdateCanvasCursor();
            NoteMouseActivity();
            Diag.Log("SLIDER percent={0:0.##} zoom={1:0.####}", _slider.Percent, _canvas.Zoom);
        }

        private void RotateCurrent()
        {
            if (!_viewing) return;
            StopZoomAnimation();
            ExitRegionMode();
            ExitTextMode();
            _canvas.RotateCW();
            _lockAspect = _canvas.AspectRatio;
            // 仅整页适应时让窗口跟随新的宽高比；已缩放状态保持窗口尺寸不变
            if (_canvas.IsFitMode) ResizeWindowToAspect(false);
            UpdateZoomUi();
            UpdateCanvasCursor();
            if (_infoOpen) BuildInfoContent();
            ShowHud("已顺时针旋转 90°（仅当前查看，不写入原文件）", 1600);
            Diag.Log("ROTATE rot={0} aspect={1:0.####} zoom={2:0.####} fit={3} win={4:0},{5:0} {6:0}x{7:0}",
                _canvas.Rotation, _lockAspect, _canvas.Zoom, _canvas.IsFitMode, Left, Top, Width, Height);
        }

        // ============================================================ 平滑缩放动画
        private static double ClampZoom(double z)
        {
            if (double.IsNaN(z) || double.IsInfinity(z)) return 1.0;
            if (z < ImageCanvas.MinZoom) return ImageCanvas.MinZoom;
            if (z > ImageCanvas.MaxZoom) return ImageCanvas.MaxZoom;
            return z;
        }

        private void StopZoomAnimation()
        {
            if (_zoomAnimTimer != null) _zoomAnimTimer.Stop();
            _zoomAnimOn = false;
            _zoomAnimSettleFit = false;
        }

        private void StartZoomAnimation(double target, Point? anchor)
        {
            StartZoomAnimation(target, anchor, false);
        }

        private void StartZoomAnimation(double target, Point? anchor, bool settleFit)
        {
            if (!_viewing || _info == null) return;
            double t = ClampZoom(target);
            double cur = _canvas.Zoom;
            if (Math.Abs(t - cur) < 0.00002)
            {
                StopZoomAnimation();
                if (settleFit)
                {
                    _canvas.SetFitMode();
                    ResizeWindowToAspect(false);
                    UpdateZoomUi();
                    UpdateCanvasCursor();
                }
                return;
            }
            _zoomAnimTarget = t;
            _zoomAnimAnchor = anchor;
            _zoomAnimSettleFit = settleFit;
            _zoomAnimOn = true;
            _zoomAnimLastMs = NowMs();
            if (!_zoomAnimTimer.IsEnabled) _zoomAnimTimer.Start();
        }

        private void OnZoomAnimTick(object sender, EventArgs e)
        {
            if (!_zoomAnimOn || !_viewing)
            {
                StopZoomAnimation();
                return;
            }
            double now = NowMs();
            double dt = (now - _zoomAnimLastMs) / 1000.0;
            _zoomAnimLastMs = now;
            if (dt <= 0) dt = 0.016;
            if (dt > 0.05) dt = 0.05;
            double cur = _canvas.Zoom;
            double target = _zoomAnimTarget;
            double k = 1.0 - Math.Exp(-dt / 0.065);
            double next = cur + (target - cur) * k;
            double diff = Math.Abs(target - next);
            bool done = false;
            if (diff <= Math.Max(0.00002, Math.Abs(target) * 0.0012))
            {
                next = target;
                _zoomAnimOn = false;
                _zoomAnimTimer.Stop();
                done = true;
            }
            bool settleFit = done && _zoomAnimSettleFit;
            _canvas.SetZoom(next, _zoomAnimAnchor);
            if (settleFit)
            {
                _zoomAnimSettleFit = false;
                // 动画收敛到整页适应比例后正式落回 fit 状态：清除残余平移并恢复窗口比例锁定。
                _canvas.SetFitMode();
                ResizeWindowToAspect(false);
                UpdateZoomUi();
                UpdateCanvasCursor();
                Diag.Log("FIT smooth zoom={0:0.####} win={1:0}x{2:0}", _canvas.Zoom, Width, Height);
            }
        }

        private void UpdateMouseModeUi()
        {
            if (_mouseMode == MouseWheelMode.Page)
            {
                _mouseModeBtn.SetContent(IconKind.MousePage, "滚轮 翻页", "当前鼠标滚轮：翻页；点击或按 Alt+F 切换为缩放");
            }
            else
            {
                _mouseModeBtn.SetContent(IconKind.MouseZoom, "滚轮 缩放", "当前鼠标滚轮：缩放（以光标为中心）；点击或按 Alt+F 切换为翻页");
            }
            _mouseModeBtn.Active = true;
        }

        private void ToggleMouseMode()
        {
            if (!_viewing) return;
            _mouseMode = _mouseMode == MouseWheelMode.Page ? MouseWheelMode.Zoom : MouseWheelMode.Page;
            UpdateMouseModeUi();
            _wheelAccum = 0;
            if (_mouseMode == MouseWheelMode.Page) HideSideNav(true);
            ShowHud("鼠标滚轮：" + (_mouseMode == MouseWheelMode.Page ? "翻页" : "缩放") + "（Alt+F 切换）", 1500);
            Diag.Log("MOUSEMODE {0}", _mouseMode);
        }

        // ============================================================ 信息面板
        private void ToggleInfoPanel()
        {
            if (!_viewing) return;
            if (_infoOpen) CloseInfoPanel();
            else OpenInfoPanel();
        }

        private void OpenInfoPanel()
        {
            if (!_viewing || _info == null) return;
            _infoOpen = true;
            BuildInfoContent();
            _infoPanel.Visibility = Visibility.Visible;
            _infoBtn.Active = true;
            RevealChrome(false);
            _idleTimer.Stop();
            UpdateCanvasCursor();
            Diag.Log("INFO open");
        }

        private void CloseInfoPanel()
        {
            if (!_infoOpen)
            {
                _infoPanel.Visibility = Visibility.Collapsed;
                _infoBtn.Active = false;
                return;
            }
            _infoOpen = false;
            _infoPanel.Visibility = Visibility.Collapsed;
            _infoBtn.Active = false;
            if (_viewing && _chromeTarget) RestartIdle();
            UpdateCanvasCursor();
            Diag.Log("INFO close");
        }

        private void AddInfoSection(string title)
        {
            TextBlock t = new TextBlock();
            t.Text = title;
            t.FontSize = 11.5;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = Ui.BrAccent;
            t.Margin = new Thickness(0, 15, 0, 7);
            _infoStack.Children.Add(t);
        }

        private void AddInfoRow(string label, string value)
        {
            Grid g = new Grid();
            g.Margin = new Thickness(0, 0, 0, 6);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock l = new TextBlock();
            l.Text = label;
            l.FontSize = 11.5;
            l.Foreground = Ui.BrText3;
            l.TextWrapping = TextWrapping.NoWrap;
            l.Margin = new Thickness(0, 0, 8, 0);
            TextBlock v = new TextBlock();
            v.Text = string.IsNullOrEmpty(value) ? "—" : value;
            v.FontSize = 11.5;
            v.Foreground = Ui.BrText;
            v.TextWrapping = TextWrapping.Wrap;
            v.LineHeight = 18;
            Grid.SetColumn(l, 0);
            Grid.SetColumn(v, 1);
            g.Children.Add(l);
            g.Children.Add(v);
            _infoStack.Children.Add(g);
        }

        private void AddInfoNote(string text)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontSize = 11;
            t.Foreground = Ui.BrText3;
            t.TextWrapping = TextWrapping.Wrap;
            t.LineHeight = 18;
            t.Margin = new Thickness(0, 4, 0, 2);
            _infoStack.Children.Add(t);
        }

        private void BuildInfoContent()
        {
            _infoStack.Children.Clear();
            if (_info == null) return;
            ImageInfo info = _info;

            TextBlock fn = new TextBlock();
            fn.Text = info.FileName;
            fn.FontSize = 15.5;
            fn.FontWeight = FontWeights.SemiBold;
            fn.Foreground = Ui.BrText;
            fn.TextWrapping = TextWrapping.Wrap;
            fn.Margin = new Thickness(0, 12, 0, 0);
            _infoStack.Children.Add(fn);

            int showW = info.IsDownscaled ? info.OriginalPixelWidth : info.PixelWidth;
            int showH = info.IsDownscaled ? info.OriginalPixelHeight : info.PixelHeight;
            TextBlock summary = new TextBlock();
            summary.Text = info.FormatLabel + " · " + showW + " × " + showH + " · " + FormatUtil.Bytes(info.FileSize);
            summary.FontSize = 11.5;
            summary.Foreground = Ui.BrText2;
            summary.TextWrapping = TextWrapping.Wrap;
            summary.Margin = new Thickness(0, 5, 0, 0);
            _infoStack.Children.Add(summary);

            AddInfoSection("文件");
            string ext = (info.Extension ?? "").TrimStart('.').ToUpperInvariant();
            string fmtFriendly = info.FormatFriendly ?? "";
            bool extRedundant = fmtFriendly.Length > 0 && ext.Length > 0 && fmtFriendly.IndexOf(ext, StringComparison.OrdinalIgnoreCase) >= 0;
            AddInfoRow("格式", fmtFriendly + (ext.Length > 0 && !extRedundant ? "（" + ext + "）" : ""));
            AddInfoRow("像素尺寸", showW + " × " + showH + " 像素"
                + (info.ExifOrientation > 1 ? "（已按 EXIF 方向自动摆正）" : ""));
            if (info.IsDownscaled)
            {
                double mp = (double)showW * showH / 1000000.0;
                AddInfoRow("超大图解码", "原图约 " + FormatUtil.Number(mp, "0.0") + " 百万像素，已等比缩小为 "
                    + info.PixelWidth + " × " + info.PixelHeight + " 查看；复制/裁剪/打印基于该查看尺寸");
            }
            AddInfoRow("文件大小", FormatUtil.Bytes(info.FileSize) + "（" + FormatUtil.Number((double)info.FileSize, "N0") + " 字节）");
            AddInfoRow("修改时间", FormatUtil.DateTimeText(info.Modified));
            AddInfoRow("所在路径", info.FilePath);

            AddInfoSection("图像");
            AddInfoRow("像素格式", info.PixelText);
            AddInfoRow("透明通道", info.HasAlpha ? "有" : "无");
            AddInfoRow("帧数", info.FrameCount <= 1 ? "1" : info.FrameCount + "（静态显示首帧）");
            string dpi = (info.DpiX > 0 && info.DpiY > 0)
                ? (Math.Round(info.DpiX) + " × " + Math.Round(info.DpiY) + " DPI（仅元数据）")
                : "未提供";
            AddInfoRow("分辨率", dpi);
            AddInfoRow("当前旋转", _canvas.Rotation + "°" + (_canvas.Rotation == 0 ? "（未旋转）" : "（仅查看，不写入文件）"));
            AddInfoRow("EXIF 方向", info.ExifOrientation > 1 ? "方向值 " + info.ExifOrientation + "（已自动摆正）" : "正常（方向值 1）");
            if (!string.IsNullOrEmpty(info.CodecName)) AddInfoRow("显示引擎", info.CodecName);

            AddInfoSection("拍摄信息（EXIF）");
            if (info.Exif == null || info.Exif.Count == 0)
            {
                AddInfoNote("这张图片没有可读取的 EXIF 拍摄信息。");
            }
            else
            {
                for (int i = 0; i < info.Exif.Count; i++)
                {
                    AddInfoRow(info.Exif[i].Key, info.Exif[i].Value);
                }
            }
            AddInfoNote("PurePic 只读取图片，不会保存或修改原文件。");
            _infoScroll.ScrollToTop();
        }

        // ============================================================ 打印
        private void RequestPrint()
        {
            if (_printing) return;
            if (!_viewing || _info == null)
            {
                ShowHud("请先打开一张图片再打印", 1500);
                return;
            }
            string folder = "";
            try { folder = Path.GetDirectoryName(_info.FilePath) ?? ""; } catch { }
            string baseName = "image";
            try
            {
                baseName = Path.GetFileNameWithoutExtension(_info.FileName);
                if (string.IsNullOrEmpty(baseName)) baseName = "image";
            }
            catch { }
            int total = Math.Max(1, _files.Count);
            Func<int, PrintImage> getPrintImage = delegate(int pageIndex)
            {
                if (pageIndex < 0 || pageIndex >= _files.Count) return null;
                if (pageIndex == _index && _info != null && _viewing)
                {
                    return BuildPrintImage(_info, _canvas.Rotation);
                }
                ImageInfo other = ImageLoader.Load(_files[pageIndex]);
                return BuildPrintImage(other, 0);
            };

            PrintDialogWindow dlg;
            try
            {
                dlg = new PrintDialogWindow(this, _index, total, baseName, folder, getPrintImage);
            }
            catch (Exception ex)
            {
                Diag.Log("PRINT dialog fail {0}", ex.Message);
                MessageBox.Show(this, "无法打开打印对话框：\n" + ex.Message, "PurePic", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            bool? ok = dlg.ShowDialog();
            if (ok != true || dlg.Request == null)
            {
                Diag.Log("PRINT cancel");
                return;
            }
            PrintRequest req = dlg.Request;

            _printing = true;
            _root.IsEnabled = false;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                ShowHud("正在准备打印…", 0);
                FlushUi();

                PrintService.PrintPages(req, getPrintImage,
                    delegate(int k, int totalPages)
                    {
                        ShowHud("正在打印 第 " + Math.Min(totalPages, k + 1) + " / " + totalPages + " 页…", 0);
                        FlushUi();
                    });

                string msg;
                if (!string.IsNullOrEmpty(req.OutputPath))
                {
                    msg = "已输出 PDF：" + Path.GetFileName(req.OutputPath);
                }
                else
                {
                    msg = "已发送打印任务：" + req.Printer + "（" + req.Pages.Count + " 页 × " + Math.Max(1, req.Copies) + " 份）";
                }
                ShowHud(msg, 3200);
                Diag.Log("PRINT ok printer=\"{0}\" pages={1} copies={2} out=\"{3}\"", req.Printer, req.Pages.Count, req.Copies, req.OutputPath ?? "");
            }
            catch (Exception ex)
            {
                Diag.Log("PRINT fail {0}", ex.Message);
                ShowHud("打印失败", 1600);
                Mouse.OverrideCursor = null;
                MessageBox.Show(this, "打印失败：\n" + ex.Message, "PurePic", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _printing = false;
                _root.IsEnabled = true;
                Mouse.OverrideCursor = null;
                if (_viewing && _chromeTarget) RestartIdle();
            }
        }

        private static PrintImage BuildPrintImage(ImageInfo info, int rotation)
        {
            PrintImage pi = new PrintImage();
            pi.Bitmap = info.Bitmap;
            pi.RotationCW = rotation;
            pi.DpiX = info.DpiX > 0.5 ? info.DpiX : 96.0;
            pi.DpiY = info.DpiY > 0.5 ? info.DpiY : 96.0;
            pi.SourceWidth = info.IsDownscaled ? info.OriginalPixelWidth : info.PixelWidth;
            pi.SourceHeight = info.IsDownscaled ? info.OriginalPixelHeight : info.PixelHeight;
            return pi;
        }

        private void FlushUi()
        {
            try
            {
                _hud.UpdateLayout();
                DispatcherFrame frame = new DispatcherFrame();
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
                Dispatcher.PushFrame(frame);
            }
            catch { }
        }

        // ============================================================ 复制 / 文字选择 / 区域选择
        private BitmapSource GetOrientedBitmap()
        {
            if (_info == null || _info.Bitmap == null) return null;
            BitmapSource src = _info.Bitmap;
            int rot = _canvas != null ? _canvas.Rotation : 0;
            if (rot == 0) return src;
            TransformedBitmap tb = new TransformedBitmap(src, new RotateTransform(rot));
            if (tb.CanFreeze) tb.Freeze();
            return tb;
        }

        private BitmapSource GetOrientedCroppedBitmap(Int32Rect rect)
        {
            BitmapSource oriented = GetOrientedBitmap();
            if (oriented == null) return null;
            int x = Math.Max(0, rect.X), y = Math.Max(0, rect.Y);
            int x2 = Math.Min(oriented.PixelWidth, rect.X + rect.Width);
            int y2 = Math.Min(oriented.PixelHeight, rect.Y + rect.Height);
            if (x2 <= x || y2 <= y) return null;
            if (x == 0 && y == 0 && x2 == oriented.PixelWidth && y2 == oriented.PixelHeight) return oriented;
            CroppedBitmap cb = new CroppedBitmap(oriented, new Int32Rect(x, y, x2 - x, y2 - y));
            if (cb.CanFreeze) cb.Freeze();
            return cb;
        }

        private static bool TryCopyBitmap(BitmapSource bmp)
        {
            if (bmp == null) return false;
            for (int i = 0; i < 8; i++)
            {
                try
                {
                    Clipboard.SetImage(bmp);
                    return true;
                }
                catch (Exception)
                {
                    try { Thread.Sleep(35); } catch { }
                }
            }
            return false;
        }

        private static bool TryCopyText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < 8; i++)
            {
                try
                {
                    Clipboard.SetText(text);
                    return true;
                }
                catch (Exception)
                {
                    try { Thread.Sleep(35); } catch { }
                }
            }
            return false;
        }

        private void CopyFullImage()
        {
            if (!_viewing || _info == null) return;
            BitmapSource bmp;
            try { bmp = GetOrientedBitmap(); }
            catch (Exception ex) { Diag.Log("COPY full prep fail {0}", ex.Message); ShowHud("复制图片失败", 1500); return; }
            if (bmp == null) { ShowHud("复制图片失败", 1500); return; }
            bool ok = TryCopyBitmap(bmp);
            ShowHud(ok ? ("已复制图片 · " + bmp.PixelWidth + " × " + bmp.PixelHeight + " 像素") : "复制图片失败", 1600);
            Diag.Log("COPY full {0} {1}x{2} rot={3}", ok ? "ok" : "fail", bmp.PixelWidth, bmp.PixelHeight, _canvas.Rotation);
        }

        private void ToggleCopyMenu()
        {
            if (!_viewing) return;
            if (_copyMenuPopup.IsOpen) CloseCopyMenu();
            else OpenCopyMenu();
        }

        private void OpenCopyMenu()
        {
            if (!_viewing || _copyMenuPopup == null) return;
            CloseTextMenu();
            CloseRegionMenu();
            _copyMenuPopup.PlacementTarget = _copyMenuBtn;
            _copyMenuPopup.IsOpen = true;
            _copyMenuBtn.Active = true;
            RevealChrome(false);
            Diag.Log("COPYMENU open");
        }

        private void CloseCopyMenu()
        {
            if (_copyMenuPopup != null && _copyMenuPopup.IsOpen) _copyMenuPopup.IsOpen = false;
            if (!_regionMode) _copyMenuBtn.Active = false;
        }

        // ---------- 文字选择（按需 OCR） ----------
        private void ToggleTextMode()
        {
            if (!_viewing) return;
            CloseCopyMenu();
            CloseTextMenu();
            CloseRegionMenu();
            if (_textMode || _ocrBusy)
            {
                ExitTextMode();
                ShowHud("已退出文字选择", 1000);
                return;
            }
            ExitRegionMode();
            if (_ocrWords != null && _ocrWords.Count > 0)
            {
                _textMode = true;
                _textBtn.Active = true;
                _textAnchor = -1;
                _textEnd = -1;
                _textHover = -1;
                UpdateCanvasCursor();
                RevealChrome(false);
                ShowHud("文字选择：拖动鼠标选择文字，Ctrl+C 或右击复制 · Esc 退出", 2400);
                Diag.Log("TEXT on cached words={0}", _ocrWords.Count);
                RefreshSelectionOverlay();
                return;
            }
            StartOcr();
        }

        private void StartOcr()
        {
            if (!_viewing || _info == null) return;
            BitmapSource oriented;
            byte[] bits;
            int cw, ch;
            try
            {
                oriented = GetOrientedBitmap();
                OcrService.RenderForOcr(oriented, out bits, out cw, out ch);
            }
            catch (Exception ex)
            {
                _textMode = false;
                _ocrBusy = false;
                _textBtn.Active = false;
                UpdateCanvasCursor();
                ShowHud("文字识别准备失败", 1600);
                Diag.Log("OCR prep fail {0}", ex.Message);
                return;
            }
            int ow = oriented.PixelWidth, oh = oriented.PixelHeight;
            _textMode = true;
            _ocrBusy = true;
            _ocrWords = null;
            _textAnchor = -1;
            _textEnd = -1;
            _textHover = -1;
            _textBtn.Active = true;
            RefreshSelectionOverlay();
            UpdateCanvasCursor();
            RevealChrome(false);
            ShowHud("正在识别文字…", 0);
            int token = ++_ocrToken;
            Diag.Log("OCR start idx={0} rot={1} bmp={2}x{3} src={4}x{5}", _index + 1, _canvas.Rotation, cw, ch, ow, oh);
            OcrService.RecognizeAsync(bits, cw, ch, ow, oh,
                delegate(List<OcrWordBox> words)
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)delegate { OnOcrDone(token, words, null); });
                },
                delegate(string err)
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)delegate { OnOcrDone(token, null, err); });
                });
        }

        private void OnOcrDone(int token, List<OcrWordBox> words, string error)
        {
            if (token != _ocrToken) return;
            _ocrBusy = false;
            if (!_viewing || !_textMode) return;
            if (error != null)
            {
                ExitTextMode();
                ShowHud("文字识别不可用：" + error, 2200);
                Diag.Log("OCR fail {0}", error);
                return;
            }
            if (words == null || words.Count == 0)
            {
                ExitTextMode();
                ShowHud("未识别到文字", 1600);
                Diag.Log("OCR empty");
                return;
            }
            _ocrWords = words;
            _textAnchor = -1;
            _textEnd = -1;
            _textHover = -1;
            ShowHud("文字选择：拖动鼠标选择文字，Ctrl+C 或右击复制 · Esc 退出", 2400);
            UpdateCanvasCursor();
            RefreshSelectionOverlay();
            Diag.Log("OCR ok words={0}", words.Count);
        }

        private void ExitTextMode()
        {
            bool was = _textMode || _ocrBusy || _textAnchor >= 0;
            _textMode = false;
            _ocrBusy = false;
            _textSelecting = false;
            _textBtn.Active = false;
            _textAnchor = -1;
            _textEnd = -1;
            _textHover = -1;
            _ocrToken++;
            _pendingTextMenu = false;
            CloseTextMenu();
            if (_canvas != null && _canvas.IsMouseCaptured && !_leftPanning && !_middleDown) _canvas.ReleaseMouseCapture();
            RefreshSelectionOverlay();
            UpdateCanvasCursor();
            if (was) Diag.Log("TEXT off");
        }

        private int HitWordIndex(Point viewPt, bool insideOnly)
        {
            if (_ocrWords == null || _ocrWords.Count == 0) return -1;
            double ox, oy;
            bool inImg = _canvas.ViewToOriented(viewPt, out ox, out oy);
            if (insideOnly && !inImg) return -1;
            int best = -1;
            double bestD = double.MaxValue;
            for (int i = 0; i < _ocrWords.Count; i++)
            {
                Rect r = _ocrWords[i].PixelRect;
                double m = Math.Max(2.0, Math.Min(r.Width, r.Height) * 0.10);
                if (ox >= r.Left - m && ox <= r.Right + m && oy >= r.Top - m && oy <= r.Bottom + m) return i;
                if (!insideOnly)
                {
                    double dx = ox < r.Left ? r.Left - ox : (ox > r.Right ? ox - r.Right : 0);
                    double dy = oy < r.Top ? r.Top - oy : (oy > r.Bottom ? oy - r.Bottom : 0);
                    double d = dx * dx + dy * dy;
                    if (d < bestD) { bestD = d; best = i; }
                }
            }
            return insideOnly ? -1 : best;
        }

        private void BeginTextSelection(Point p)
        {
            if (_ocrBusy) { ShowHud("正在识别文字，请稍候…", 1000); return; }
            if (_ocrWords == null || _ocrWords.Count == 0) return;
            int hit = HitWordIndex(p, true);
            if (hit < 0)
            {
                _textAnchor = -1;
                _textEnd = -1;
                _textHover = -1;
                RefreshSelectionOverlay();
                return;
            }
            _textSelecting = true;
            _textDownMs = NowMs();
            _textAnchor = hit;
            _textEnd = hit;
            _textHover = hit;
            _canvas.CaptureMouse();
            RefreshSelectionOverlay();
            UpdateCanvasCursor();
            Diag.Log("TEXT start word={0} \"{1}\"", hit, _ocrWords[hit].Text);
        }

        private void UpdateTextSelection(Point p)
        {
            int idx = HitWordIndex(p, false);
            if (idx >= 0 && idx != _textEnd)
            {
                _textEnd = idx;
                RefreshSelectionOverlay();
            }
        }

        private void FinishTextSelection()
        {
            if (!_textSelecting) return;
            _textSelecting = false;
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
            int lo = Math.Min(_textAnchor, _textEnd);
            int hi = Math.Max(_textAnchor, _textEnd);
            string text = OcrService.JoinWords(_ocrWords, lo, hi);
            RefreshSelectionOverlay();
            UpdateCanvasCursor();
            if (string.IsNullOrEmpty(text)) return;
            // 只保留选区，不自动复制；等待 Ctrl+C 或右键菜单
            ShowHud("已选择 " + text.Length + " 字 · Ctrl+C 或右击复制", 1800);
            Diag.Log("TEXT select words={0} chars={1}", hi - lo + 1, text.Length);
        }

        private string SelectedText()
        {
            if (_ocrWords == null || _ocrWords.Count == 0 || _textAnchor < 0 || _textEnd < 0) return "";
            int lo = Math.Min(_textAnchor, _textEnd);
            int hi = Math.Max(_textAnchor, _textEnd);
            lo = Math.Max(0, lo);
            hi = Math.Min(_ocrWords.Count - 1, hi);
            if (hi < lo) return "";
            return OcrService.JoinWords(_ocrWords, lo, hi);
        }

        private void CopySelectedText()
        {
            if (!_textMode) return;
            string text = SelectedText();
            if (string.IsNullOrEmpty(text))
            {
                ShowHud("请先拖动选择文字", 1200);
                return;
            }
            bool ok = TryCopyText(text);
            ShowHud(ok ? ("已复制文字 · " + text.Length + " 字") : "复制文字失败", 1500);
            Diag.Log("TEXT copy {0} chars={1} text=\"{2}\"", ok ? "ok" : "fail", text.Length, text);
        }

        private void ShowPopupNear(Popup popup, FrameworkElement panel, Point p)
        {
            if (popup == null || panel == null) return;
            double cw = _canvas.ActualWidth, ch = _canvas.ActualHeight;
            double pw = panel.ActualWidth > 0 ? panel.ActualWidth : panel.DesiredSize.Width;
            double ph = panel.ActualHeight > 0 ? panel.ActualHeight : panel.DesiredSize.Height;
            if (pw <= 0) pw = 210;
            if (ph <= 0) ph = 44;
            double x = p.X + 4;
            double y = p.Y + 4;
            if (x + pw + 4 > cw) x = p.X - pw - 4;
            if (y + ph + 4 > ch) y = p.Y - ph - 4;
            popup.HorizontalOffset = Math.Max(4, x);
            popup.VerticalOffset = Math.Max(4, y);
            popup.IsOpen = true;
        }

        private void ShowTextContextMenu(Point p)
        {
            if (!_textMode || _textMenuPopup == null) return;
            if (string.IsNullOrEmpty(SelectedText())) return;
            CloseRegionMenu();
            if (_textCopyItem != null) _textCopyItem.SetButtonEnabled(true);
            ShowPopupNear(_textMenuPopup, _textMenuPopup.Child as FrameworkElement, p);
            Diag.Log("TEXTMENU open");
        }

        private void ShowRegionContextMenu(Point p)
        {
            if (!_regionMode || !_regionRectPx.HasValue || _regionMenuPopup == null) return;
            CloseTextMenu();
            CloseCopyMenu();
            if (_regionClearItem != null) _regionClearItem.SetButtonEnabled(_regionStrokes.Count > 0);
            for (int i = 0; i < _regionColorBtns.Count; i++) _regionColorBtns[i].Selected = (_regionColorBtns[i].Swatch == _regionPenColor);
            for (int i = 0; i < _regionWidthBtns.Count; i++) _regionWidthBtns[i].Selected = (Math.Abs(_regionWidthBtns[i].StrokeWidth - _regionPenWidthDip) < 0.01);
            ShowPopupNear(_regionMenuPopup, _regionMenuPopup.Child as FrameworkElement, p);
            Diag.Log("REGIONMENU open");
        }

        private void OnRegionColorClick(object sender, EventArgs e)
        {
            ColorDotButton b = sender as ColorDotButton;
            if (b == null) return;
            _regionPenColor = b.Swatch;
            for (int i = 0; i < _regionColorBtns.Count; i++) _regionColorBtns[i].Selected = (_regionColorBtns[i] == b);
            Diag.Log("REGION pen color=#{0:X2}{1:X2}{2:X2}", _regionPenColor.R, _regionPenColor.G, _regionPenColor.B);
        }

        private void OnRegionWidthClick(object sender, EventArgs e)
        {
            StrokeWidthButton b = sender as StrokeWidthButton;
            if (b == null) return;
            _regionPenWidthDip = b.StrokeWidth;
            for (int i = 0; i < _regionWidthBtns.Count; i++) _regionWidthBtns[i].Selected = (_regionWidthBtns[i] == b);
            Diag.Log("REGION pen widthDip={0:0.##}", _regionPenWidthDip);
        }

        private void CloseTextMenu()
        {
            if (_textMenuPopup != null && _textMenuPopup.IsOpen) _textMenuPopup.IsOpen = false;
        }

        private void CloseRegionMenu()
        {
            if (_regionMenuPopup != null && _regionMenuPopup.IsOpen) _regionMenuPopup.IsOpen = false;
        }

        private void OnCanvasRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_viewing) return;
            _pendingTextMenu = false;
            _pendingRegionMenu = false;
            Point p = e.GetPosition(_canvas);
            if (_regionMode && _regionRectPx.HasValue)
            {
                Rect vr = RegionViewRect();
                Rect hit = vr;
                hit.Inflate(8, 8);
                if (!hit.IsEmpty && hit.Contains(p))
                {
                    _pendingRegionMenu = true;
                    _pendingMenuPoint = p;
                }
                e.Handled = true;
                return;
            }
            if (_textMode && !_ocrBusy && _ocrWords != null && _ocrWords.Count > 0)
            {
                int selLo = -1, selHi = -2;
                if (_textAnchor >= 0 && _textEnd >= 0)
                {
                    selLo = Math.Min(_textAnchor, _textEnd);
                    selHi = Math.Max(_textAnchor, _textEnd);
                }
                int hit = HitWordIndex(p, true);
                if (hit < 0)
                {
                    // 点在选区范围（含行间空隙）内也允许弹出复制菜单
                    if (selLo >= 0)
                    {
                        Rect union = Rect.Empty;
                        for (int i = selLo; i <= selHi; i++)
                        {
                            Rect vr = WordViewRect(_ocrWords[i]);
                            if (vr.IsEmpty) continue;
                            if (union.IsEmpty) union = vr;
                            else union.Union(vr);
                        }
                        if (!union.IsEmpty)
                        {
                            union.Inflate(4, 4);
                            if (union.Contains(p)) hit = selLo;
                        }
                    }
                }
                if (hit >= 0)
                {
                    if (hit < selLo || hit > selHi)
                    {
                        _textAnchor = hit;
                        _textEnd = hit;
                        _textHover = hit;
                        RefreshSelectionOverlay();
                    }
                    _pendingTextMenu = true;
                    _pendingMenuPoint = p;
                    e.Handled = true;
                    return;
                }
            }
        }

        // 在鼠标右键抬起后再打开菜单：避免 StaysOpen=false 的弹层被同一次右键抬起立即关闭
        private void OnCanvasRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_viewing) return;
            if (_pendingRegionMenu)
            {
                _pendingRegionMenu = false;
                if (_regionMode && _regionRectPx.HasValue) ShowRegionContextMenu(_pendingMenuPoint);
                e.Handled = true;
                return;
            }
            if (_pendingTextMenu)
            {
                _pendingTextMenu = false;
                if (_textMode) ShowTextContextMenu(_pendingMenuPoint);
                e.Handled = true;
            }
        }

        // ---------- 区域选择复制 ----------
        private void EnterRegionMode()
        {
            if (!_viewing) return;
            ExitTextMode();
            CloseCopyMenu();
            CloseTextMenu();
            CloseRegionMenu();
            _regionMode = true;
            _regionSelecting = false;
            _regionDrawing = false;
            _regionAdjustZone = RegionZoneNone;
            _regionHoverZone = RegionZoneNone;
            _regionRectPx = null;
            _regionStrokes.Clear();
            _regionAdjustStartStrokes = null;
            _copyBtn.Active = true;
            _copyMenuBtn.Active = true;
            RefreshSelectionOverlay();
            UpdateCanvasCursor();
            RevealChrome(false);
            ShowHud("区域选择：拖动鼠标框选要复制的区域 · Esc 取消", 2400);
            Diag.Log("REGION on");
        }

        private void ExitRegionMode()
        {
            CloseRegionMenu();
            bool was = _regionMode || _regionSelecting || _regionRectPx.HasValue;
            _regionMode = false;
            _regionSelecting = false;
            _regionDrawing = false;
            _regionAdjustZone = RegionZoneNone;
            _regionHoverZone = RegionZoneNone;
            _regionRectPx = null;
            _regionStrokes.Clear();
            _regionAdjustStartStrokes = null;
            _pendingRegionMenu = false;
            if (_copyBtn != null) _copyBtn.Active = false;
            if (_copyMenuBtn != null) _copyMenuBtn.Active = false;
            if (_canvas != null && _canvas.IsMouseCaptured && !_leftPanning && !_middleDown) _canvas.ReleaseMouseCapture();
            RefreshSelectionOverlay();
            UpdateCanvasCursor();
            if (was) Diag.Log("REGION off");
        }

        private void ResetInteractionModes()
        {
            CloseCopyMenu();
            CloseTextMenu();
            CloseRegionMenu();
            _regionMode = false;
            _regionSelecting = false;
            _regionDrawing = false;
            _regionAdjustZone = RegionZoneNone;
            _regionHoverZone = RegionZoneNone;
            _regionRectPx = null;
            _regionStrokes.Clear();
            _regionAdjustStartStrokes = null;
            _pendingTextMenu = false;
            _pendingRegionMenu = false;
            _textMode = false;
            _ocrBusy = false;
            _textSelecting = false;
            _textAnchor = -1;
            _textEnd = -1;
            _textHover = -1;
            _ocrWords = null;
            _ocrToken++;
            if (_textBtn != null) _textBtn.Active = false;
            if (_copyBtn != null) _copyBtn.Active = false;
            if (_copyMenuBtn != null) _copyMenuBtn.Active = false;
            if (_overlay != null) _overlay.ClearAll();
            if (_canvas != null && _canvas.IsMouseCaptured && !_leftPanning && !_middleDown) _canvas.ReleaseMouseCapture();
            UpdateCanvasCursor();
            Diag.Log("MODES reset");
        }

        private static double ClampD(double v, double lo, double hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }

        private Rect GetRegionAllowedViewRect()
        {
            if (_canvas == null || !_canvas.HasImage) return Rect.Empty;
            Rect imageRect = _canvas.GetImageRectInView();
            Rect cw = new Rect(0, 0, _canvas.ActualWidth, _canvas.ActualHeight);
            Rect allowed = Rect.Intersect(imageRect, cw);
            if (allowed.IsEmpty || allowed.Width <= 0 || allowed.Height <= 0) return Rect.Empty;
            return allowed;
        }

        private Rect GetClampedRegionViewRect()
        {
            Rect allowed = GetRegionAllowedViewRect();
            if (allowed.IsEmpty) return Rect.Empty;
            double ax = ClampD(_regionStartView.X, allowed.Left, allowed.Right);
            double ay = ClampD(_regionStartView.Y, allowed.Top, allowed.Bottom);
            double bx = ClampD(_regionCurView.X, allowed.Left, allowed.Right);
            double by = ClampD(_regionCurView.Y, allowed.Top, allowed.Bottom);
            double x0 = Math.Min(ax, bx), y0 = Math.Min(ay, by);
            double x1 = Math.Max(ax, bx), y1 = Math.Max(ay, by);
            return new Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        }

        private Rect RegionViewRect()
        {
            if (!_regionRectPx.HasValue || _canvas == null || !_canvas.HasImage) return Rect.Empty;
            Rect px = _regionRectPx.Value;
            return _canvas.OrientedToViewRect(px.X, px.Y, px.Width, px.Height);
        }

        private Rect ConvertViewRectToPx(Rect r)
        {
            double ox0, oy0, ox1, oy1;
            _canvas.ViewToOriented(new Point(r.Left, r.Top), out ox0, out oy0);
            _canvas.ViewToOriented(new Point(r.Right, r.Bottom), out ox1, out oy1);
            int ow = _canvas.OrientedPixelWidth, oh = _canvas.OrientedPixelHeight;
            double x0 = ClampD(Math.Min(ox0, ox1), 0, ow);
            double x1 = ClampD(Math.Max(ox0, ox1), 0, ow);
            double y0 = ClampD(Math.Min(oy0, oy1), 0, oh);
            double y1 = ClampD(Math.Max(oy0, oy1), 0, oh);
            if (x1 - x0 < 0.5) x1 = Math.Min(ow, x0 + 0.5);
            if (y1 - y0 < 0.5) y1 = Math.Min(oh, y0 + 0.5);
            return new Rect(x0, y0, Math.Max(0.5, x1 - x0), Math.Max(0.5, y1 - y0));
        }

        private void BeginRegionSelection(Point p)
        {
            double ox, oy;
            if (!_canvas.ViewToOriented(p, out ox, out oy))
            {
                ShowHud("请在图片范围内框选", 1100);
                return;
            }
            _regionSelecting = true;
            _regionDownMs = NowMs();
            _regionDrawing = false;
            _regionAdjustZone = RegionZoneNone;
            _regionStartView = p;
            _regionCurView = p;
            _regionRectPx = null;
            _regionStrokes.Clear();
            _canvas.CaptureMouse();
            RefreshSelectionOverlay();
            UpdateCanvasCursor();
        }

        private void UpdateRegionSelection(Point p)
        {
            if (!_regionSelecting) return;
            _regionCurView = p;
            RefreshSelectionOverlay();
        }

        private void FinishRegionSelection()
        {
            if (!_regionSelecting) return;
            _regionSelecting = false;
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
            Rect r = GetClampedRegionViewRect();
            bool tooSmall = r.IsEmpty || r.Width < 5.0 || r.Height < 5.0;
            if (!tooSmall)
            {
                Rect px = ConvertViewRectToPx(r);
                tooSmall = px.Width < RegionMinPx || px.Height < RegionMinPx;
                if (!tooSmall)
                {
                    _regionRectPx = px;
                    _regionStrokes.Clear();
                    _regionHoverZone = RegionZoneDraw;
                    RefreshSelectionOverlay();
                    UpdateCanvasCursor();
                    ShowHud("选区已创建 · 拖边角调整 · 选区内涂鸦 · 回车/双击/右击复制 · Esc 取消", 2800);
                    Diag.Log("REGION select x={0:0.0} y={1:0.0} w={2:0.0} h={3:0.0}", px.X, px.Y, px.Width, px.Height);
                    return;
                }
            }
            _regionRectPx = null;
            _regionStrokes.Clear();
            _regionHoverZone = RegionZoneNone;
            RefreshSelectionOverlay();
            UpdateCanvasCursor();
            ShowHud("请在图片上拖动框选区域 · Esc 取消", 1500);
            Diag.Log("REGION select cancel small");
        }

        private int HitRegionZone(Point p)
        {
            if (!_regionRectPx.HasValue) return RegionZoneNone;
            Rect r = RegionViewRect();
            if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) return RegionZoneNone;
            const double cornerHit = 9.0;
            const double edgeBand = 6.0;
            // 四角
            if (p.X >= r.Left - cornerHit && p.X <= r.Left + cornerHit && p.Y >= r.Top - cornerHit && p.Y <= r.Top + cornerHit) return RegionZoneNW;
            if (p.X >= r.Right - cornerHit && p.X <= r.Right + cornerHit && p.Y >= r.Top - cornerHit && p.Y <= r.Top + cornerHit) return RegionZoneNE;
            if (p.X >= r.Left - cornerHit && p.X <= r.Left + cornerHit && p.Y >= r.Bottom - cornerHit && p.Y <= r.Bottom + cornerHit) return RegionZoneSW;
            if (p.X >= r.Right - cornerHit && p.X <= r.Right + cornerHit && p.Y >= r.Bottom - cornerHit && p.Y <= r.Bottom + cornerHit) return RegionZoneSE;
            // 四边（整条边可拖拽调整）
            if (p.Y >= r.Top - edgeBand && p.Y <= r.Top + edgeBand && p.X >= r.Left && p.X <= r.Right) return RegionZoneN;
            if (p.Y >= r.Bottom - edgeBand && p.Y <= r.Bottom + edgeBand && p.X >= r.Left && p.X <= r.Right) return RegionZoneS;
            if (p.X >= r.Left - edgeBand && p.X <= r.Left + edgeBand && p.Y >= r.Top && p.Y <= r.Bottom) return RegionZoneW;
            if (p.X >= r.Right - edgeBand && p.X <= r.Right + edgeBand && p.Y >= r.Top && p.Y <= r.Bottom) return RegionZoneE;
            // 内部：涂鸦（按住 Shift 拖动则整体移动）
            if (r.Contains(p)) return RegionZoneDraw;
            return RegionZoneNone;
        }

        private static bool IsRegionResizeZone(int zone)
        {
            return zone >= RegionZoneNW && zone <= RegionZoneW;
        }

        private static Cursor RegionCursorForZone(int zone)
        {
            switch (zone)
            {
                case RegionZoneNW:
                case RegionZoneSE:
                    return Cursors.SizeNWSE;
                case RegionZoneNE:
                case RegionZoneSW:
                    return Cursors.SizeNESW;
                case RegionZoneN:
                case RegionZoneS:
                    return Cursors.SizeNS;
                case RegionZoneW:
                case RegionZoneE:
                    return Cursors.SizeWE;
                case RegionZoneMove:
                    return Cursors.SizeAll;
                case RegionZoneDraw:
                    return Cursors.Pen;
                default:
                    return Cursors.Cross;
            }
        }

        // 区域模式左键按下统一入口，返回是否已处理
        private bool HandleRegionMouseDown(Point p, int clickCount, bool shift)
        {
            if (!_regionMode) return false;
            if (_regionRectPx.HasValue && !_regionSelecting)
            {
                int zone = HitRegionZone(p);
                if (zone != RegionZoneNone && clickCount >= 2)
                {
                    CopyRegionFromSelection();
                    return true;
                }
                if (zone == RegionZoneDraw)
                {
                    if (shift) BeginRegionMove(p);
                    else BeginRegionStroke(p);
                    return true;
                }
                if (IsRegionResizeZone(zone))
                {
                    BeginRegionResize(p, zone);
                    return true;
                }
                // 点击选区外：若在图片内则重新框选
                double ox, oy;
                if (_canvas.ViewToOriented(p, out ox, out oy))
                {
                    BeginRegionSelection(p);
                    return true;
                }
                return true;
            }
            BeginRegionSelection(p);
            return true;
        }

        private void BeginRegionResize(Point p, int zone)
        {
            _regionAdjustZone = zone;
            _regionDownMs = NowMs();
            _regionAdjustStartView = p;
            _regionAdjustStartViewRect = RegionViewRect();
            _regionAdjustStartRectPx = _regionRectPx ?? Rect.Empty;
            _regionAdjustStartStrokes = null;
            _regionHoverZone = zone;
            if (!_canvas.IsMouseCaptured) _canvas.CaptureMouse();
            UpdateCanvasCursor();
        }

        private void BeginRegionMove(Point p)
        {
            _regionAdjustZone = RegionZoneMove;
            _regionDownMs = NowMs();
            _regionAdjustStartView = p;
            _regionAdjustStartViewRect = RegionViewRect();
            _regionAdjustStartRectPx = _regionRectPx ?? Rect.Empty;
            _regionAdjustStartStrokes = CloneStrokes(_regionStrokes);
            _regionHoverZone = RegionZoneMove;
            if (!_canvas.IsMouseCaptured) _canvas.CaptureMouse();
            UpdateCanvasCursor();
        }

        private static List<RegionStroke> CloneStrokes(List<RegionStroke> src)
        {
            List<RegionStroke> copy = new List<RegionStroke>();
            if (src == null) return copy;
            for (int i = 0; i < src.Count; i++)
            {
                RegionStroke a = src[i];
                RegionStroke b = new RegionStroke();
                b.WidthPx = a.WidthPx;
                b.Color = a.Color;
                for (int k = 0; k < a.Points.Count; k++) b.Points.Add(a.Points[k]);
                copy.Add(b);
            }
            return copy;
        }

        private void BeginRegionStroke(Point p)
        {
            double ox, oy;
            _canvas.ViewToOriented(p, out ox, out oy);
            int ow = _canvas.OrientedPixelWidth, oh = _canvas.OrientedPixelHeight;
            ox = ClampD(ox, 0, ow);
            oy = ClampD(oy, 0, oh);
            RegionStroke s = new RegionStroke();
            double dpi = _canvas.DpiScaleX();
            s.WidthPx = Math.Max(0.8, _regionPenWidthDip * dpi / Math.Max(0.0001, _canvas.Zoom));
            s.Color = _regionPenColor;
            s.Points.Add(new Point(ox, oy));
            _regionStrokes.Add(s);
            _regionDrawing = true;
            _regionAdjustZone = RegionZoneDraw;
            _regionDownMs = NowMs();
            _regionHoverZone = RegionZoneDraw;
            if (!_canvas.IsMouseCaptured) _canvas.CaptureMouse();
            RefreshSelectionOverlay();
            UpdateCanvasCursor();
        }

        private void AppendRegionStroke(Point p)
        {
            if (!_regionDrawing || _regionStrokes.Count == 0) return;
            RegionStroke s = _regionStrokes[_regionStrokes.Count - 1];
            double ox, oy;
            _canvas.ViewToOriented(p, out ox, out oy);
            ox = ClampD(ox, 0, _canvas.OrientedPixelWidth);
            oy = ClampD(oy, 0, _canvas.OrientedPixelHeight);
            Point last = s.Points[s.Points.Count - 1];
            double dx = ox - last.X, dy = oy - last.Y;
            if (dx * dx + dy * dy < 1.5) return;
            s.Points.Add(new Point(ox, oy));
            RefreshSelectionOverlay();
        }

        private void FinishRegionStroke()
        {
            if (!_regionDrawing) return;
            _regionDrawing = false;
            _regionAdjustZone = RegionZoneNone;
            if (_regionStrokes.Count > 0)
            {
                int idx = _regionStrokes.Count - 1;
                RegionStroke s = _regionStrokes[idx];
                bool tiny = s.Points.Count < 2;
                if (!tiny)
                {
                    double len = 0;
                    for (int i = 1; i < s.Points.Count; i++)
                    {
                        double dx = s.Points[i].X - s.Points[i - 1].X;
                        double dy = s.Points[i].Y - s.Points[i - 1].Y;
                        len += Math.Sqrt(dx * dx + dy * dy);
                    }
                    if (len < 2.5) tiny = true;
                }
                if (tiny) _regionStrokes.RemoveAt(idx);
                else Diag.Log("REGION stroke points={0} widthPx={1:0.##} color=#{2:X2}{3:X2}{4:X2}", s.Points.Count, s.WidthPx, s.Color.R, s.Color.G, s.Color.B);
            }
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
            RefreshSelectionOverlay();
            UpdateCanvasCursor();
        }

        private void UpdateRegionAdjust(Point p)
        {
            Rect allowed = GetRegionAllowedViewRect();
            if (allowed.IsEmpty) return;
            Rect start = _regionAdjustStartViewRect;
            if (start.IsEmpty) return;
            double dx = p.X - _regionAdjustStartView.X;
            double dy = p.Y - _regionAdjustStartView.Y;

            if (_regionAdjustZone == RegionZoneMove)
            {
                double nx = ClampD(start.X + dx, allowed.Left, Math.Max(allowed.Left, allowed.Right - start.Width));
                double ny = ClampD(start.Y + dy, allowed.Top, Math.Max(allowed.Top, allowed.Bottom - start.Height));
                Rect moved = new Rect(nx, ny, start.Width, start.Height);
                _regionRectPx = ConvertViewRectToPx(moved);
                if (_regionAdjustStartStrokes != null)
                {
                    double ox0, oy0, ox1, oy1;
                    _canvas.ViewToOriented(new Point(start.X, start.Y), out ox0, out oy0);
                    _canvas.ViewToOriented(new Point(moved.X, moved.Y), out ox1, out oy1);
                    double ddx = ox1 - ox0, ddy = oy1 - oy0;
                    _regionStrokes.Clear();
                    for (int i = 0; i < _regionAdjustStartStrokes.Count; i++)
                    {
                        RegionStroke a = _regionAdjustStartStrokes[i];
                        RegionStroke b = new RegionStroke();
                        b.WidthPx = a.WidthPx;
                        b.Color = a.Color;
                        for (int k = 0; k < a.Points.Count; k++) b.Points.Add(new Point(a.Points[k].X + ddx, a.Points[k].Y + ddy));
                        _regionStrokes.Add(b);
                    }
                }
                RefreshSelectionOverlay();
                return;
            }

            if (!IsRegionResizeZone(_regionAdjustZone)) return;
            double left = start.Left, top = start.Top, right = start.Right, bottom = start.Bottom;
            int z = _regionAdjustZone;
            bool moveL = z == RegionZoneNW || z == RegionZoneW || z == RegionZoneSW;
            bool moveR = z == RegionZoneNE || z == RegionZoneE || z == RegionZoneSE;
            bool moveT = z == RegionZoneNW || z == RegionZoneN || z == RegionZoneNE;
            bool moveB = z == RegionZoneSW || z == RegionZoneS || z == RegionZoneSE;
            double minW = Math.Min(6.0, Math.Max(1.0, start.Width));
            double minH = Math.Min(6.0, Math.Max(1.0, start.Height));
            if (moveL) left = ClampD(left + dx, allowed.Left, Math.Max(allowed.Left, right - minW));
            if (moveR) right = ClampD(right + dx, Math.Min(allowed.Right, left + minW), allowed.Right);
            if (moveT) top = ClampD(top + dy, allowed.Top, Math.Max(allowed.Top, bottom - minH));
            if (moveB) bottom = ClampD(bottom + dy, Math.Min(allowed.Bottom, top + minH), allowed.Bottom);
            Rect nr = new Rect(left, top, Math.Max(1.0, right - left), Math.Max(1.0, bottom - top));
            _regionRectPx = ConvertViewRectToPx(nr);
            RefreshSelectionOverlay();
        }

        private void HandleRegionMouseMove(Point p)
        {
            if (_regionDrawing) { AppendRegionStroke(p); return; }
            if (_regionAdjustZone != RegionZoneNone) { UpdateRegionAdjust(p); return; }
            if (_regionRectPx.HasValue)
            {
                int z = HitRegionZone(p);
                if (z != _regionHoverZone)
                {
                    _regionHoverZone = z;
                    UpdateCanvasCursor();
                }
            }
        }

        private void HandleRegionMouseUp(Point p)
        {
            if (_regionDrawing)
            {
                FinishRegionStroke();
                _regionHoverZone = _regionRectPx.HasValue ? HitRegionZone(p) : RegionZoneNone;
                UpdateCanvasCursor();
                return;
            }
            if (_regionAdjustZone != RegionZoneNone)
            {
                int z = _regionAdjustZone;
                _regionAdjustZone = RegionZoneNone;
                _regionAdjustStartStrokes = null;
                if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
                _regionHoverZone = _regionRectPx.HasValue ? HitRegionZone(p) : RegionZoneNone;
                RefreshSelectionOverlay();
                UpdateCanvasCursor();
                if (_regionRectPx.HasValue)
                {
                    Rect px = _regionRectPx.Value;
                    Diag.Log("REGION adjust done zone={0} x={1:0.0} y={2:0.0} w={3:0.0} h={4:0.0} strokes={5}", z, px.X, px.Y, px.Width, px.Height, _regionStrokes.Count);
                }
            }
        }

        private void ClearRegionStrokes(bool showHud)
        {
            bool had = _regionStrokes.Count > 0;
            _regionStrokes.Clear();
            CloseRegionMenu();
            RefreshSelectionOverlay();
            if (showHud) ShowHud(had ? "已清除涂鸦" : "没有涂鸦可清除", 1000);
            if (had) Diag.Log("REGION strokes cleared");
        }

        private BitmapSource CompositeRegionStrokes(BitmapSource crop, int ox, int oy, int pw, int ph)
        {
            if (crop == null) return null;
            if (_regionStrokes.Count == 0) return crop;
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawImage(crop, new Rect(0, 0, pw, ph));
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, pw, ph)));
                for (int i = 0; i < _regionStrokes.Count; i++)
                {
                    RegionStroke s = _regionStrokes[i];
                    if (s.Points.Count < 2) continue;
                    Pen pen = new Pen(Ui.Frozen(s.Color), Math.Max(0.8, s.WidthPx));
                    pen.StartLineCap = PenLineCap.Round;
                    pen.EndLineCap = PenLineCap.Round;
                    pen.LineJoin = PenLineJoin.Round;
                    StreamGeometry g = new StreamGeometry();
                    using (StreamGeometryContext gc = g.Open())
                    {
                        gc.BeginFigure(new Point(s.Points[0].X - ox, s.Points[0].Y - oy), false, false);
                        for (int k = 1; k < s.Points.Count; k++)
                        {
                            gc.LineTo(new Point(s.Points[k].X - ox, s.Points[k].Y - oy), true, true);
                        }
                    }
                    g.Freeze();
                    dc.DrawGeometry(null, pen, g);
                }
                dc.Pop();
            }
            RenderTargetBitmap rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            if (rtb.CanFreeze) rtb.Freeze();
            return rtb;
        }

        private void CopyRegionFromSelection()
        {
            if (!_regionMode || !_regionRectPx.HasValue) return;
            CloseRegionMenu();
            Rect px = _regionRectPx.Value;
            int ow = _canvas.OrientedPixelWidth, oh = _canvas.OrientedPixelHeight;
            int x0 = Math.Max(0, Math.Min(ow - 1, (int)Math.Floor(px.X)));
            int y0 = Math.Max(0, Math.Min(oh - 1, (int)Math.Floor(px.Y)));
            int x1 = Math.Max(x0 + 1, Math.Min(ow, (int)Math.Ceiling(px.X + px.Width)));
            int y1 = Math.Max(y0 + 1, Math.Min(oh, (int)Math.Ceiling(px.Y + px.Height)));
            int pw = Math.Max(1, x1 - x0), ph = Math.Max(1, y1 - y0);
            int strokeCount = _regionStrokes.Count;
            bool copied = false;
            try
            {
                BitmapSource crop = GetOrientedCroppedBitmap(new Int32Rect(x0, y0, pw, ph));
                BitmapSource finalBmp = CompositeRegionStrokes(crop, x0, y0, pw, ph);
                copied = TryCopyBitmap(finalBmp);
            }
            catch (Exception ex)
            {
                Diag.Log("REGION crop fail {0}", ex.Message);
                copied = false;
            }
            if (copied)
            {
                Diag.Log("REGION copy ok x={0} y={1} w={2} h={3} strokes={4}", x0, y0, pw, ph, strokeCount);
                ExitRegionMode();
                ShowHud("已复制选区 · " + pw + " × " + ph + " 像素", 1800);
            }
            else
            {
                ShowHud("复制选区失败", 1600);
                Diag.Log("REGION copy fail");
            }
        }

        private Rect WordViewRect(OcrWordBox w)
        {
            if (w == null || _canvas == null) return Rect.Empty;
            return _canvas.OrientedToViewRect(w.PixelRect.X, w.PixelRect.Y, w.PixelRect.Width, w.PixelRect.Height);
        }

        private void RefreshSelectionOverlay()
        {
            if (_overlay == null) return;
            if (_regionMode)
            {
                Rect? rr = null;
                bool handles = false;
                if (_regionSelecting)
                {
                    Rect r = GetClampedRegionViewRect();
                    if (!r.IsEmpty && r.Width > 0.5 && r.Height > 0.5) rr = r;
                }
                else if (_regionRectPx.HasValue)
                {
                    Rect r = RegionViewRect();
                    if (!r.IsEmpty && r.Width > 0.5 && r.Height > 0.5) { rr = r; handles = true; }
                }
                List<SelectionOverlay.StrokeView> strokes = null;
                if (rr.HasValue && _regionStrokes.Count > 0)
                {
                    strokes = new List<SelectionOverlay.StrokeView>();
                    double z = _canvas.Zoom;
                    double sx = _canvas.DpiScaleX();
                    for (int i = 0; i < _regionStrokes.Count; i++)
                    {
                        RegionStroke s = _regionStrokes[i];
                        if (s.Points.Count < 2) continue;
                        SelectionOverlay.StrokeView sv = new SelectionOverlay.StrokeView();
                        sv.Width = Math.Max(1.0, s.WidthPx * z / sx);
                        sv.Color = s.Color;
                        for (int k = 0; k < s.Points.Count; k++)
                        {
                            sv.Points.Add(_canvas.OrientedToViewPoint(s.Points[k].X, s.Points[k].Y));
                        }
                        strokes.Add(sv);
                    }
                }
                _overlay.SetRegion(rr, rr.HasValue, handles, strokes);
                return;
            }
            if (!_viewing || !_textMode || _ocrWords == null || _ocrWords.Count == 0)
            {
                _overlay.ClearAll();
                return;
            }
            List<Rect> sel = new List<Rect>();
            int selLo = -1, selHi = -2;
            if (_textAnchor >= 0 && _textEnd >= 0)
            {
                selLo = Math.Min(_textAnchor, _textEnd);
                selHi = Math.Max(_textAnchor, _textEnd);
                for (int i = selLo; i <= selHi; i++)
                {
                    Rect vr = WordViewRect(_ocrWords[i]);
                    if (!vr.IsEmpty && vr.Width > 0.2 && vr.Height > 0.2) sel.Add(vr);
                }
            }
            Rect? hover = null;
            int hv = _textHover;
            if (hv >= 0 && hv < _ocrWords.Count && !(hv >= selLo && hv <= selHi) && !_textSelecting)
            {
                Rect vr = WordViewRect(_ocrWords[hv]);
                if (!vr.IsEmpty && vr.Width > 0.2 && vr.Height > 0.2) hover = vr;
            }
            _overlay.SetText(sel, hover);
        }

        // ============================================================ 画布鼠标：平移 / 中键全屏 / 滚轮
        private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!_viewing) return;
            if (e.ChangedButton == MouseButton.Middle)
            {
                _middleDown = true;
                _middleDragged = false;
                _middleMoved = 0;
                _lastPanPoint = e.GetPosition(_canvas);
                _canvas.CaptureMouse();
                UpdateCanvasCursor();
                e.Handled = true;
                return;
            }
            if (e.ChangedButton == MouseButton.Left)
            {
                if (_regionMode)
                {
                    Point rp = e.GetPosition(_canvas);
                    bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                    HandleRegionMouseDown(rp, e.ClickCount, shift);
                    e.Handled = true;
                    return;
                }
                if (_textMode)
                {
                    BeginTextSelection(e.GetPosition(_canvas));
                    e.Handled = true;
                    return;
                }
                if (e.ClickCount == 2)
                {
                    // 双击画面：整页适应 <-> 实际大小平滑切换（区域/文字模式已在上面优先处理）。
                    ToggleFitActualSmooth(e.GetPosition(_canvas));
                    e.Handled = true;
                    return;
                }
                if (e.ClickCount > 2) return;
                if (_infoOpen)
                {
                    CloseInfoPanel();
                    e.Handled = true;
                    return;
                }
                if (_canvas.IsOverflowing)
                {
                    _leftPanning = true;
                    _lastPanPoint = e.GetPosition(_canvas);
                    _canvas.CaptureMouse();
                    UpdateCanvasCursor();
                    e.Handled = true;
                }
                else
                {
                    StartWindowMoveFromDrag();
                    e.Handled = true;
                }
            }
        }

        private void OnCanvasMouseMove(object sender, MouseEventArgs e)
        {
            if (!_viewing) return;
            if (_regionSelecting)
            {
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    // 捕获鼠标瞬间可能收到一次无按键的合成移动事件，给真实拖拽一点容错时间
                    if (NowMs() - _regionDownMs >= 150.0) FinishRegionSelection();
                    return;
                }
                UpdateRegionSelection(e.GetPosition(_canvas));
                e.Handled = true;
                return;
            }
            if (_regionMode)
            {
                if (e.LeftButton == MouseButtonState.Pressed)
                {
                    if (_regionDrawing || _regionAdjustZone != RegionZoneNone)
                    {
                        HandleRegionMouseMove(e.GetPosition(_canvas));
                        e.Handled = true;
                    }
                }
                else if (_regionDrawing || _regionAdjustZone != RegionZoneNone)
                {
                    // 刚捕获鼠标时可能收到一次无按键的合成移动事件，给真实拖拽一点容错时间
                    if (NowMs() - _regionDownMs >= 150.0) HandleRegionMouseUp(e.GetPosition(_canvas));
                }
                else
                {
                    HandleRegionMouseMove(e.GetPosition(_canvas));
                }
                return;
            }
            if (_textSelecting)
            {
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    if (NowMs() - _textDownMs >= 150.0) FinishTextSelection();
                    return;
                }
                UpdateTextSelection(e.GetPosition(_canvas));
                e.Handled = true;
                return;
            }
            if (_leftPanning)
            {
                if (e.LeftButton != MouseButtonState.Pressed) { EndLeftPan(); return; }
                Point p = e.GetPosition(_canvas);
                double dx = p.X - _lastPanPoint.X, dy = p.Y - _lastPanPoint.Y;
                _lastPanPoint = p;
                if (dx != 0 || dy != 0) _canvas.PanBy(dx, dy);
                e.Handled = true;
                return;
            }
            if (_middleDown)
            {
                if (e.MiddleButton != MouseButtonState.Pressed) { EndMiddlePan(true); return; }
                Point p = e.GetPosition(_canvas);
                double dx = p.X - _lastPanPoint.X, dy = p.Y - _lastPanPoint.Y;
                _lastPanPoint = p;
                if (!_middleDragged)
                {
                    _middleMoved += Math.Abs(dx) + Math.Abs(dy);
                    if (_middleMoved > 4.0) _middleDragged = true;
                }
                if (_middleDragged && (dx != 0 || dy != 0)) _canvas.PanBy(dx, dy);
                e.Handled = true;
                return;
            }
            if (_textMode && !_ocrBusy && _ocrWords != null && _ocrWords.Count > 0)
            {
                int h = HitWordIndex(e.GetPosition(_canvas), true);
                if (h != _textHover)
                {
                    _textHover = h;
                    RefreshSelectionOverlay();
                }
            }
        }

        private void OnCanvasMouseLeave(object sender, MouseEventArgs e)
        {
            if (_textHover >= 0)
            {
                _textHover = -1;
                RefreshSelectionOverlay();
            }
            if (_regionMode && !_regionSelecting && _regionHoverZone != RegionZoneNone && _regionAdjustZone == RegionZoneNone && !_regionDrawing)
            {
                _regionHoverZone = RegionZoneNone;
                UpdateCanvasCursor();
            }
        }

        private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && _regionSelecting)
            {
                FinishRegionSelection();
                e.Handled = true;
                return;
            }
            if (e.ChangedButton == MouseButton.Left && _regionMode && (_regionDrawing || _regionAdjustZone != RegionZoneNone))
            {
                HandleRegionMouseUp(e.GetPosition(_canvas));
                e.Handled = true;
                return;
            }
            if (e.ChangedButton == MouseButton.Left && _textSelecting)
            {
                FinishTextSelection();
                e.Handled = true;
                return;
            }
            if (e.ChangedButton == MouseButton.Middle && _middleDown)
            {
                bool wasClick = !_middleDragged;
                EndMiddlePan(true);
                e.Handled = true;
                if (wasClick)
                {
                    Diag.Log("MIDDLE click");
                    ToggleFullscreen();
                }
                return;
            }
            if (e.ChangedButton == MouseButton.Left && _leftPanning)
            {
                EndLeftPan();
                e.Handled = true;
            }
        }

        private void EndLeftPan()
        {
            _leftPanning = false;
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
            UpdateCanvasCursor();
        }

        private void EndMiddlePan(bool releaseCapture)
        {
            _middleDown = false;
            _middleDragged = false;
            _middleMoved = 0;
            if (releaseCapture && _canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
            UpdateCanvasCursor();
        }

        private void OnCanvasLostCapture(object sender, MouseEventArgs e)
        {
            _leftPanning = false;
            _middleDown = false;
            _middleDragged = false;
            _middleMoved = 0;
            if (_regionSelecting) { _regionSelecting = false; RefreshSelectionOverlay(); }
            if (_regionDrawing) { FinishRegionStroke(); }
            if (_regionAdjustZone != RegionZoneNone) { _regionAdjustZone = RegionZoneNone; _regionAdjustStartStrokes = null; RefreshSelectionOverlay(); }
            if (_textSelecting) { _textSelecting = false; RefreshSelectionOverlay(); }
            UpdateCanvasCursor();
        }

        private void OnCanvasWheel(object sender, MouseWheelEventArgs e)
        {
            if (!_viewing) return;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            e.Handled = true;
            if (ctrl || _mouseMode == MouseWheelMode.Zoom)
            {
                // 全屏 + 滚轮缩放模式下滚动即浮现两侧半透明翻页按钮；切回翻页模式时隐藏。
                if (_mouseMode == MouseWheelMode.Zoom && _isFullscreen) ShowSideNav();
                double baseZoom = _zoomAnimOn ? _zoomAnimTarget : _canvas.Zoom;
                if (baseZoom <= 0.0001) return;
                double factor = Math.Pow(1.14, e.Delta / 120.0);
                double target = ClampZoom(baseZoom * factor);
                if (Math.Abs(target - baseZoom) < 0.00002) return;
                Point pos = e.GetPosition(_canvas);
                StartZoomAnimation(target, pos);
                ShowHud("缩放 " + FormatUtil.Percent(target * 100.0), 750);
                Diag.Log("WHEEL zoom delta={0} target={1:0.####} zoom={2:0.####}", e.Delta, target, _canvas.Zoom);
            }
            else
            {
                _wheelAccum += e.Delta;
                double now = NowMs();
                if (Math.Abs(_wheelAccum) >= 120 && now - _lastPageNavMs >= 90)
                {
                    int step = _wheelAccum > 0 ? -1 : 1;
                    _wheelAccum = 0;
                    _lastPageNavMs = now;
                    Diag.Log("WHEEL page delta={0} step={1}", e.Delta, step);
                    Navigate(step);
                }
            }
        }

        // ============================================================ 拖放
        private void ShowDragOverlay()
        {
            _dragHideTimer.Stop();
            _dragOverlay.Visibility = Visibility.Visible;
        }

        private void HideDragOverlay()
        {
            _dragHideTimer.Stop();
            _dragOverlay.Visibility = Visibility.Collapsed;
        }

        private void OnDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                ShowDragOverlay();
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                ShowDragOverlay();
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void OnDragLeave(object sender, DragEventArgs e)
        {
            e.Handled = true;
            _dragHideTimer.Stop();
            _dragHideTimer.Start();
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            HideDragOverlay();
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] files;
            try { files = (string[])e.Data.GetData(DataFormats.FileDrop); }
            catch { return; }
            if (files == null || files.Length == 0) return;

            string chosen = null;
            string firstUnsupported = null;
            bool sawDirectory = false;
            for (int i = 0; i < files.Length; i++)
            {
                string f = files[i];
                if (string.IsNullOrEmpty(f)) continue;
                if (Directory.Exists(f))
                {
                    sawDirectory = true;
                    List<string> imgs = ImageFormats.ScanFolder(f, null);
                    if (imgs.Count > 0) { chosen = imgs[0]; break; }
                }
                else if (File.Exists(f))
                {
                    if (ImageFormats.IsSupportedExt(Path.GetExtension(f))) { chosen = f; break; }
                    if (firstUnsupported == null) firstUnsupported = f;
                }
                else if (firstUnsupported == null)
                {
                    firstUnsupported = f;
                }
            }
            if (chosen == null)
            {
                if (firstUnsupported != null) ShowHud("仅支持图片文件", 1600);
                else if (sawDirectory) ShowHud("文件夹内没有可查看的图片", 1600);
                else ShowHud("没有可查看的图片", 1600);
                return;
            }
            Diag.Log("DROP open \"{0}\"", chosen);
            OpenSinglePath(chosen, false);
        }
    }
}
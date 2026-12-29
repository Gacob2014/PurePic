using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PreviewLite
{
    public enum MouseWheelMode { Page, Zoom }

    public sealed partial class PreviewWindow : Window
    {
        private const double WindowCornerRadius = Native.SystemCornerRadiusDip;
        private const double ChromeIdleMs = 2300.0;
        private const double ChromeFadeInSeconds = 0.15;
        private const double ChromeFadeOutSeconds = 0.14;

        // ---------- 会话与图片状态 ----------
        private readonly string[] _startupArgs;
        private string _pendingStartupPath;
        private readonly List<string> _files = new List<string>();
        private int _index = -1;
        private ImageInfo _info;
        private bool _viewing;
        private bool _hasSession;
        private double _lockAspect;
        private MouseWheelMode _mouseMode = MouseWheelMode.Page;

        // ---------- 窗口与全屏/最大化 ----------
        private IntPtr _hwnd;
        private WindowChrome _wc;
        private bool _isFullscreen;
        private bool _isMaximized;
        private bool _wasMaximizedBeforeFs;
        private double _normalLeft, _normalTop, _normalWidth, _normalHeight;

        // ---------- 根元素与界面 ----------
        private Grid _root;
        private ImageCanvas _canvas;
        private Grid _emptyView;
        private WrapPanel _chipWrap;
        private Grid _errorView;
        private TextBlock _errName;
        private TextBlock _errMsg;
        private TextBlock _errHint;
        private AccentButton _pickBtn;

        private Grid _chromeLayer;
        private Grid _sideNavLayer;
        private SideNavButton _sidePrevBtn;
        private SideNavButton _sideNextBtn;
        private bool _sideNavTarget;
        private double _sideNavOpacity;
        private Grid _topBar;
        private Border _titlePill;
        private Border _winPill;
        private TextBlock _titleText;
        private Border _indexChip;
        private TextBlock _indexText;
        private IconButton _minBtn;
        private IconButton _maxBtn;
        private IconButton _closeBtn;

        private Border _bottomPanel;
        private IconButton _rotateBtn;
        private IconButton _infoBtn;
        private IconButton _fullBtn;
        private PillButton _mouseModeBtn;
        private PillButton _fitBtn;
        private PillButton _textBtn;
        private PillButton _copyBtn;
        private IconButton _copyMenuBtn;
        private readonly List<Border> _seps = new List<Border>();
        private IconButton _zoomOutBtn;
        private IconButton _zoomInBtn;
        private ZoomSlider _slider;
        private TextBlock _zoomText;
        private TextBlock _statusText;
        private TextBlock _hintText;

        private Border _infoPanel;
        private ScrollViewer _infoScroll;
        private StackPanel _infoStack;
        private IconButton _infoCloseBtn;

        private SelectionOverlay _overlay;
        private Popup _copyMenuPopup;
        private MenuRow _copyRegionItem;
        private Popup _textMenuPopup;
        private MenuRow _textCopyItem;
        private Popup _regionMenuPopup;
        private MenuRow _regionCopyItem;
        private MenuRow _regionClearItem;
        private MenuRow _regionExitItem;
        private bool _pendingTextMenu;
        private bool _pendingRegionMenu;
        private Point _pendingMenuPoint;

        private DragOverlayView _dragOverlay;
        private DispatcherTimer _dragHideTimer;

        // ---------- 文字选择 / 区域复制 ----------
        private bool _textMode;
        private bool _ocrBusy;
        private int _ocrToken;
        private List<OcrWordBox> _ocrWords;
        private bool _textSelecting;
        private int _textAnchor = -1;
        private int _textEnd = -1;
        private int _textHover = -1;
        private bool _regionMode;
        private bool _regionSelecting;
        private Point _regionStartView;
        private Point _regionCurView;
        // 选区（旋转后图像像素坐标）与涂鸦（同坐标系，笔迹宽度为图像像素）
        private Rect? _regionRectPx;
        private readonly List<RegionStroke> _regionStrokes = new List<RegionStroke>();
        private bool _regionDrawing;
        private int _regionAdjustZone;
        private int _regionHoverZone;
        private Point _regionAdjustStartView;
        private Rect _regionAdjustStartViewRect;
        private Rect _regionAdjustStartRectPx;
        private List<RegionStroke> _regionAdjustStartStrokes;
        private double _regionDownMs;
        private double _textDownMs;
        private const int RegionZoneNone = 0, RegionZoneNW = 1, RegionZoneN = 2, RegionZoneNE = 3, RegionZoneE = 4,
            RegionZoneSE = 5, RegionZoneS = 6, RegionZoneSW = 7, RegionZoneW = 8, RegionZoneMove = 9, RegionZoneDraw = 10;
        private const double RegionMinPx = 2.0;

        // 区域涂鸦画笔（颜色 / 粗细 DIP）
        private Color _regionPenColor = SelectionOverlay.PenColor;
        private double _regionPenWidthDip = 3.2;
        private readonly List<ColorDotButton> _regionColorBtns = new List<ColorDotButton>();
        private readonly List<StrokeWidthButton> _regionWidthBtns = new List<StrokeWidthButton>();
        public static readonly Color[] RegionPenColors = new Color[]
        {
            Color.FromRgb(255, 59, 48),    // 红（默认）
            Color.FromRgb(255, 149, 0),    // 橙
            Color.FromRgb(255, 214, 10),   // 黄
            Color.FromRgb(52, 199, 89),    // 绿
            Color.FromRgb(50, 199, 220),   // 青
            Color.FromRgb(10, 132, 255),   // 蓝
            Color.FromRgb(191, 90, 242),   // 紫
            Colors.White                   // 白
        };
        public static readonly double[] RegionPenWidthsDip = new double[] { 2.0, 3.2, 5.0, 7.2 };
        public static readonly string[] RegionPenWidthNames = new string[] { "细", "中", "粗", "特粗" };

        private sealed class RegionStroke
        {
            public readonly List<Point> Points = new List<Point>();
            public double WidthPx = 3.0;
            public Color Color;
            public RegionStroke() { Color = SelectionOverlay.PenColor; }
        }

        // ---------- 平滑缩放动画 ----------
        private DispatcherTimer _zoomAnimTimer;
        private bool _zoomAnimOn;
        private double _zoomAnimTarget;
        private Point? _zoomAnimAnchor;
        private double _zoomAnimLastMs;
        // 双击切回整页适应：缩放动画收敛后再落回 _fitMode，动画过程保持平滑且结束后方向键恢复翻页。
        private bool _zoomAnimSettleFit;

        private Border _hud;
        private TextBlock _hudText;
        private DispatcherTimer _hudHoldTimer;
        private double _hudOpacity;
        private double _hudUntilMs;

        // ---------- 控件自动隐藏动画 ----------
        private DispatcherTimer _animTimer;
        private DispatcherTimer _idleTimer;
        private double _chromeOpacity = 1.0;
        private bool _chromeTarget = true;
        private double _lastAnimMs;
        private bool _hasLastMousePos;
        private Point _lastMousePos;

        // ---------- 信息面板 ----------
        private bool _infoOpen;

        // ---------- 鼠标平移 / 滚轮 ----------
        private bool _leftPanning;
        private bool _middleDown;
        private bool _middleDragged;
        private double _middleMoved;
        private Point _lastPanPoint;
        private int _wheelAccum;
        private double _lastPageNavMs;
        private bool _printing;

        public PreviewWindow(string[] args)
        {
            _startupArgs = args ?? new string[0];
            InitWindowProperties();
            BuildUi();
            InitTimers();
            WireEvents();
            ApplyEmptyState();
            _pendingStartupPath = ResolveStartupPath(_startupArgs);
            Diag.Log("INIT args={0} pending=\"{1}\"", _startupArgs.Length, _pendingStartupPath ?? "");
        }

        private static string ResolveStartupPath(string[] args)
        {
            if (args == null) return null;
            string firstExisting = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.IsNullOrEmpty(a) || a.StartsWith("-", StringComparison.Ordinal)) continue;
                string p;
                try { p = Path.GetFullPath(a); } catch { p = a; }
                if (firstExisting == null) firstExisting = p;
                if (Directory.Exists(p) || File.Exists(p)) return p;
            }
            return firstExisting;
        }

        private void InitWindowProperties()
        {
            Title = "PurePic";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ShowInTaskbar = true;
            Background = Ui.BrBg;
            FontFamily = Ui.FontFamily;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            MinWidth = 480;
            MinHeight = 180;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            ToolTipService.SetInitialShowDelay(this, 420);
            ToolTipService.SetShowDuration(this, 8000);

            _wc = new WindowChrome();
            _wc.CaptionHeight = 0;
            _wc.ResizeBorderThickness = new Thickness(12);
            _wc.GlassFrameThickness = new Thickness(0);
            _wc.UseAeroCaptionButtons = false;
            // 不设置 WindowChrome.CornerRadius：由 UpdateRoundRegion / UpdateRootClip 按系统 8 DIP 圆角控制
            WindowChrome.SetWindowChrome(this, _wc);

            Rect wa = SystemParameters.WorkArea;
            double w = Math.Min(1080, Math.Max(720, wa.Width * 0.78));
            double h = Math.Min(710, Math.Max(500, wa.Height * 0.78));
            if (w > wa.Width) w = wa.Width;
            if (h > wa.Height) h = wa.Height;
            Left = Math.Round(wa.Left + (wa.Width - w) / 2.0);
            Top = Math.Round(wa.Top + (wa.Height - h) / 2.0);
            Width = w;
            Height = h;
            _normalLeft = Left; _normalTop = Top; _normalWidth = w; _normalHeight = h;
        }

        private void InitTimers()
        {
            _animTimer = new DispatcherTimer(DispatcherPriority.Render);
            _animTimer.Interval = TimeSpan.FromMilliseconds(30);
            _animTimer.Tick += OnAnimTick;

            _idleTimer = new DispatcherTimer();
            _idleTimer.Interval = TimeSpan.FromMilliseconds(ChromeIdleMs);
            _idleTimer.Tick += OnIdleTick;

            _hudHoldTimer = new DispatcherTimer();
            _hudHoldTimer.Tick += delegate { _hudHoldTimer.Stop(); EnsureAnim(); };

            _dragHideTimer = new DispatcherTimer();
            _dragHideTimer.Interval = TimeSpan.FromMilliseconds(140);
            _dragHideTimer.Tick += delegate { _dragHideTimer.Stop(); HideDragOverlay(); };

            _zoomAnimTimer = new DispatcherTimer(DispatcherPriority.Render);
            _zoomAnimTimer.Interval = TimeSpan.FromMilliseconds(15);
            _zoomAnimTimer.Tick += OnZoomAnimTick;
        }

        // ============================================================ 界面构建
        private Style BuildTooltipStyle()
        {
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, Ui.AlphaBrush(Color.FromRgb(20, 24, 32), 226));
            bd.SetValue(Border.BorderBrushProperty, Ui.AlphaBrush(Colors.White, 48));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            bd.SetValue(Border.PaddingProperty, new Thickness(9, 5, 9, 6));
            bd.SetValue(TextElement.ForegroundProperty, Ui.BrText);
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            bd.AppendChild(cp);
            ControlTemplate tpl = new ControlTemplate(typeof(ToolTip));
            tpl.VisualTree = bd;
            Style s = new Style(typeof(ToolTip));
            s.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            s.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            s.Setters.Add(new Setter(Control.ForegroundProperty, Ui.BrText));
            s.Setters.Add(new Setter(Control.FontFamilyProperty, Ui.FontFamily));
            s.Setters.Add(new Setter(Control.FontSizeProperty, 11.5));
            s.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            s.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            s.Seal();
            return s;
        }

        private void BuildUi()
        {
            Resources.Add(typeof(ToolTip), BuildTooltipStyle());

            _root = new Grid();
            _root.Background = Ui.BrBg;
            _root.ClipToBounds = true;
            _root.Focusable = false;
            _root.AllowDrop = true;
            AllowDrop = true;
            InputMethod.SetIsInputMethodEnabled(_root, false);
            InputMethod.SetIsInputMethodEnabled(this, false);
            Content = _root;

            _canvas = new ImageCanvas();
            _canvas.ViewChanged += delegate { UpdateZoomUi(); UpdateCanvasCursor(); RefreshSelectionOverlay(); };
            _root.Children.Add(_canvas);

            _overlay = new SelectionOverlay();
            _root.Children.Add(_overlay);

            BuildEmptyView();
            _root.Children.Add(_emptyView);

            BuildErrorView();
            _root.Children.Add(_errorView);

            _chromeLayer = new Grid();
            // 不铺满透明背景：否则整层会拦截画布上的点击、拖动与滚轮；仅子控件本身参与命中测试
            _chromeLayer.Background = null;
            _chromeLayer.IsHitTestVisible = true;
            BuildTopBar();
            BuildBottomPanel();
            BuildCopyMenu();
            BuildContextMenus();
            BuildInfoPanel();
            _chromeLayer.Children.Add(_topBar);
            _chromeLayer.Children.Add(_bottomPanel);
            _chromeLayer.Children.Add(_infoPanel);
            _root.Children.Add(_chromeLayer);

            BuildSideNav();
            _root.Children.Add(_sideNavLayer);

            _dragOverlay = new DragOverlayView();
            _dragOverlay.Visibility = Visibility.Collapsed;
            _root.Children.Add(_dragOverlay);

            BuildHud();
            _root.Children.Add(_hud);
        }

        private void BuildSideNav()
        {
            _sideNavLayer = new Grid();
            _sideNavLayer.Background = null;
            _sideNavLayer.Visibility = Visibility.Collapsed;
            _sideNavLayer.IsHitTestVisible = false;
            _sideNavLayer.Opacity = 0.0;
            _sideNavLayer.Margin = new Thickness(18, 0, 18, 0);

            _sidePrevBtn = new SideNavButton(true, "上一张 (←)");
            _sidePrevBtn.HorizontalAlignment = HorizontalAlignment.Left;
            _sidePrevBtn.VerticalAlignment = VerticalAlignment.Center;
            _sidePrevBtn.Click += delegate { SideNavigate(-1); };
            _sideNavLayer.Children.Add(_sidePrevBtn);

            _sideNextBtn = new SideNavButton(false, "下一张 (→)");
            _sideNextBtn.HorizontalAlignment = HorizontalAlignment.Right;
            _sideNextBtn.VerticalAlignment = VerticalAlignment.Center;
            _sideNextBtn.Click += delegate { SideNavigate(1); };
            _sideNavLayer.Children.Add(_sideNextBtn);
        }

        // ============================================================ 全屏缩放模式两侧翻页按钮
        private void ShowSideNav()
        {
            if (_sideNavLayer == null || !_isFullscreen || !_viewing || _mouseMode != MouseWheelMode.Zoom) return;
            bool changed = !_sideNavTarget;
            _sideNavTarget = true;
            _sideNavLayer.Visibility = Visibility.Visible;
            _sideNavLayer.IsHitTestVisible = true;
            if (changed) Diag.Log("SIDENAV show");
            EnsureAnim();
        }

        private void HideSideNav(bool immediate)
        {
            if (_sideNavLayer == null) return;
            bool wasShown = _sideNavTarget || _sideNavLayer.Visibility == Visibility.Visible;
            _sideNavTarget = false;
            _sideNavLayer.IsHitTestVisible = false;
            if (immediate)
            {
                _sideNavOpacity = 0.0;
                _sideNavLayer.Opacity = 0.0;
                _sideNavLayer.Visibility = Visibility.Collapsed;
            }
            else
            {
                EnsureAnim();
            }
            if (wasShown) Diag.Log("SIDENAV hide");
        }

        private void SideNavigate(int step)
        {
            if (!_viewing || _files.Count <= 1) return;
            Diag.Log("SIDENAV page step={0}", step);
            Navigate(step);
        }

        private void BuildTopBar()
        {
            _topBar = new Grid();
            _topBar.VerticalAlignment = VerticalAlignment.Top;
            // 顶栏比按钮高、右侧留出余量，让窗口按钮的悬停底色与投影完整落在内容边界内，不被裁切。
            _topBar.Margin = new Thickness(12, 4, 8, 0);
            _topBar.Height = 46;
            _topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _titlePill = new Border();
            // 顶部不再使用半透明圆角底框：只保留图标与程序名，悬停/拖拽区域仍透明可点。
            _titlePill.Background = Brushes.Transparent;
            _titlePill.BorderThickness = new Thickness(0);
            _titlePill.CornerRadius = new CornerRadius(0);
            _titlePill.Height = 36;
            _titlePill.Padding = new Thickness(6, 0, 8, 0);
            // 去掉圆角底框后，用轻微暗色描边阴影保证控件在纯白图片上仍可读（不是背景框，也不改变布局）
            DropShadowEffect topFx = new DropShadowEffect();
            topFx.Color = Colors.Black; topFx.BlurRadius = 7; topFx.ShadowDepth = 0; topFx.Opacity = 0.9;
            topFx.Freeze();
            _titlePill.Effect = topFx;
            _titlePill.HorizontalAlignment = HorizontalAlignment.Left;
            _titlePill.VerticalAlignment = VerticalAlignment.Center;
            _titlePill.Cursor = Cursors.SizeAll;
            StackPanel tsp = new StackPanel();
            tsp.Orientation = Orientation.Horizontal;
            tsp.VerticalAlignment = VerticalAlignment.Center;
            AppMark mark = new AppMark();
            mark.Width = 22;
            mark.Height = 22;
            mark.VerticalAlignment = VerticalAlignment.Center;
            tsp.Children.Add(mark);
            _titleText = new TextBlock();
            _titleText.Text = "PurePic";
            _titleText.FontSize = 12.5;
            _titleText.FontWeight = FontWeights.SemiBold;
            _titleText.Foreground = Ui.BrText;
            _titleText.VerticalAlignment = VerticalAlignment.Center;
            _titleText.Margin = new Thickness(8, 0, 0, 1);
            _titleText.TextTrimming = TextTrimming.CharacterEllipsis;
            _titleText.MaxWidth = 320;
            tsp.Children.Add(_titleText);
            _indexChip = new Border();
            _indexChip.Background = Ui.AlphaBrush(Ui.ColAccent, 30);
            _indexChip.CornerRadius = new CornerRadius(8);
            _indexChip.Padding = new Thickness(7, 2, 7, 3);
            _indexChip.Margin = new Thickness(8, 0, 0, 0);
            _indexChip.VerticalAlignment = VerticalAlignment.Center;
            _indexChip.Visibility = Visibility.Collapsed;
            _indexText = new TextBlock();
            _indexText.FontSize = 10.5;
            _indexText.FontWeight = FontWeights.SemiBold;
            _indexText.Foreground = Ui.BrAccent;
            _indexChip.Child = _indexText;
            tsp.Children.Add(_indexChip);
            _titlePill.Child = tsp;
            Grid.SetColumn(_titlePill, 0);
            _topBar.Children.Add(_titlePill);

            _winPill = new Border();
            _winPill.Background = Brushes.Transparent;
            _winPill.BorderThickness = new Thickness(0);
            _winPill.CornerRadius = new CornerRadius(0);
            _winPill.Height = 46;
            // 上、下、右各留 8 DIP 透明内边距：按钮悬停红块的投影（模糊半径 7）不会被容器边界截断。
            _winPill.Padding = new Thickness(0, 8, 8, 8);
            DropShadowEffect winFx = new DropShadowEffect();
            winFx.Color = Colors.Black; winFx.BlurRadius = 7; winFx.ShadowDepth = 0; winFx.Opacity = 0.9;
            winFx.Freeze();
            _winPill.Effect = winFx;
            _winPill.HorizontalAlignment = HorizontalAlignment.Right;
            _winPill.VerticalAlignment = VerticalAlignment.Center;
            StackPanel wsp = new StackPanel();
            wsp.Orientation = Orientation.Horizontal;
            _minBtn = new IconButton(IconKind.Minimize, "最小化");
            _maxBtn = new IconButton(IconKind.Maximize, "最大化");
            _closeBtn = new IconButton(IconKind.Close, "关闭 (Alt+F4)");
            _closeBtn.Danger = true;
            wsp.Children.Add(_minBtn);
            wsp.Children.Add(_maxBtn);
            wsp.Children.Add(_closeBtn);
            _winPill.Child = wsp;
            Grid.SetColumn(_winPill, 1);
            _topBar.Children.Add(_winPill);
        }

        private static Border MakeSeparator()
        {
            Border b = new Border();
            b.Width = 1;
            b.Height = 18;
            b.Background = Ui.AlphaBrush(Colors.White, 28);
            b.Margin = new Thickness(7, 0, 7, 0);
            b.VerticalAlignment = VerticalAlignment.Center;
            b.SnapsToDevicePixels = true;
            return b;
        }

        private Border AddSeparator(StackPanel row)
        {
            Border b = MakeSeparator();
            _seps.Add(b);
            row.Children.Add(b);
            return b;
        }

        private void BuildBottomPanel()
        {
            _seps.Clear();
            _bottomPanel = new Border();
            _bottomPanel.VerticalAlignment = VerticalAlignment.Bottom;
            _bottomPanel.HorizontalAlignment = HorizontalAlignment.Center;
            _bottomPanel.Margin = new Thickness(12, 0, 12, 12);
            _bottomPanel.Background = Ui.AlphaBrush(Color.FromRgb(15, 18, 24), 200);
            _bottomPanel.BorderBrush = Ui.AlphaBrush(Colors.White, 38);
            _bottomPanel.BorderThickness = new Thickness(1);
            _bottomPanel.CornerRadius = new CornerRadius(16);
            _bottomPanel.Padding = new Thickness(14, 7, 14, 8);

            StackPanel outer = new StackPanel();
            outer.Orientation = Orientation.Vertical;

            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.HorizontalAlignment = HorizontalAlignment.Center;
            row.Height = 32;
            row.VerticalAlignment = VerticalAlignment.Center;

            _rotateBtn = new IconButton(IconKind.RotateCW, "顺时针旋转 90° (Alt+R)");
            _rotateBtn.Margin = new Thickness(0, 0, 2, 0);
            _infoBtn = new IconButton(IconKind.Info, "图片信息 / EXIF");
            _infoBtn.Margin = new Thickness(0, 0, 2, 0);
            _fullBtn = new IconButton(IconKind.Fullscreen, "全屏 (Ctrl+L / 单击鼠标中键)");
            row.Children.Add(_rotateBtn);
            row.Children.Add(_infoBtn);
            row.Children.Add(_fullBtn);
            AddSeparator(row);

            _mouseModeBtn = new PillButton(IconKind.MousePage, "滚轮 翻页", "切换鼠标滚轮功能：翻页 / 缩放 (Alt+F)");
            _mouseModeBtn.Active = true;
            _mouseModeBtn.Margin = new Thickness(0, 0, 0, 0);
            row.Children.Add(_mouseModeBtn);
            AddSeparator(row);

            _fitBtn = new PillButton(IconKind.Fit, "整页", "整页适应 / 实际大小切换 (Ctrl+0 整页，Ctrl+9 实际)");
            _fitBtn.Margin = new Thickness(0, 0, 0, 0);
            row.Children.Add(_fitBtn);

            _textBtn = new PillButton(IconKind.TextSelect, "文字选择", "文字选择：点击后识别图中文字，拖动选择并复制 (Esc 退出)");
            _textBtn.Margin = new Thickness(4, 0, 0, 0);
            row.Children.Add(_textBtn);

            _copyBtn = new PillButton(IconKind.Copy, "复制", "复制当前整张图片到剪贴板");
            _copyBtn.Margin = new Thickness(2, 0, 0, 0);
            row.Children.Add(_copyBtn);

            _copyMenuBtn = new IconButton(IconKind.ChevronDown, "更多复制选项：区域选择并复制");
            _copyMenuBtn.Width = 26;
            _copyMenuBtn.Margin = new Thickness(2, 0, 0, 0);
            row.Children.Add(_copyMenuBtn);
            AddSeparator(row);

            _zoomOutBtn = new IconButton(IconKind.Minus, "缩小 (Ctrl+-)");
            _zoomOutBtn.Margin = new Thickness(0, 0, 0, 0);
            _slider = new ZoomSlider();
            _slider.Width = 140;
            _slider.VerticalAlignment = VerticalAlignment.Center;
            _slider.Margin = new Thickness(2, 0, 2, 0);
            _zoomInBtn = new IconButton(IconKind.Plus, "放大 (Ctrl++)");
            _zoomText = new TextBlock();
            _zoomText.Width = 46;
            _zoomText.Text = "100%";
            _zoomText.TextAlignment = TextAlignment.Center;
            _zoomText.FontSize = 11.5;
            _zoomText.FontWeight = FontWeights.SemiBold;
            _zoomText.Foreground = Ui.BrText;
            _zoomText.VerticalAlignment = VerticalAlignment.Center;
            _zoomText.Margin = new Thickness(4, 0, 0, 1);
            row.Children.Add(_zoomOutBtn);
            row.Children.Add(_slider);
            row.Children.Add(_zoomInBtn);
            row.Children.Add(_zoomText);

            outer.Children.Add(row);

            Grid foot = new Grid();
            foot.Margin = new Thickness(4, 5, 4, 0);
            foot.Height = 19;
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _statusText = new TextBlock();
            _statusText.FontSize = 11.5;
            _statusText.Foreground = Ui.BrText2;
            _statusText.VerticalAlignment = VerticalAlignment.Center;
            _statusText.TextTrimming = TextTrimming.CharacterEllipsis;
            _statusText.MaxWidth = 430;
            Grid.SetColumn(_statusText, 0);
            foot.Children.Add(_statusText);
            _hintText = new TextBlock();
            _hintText.Text = "方向键 翻页 / 放大后滚动  ·  中键单击全屏，按住拖动平移  ·  Ctrl+P 打印";
            _hintText.FontSize = 10.5;
            _hintText.Foreground = Ui.BrText3;
            _hintText.VerticalAlignment = VerticalAlignment.Center;
            _hintText.HorizontalAlignment = HorizontalAlignment.Right;
            _hintText.Margin = new Thickness(22, 0, 0, 0);
            Grid.SetColumn(_hintText, 1);
            foot.Children.Add(_hintText);
            outer.Children.Add(foot);

            _bottomPanel.Child = outer;
        }

        private static Border CreatePopupPanel(UIElement child)
        {
            Border panel = new Border();
            panel.Background = Ui.AlphaBrush(Color.FromRgb(16, 19, 25), 214);
            panel.BorderBrush = Ui.AlphaBrush(Colors.White, 46);
            panel.BorderThickness = new Thickness(1);
            panel.CornerRadius = new CornerRadius(12);
            panel.Padding = new Thickness(5);
            DropShadowEffect se = new DropShadowEffect();
            se.BlurRadius = 22;
            se.ShadowDepth = 6;
            se.Opacity = 0.42;
            se.Color = Colors.Black;
            panel.Effect = se;
            if (child != null) panel.Child = child;
            return panel;
        }

        private void BuildCopyMenu()
        {
            _copyMenuPopup = new Popup();
            _copyMenuPopup.AllowsTransparency = true;
            _copyMenuPopup.StaysOpen = false;
            _copyMenuPopup.PopupAnimation = PopupAnimation.Fade;
            _copyMenuPopup.PlacementTarget = _copyMenuBtn;
            _copyMenuPopup.Placement = PlacementMode.Top;
            _copyMenuPopup.VerticalOffset = -6;

            _copyRegionItem = new MenuRow(IconKind.Copy, "区域选择并复制", "进入区域选择：框选后可调整、涂鸦，再按回车/双击/右击复制");
            _copyMenuPopup.Child = CreatePopupPanel(_copyRegionItem);
            _copyMenuPopup.Closed += delegate
            {
                if (!_regionMode) _copyMenuBtn.Active = false;
            };
        }

        private void BuildContextMenus()
        {
            // 文字选择右键菜单
            _textMenuPopup = new Popup();
            _textMenuPopup.AllowsTransparency = true;
            _textMenuPopup.StaysOpen = false;
            _textMenuPopup.PopupAnimation = PopupAnimation.Fade;
            _textMenuPopup.PlacementTarget = _canvas;
            _textMenuPopup.Placement = PlacementMode.Relative;
            _textCopyItem = new MenuRow(IconKind.Copy, "复制", "复制所选文字 (Ctrl+C)", 132);
            _textMenuPopup.Child = CreatePopupPanel(_textCopyItem);

            // 区域选择右键菜单
            _regionMenuPopup = new Popup();
            _regionMenuPopup.AllowsTransparency = true;
            _regionMenuPopup.StaysOpen = false;
            _regionMenuPopup.PopupAnimation = PopupAnimation.Fade;
            _regionMenuPopup.PlacementTarget = _canvas;
            _regionMenuPopup.Placement = PlacementMode.Relative;
            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Vertical;
            sp.Width = 244;
            _regionCopyItem = new MenuRow(IconKind.Copy, "复制选区", "复制选区并退出 (回车 / 双击)", 244);
            _regionClearItem = new MenuRow(IconKind.Close, "清除涂鸦", "清除选区内的涂鸦笔迹", 244);
            _regionExitItem = new MenuRow(IconKind.ExitFullscreen, "取消区域选择", "退出区域选择 (Esc)", 244);
            _regionCopyItem.Margin = new Thickness(0, 0, 0, 1);
            _regionClearItem.Margin = new Thickness(0, 0, 0, 1);
            sp.Children.Add(_regionCopyItem);
            sp.Children.Add(_regionClearItem);
            sp.Children.Add(_regionExitItem);

            TextBlock colorLabel = MakeMenuSectionLabel("涂鸦颜色");
            sp.Children.Add(colorLabel);
            StackPanel colorRow = new StackPanel();
            colorRow.Orientation = Orientation.Horizontal;
            colorRow.HorizontalAlignment = HorizontalAlignment.Center;
            colorRow.Margin = new Thickness(0, 0, 0, 2);
            _regionColorBtns.Clear();
            for (int i = 0; i < RegionPenColors.Length; i++)
            {
                Color c = RegionPenColors[i];
                ColorDotButton b = new ColorDotButton(c, "画笔颜色");
                b.Selected = (c == _regionPenColor);
                b.Margin = new Thickness(0, 0, 1, 0);
                b.Click += OnRegionColorClick;
                _regionColorBtns.Add(b);
                colorRow.Children.Add(b);
            }
            sp.Children.Add(colorRow);

            TextBlock widthLabel = MakeMenuSectionLabel("画笔粗细");
            sp.Children.Add(widthLabel);
            StackPanel widthRow = new StackPanel();
            widthRow.Orientation = Orientation.Horizontal;
            widthRow.HorizontalAlignment = HorizontalAlignment.Center;
            widthRow.Margin = new Thickness(0, 0, 0, 2);
            _regionWidthBtns.Clear();
            for (int i = 0; i < RegionPenWidthsDip.Length; i++)
            {
                StrokeWidthButton b = new StrokeWidthButton(RegionPenWidthsDip[i], RegionPenWidthNames[i], "画笔粗细");
                b.Selected = Math.Abs(RegionPenWidthsDip[i] - _regionPenWidthDip) < 0.01;
                b.Margin = new Thickness(0, 0, 2, 0);
                b.Click += OnRegionWidthClick;
                _regionWidthBtns.Add(b);
                widthRow.Children.Add(b);
            }
            sp.Children.Add(widthRow);
            _regionMenuPopup.Child = CreatePopupPanel(sp);
        }

        private static TextBlock MakeMenuSectionLabel(string text)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontSize = 10.5;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = Ui.BrText3;
            t.Margin = new Thickness(8, 7, 0, 3);
            return t;
        }

        private static Border MakeChip(string text, Color color)
        {
            Border b = new Border();
            b.Background = Ui.AlphaBrush(color, 20);
            b.BorderBrush = Ui.AlphaBrush(color, 66);
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(14);
            b.Padding = new Thickness(11, 4, 11, 5);
            b.Margin = new Thickness(4, 4, 4, 4);
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontSize = 11.5;
            t.FontWeight = FontWeights.Medium;
            t.Foreground = Ui.Frozen(color);
            b.Child = t;
            return b;
        }

        private void BuildEmptyView()
        {
            _emptyView = new Grid();
            _emptyView.Background = Ui.MakeLinear(0.5, 0, 0.5, 1,
                new GradientStop(Color.FromRgb(20, 24, 32), 0),
                new GradientStop(Color.FromRgb(11, 14, 20), 0.55),
                new GradientStop(Color.FromRgb(6, 8, 12), 1));

            Border glow = new Border();
            glow.IsHitTestVisible = false;
            RadialGradientBrush rg = new RadialGradientBrush();
            rg.Center = new Point(0.5, 0.42);
            rg.GradientOrigin = new Point(0.5, 0.42);
            rg.RadiusX = 0.58;
            rg.RadiusY = 0.58;
            rg.GradientStops.Add(new GradientStop(Color.FromArgb(30, 255, 170, 36), 0));
            rg.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 170, 36), 1));
            rg.Freeze();
            glow.Background = rg;
            _emptyView.Children.Add(glow);

            Border dots = new Border();
            dots.IsHitTestVisible = false;
            dots.Background = Ui.MakeDottedBrush();
            dots.Margin = new Thickness(0);
            _emptyView.Children.Add(dots);

            StackPanel sp = new StackPanel();
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.VerticalAlignment = VerticalAlignment.Center;
            sp.Margin = new Thickness(20, 16, 20, 20);

            AppMark mark = new AppMark();
            mark.Width = 78;
            mark.Height = 78;
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            DropShadowEffect se = new DropShadowEffect();
            se.BlurRadius = 32;
            se.ShadowDepth = 10;
            se.Opacity = 0.42;
            se.Color = Colors.Black;
            mark.Effect = se;
            sp.Children.Add(mark);

            TextBlock title = new TextBlock();
            title.Text = "拖入图片，即刻查看";
            title.FontSize = 27;
            title.FontWeight = FontWeights.Bold;
            title.Foreground = Ui.BrText;
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.Margin = new Thickness(0, 24, 0, 0);
            sp.Children.Add(title);

            TextBlock sub = new TextBlock();
            sub.Text = "只读查看 · 不修改原图 · 支持常见图片格式";
            sub.FontSize = 12.5;
            sub.Foreground = Ui.BrText2;
            sub.HorizontalAlignment = HorizontalAlignment.Center;
            sub.Margin = new Thickness(0, 9, 0, 0);
            sp.Children.Add(sub);

            _chipWrap = new WrapPanel();
            _chipWrap.Orientation = Orientation.Horizontal;
            _chipWrap.HorizontalAlignment = HorizontalAlignment.Center;
            // 不设固定 ItemHeight：让每枚格式标签按自身 padding + 文字高度完整排版，避免底部被裁掉。
            _chipWrap.Margin = new Thickness(0, 16, 0, 0);
            _chipWrap.Children.Add(MakeChip("JPG · PNG · WebP · AVIF · HEIC", Color.FromRgb(255, 188, 66)));
            _chipWrap.Children.Add(MakeChip("BMP · GIF · TIFF · ICO · JXL", Color.FromRgb(83, 199, 246)));
            _chipWrap.Children.Add(MakeChip("TGA · QOI · PNM · DDS · RAW", Color.FromRgb(199, 155, 255)));
            sp.Children.Add(_chipWrap);

            _pickBtn = new AccentButton("选择图片", IconKind.Folder, "选择要查看的图片 (Ctrl+O)");
            _pickBtn.HorizontalAlignment = HorizontalAlignment.Center;
            _pickBtn.Margin = new Thickness(0, 20, 0, 0);
            sp.Children.Add(_pickBtn);

            TextBlock hint = new TextBlock();
            hint.Text = "也可以按 Ctrl+O 选择，或直接把图片 / 文件夹拖进来";
            hint.FontSize = 11.5;
            hint.Foreground = Ui.BrText3;
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            hint.Margin = new Thickness(0, 14, 0, 0);
            sp.Children.Add(hint);

            _emptyView.Children.Add(sp);
        }

        private void BuildErrorView()
        {
            _errorView = new Grid();
            _errorView.Background = Ui.BrBg;
            _errorView.Visibility = Visibility.Collapsed;
            StackPanel sp = new StackPanel();
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.VerticalAlignment = VerticalAlignment.Center;
            sp.MaxWidth = 470;
            sp.Margin = new Thickness(24);

            Border badge = new Border();
            badge.Width = 66;
            badge.Height = 66;
            badge.CornerRadius = new CornerRadius(33);
            badge.Background = Ui.AlphaBrush(Ui.ColAccent, 26);
            badge.BorderBrush = Ui.AlphaBrush(Ui.ColAccent, 68);
            badge.BorderThickness = new Thickness(1);
            badge.HorizontalAlignment = HorizontalAlignment.Center;
            IconView icon = new IconView(IconKind.Warning, Ui.BrAccent, 31);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            badge.Child = icon;
            sp.Children.Add(badge);

            TextBlock title = new TextBlock();
            title.Text = "无法打开这张图片";
            title.FontSize = 20;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = Ui.BrText;
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.Margin = new Thickness(0, 18, 0, 0);
            sp.Children.Add(title);

            _errName = new TextBlock();
            _errName.FontSize = 13.5;
            _errName.Foreground = Ui.BrText2;
            _errName.HorizontalAlignment = HorizontalAlignment.Center;
            _errName.TextAlignment = TextAlignment.Center;
            _errName.TextTrimming = TextTrimming.CharacterEllipsis;
            _errName.MaxWidth = 460;
            _errName.Margin = new Thickness(0, 9, 0, 0);
            sp.Children.Add(_errName);

            _errMsg = new TextBlock();
            _errMsg.FontSize = 11.5;
            _errMsg.Foreground = Ui.BrText3;
            _errMsg.HorizontalAlignment = HorizontalAlignment.Center;
            _errMsg.TextAlignment = TextAlignment.Center;
            _errMsg.TextWrapping = TextWrapping.Wrap;
            _errMsg.Margin = new Thickness(0, 7, 0, 0);
            sp.Children.Add(_errMsg);

            _errHint = new TextBlock();
            _errHint.FontSize = 11.5;
            _errHint.Foreground = Ui.BrAccent;
            _errHint.HorizontalAlignment = HorizontalAlignment.Center;
            _errHint.TextAlignment = TextAlignment.Center;
            _errHint.TextWrapping = TextWrapping.Wrap;
            _errHint.Margin = new Thickness(0, 15, 0, 0);
            sp.Children.Add(_errHint);

            _errorView.Children.Add(sp);
        }

        private void BuildInfoPanel()
        {
            _infoPanel = new Border();
            _infoPanel.HorizontalAlignment = HorizontalAlignment.Right;
            _infoPanel.VerticalAlignment = VerticalAlignment.Top;
            _infoPanel.Margin = new Thickness(0, 56, 12, 0);
            _infoPanel.Width = 372;
            _infoPanel.MaxHeight = 520;
            _infoPanel.Background = Ui.AlphaBrush(Color.FromRgb(16, 19, 25), 205);
            _infoPanel.BorderBrush = Ui.AlphaBrush(Colors.White, 36);
            _infoPanel.BorderThickness = new Thickness(1);
            _infoPanel.CornerRadius = new CornerRadius(16);
            _infoPanel.Visibility = Visibility.Collapsed;

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid header = new Grid();
            header.Margin = new Thickness(18, 13, 10, 10);
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel ht = new StackPanel();
            TextBlock tt = new TextBlock();
            tt.Text = "图片信息";
            tt.FontSize = 14.5;
            tt.FontWeight = FontWeights.SemiBold;
            tt.Foreground = Ui.BrText;
            ht.Children.Add(tt);
            TextBlock ts = new TextBlock();
            ts.Text = "文件属性与 EXIF 拍摄信息（只读）";
            ts.FontSize = 10.5;
            ts.Foreground = Ui.BrText3;
            ts.Margin = new Thickness(0, 3, 0, 0);
            ht.Children.Add(ts);
            header.Children.Add(ht);
            _infoCloseBtn = new IconButton(IconKind.Close, "关闭信息面板 (Esc)");
            _infoCloseBtn.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(_infoCloseBtn, 1);
            header.Children.Add(_infoCloseBtn);
            Grid.SetRow(header, 0);
            g.Children.Add(header);

            Border sep = new Border();
            sep.Height = 1;
            sep.Background = Ui.AlphaBrush(Colors.White, 22);
            Grid.SetRow(sep, 1);
            g.Children.Add(sep);

            _infoScroll = new ScrollViewer();
            _infoScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _infoScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _infoScroll.Padding = new Thickness(18, 2, 11, 14);
            _infoScroll.Focusable = false;
            _infoScroll.CanContentScroll = false;
            _infoScroll.Resources[typeof(ScrollBar)] = Ui.CreateDarkScrollBarStyle();
            _infoStack = new StackPanel();
            _infoStack.Margin = new Thickness(0, 0, 4, 0);
            _infoScroll.Content = _infoStack;
            Grid.SetRow(_infoScroll, 2);
            g.Children.Add(_infoScroll);

            _infoPanel.Child = g;
        }

        private void BuildHud()
        {
            _hud = new Border();
            _hud.HorizontalAlignment = HorizontalAlignment.Center;
            _hud.VerticalAlignment = VerticalAlignment.Top;
            _hud.Margin = new Thickness(0, 54, 0, 0);
            _hud.Background = Ui.AlphaBrush(Color.FromRgb(16, 20, 27), 205);
            _hud.BorderBrush = Ui.AlphaBrush(Colors.White, 40);
            _hud.BorderThickness = new Thickness(1);
            _hud.CornerRadius = new CornerRadius(17);
            _hud.Padding = new Thickness(13, 7, 16, 8);
            _hud.Opacity = 0;
            _hud.Visibility = Visibility.Collapsed;
            _hud.IsHitTestVisible = false;

            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            Border dot = new Border();
            dot.Width = 6;
            dot.Height = 6;
            dot.CornerRadius = new CornerRadius(3);
            dot.Background = Ui.BrAccent;
            dot.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(dot);
            _hudText = new TextBlock();
            _hudText.FontSize = 12;
            _hudText.FontWeight = FontWeights.Medium;
            _hudText.Foreground = Ui.BrText;
            _hudText.VerticalAlignment = VerticalAlignment.Center;
            _hudText.Margin = new Thickness(8, 0, 0, 1);
            sp.Children.Add(_hudText);
            _hud.Child = sp;
        }
    }
}
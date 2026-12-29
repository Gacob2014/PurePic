using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PreviewLite
{
    public sealed class PrintDialogWindow : Window
    {
        private readonly FrameworkElement _layout;
        private ComboBox _printerBox;
        private Button _printerPropsBtn;
        private RadioButton _rangeCurrent;
        private RadioButton _rangeAll;
        private RadioButton _rangeCustom;
        private TextBox _customBox;
        private Button _matrixBtn;
        private TextBox _copiesBox;
        private TextBlock _printerHint;
        private TextBlock _summaryText;
        private Button _printBtn;
        private Button _cancelBtn;
        private Button _closeBtn;
        private Grid _header;

        private ComboBox _paperBox;
        private RadioButton _portraitRadio;
        private RadioButton _landscapeRadio;
        private ComboBox _scaleBox;
        private TextBox _customScaleBox;
        private TextBlock _scaleHint;
        private TextBlock _customScaleUnit;
        private ComboBox _duplexBox;

        private Border _previewPane;
        private Border _previewHost;
        private PrintPreviewView _previewView;
        private Button _previewToggleBtn;
        private Button _previewPrevBtn;
        private Button _previewNextBtn;
        private TextBlock _previewPageText;
        private TextBlock _previewInfoText;

        private readonly int _currentIndex;
        private readonly int _count;
        private readonly string _baseName;
        private readonly string _folder;
        private readonly Func<int, PrintImage> _imageProvider;
        private List<string> _printers = new List<string>();
        private List<PaperOption> _papers = new List<PaperOption>();
        private string _defaultPrinter = "";
        private bool _errorShown;
        private bool _initializing = true;
        private bool _syncingAutoScale;
        private string _lastCustomScale = "100";
        private IntPtr _hwnd = IntPtr.Zero;

        private bool _previewVisible;
        private bool _refreshAfterProperties;
        private int _previewPage;
        private int _previewImageIndex = -1;
        private PrintImage _previewImage;
        private string _previewError;
        private string _metricsKey = "";
        private PrintPageMetrics _cachedMetrics;
        private PrintMatrix _matrix = new PrintMatrix();
        private BitmapSource _matrixPreviewBitmap;
        private string _matrixPreviewKey = "";
        private string _matrixPreviewError;
        private int _matrixPreviewFilled;
        private int _matrixPreviewCells;

        public PrintRequest Request;

        public PrintDialogWindow(Window owner, int currentIndex, int count, string baseName, string folder,
            Func<int, PrintImage> imageProvider = null)
        {
            _currentIndex = Math.Max(0, currentIndex);
            _count = Math.Max(1, count);
            _previewPage = Math.Min(_currentIndex, _count - 1);
            _baseName = string.IsNullOrEmpty(baseName) ? "image" : baseName;
            _folder = folder;
            _imageProvider = imageProvider;

            Title = "打印图片 - PurePic";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            Background = new SolidColorBrush(Color.FromRgb(21, 25, 32));
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = Ui.FontFamily;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            if (owner != null) Owner = owner;

            _layout = LoadLayout();
            Content = _layout;

            _printerBox = Find<ComboBox>("PrinterBox");
            _printerPropsBtn = Find<Button>("PrinterPropsBtn");
            _rangeCurrent = Find<RadioButton>("RangeCurrent");
            _rangeAll = Find<RadioButton>("RangeAll");
            _rangeCustom = Find<RadioButton>("RangeCustom");
            _customBox = Find<TextBox>("CustomBox");
            _matrixBtn = Find<Button>("MatrixBtn");
            _copiesBox = Find<TextBox>("CopiesBox");
            _printerHint = Find<TextBlock>("PrinterHint");
            _summaryText = Find<TextBlock>("SummaryText");
            _printBtn = Find<Button>("PrintBtn");
            _cancelBtn = Find<Button>("CancelBtn");
            _closeBtn = Find<Button>("CloseBtn");
            _header = Find<Grid>("Header");

            _paperBox = Find<ComboBox>("PaperBox");
            _portraitRadio = Find<RadioButton>("PortraitRadio");
            _landscapeRadio = Find<RadioButton>("LandscapeRadio");
            _scaleBox = Find<ComboBox>("ScaleBox");
            _customScaleBox = Find<TextBox>("CustomScaleBox");
            _scaleHint = Find<TextBlock>("ScaleHint");
            _customScaleUnit = Find<TextBlock>("CustomScaleUnit");
            _duplexBox = Find<ComboBox>("DuplexBox");

            _previewPane = Find<Border>("PreviewPane");
            _previewHost = Find<Border>("PreviewHost");
            _previewToggleBtn = Find<Button>("PreviewToggleBtn");
            _previewPrevBtn = Find<Button>("PreviewPrevBtn");
            _previewNextBtn = Find<Button>("PreviewNextBtn");
            _previewPageText = Find<TextBlock>("PreviewPageText");
            _previewInfoText = Find<TextBlock>("PreviewInfoText");
            _previewView = new PrintPreviewView();
            _previewHost.Child = _previewView;

            _rangeCurrent.Content = "当前图片（第 " + (_currentIndex + 1) + " 张）";
            _rangeAll.Content = "文件夹内全部图片（共 " + _count + " 张）";
            _rangeCurrent.IsChecked = true;
            _customBox.IsEnabled = false;
            _copiesBox.Text = "1";

            _scaleBox.Items.Add("适合打印区域");
            _scaleBox.Items.Add("实际大小（100%）");
            _scaleBox.Items.Add("自定义缩放比例");
            _scaleBox.SelectedIndex = 0;
            _customScaleBox.IsEnabled = false;

            _duplexBox.Items.Add("关闭（单面）");
            _duplexBox.Items.Add("沿长边翻转");
            _duplexBox.Items.Add("沿短边翻转");
            _duplexBox.SelectedIndex = 0;

            _portraitRadio.IsChecked = true;

            _printers = PrintService.ListPrinters(out _defaultPrinter);
            for (int i = 0; i < _printers.Count; i++) _printerBox.Items.Add(_printers[i]);
            if (_printers.Count > 0)
            {
                int sel = _printers.IndexOf(_defaultPrinter);
                if (sel < 0) sel = 0;
                _printerBox.SelectedIndex = sel;
            }
            else
            {
                _printerBox.IsEnabled = false;
                _printerPropsBtn.IsEnabled = false;
                _printerHint.Text = "没有可用的打印机，请先在 Windows 中添加打印机。";
                _printerHint.Visibility = Visibility.Visible;
                _printBtn.IsEnabled = false;
            }
            LoadPaperOptions(null);

            _initializing = false;

            SourceInitialized += delegate
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                Native.ApplyWindowChromeLook(_hwnd, true);
                UpdateRoundRegion();
                ScheduleRoundRegion();
            };
            SizeChanged += delegate { ScheduleRoundRegion(); };

            _printerBox.SelectionChanged += delegate
            {
                if (_initializing) return;
                ClearError();
                LoadPaperOptions(null);
                UpdatePreview(true);
                UpdateSummary();
            };
            _printerPropsBtn.Click += delegate { OpenPrinterProperties(); };
            _paperBox.SelectionChanged += delegate
            {
                if (_initializing) return;
                ClearError();
                UpdatePreview(false);
                UpdateSummary();
            };
            _portraitRadio.Checked += delegate { OnOrientationChanged(); };
            _landscapeRadio.Checked += delegate { OnOrientationChanged(); };
            _scaleBox.SelectionChanged += delegate
            {
                if (_initializing) return;
                SyncScaleUi();
                ClearError();
                UpdatePreview(false);
                UpdateSummary();
            };
            _customScaleBox.TextChanged += delegate
            {
                if (_initializing || _syncingAutoScale) return;
                if (_customScaleBox.IsEnabled) _lastCustomScale = _customScaleBox.Text ?? "";
                ClearError();
                UpdatePreview(false);
                UpdateSummary();
            };
            _duplexBox.SelectionChanged += delegate
            {
                if (_initializing) return;
                ClearError();
                UpdateSummary();
            };
            _rangeCurrent.Checked += delegate { SyncRangeUi(); };
            _rangeAll.Checked += delegate { SyncRangeUi(); };
            _rangeCustom.Checked += delegate { SyncRangeUi(); };
            _matrixBtn.Click += delegate { OpenMatrixDialog(); };
            _customBox.GotFocus += delegate { _rangeCustom.IsChecked = true; };
            _customBox.TextChanged += delegate { ClearError(); if (_rangeCustom.IsChecked == true) SyncRangeUi(); };
            _copiesBox.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (!_copiesBox.IsKeyboardFocusWithin)
                {
                    _copiesBox.Focus();
                    e.Handled = true;
                }
            };
            _copiesBox.GotFocus += delegate { _copiesBox.SelectAll(); };
            WireWheelAdjust();
            _printBtn.Click += delegate { TryPrint(); };
            _cancelBtn.Click += delegate { Cancel(); };
            _closeBtn.Click += delegate { Cancel(); };
            _previewToggleBtn.Click += delegate { TogglePreviewPane(); };
            _previewPrevBtn.Click += delegate { StepPreviewPage(-1); };
            _previewNextBtn.Click += delegate { StepPreviewPage(1); };
            _header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Left) { try { DragMove(); } catch { } }
            };
            PreviewKeyDown += OnPreviewKeyDown;
            Activated += delegate
            {
                if (!_refreshAfterProperties) return;
                _refreshAfterProperties = false;
                // 属性里可能改了默认纸张/方向，重新读取能力并刷新预览
                LoadPaperOptions(null);
                UpdatePreview(true);
                UpdateSummary();
            };

            SyncRangeUi();
            SyncScaleUi();
            SyncMatrixUi();
            UpdatePreview(false);
            UpdateSummary();
        }

        private static FrameworkElement LoadLayout()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream("PreviewLite.PrintDialog.xaml"))
            {
                if (s == null) throw new InvalidOperationException("缺少打印对话框资源");
                using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                {
                    string xaml = r.ReadToEnd();
                    return (FrameworkElement)XamlReader.Parse(xaml);
                }
            }
        }

        private T Find<T>(string name) where T : class
        {
            object o = _layout.FindName(name);
            T t = o as T;
            if (t == null) throw new InvalidOperationException("打印对话框缺少控件：" + name);
            return t;
        }

        private double DpiScale()
        {
            try
            {
                double s = VisualTreeHelper.GetDpi(this).DpiScaleX;
                return s > 0.1 ? s : 1.0;
            }
            catch { return 1.0; }
        }

        private void UpdateRoundRegion()
        {
            if (_hwnd == IntPtr.Zero) return;
            try
            {
                Native.RECT wr;
                if (!Native.TryGetWindowRect(_hwnd, out wr)) return;
                int rPx = (int)Math.Round(Native.SystemCornerRadiusDip * DpiScale());
                Native.SetRoundRegion(_hwnd, wr.Width, wr.Height, rPx, true);
            }
            catch { }
        }

        // WPF SizeToContent 在 SizeChanged 触发时原生窗口矩形可能还没更新完，延后到布局空闲后再按新矩形重设圆角 Region。
        private void ScheduleRoundRegion()
        {
            if (_hwnd == IntPtr.Zero) return;
            Dispatcher.BeginInvoke(new Action(UpdateRoundRegion), DispatcherPriority.ContextIdle);
        }

        private void OnOrientationChanged()
        {
            if (_initializing) return;
            ClearError();
            UpdatePreview(false);
            UpdateSummary();
        }

        private bool IsMatrixEligible()
        {
            return _rangeAll.IsChecked == true || _rangeCustom.IsChecked == true;
        }

        private bool IsMatrixActive()
        {
            return _matrix != null && _matrix.Enabled && IsMatrixEligible();
        }

        private void SyncScaleUi()
        {
            bool matrix = IsMatrixActive();
            bool custom = !matrix && _scaleBox.SelectedIndex == 2;
            _scaleBox.IsEnabled = !matrix;
            _scaleHint.Foreground = Ui.BrText2;
            if (custom)
            {
                if (!_customScaleBox.IsEnabled)
                {
                    _syncingAutoScale = true;
                    try { _customScaleBox.Text = _lastCustomScale; } finally { _syncingAutoScale = false; }
                    _customScaleBox.IsEnabled = true;
                }
                _scaleHint.Text = "5 – 500";
                _scaleHint.Visibility = Visibility.Visible;
                _customScaleUnit.Visibility = Visibility.Visible;
                return;
            }
            if (_customScaleBox.IsEnabled) _lastCustomScale = _customScaleBox.Text ?? "";
            _customScaleBox.IsEnabled = false;
            _scaleHint.Text = "";
            _scaleHint.Visibility = Visibility.Collapsed;
            UpdateAutoScaleDisplay();
        }

        // 自定义比例输入框在禁用状态下显示当前模式的实际百分比（适合打印区域按当前图片/纸张计算，实际大小固定 100，矩阵显示“自动”）。
        private void UpdateAutoScaleDisplay()
        {
            if (_syncingAutoScale) return;
            if (_scaleBox.SelectedIndex == 2 && _customScaleBox.IsEnabled) return;
            string text;
            bool showUnit = true;
            if (IsMatrixActive())
            {
                text = "自动";
                showUnit = false;
            }
            else if (_scaleBox.SelectedIndex == 1)
            {
                text = "100";
            }
            else if (_scaleBox.SelectedIndex == 2)
            {
                text = _lastCustomScale;
            }
            else
            {
                double pct;
                text = TryComputeFitPercent(out pct) ? FormatPercent(pct) : "—";
            }
            _syncingAutoScale = true;
            try
            {
                if (!string.Equals(_customScaleBox.Text, text, StringComparison.Ordinal)) _customScaleBox.Text = text;
                _customScaleUnit.Visibility = showUnit ? Visibility.Visible : Visibility.Collapsed;
            }
            finally { _syncingAutoScale = false; }
        }

        private static string FormatPercent(double pct)
        {
            double r = Math.Round(pct, 1);
            if (r >= 99.95 && r <= 100.05) return "100";
            if (r >= 100) return Math.Round(pct).ToString("0", CultureInfo.InvariantCulture);
            return r.ToString("0.#", CultureInfo.InvariantCulture);
        }

        private bool TryComputeFitPercent(out double pct)
        {
            pct = 0;
            EnsurePreviewImage();
            if (_previewImage == null || _previewImage.Bitmap == null) return false;
            string err;
            PrintPageSetup setup = BuildSetup(true, out err);
            PrintPageMetrics metrics = GetMetrics(setup);
            if (metrics == null) return false;
            BitmapSource bmp = _previewImage.Bitmap;
            int rot = ((_previewImage.RotationCW % 360) + 360) % 360;
            bool swap = rot == 90 || rot == 270;
            int opw = swap ? bmp.PixelHeight : bmp.PixelWidth;
            int oph = swap ? bmp.PixelWidth : bmp.PixelHeight;
            if (opw <= 0 || oph <= 0) return false;
            int sw = _previewImage.SourceWidth > 0 ? _previewImage.SourceWidth : bmp.PixelWidth;
            int sh = _previewImage.SourceHeight > 0 ? _previewImage.SourceHeight : bmp.PixelHeight;
            double dx = _previewImage.DpiX > 0.5 ? _previewImage.DpiX : 96.0;
            double dy = _previewImage.DpiY > 0.5 ? _previewImage.DpiY : 96.0;
            double ow = swap ? sh : sw;
            double dpiW = swap ? dy : dx;
            double baseWmm = ow / dpiW * 25.4;
            if (baseWmm <= 0.001) return false;
            PrintPlacement pl = PrintService.ComputePlacement(metrics, setup, _previewImage, opw, oph);
            if (pl == null || pl.WMm <= 0) return false;
            double val = pl.WMm / baseWmm * 100.0;
            if (double.IsNaN(val) || double.IsInfinity(val) || val <= 0) return false;
            pct = val;
            return true;
        }

        private void SyncMatrixUi()
        {
            bool eligible = IsMatrixEligible();
            if (!eligible && _matrix != null && _matrix.Enabled)
            {
                _matrix.Enabled = false;
                ClearMatrixPreviewCache();
                Diag.Log("PRINT_MATRIX auto-off (range=current)");
            }
            _matrixBtn.IsEnabled = eligible;
            if (_matrix.Enabled)
            {
                _matrixBtn.Content = "矩阵打印：" + PrintService.ClampMatrixRows(_matrix) + "×" + PrintService.ClampMatrixCols(_matrix) + "（调整…）";
            }
            else
            {
                _matrixBtn.Content = "矩阵打印…";
            }
        }

        private void ClearMatrixPreviewCache()
        {
            _matrixPreviewBitmap = null;
            _matrixPreviewKey = "";
            _matrixPreviewError = null;
            _matrixPreviewFilled = 0;
            _matrixPreviewCells = 0;
        }

        // 解析当前打印范围对应的图片序号列表（0 起）。失败时返回 null 并给出提示。
        private List<int> GetSelectedPages(out string error)
        {
            error = null;
            List<int> pages = new List<int>();
            if (_rangeCurrent.IsChecked == true)
            {
                pages.Add(Math.Min(_count - 1, _currentIndex));
                return pages;
            }
            if (_rangeAll.IsChecked == true)
            {
                for (int i = 0; i < _count; i++) pages.Add(i);
                return pages;
            }
            pages = ParseCustomPages(_customBox.Text, out error);
            return pages;
        }

        private void OpenMatrixDialog()
        {
            if (!IsMatrixEligible())
            {
                SyncMatrixUi();
                return;
            }
            string pageErr;
            List<int> pages = GetSelectedPages(out pageErr);
            if (pages == null || pages.Count == 0)
            {
                ShowError(pageErr ?? "请先填写有效的页码。");
                if (_rangeCustom.IsChecked == true) { _customBox.Focus(); }
                return;
            }
            string scaleErr;
            PrintPageSetup setup = BuildSetup(true, out scaleErr);
            if (scaleErr != null) setup.CustomScalePercent = 100;
            PrintPageMetrics metrics = GetMetrics(setup);
            string printer = _printerBox.SelectedItem as string ?? "";
            PaperOption po = _paperBox.SelectedItem as PaperOption;
            string paper = po != null ? po.Name : setup.PaperName;
            string paperInfo = paper + " · " + (setup.Landscape ? "横向" : "纵向")
                + " · " + metrics.PaperWidthMm.ToString("0.#", CultureInfo.InvariantCulture) + " × "
                + metrics.PaperHeightMm.ToString("0.#", CultureInfo.InvariantCulture) + " mm · 可打印 "
                + metrics.PrintableWidthMm.ToString("0.#", CultureInfo.InvariantCulture) + " × "
                + metrics.PrintableHeightMm.ToString("0.#", CultureInfo.InvariantCulture) + " mm";
            string rangeText = _rangeAll.IsChecked == true
                ? "文件夹内全部图片（共 " + pages.Count + " 张）"
                : "指定页码（共 " + pages.Count + " 张）";
            string rangeInfo = "打印机：" + (string.IsNullOrEmpty(printer) ? "未选择" : printer)
                + "\n打印范围：" + rangeText + " · 纸张：" + paperInfo;

            ClearError();
            MatrixDialogWindow dlg;
            try
            {
                dlg = new MatrixDialogWindow(this, _matrix, pages, rangeInfo, paperInfo, setup, metrics, _imageProvider);
            }
            catch (Exception ex)
            {
                Diag.Log("PRINT_MATRIX_DIALOG fail {0}", ex.Message);
                ShowError("无法打开矩阵打印设置：" + ex.Message);
                return;
            }
            bool? ok = false;
            try { ok = dlg.ShowDialog(); }
            catch (Exception ex)
            {
                Diag.Log("PRINT_MATRIX_DIALOG show fail {0}", ex.Message);
                return;
            }
            if (ok == true && dlg.Result != null)
            {
                _matrix = dlg.Result;
                ClearMatrixPreviewCache();
                _previewPage = 0;
                SyncMatrixUi();
                _initializing = true; // 避免连锁触发重复刷新
                try { SyncScaleUi(); } finally { _initializing = false; }
                UpdatePreview(true);
                UpdateSummary();
                Diag.Log("PRINT_MATRIX_STATE enabled={0} rows={1} cols={2} margin={3:0.##} gap={4:0.##}",
                    _matrix.Enabled, _matrix.Rows, _matrix.Cols, _matrix.MarginMm, _matrix.GapMm);
            }
        }

        private void OpenPrinterProperties()
        {
            string printer = _printerBox.SelectedItem as string;
            if (string.IsNullOrEmpty(printer)) return;
            bool ok = false;
            try { ok = PrintService.ShowPrinterProperties(this, printer); }
            catch { ok = false; }
            Diag.Log("PRINT_PROPERTIES printer=\"{0}\" ok={1}", printer, ok);
            if (!ok)
            {
                ShowError("无法打开打印机属性对话框，请检查打印机驱动是否正常。");
                return;
            }
            ClearError();
            // 属性页在独立的系统进程里，关闭并回到本窗口时再重新读取能力（见 Activated 事件）。
            _refreshAfterProperties = true;
        }

        private void LoadPaperOptions(string preferName)
        {
            string printer = _printerBox.SelectedItem as string;
            PaperOption old = _paperBox.SelectedItem as PaperOption;
            string keep = preferName;
            if (keep == null && old != null) keep = old.Name;
            _papers = PrintService.GetPaperOptions(printer);
            _paperBox.Items.Clear();
            for (int i = 0; i < _papers.Count; i++) _paperBox.Items.Add(_papers[i]);
            int sel = -1;
            if (!string.IsNullOrEmpty(keep))
            {
                for (int i = 0; i < _papers.Count; i++)
                {
                    if (string.Equals(_papers[i].Name, keep, StringComparison.OrdinalIgnoreCase)) { sel = i; break; }
                }
            }
            if (sel < 0)
            {
                for (int i = 0; i < _papers.Count; i++)
                {
                    if (_papers[i].Code == 9) { sel = i; break; }
                }
            }
            if (sel < 0)
            {
                for (int i = 0; i < _papers.Count; i++)
                {
                    if ((_papers[i].Name ?? "").IndexOf("A4", StringComparison.OrdinalIgnoreCase) >= 0) { sel = i; break; }
                }
            }
            if (sel < 0 && _papers.Count > 0) sel = 0;
            if (sel >= 0) _paperBox.SelectedIndex = sel;
            _metricsKey = "";
            _cachedMetrics = null;
            Diag.Log("PRINT_PAPERS printer=\"{0}\" count={1} selected={2}", printer ?? "", _papers.Count, sel);
        }

        private void WireWheelAdjust()
        {
            _printerBox.PreviewMouseWheel += OnComboWheel;
            _paperBox.PreviewMouseWheel += OnComboWheel;
            _scaleBox.PreviewMouseWheel += OnComboWheel;
            _duplexBox.PreviewMouseWheel += OnComboWheel;
            _copiesBox.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                if (!_copiesBox.IsEnabled) return;
                StepNumericBox(_copiesBox, 1, 99, 1, WheelDir(e), 1, "0");
                e.Handled = true;
            };
            _customScaleBox.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                if (!_customScaleBox.IsEnabled) return;
                StepNumericBox(_customScaleBox, 5, 500, 1, WheelDir(e), 100, "0.##");
                e.Handled = true;
            };
            UIElement orientParent = _portraitRadio.Parent as UIElement;
            if (orientParent != null) orientParent.PreviewMouseWheel += OnOrientationWheel;
        }

        private static int WheelDir(MouseWheelEventArgs e)
        {
            return e.Delta > 0 ? 1 : -1;
        }

        private void OnComboWheel(object sender, MouseWheelEventArgs e)
        {
            ComboBox cb = sender as ComboBox;
            if (cb == null || !cb.IsEnabled || cb.IsDropDownOpen || cb.Items.Count == 0) return;
            int step = e.Delta > 0 ? -1 : 1;
            int idx = Math.Max(0, Math.Min(cb.Items.Count - 1, cb.SelectedIndex + step));
            if (idx != cb.SelectedIndex) cb.SelectedIndex = idx;
            e.Handled = true;
        }

        private void OnOrientationWheel(object sender, MouseWheelEventArgs e)
        {
            int cur = _landscapeRadio.IsChecked == true ? 1 : 0;
            int idx = Math.Max(0, Math.Min(1, cur + (e.Delta > 0 ? -1 : 1)));
            if (idx == 0) _portraitRadio.IsChecked = true;
            else _landscapeRadio.IsChecked = true;
            e.Handled = true;
        }

        private static void StepNumericBox(TextBox box, double min, double max, double step, int dir, double fallback, string format)
        {
            if (box == null || !box.IsEnabled) return;
            string txt = (box.Text ?? "").Trim().Replace("%", "").Trim();
            double v;
            if (!double.TryParse(txt, NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                && !double.TryParse(txt, NumberStyles.Float, CultureInfo.CurrentCulture, out v))
                v = fallback;
            if (double.IsNaN(v) || double.IsInfinity(v)) v = fallback;
            v = Math.Max(min, Math.Min(max, v + dir * step));
            string s = v.ToString(format, CultureInfo.InvariantCulture);
            if (box.Text != s) box.Text = s;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape)
            {
                e.Handled = true;
                Cancel();
            }
            else if (key == Key.Enter)
            {
                if (_printerBox.IsDropDownOpen || _paperBox.IsDropDownOpen || _scaleBox.IsDropDownOpen || _duplexBox.IsDropDownOpen) return;
                if (_customScaleBox.IsKeyboardFocused || _customBox.IsKeyboardFocused || _copiesBox.IsKeyboardFocused) return;
                e.Handled = true;
                TryPrint();
            }
        }

        private bool ParseCustomScale(out double percent, out string error)
        {
            percent = 100;
            error = null;
            string txt = (_customScaleBox.Text ?? "").Trim().Replace("%", "");
            if (txt.Length == 0)
            {
                error = "自定义缩放比例不能为空，请输入 5 – 500 的数字。";
                return false;
            }
            double v;
            if (!double.TryParse(txt, NumberStyles.Float, CultureInfo.CurrentCulture, out v)
                && !double.TryParse(txt, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            {
                error = "自定义缩放比例格式不对，请输入 5 – 500 的数字。";
                return false;
            }
            if (v < 5 || v > 500)
            {
                error = "自定义缩放比例请输入 5 – 500 之间的数字。";
                return false;
            }
            percent = v;
            return true;
        }

        private PrintPageSetup BuildSetup(bool strictScale, out string scaleError)
        {
            scaleError = null;
            PrintPageSetup s = new PrintPageSetup();
            PaperOption po = _paperBox.SelectedItem as PaperOption;
            if (po != null)
            {
                s.PaperCode = po.Code;
                s.PaperName = po.Name;
                s.PaperWidthMm = po.WidthMm;
                s.PaperHeightMm = po.HeightMm;
            }
            s.Landscape = _landscapeRadio.IsChecked == true;
            if (IsMatrixActive())
            {
                // 矩阵模式由每个单元格自动等比适应，不使用页面的缩放处理
                s.ScaleMode = PrintScaleMode.Fit;
                s.CustomScalePercent = 100;
                scaleError = null;
            }
            else if (_scaleBox.SelectedIndex == 1) s.ScaleMode = PrintScaleMode.ActualSize;
            else if (_scaleBox.SelectedIndex == 2)
            {
                s.ScaleMode = PrintScaleMode.Custom;
                double pct; string err;
                if (ParseCustomScale(out pct, out err)) s.CustomScalePercent = pct;
                else { s.CustomScalePercent = 100; scaleError = err; }
            }
            else s.ScaleMode = PrintScaleMode.Fit;
            int dup = _duplexBox.SelectedIndex;
            s.Duplex = dup == 1 ? PrintDuplex.LongEdge : (dup == 2 ? PrintDuplex.ShortEdge : PrintDuplex.Simplex);
            return s;
        }

        private void SyncRangeUi()
        {
            bool custom = _rangeCustom.IsChecked == true;
            _customBox.IsEnabled = custom;
            ClearError();
            SyncMatrixUi();
            SyncScaleUi();
            int page = _currentIndex;
            if (custom)
            {
                string err;
                List<int> pages = ParseCustomPages(_customBox.Text, out err);
                if (pages != null && pages.Count > 0) page = pages[0];
            }
            page = Math.Max(0, Math.Min(_count - 1, page));
            if (page != _previewPage)
            {
                _previewPage = page;
                UpdatePreview(true);
            }
            else
            {
                UpdatePreview(false);
            }
            UpdateSummary();
        }

        private void ClearError()
        {
            if (!_errorShown) return;
            _errorShown = false;
            _summaryText.Foreground = Ui.BrText2;
        }

        private void ShowError(string message)
        {
            _errorShown = true;
            _summaryText.Foreground = Ui.BrDanger;
            _summaryText.Text = message ?? "";
        }

        private string GetScaleText(PrintPageSetup s)
        {
            if (s.ScaleMode == PrintScaleMode.Fit) return "适合打印区域";
            if (s.ScaleMode == PrintScaleMode.ActualSize) return "实际大小（100%）";
            return "自定义缩放 " + s.CustomScalePercent.ToString("0.##", CultureInfo.InvariantCulture) + "%";
        }

        private string GetDuplexText(PrintDuplex d)
        {
            if (d == PrintDuplex.LongEdge) return "沿长边翻转";
            if (d == PrintDuplex.ShortEdge) return "沿短边翻转";
            return "关闭";
        }

        private void UpdateSummary()
        {
            UpdateAutoScaleDisplay();
            if (_errorShown) return;
            string printer = _printerBox.SelectedItem as string;
            if (string.IsNullOrEmpty(printer))
            {
                ShowError("没有可用的打印机，请先在 Windows 中添加打印机。");
                return;
            }
            string scaleErr;
            PrintPageSetup s = BuildSetup(true, out scaleErr);
            if (scaleErr != null)
            {
                ShowError(scaleErr);
                return;
            }
            PaperOption po = _paperBox.SelectedItem as PaperOption;
            string paper = po != null ? po.Name + "（" + (s.Landscape ? po.HeightMm : po.WidthMm).ToString("0.#") + " × "
                + (s.Landscape ? po.WidthMm : po.HeightMm).ToString("0.#") + " mm）" : "未选择";
            string pageLine = "页面：" + paper + " · " + (s.Landscape ? "横向" : "纵向");
            bool matrix = IsMatrixActive();
            string text;
            if (matrix)
            {
                PrintPageMetrics mxMetrics = GetMetrics(s);
                string mxErr;
                PrintMatrixLayout layout = PrintService.ComputeMatrixLayout(mxMetrics, _matrix, out mxErr);
                if (layout == null)
                {
                    ShowError("矩阵设置无效：" + (mxErr ?? "请重新打开矩阵打印设置。"));
                    return;
                }
                int cells = layout.Rows * layout.Cols;
                string matrixLine = "矩阵：" + layout.Rows + " 行 × " + layout.Cols + " 列（每张纸 " + cells + " 张） · 边距 "
                    + _matrix.MarginMm.ToString("0.##", CultureInfo.InvariantCulture) + " mm · 间距 "
                    + _matrix.GapMm.ToString("0.##", CultureInfo.InvariantCulture) + " mm";
                string pe;
                List<int> sel = GetSelectedPages(out pe);
                if (sel != null && sel.Count > 0)
                    matrixLine += " · 所选 " + sel.Count + " 张 → " + PrintService.MatrixSheetCount(sel.Count, _matrix) + " 张纸";
                if (s.Duplex != PrintDuplex.Simplex) matrixLine += " · 双面：" + GetDuplexText(s.Duplex);
                text = pageLine + "\n" + matrixLine;
            }
            else
            {
                text = pageLine + " · " + GetScaleText(s)
                    + (s.Duplex == PrintDuplex.Simplex ? "" : " · 双面：" + GetDuplexText(s.Duplex));
            }
            if (PrintService.IsPdfPrinter(printer))
                text = "输出为 PDF 文件，点击「打印」后选择保存位置。\n" + text;
            _errorShown = false;
            _summaryText.Foreground = Ui.BrText2;
            _summaryText.Text = text;
        }

        private PrintPageMetrics GetMetrics(PrintPageSetup setup)
        {
            string printer = _printerBox.SelectedItem as string ?? "";
            string key = printer + "|" + setup.PaperCode + "|" + setup.PaperWidthMm + "|" + setup.PaperHeightMm + "|" + (setup.Landscape ? "L" : "P");
            if (_cachedMetrics == null || key != _metricsKey)
            {
                _cachedMetrics = PrintService.GetPageMetrics(printer, setup);
                _metricsKey = key;
            }
            return _cachedMetrics;
        }

        private void EnsurePreviewImage()
        {
            int page = Math.Max(0, Math.Min(_count - 1, _previewPage));
            if (_previewImage != null && _previewImageIndex == page) return;
            _previewImage = null;
            _previewImageIndex = page;
            _previewError = null;
            if (_imageProvider == null)
            {
                _previewError = "当前环境不支持打印预览";
                return;
            }
            try
            {
                _previewImage = _imageProvider(page);
                if (_previewImage == null || _previewImage.Bitmap == null) _previewError = "无法载入第 " + (page + 1) + " 张图片";
            }
            catch (Exception ex)
            {
                _previewImage = null;
                _previewError = "无法载入第 " + (page + 1) + " 张图片：" + ex.Message;
            }
        }

        private void UpdatePreview(bool reloadPageImage)
        {
            if (IsMatrixActive())
            {
                string pageErr;
                List<int> pages = GetSelectedPages(out pageErr);
                string scaleErr;
                PrintPageSetup mxSetup = BuildSetup(true, out scaleErr);
                if (scaleErr != null) mxSetup.CustomScalePercent = 100;
                PrintPageMetrics mxMetrics = GetMetrics(mxSetup);
                string mxErr;
                PrintMatrixLayout layout = PrintService.ComputeMatrixLayout(mxMetrics, _matrix, out mxErr);
                if (pages == null || pages.Count == 0 || layout == null)
                {
                    _previewPageText.Text = "—";
                    _previewPrevBtn.IsEnabled = false;
                    _previewNextBtn.IsEnabled = false;
                    _previewView.UpdateSheet(null, mxSetup, mxMetrics, null, "无法预览");
                    _previewInfoText.Foreground = Ui.BrDanger;
                    _previewInfoText.Text = layout == null ? ("矩阵设置无效：" + (mxErr ?? "请重新调整矩阵参数。"))
                        : (pageErr ?? "请先填写有效的页码。");
                    return;
                }
                int cells = layout.Rows * layout.Cols;
                int sheets = Math.Max(1, PrintService.MatrixSheetCount(pages.Count, _matrix));
                if (_previewPage < 0 || _previewPage >= sheets) _previewPage = 0;
                _previewPageText.Text = "第 " + (_previewPage + 1) + " / " + sheets + " 张纸";
                _previewPrevBtn.IsEnabled = sheets > 1;
                _previewNextBtn.IsEnabled = sheets > 1;
                if (!_previewVisible) return;

                StringBuilder keyb = new StringBuilder();
                keyb.Append(_previewPage).Append('|').Append(layout.Rows).Append('x').Append(layout.Cols).Append('|')
                    .Append(_matrix.MarginMm.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                    .Append(_matrix.GapMm.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                    .Append(_metricsKey).Append('|');
                for (int i = 0; i < pages.Count; i++) keyb.Append(pages[i]).Append(',');
                string key = keyb.ToString();
                if (reloadPageImage || key != _matrixPreviewKey || _matrixPreviewBitmap == null)
                {
                    _matrixPreviewKey = key;
                    _matrixPreviewError = null;
                    PrintService.MatrixSheetPreview res = null;
                    try { res = PrintService.RenderMatrixSheetPreview(mxMetrics, mxSetup, _matrix, pages, _previewPage, _imageProvider, 1200); }
                    catch (Exception ex)
                    {
                        res = new PrintService.MatrixSheetPreview();
                        res.LayoutError = "预览失败：" + ex.Message;
                    }
                    if (res != null && res.Bitmap != null)
                    {
                        _matrixPreviewBitmap = res.Bitmap;
                        _matrixPreviewFilled = res.FilledCells;
                        _matrixPreviewCells = cells;
                        if (res.Errors.Count > 0)
                        {
                            _matrixPreviewError = res.Errors[0] + (res.Errors.Count > 1 ? " 等 " + res.Errors.Count + " 张读取失败" : "");
                        }
                    }
                    else
                    {
                        _matrixPreviewBitmap = null;
                        _matrixPreviewCells = cells;
                        _matrixPreviewError = res != null && !string.IsNullOrEmpty(res.LayoutError) ? res.LayoutError : "无法生成矩阵预览";
                    }
                }
                _previewView.UpdateSheet(_matrixPreviewBitmap, mxSetup, mxMetrics, _matrix, _matrixPreviewError ?? "无预览");
                if (_matrixPreviewBitmap == null)
                {
                    _previewInfoText.Foreground = Ui.BrDanger;
                    _previewInfoText.Text = _matrixPreviewError ?? "无预览";
                    return;
                }
                PaperOption po = _paperBox.SelectedItem as PaperOption;
                string paper = po != null ? po.Name : mxSetup.PaperName;
                StringBuilder info = new StringBuilder();
                info.Append("矩阵 ").Append(layout.Rows).Append(" 行 × ").Append(layout.Cols).Append(" 列 · 每张纸 ").Append(cells).Append(" 张")
                    .Append(" · 本页 ").Append(_matrixPreviewFilled).Append(" 张")
                    .Append(" · 边距 ").Append(_matrix.MarginMm.ToString("0.##", CultureInfo.InvariantCulture))
                    .Append(" mm · 间距 ").Append(_matrix.GapMm.ToString("0.##", CultureInfo.InvariantCulture)).Append(" mm\n")
                    .Append(paper).Append(" · ").Append(mxSetup.Landscape ? "横向" : "纵向")
                    .Append(" · 纸张 ").Append(mxMetrics.PaperWidthMm.ToString("0.#")).Append(" × ").Append(mxMetrics.PaperHeightMm.ToString("0.#")).Append(" mm");
                if (_matrixPreviewError != null)
                {
                    info.Append("\n提示：").Append(_matrixPreviewError);
                    _previewInfoText.Foreground = Ui.BrDanger;
                }
                else _previewInfoText.Foreground = Ui.BrText2;
                _previewInfoText.Text = info.ToString();
                return;
            }

            _matrixPreviewBitmap = null;
            _matrixPreviewKey = "";
            _previewPage = Math.Max(0, Math.Min(_count - 1, _previewPage));
            _previewPageText.Text = "第 " + (_previewPage + 1) + " / " + _count + " 张";
            _previewPrevBtn.IsEnabled = _count > 1;
            _previewNextBtn.IsEnabled = _count > 1;
            if (!_previewVisible) return;
            if (reloadPageImage || _previewImageIndex != _previewPage) EnsurePreviewImage();
            UpdateAutoScaleDisplay();

            string stdScaleErr;
            PrintPageSetup setup = BuildSetup(true, out stdScaleErr);
            if (stdScaleErr != null) setup.CustomScalePercent = 100;
            PrintPageMetrics metrics = _previewImage != null ? GetMetrics(setup) : null;
            _previewView.Update(_previewImage, setup, metrics, _previewError ?? "无预览");

            if (_previewImage == null || metrics == null)
            {
                _previewInfoText.Foreground = Ui.BrDanger;
                _previewInfoText.Text = _previewError ?? "无预览";
                return;
            }
            PaperOption stdPo = _paperBox.SelectedItem as PaperOption;
            string stdPaper = stdPo != null ? stdPo.Name : setup.PaperName;
            string stdInfo = stdPaper + " · " + (setup.Landscape ? "横向" : "纵向") + " · " + GetScaleText(setup)
                + "\n纸张 " + metrics.PaperWidthMm.ToString("0.#") + " × " + metrics.PaperHeightMm.ToString("0.#")
                + " mm · 可打印 " + metrics.PrintableWidthMm.ToString("0.#") + " × " + metrics.PrintableHeightMm.ToString("0.#") + " mm";
            BitmapSource bmp = _previewImage.Bitmap;
            int rot = ((_previewImage.RotationCW % 360) + 360) % 360;
            bool swap = rot == 90 || rot == 270;
            int opw = swap ? bmp.PixelHeight : bmp.PixelWidth;
            int oph = swap ? bmp.PixelWidth : bmp.PixelHeight;
            PrintPlacement pl = PrintService.ComputePlacement(metrics, setup, _previewImage, opw, oph);
            bool clipped = pl.XMm < metrics.PrintableLeftMm - 0.2 || pl.YMm < metrics.PrintableTopMm - 0.2
                || pl.XMm + pl.WMm > metrics.PrintableLeftMm + metrics.PrintableWidthMm + 0.2
                || pl.YMm + pl.HMm > metrics.PrintableTopMm + metrics.PrintableHeightMm + 0.2;
            if (clipped) stdInfo += "\n提示：图片超出可打印区域，超出部分将被裁切。";
            if (stdScaleErr != null) stdInfo += "\n" + stdScaleErr;
            _previewInfoText.Foreground = stdScaleErr != null ? Ui.BrDanger : Ui.BrText2;
            _previewInfoText.Text = stdInfo;
        }

        private void TogglePreviewPane()
        {
            _previewVisible = !_previewVisible;
            if (_previewVisible)
            {
                _previewPane.Visibility = Visibility.Visible;
                _previewToggleBtn.Content = "收起预览";
                UpdatePreview(true);
            }
            else
            {
                _previewPane.Visibility = Visibility.Collapsed;
                _previewToggleBtn.Content = "显示预览";
                _previewImage = null;
                _previewImageIndex = -1;
                ClearMatrixPreviewCache();
                _previewView.Update(null, null, null, "无预览");
            }
            Diag.Log("PRINT_PREVIEW visible={0}", _previewVisible);
            ScheduleRoundRegion();
        }

        private void StepPreviewPage(int delta)
        {
            int total = _count;
            if (IsMatrixActive())
            {
                string err;
                List<int> pages = GetSelectedPages(out err);
                if (pages != null && pages.Count > 0)
                    total = Math.Max(1, PrintService.MatrixSheetCount(pages.Count, _matrix));
            }
            if (total <= 0) return;
            _previewPage = ((_previewPage + delta) % total + total) % total;
            UpdatePreview(true);
        }

        private void Cancel()
        {
            Request = null;
            ReleasePreview();
            try { DialogResult = false; }
            catch { Close(); }
        }

        private void ReleasePreview()
        {
            _previewImage = null;
            _previewImageIndex = -1;
            ClearMatrixPreviewCache();
            try { _previewView.Update(null, null, null, "无预览"); } catch { }
        }

        private void TryPrint()
        {
            string printer = _printerBox.SelectedItem as string;
            if (string.IsNullOrEmpty(printer))
            {
                ShowError("没有可用的打印机，请先在 Windows 中添加打印机。");
                return;
            }
            string scaleErr;
            PrintPageSetup setup = BuildSetup(true, out scaleErr);
            if (scaleErr != null)
            {
                ShowError(scaleErr);
                _customScaleBox.Focus();
                _customScaleBox.SelectAll();
                return;
            }
            List<int> pages;
            if (_rangeCurrent.IsChecked == true)
            {
                pages = new List<int>();
                pages.Add(Math.Min(_count - 1, _currentIndex));
            }
            else if (_rangeAll.IsChecked == true)
            {
                pages = new List<int>();
                for (int i = 0; i < _count; i++) pages.Add(i);
            }
            else
            {
                string err;
                pages = ParseCustomPages(_customBox.Text, out err);
                if (pages == null)
                {
                    ShowError(err);
                    _customBox.Focus();
                    return;
                }
            }
            int copies;
            if (!int.TryParse((_copiesBox.Text ?? "").Trim(), out copies) || copies < 1 || copies > 99)
            {
                ShowError("份数请输入 1 – 99 的整数。");
                _copiesBox.Focus();
                _copiesBox.SelectAll();
                return;
            }

            PrintMatrix matrixToUse = new PrintMatrix();
            if (IsMatrixActive())
            {
                PrintPageMetrics mxMetrics = GetMetrics(setup);
                string mxErr;
                if (PrintService.ComputeMatrixLayout(mxMetrics, _matrix, out mxErr) == null)
                {
                    ShowError("矩阵设置无效：" + (mxErr ?? "请重新打开矩阵打印设置。"));
                    return;
                }
                matrixToUse = _matrix.Clone();
                matrixToUse.Enabled = true;
            }

            string output = null;
            if (PrintService.IsPdfPrinter(printer))
            {
                Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
                dlg.Title = "打印到 PDF 文件";
                dlg.Filter = "PDF 文件 (*.pdf)|*.pdf";
                dlg.DefaultExt = ".pdf";
                dlg.AddExtension = true;
                dlg.OverwritePrompt = true;
                dlg.FileName = _baseName + "_打印.pdf";
                try { if (!string.IsNullOrEmpty(_folder) && Directory.Exists(_folder)) dlg.InitialDirectory = _folder; } catch { }
                bool? ok = dlg.ShowDialog(this);
                if (ok != true) return;
                output = dlg.FileName;
            }

            PrintRequest req = new PrintRequest();
            req.Printer = printer;
            req.Pages = pages;
            req.Copies = copies;
            req.OutputPath = output;
            req.JobName = "PurePic - " + _baseName;
            req.Setup = setup;
            req.Matrix = matrixToUse;
            Request = req;
            Diag.Log("PRINT_REQUEST printer=\"{0}\" paper={1} code={2} {3:0.#}x{4:0.#}mm orientation={5} scale={6} custom={7:0.##} duplex={8} pages={9} copies={10} matrix={11} out=\"{12}\"",
                printer, setup.PaperName, setup.PaperCode, setup.PaperWidthMm, setup.PaperHeightMm,
                setup.Landscape ? "Landscape" : "Portrait", setup.ScaleMode, setup.CustomScalePercent, setup.Duplex,
                pages.Count, copies,
                matrixToUse.Enabled ? (matrixToUse.Rows + "x" + matrixToUse.Cols + " margin=" + matrixToUse.MarginMm.ToString("0.##", CultureInfo.InvariantCulture)
                    + " gap=" + matrixToUse.GapMm.ToString("0.##", CultureInfo.InvariantCulture)) : "off",
                output ?? "");
            ReleasePreview();
            try { DialogResult = true; }
            catch { Close(); }
        }

        private List<int> ParseCustomPages(string input, out string error)
        {
            error = null;
            string txt = (input ?? "").Replace("，", ",").Replace("；", ",").Replace(";", ",").Trim();
            if (txt.Length == 0)
            {
                error = "请输入要打印的页码，例如 1-3,5。";
                return null;
            }
            SortedSet<int> set = new SortedSet<int>();
            string[] parts = txt.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0) continue;
                int a, b;
                if (part.IndexOf('-') >= 0)
                {
                    string[] ab = part.Split(new char[] { '-' }, 2);
                    if (ab.Length != 2 || !int.TryParse(ab[0].Trim(), out a) || !int.TryParse(ab[1].Trim(), out b))
                    {
                        error = "页码格式不对：「" + part + "」\n请输入形如 1-3,5 的页码。";
                        return null;
                    }
                    if (a > b) { int t = a; a = b; b = t; }
                    if (b - a > 100000) b = a + 100000;
                    for (int p = a; p <= b; p++)
                    {
                        if (p >= 1 && p <= _count) set.Add(p - 1);
                    }
                }
                else
                {
                    if (!int.TryParse(part, out a))
                    {
                        error = "页码格式不对：「" + part + "」\n请输入形如 1-3,5 的页码。";
                        return null;
                    }
                    if (a >= 1 && a <= _count) set.Add(a - 1);
                }
            }
            if (set.Count == 0)
            {
                error = "没有符合条件的页码（文件夹内共 " + _count + " 张图片）。";
                return null;
            }
            return new List<int>(set);
        }
    }
}
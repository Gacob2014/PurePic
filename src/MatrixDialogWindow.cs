using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace PreviewLite
{
    // 矩阵打印设置弹窗：调整行/列/边距/间距并实时预览；确认后把矩阵参数交回打印对话框。
    public sealed class MatrixDialogWindow : Window
    {
        private readonly FrameworkElement _layout;
        private readonly PrintMatrix _initialMatrix;
        private readonly List<int> _pages;
        private readonly PrintPageSetup _setup;
        private readonly PrintPageMetrics _metrics;
        private readonly Func<int, PrintImage> _imageProvider;
        private readonly string _rangeInfo;
        private readonly string _paperInfo;
        private readonly DispatcherTimer _previewTimer;

        private Grid _header;
        private TextBox _rowsBox;
        private TextBox _colsBox;
        private TextBox _marginBox;
        private TextBox _gapBox;
        private TextBlock _rangeInfoText;
        private TextBlock _validationText;
        private Border _previewHost;
        private PrintPreviewView _previewView;
        private TextBlock _previewPageText;
        private TextBlock _previewInfoText;
        private Button _previewPrevBtn;
        private Button _previewNextBtn;
        private Button _applyBtn;
        private Button _disableBtn;
        private Button _cancelBtn;
        private Button _closeBtn;

        private IntPtr _hwnd = IntPtr.Zero;
        private int _sheetIndex;
        private bool _initializing = true;
        private bool _updatingPreview;

        public PrintMatrix Result;

        public MatrixDialogWindow(Window owner, PrintMatrix current, List<int> pages, string rangeInfo,
            string paperInfo, PrintPageSetup setup, PrintPageMetrics metrics, Func<int, PrintImage> imageProvider)
        {
            _initialMatrix = current != null ? current.Clone() : new PrintMatrix();
            _pages = pages ?? new List<int>();
            _rangeInfo = rangeInfo ?? "";
            _paperInfo = paperInfo ?? "";
            _setup = setup ?? new PrintPageSetup();
            _metrics = metrics;
            _imageProvider = imageProvider;

            Title = "矩阵打印设置 - PurePic";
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

            _header = Find<Grid>("Header");
            _rowsBox = Find<TextBox>("RowsBox");
            _colsBox = Find<TextBox>("ColsBox");
            _marginBox = Find<TextBox>("MarginBox");
            _gapBox = Find<TextBox>("GapBox");
            _rangeInfoText = Find<TextBlock>("RangeInfoText");
            _validationText = Find<TextBlock>("ValidationText");
            _previewHost = Find<Border>("PreviewHost");
            _previewPageText = Find<TextBlock>("PreviewPageText");
            _previewInfoText = Find<TextBlock>("PreviewInfoText");
            _previewPrevBtn = Find<Button>("PreviewPrevBtn");
            _previewNextBtn = Find<Button>("PreviewNextBtn");
            _applyBtn = Find<Button>("ApplyBtn");
            _disableBtn = Find<Button>("DisableBtn");
            _cancelBtn = Find<Button>("CancelBtn");
            _closeBtn = Find<Button>("CloseBtn");

            _previewView = new PrintPreviewView();
            _previewHost.Child = _previewView;

            int initRows = PrintService.ClampMatrixRows(_initialMatrix);
            int initCols = PrintService.ClampMatrixCols(_initialMatrix);
            _rowsBox.Text = initRows.ToString(CultureInfo.InvariantCulture);
            _colsBox.Text = initCols.ToString(CultureInfo.InvariantCulture);
            double mm = Math.Max(0.0, Math.Min(120.0, _initialMatrix.MarginMm));
            double gap = Math.Max(0.0, Math.Min(120.0, _initialMatrix.GapMm));
            _marginBox.Text = mm.ToString("0.##", CultureInfo.InvariantCulture);
            _gapBox.Text = gap.ToString("0.##", CultureInfo.InvariantCulture);
            _rangeInfoText.Text = _rangeInfo;

            _previewTimer = new DispatcherTimer();
            _previewTimer.Interval = TimeSpan.FromMilliseconds(170);
            _previewTimer.Tick += delegate { _previewTimer.Stop(); UpdatePreview(true); };

            SourceInitialized += delegate
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                Native.ApplyWindowChromeLook(_hwnd, true);
                UpdateRoundRegion();
                ScheduleRoundRegion();
            };
            SizeChanged += delegate { ScheduleRoundRegion(); };

            _rowsBox.TextChanged += delegate { if (!_initializing) OnTextChanged(); };
            _colsBox.TextChanged += delegate { if (!_initializing) OnTextChanged(); };
            _marginBox.TextChanged += delegate { if (!_initializing) OnTextChanged(); };
            _gapBox.TextChanged += delegate { if (!_initializing) OnTextChanged(); };
            _rowsBox.GotFocus += delegate { _rowsBox.SelectAll(); };
            _colsBox.GotFocus += delegate { _colsBox.SelectAll(); };
            _marginBox.GotFocus += delegate { _marginBox.SelectAll(); };
            _gapBox.GotFocus += delegate { _gapBox.SelectAll(); };

            Find<RepeatButton>("RowsUpBtn").Click += delegate { StepIntBox(_rowsBox, 1, 1, 12, 2); };
            Find<RepeatButton>("RowsDownBtn").Click += delegate { StepIntBox(_rowsBox, -1, 1, 12, 2); };
            Find<RepeatButton>("ColsUpBtn").Click += delegate { StepIntBox(_colsBox, 1, 1, 12, 2); };
            Find<RepeatButton>("ColsDownBtn").Click += delegate { StepIntBox(_colsBox, -1, 1, 12, 2); };
            Find<RepeatButton>("MarginUpBtn").Click += delegate { StepMmBox(_marginBox, 1); };
            Find<RepeatButton>("MarginDownBtn").Click += delegate { StepMmBox(_marginBox, -1); };
            Find<RepeatButton>("GapUpBtn").Click += delegate { StepMmBox(_gapBox, 1); };
            Find<RepeatButton>("GapDownBtn").Click += delegate { StepMmBox(_gapBox, -1); };

            WireWheelAdjust();
            _previewPrevBtn.Click += delegate { StepSheet(-1); };
            _previewNextBtn.Click += delegate { StepSheet(1); };
            _applyBtn.Click += delegate { Apply(); };
            _disableBtn.Click += delegate { DisableMatrix(); };
            _cancelBtn.Click += delegate { Cancel(); };
            _closeBtn.Click += delegate { Cancel(); };
            _header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Left) { try { DragMove(); } catch { } }
            };
            PreviewKeyDown += OnPreviewKeyDown;

            _initializing = false;
            UpdatePreview(true);
            Diag.Log("PRINT_MATRIX_DIALOG pages={0} rows={1} cols={2} margin={3:0.##} gap={4:0.##}",
                _pages.Count, initRows, initCols, mm, gap);
        }

        private static FrameworkElement LoadLayout()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream("PreviewLite.MatrixDialog.xaml"))
            {
                if (s == null) throw new InvalidOperationException("缺少矩阵打印设置资源");
                using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                {
                    return (FrameworkElement)XamlReader.Parse(r.ReadToEnd());
                }
            }
        }

        private T Find<T>(string name) where T : class
        {
            object o = _layout.FindName(name);
            T t = o as T;
            if (t == null) throw new InvalidOperationException("矩阵设置窗口缺少控件：" + name);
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

        private void ScheduleRoundRegion()
        {
            if (_hwnd == IntPtr.Zero) return;
            Dispatcher.BeginInvoke(new Action(UpdateRoundRegion), DispatcherPriority.ContextIdle);
        }

        private void WireWheelAdjust()
        {
            WireNumberWheel(_rowsBox, delegate(int dir) { StepIntBox(_rowsBox, dir, 1, 12, 2); });
            WireNumberWheel(_colsBox, delegate(int dir) { StepIntBox(_colsBox, dir, 1, 12, 2); });
            WireNumberWheel(_marginBox, delegate(int dir) { StepMmBox(_marginBox, dir); });
            WireNumberWheel(_gapBox, delegate(int dir) { StepMmBox(_gapBox, dir); });
        }

        // 把滚轮挂到整个数值框容器（含右侧上下箭头），统一约定：向上滚增大数值。
        private static void WireNumberWheel(TextBox box, Action<int> step)
        {
            if (box == null || step == null) return;
            MouseWheelEventHandler handler = delegate(object s, MouseWheelEventArgs e)
            {
                if (!box.IsEnabled) return;
                step(e.Delta > 0 ? 1 : -1);
                e.Handled = true;
            };
            UIElement host = box.Parent as UIElement;
            if (host != null) host.PreviewMouseWheel += handler;
            else box.PreviewMouseWheel += handler;
        }

        private static void StepIntBox(TextBox box, int dir, int min, int max, int fallback)
        {
            if (box == null || !box.IsEnabled) return;
            int v;
            string txt = (box.Text ?? "").Trim();
            if (!int.TryParse(txt, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) v = fallback;
            v = Math.Max(min, Math.Min(max, v));
            v = Math.Max(min, Math.Min(max, v + dir));
            string s = v.ToString(CultureInfo.InvariantCulture);
            if (box.Text != s)
            {
                box.Text = s;
                if (box.IsKeyboardFocused) box.CaretIndex = box.Text.Length;
            }
        }

        private static void StepMmBox(TextBox box, int dir)
        {
            if (box == null || !box.IsEnabled) return;
            string txt = (box.Text ?? "").Trim();
            if (txt.EndsWith("mm", StringComparison.OrdinalIgnoreCase)) txt = txt.Substring(0, txt.Length - 2).Trim();
            double v;
            if (!double.TryParse(txt, NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                && !double.TryParse(txt, NumberStyles.Float, CultureInfo.CurrentCulture, out v))
                v = 0;
            if (double.IsNaN(v) || double.IsInfinity(v)) v = 0;
            v = Math.Max(0, Math.Min(120, v));
            v = Math.Max(0, Math.Min(120, Math.Round(v + dir, 2)));
            string s = v.ToString("0.##", CultureInfo.InvariantCulture);
            if (box.Text != s)
            {
                box.Text = s;
                if (box.IsKeyboardFocused) box.CaretIndex = box.Text.Length;
            }
        }

        private static bool ParseMatrixCount(string text, string label, out int value, out string error)
        {
            value = 0;
            error = null;
            string t = (text ?? "").Trim();
            if (t.Length == 0)
            {
                error = label + "不能为空，请输入 1 – 12 的整数。";
                return false;
            }
            int v;
            if (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < 1 || v > 12)
            {
                error = label + "请输入 1 – 12 的整数。";
                return false;
            }
            value = v;
            return true;
        }

        private void OnTextChanged()
        {
            // 先即时校验文本格式，数字输入暂停 170ms 再重新合成预览，避免连续按键反复解码图片。
            PrintMatrix mat; string err;
            ReadMatrixInputs(out mat, out err);
            if (err != null) ShowValidation(err);
            _previewTimer.Stop();
            _previewTimer.Start();
        }

        private static double ParseMm(string text, string label, out string error)
        {
            error = null;
            string t = (text ?? "").Trim();
            if (t.EndsWith("mm", StringComparison.OrdinalIgnoreCase)) t = t.Substring(0, t.Length - 2).Trim();
            if (t.Length == 0)
            {
                error = label + "不能为空，请输入 0 – 120 的数字。";
                return 0;
            }
            double v;
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                && !double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out v))
            {
                error = label + "格式不对，请输入 0 – 120 的数字。";
                return 0;
            }
            if (double.IsNaN(v) || double.IsInfinity(v) || v < 0 || v > 120)
            {
                error = label + "请输入 0 – 120 mm 之间的数字。";
                return 0;
            }
            return v;
        }

        private bool ReadMatrixInputs(out PrintMatrix mat, out string error)
        {
            mat = new PrintMatrix();
            error = null;
            mat.Enabled = true;
            int rows, cols;
            if (!ParseMatrixCount(_rowsBox.Text, "行数", out rows, out error)) return false;
            if (!ParseMatrixCount(_colsBox.Text, "列数", out cols, out error)) return false;
            mat.Rows = rows;
            mat.Cols = cols;
            string err;
            double margin = ParseMm(_marginBox.Text, "边距", out err);
            if (err != null) { error = err; return false; }
            double gap = ParseMm(_gapBox.Text, "间距", out err);
            if (err != null) { error = err; return false; }
            mat.MarginMm = margin;
            mat.GapMm = gap;
            PrintMatrixLayout layout = PrintService.ComputeMatrixLayout(_metrics, mat, out err);
            if (layout == null)
            {
                error = err ?? "矩阵参数无效。";
                return false;
            }
            return true;
        }

        private void ShowValidation(string error)
        {
            if (string.IsNullOrEmpty(error))
            {
                _validationText.Visibility = Visibility.Collapsed;
                _validationText.Text = "";
                _applyBtn.IsEnabled = true;
                return;
            }
            _validationText.Text = error;
            _validationText.Visibility = Visibility.Visible;
            _applyBtn.IsEnabled = false;
        }

        private void UpdatePreview(bool reload)
        {
            if (_updatingPreview) return;
            _updatingPreview = true;
            try
            {
                PrintMatrix mat; string err;
                if (!ReadMatrixInputs(out mat, out err))
                {
                    ShowValidation(err);
                    _previewPageText.Text = "—";
                    _previewPrevBtn.IsEnabled = false;
                    _previewNextBtn.IsEnabled = false;
                    _previewInfoText.Foreground = Ui.BrDanger;
                    _previewInfoText.Text = err ?? "矩阵参数无效。";
                    _previewView.UpdateSheet(null, _setup, _metrics, null, "参数无效，无法预览");
                    return;
                }
                ShowValidation(null);
                PrintMatrixLayout layout = PrintService.ComputeMatrixLayout(_metrics, mat, out err);
                int cells = layout.Rows * layout.Cols;
                int sheets = PrintService.MatrixSheetCount(_pages.Count, mat);
                if (sheets <= 0) sheets = 1;
                _sheetIndex = ((_sheetIndex % sheets) + sheets) % sheets;

                _previewPageText.Text = "第 " + (_sheetIndex + 1) + " / " + sheets + " 张纸";
                _previewPrevBtn.IsEnabled = sheets > 1;
                _previewNextBtn.IsEnabled = sheets > 1;

                PrintService.MatrixSheetPreview res = null;
                try
                {
                    res = PrintService.RenderMatrixSheetPreview(_metrics, _setup, mat, _pages, _sheetIndex, _imageProvider, 1200);
                }
                catch (Exception ex)
                {
                    res = new PrintService.MatrixSheetPreview();
                    res.LayoutError = "预览失败：" + ex.Message;
                }
                if (res == null || res.Bitmap == null)
                {
                    string msg = res != null && !string.IsNullOrEmpty(res.LayoutError) ? res.LayoutError : "预览失败";
                    _previewView.UpdateSheet(null, _setup, _metrics, null, "无法预览");
                    _previewInfoText.Foreground = Ui.BrDanger;
                    _previewInfoText.Text = msg;
                    return;
                }
                _previewView.UpdateSheet(res.Bitmap, _setup, _metrics, mat, null);
                StringBuilder sb = new StringBuilder();
                sb.Append("本页 ").Append(res.FilledCells).Append(" / ").Append(cells).Append(" 格已排入图片");
                if (!string.IsNullOrEmpty(_paperInfo)) sb.Append(" · ").Append(_paperInfo);
                if (res.Errors.Count > 0)
                {
                    sb.Append("\n提示：").Append(res.Errors[0]);
                    if (res.Errors.Count > 1) sb.Append(" 等 ").Append(res.Errors.Count).Append(" 张读取失败");
                    _previewInfoText.Foreground = Ui.BrDanger;
                }
                else
                {
                    _previewInfoText.Foreground = Ui.BrText2;
                }
                _previewInfoText.Text = sb.ToString();
                Diag.Log("PRINT_MATRIX_PREVIEW sheet={0}/{1} grid={2}x{3} margin={4:0.##} gap={5:0.##} filled={6} cells={7} errs={8}",
                    _sheetIndex + 1, sheets, layout.Rows, layout.Cols, mat.MarginMm, mat.GapMm, res.FilledCells, cells, res.Errors.Count);
            }
            finally { _updatingPreview = false; }
        }

        private void StepSheet(int delta)
        {
            PrintMatrix mat; string err;
            if (!ReadMatrixInputs(out mat, out err)) return;
            int sheets = Math.Max(1, PrintService.MatrixSheetCount(_pages.Count, mat));
            _sheetIndex = ((_sheetIndex + delta) % sheets + sheets) % sheets;
            UpdatePreview(false);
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
                e.Handled = true;
                Apply();
            }
        }

        private void Apply()
        {
            PrintMatrix mat; string err;
            if (!ReadMatrixInputs(out mat, out err))
            {
                ShowValidation(err ?? "矩阵参数无效。");
                if (_rowsBox.IsKeyboardFocusWithin || _colsBox.IsKeyboardFocusWithin
                    || _marginBox.IsKeyboardFocusWithin || _gapBox.IsKeyboardFocusWithin) return;
                string e = err ?? "";
                if (e.StartsWith("行数", StringComparison.Ordinal)) { _rowsBox.Focus(); _rowsBox.SelectAll(); }
                else if (e.StartsWith("列数", StringComparison.Ordinal)) { _colsBox.Focus(); _colsBox.SelectAll(); }
                else if (e.IndexOf("边距", StringComparison.Ordinal) >= 0) { _marginBox.Focus(); _marginBox.SelectAll(); }
                else { _gapBox.Focus(); _gapBox.SelectAll(); }
                return;
            }
            Result = mat;
            Diag.Log("PRINT_MATRIX_APPLY rows={0} cols={1} margin={2:0.##} gap={3:0.##}", mat.Rows, mat.Cols, mat.MarginMm, mat.GapMm);
            try { DialogResult = true; }
            catch { Close(); }
        }

        private void DisableMatrix()
        {
            PrintMatrix mat = _initialMatrix != null ? _initialMatrix.Clone() : new PrintMatrix();
            mat.Enabled = false;
            Result = mat;
            Diag.Log("PRINT_MATRIX_DISABLE");
            try { DialogResult = true; }
            catch { Close(); }
        }

        private void Cancel()
        {
            Result = null;
            try { DialogResult = false; }
            catch { Close(); }
        }
    }
}
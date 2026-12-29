using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PreviewLite
{
    public sealed class PrintException : Exception
    {
        public PrintException(string message) : base(message) { }
    }

    public enum PrintScaleMode { Fit, ActualSize, Custom }
    public enum PrintDuplex { Simplex, LongEdge, ShortEdge }

    public sealed class PaperOption
    {
        public short Code;
        public string Name;
        public double WidthMm;
        public double HeightMm;

        public override string ToString()
        {
            return string.Format("{0}（{1:0.#} × {2:0.#} mm）", Name, WidthMm, HeightMm);
        }
    }

    public sealed class PrintPageSetup
    {
        public short PaperCode;                 // DEVMODE dmPaperSize；0 表示按宽高自定义
        public string PaperName = "A4";
        public double PaperWidthMm = 210.0;     // 纵向尺寸
        public double PaperHeightMm = 297.0;
        public bool Landscape;
        public PrintScaleMode ScaleMode = PrintScaleMode.Fit;
        public double CustomScalePercent = 100.0;
        public PrintDuplex Duplex = PrintDuplex.Simplex;
    }

    public sealed class PrintPageMetrics
    {
        public double PaperWidthMm;
        public double PaperHeightMm;
        public double PrintableLeftMm;
        public double PrintableTopMm;
        public double PrintableWidthMm;
        public double PrintableHeightMm;
    }

    public sealed class PrintPlacement
    {
        public double XMm;
        public double YMm;
        public double WMm;
        public double HMm;
    }

    public sealed class PrintMatrix
    {
        public bool Enabled;
        public int Rows = 2;                    // 每张纸行数 1–12
        public int Cols = 2;                    // 每张纸列数 1–12
        public double MarginMm = 6.0;           // 纸张四周留白（mm）
        public double GapMm = 4.0;              // 单元格间距（mm）

        public PrintMatrix Clone()
        {
            PrintMatrix m = new PrintMatrix();
            m.Enabled = Enabled; m.Rows = Rows; m.Cols = Cols; m.MarginMm = MarginMm; m.GapMm = GapMm;
            return m;
        }
    }

    public sealed class PrintMatrixLayout
    {
        public int Rows;
        public int Cols;
        public double AreaLeftMm;
        public double AreaTopMm;
        public double AreaWidthMm;
        public double AreaHeightMm;
        public double CellWidthMm;
        public double CellHeightMm;
        public double GapMm;

        public PrintPlacement CellRect(int row, int col)
        {
            PrintPlacement p = new PrintPlacement();
            p.XMm = AreaLeftMm + col * (CellWidthMm + GapMm);
            p.YMm = AreaTopMm + row * (CellHeightMm + GapMm);
            p.WMm = CellWidthMm;
            p.HMm = CellHeightMm;
            return p;
        }
    }

    public sealed class PrintRequest
    {
        public string Printer;
        public List<int> Pages = new List<int>(); // 0 起，同文件夹自然排序的图片序号
        public int Copies = 1;
        public string OutputPath;                  // 仅“打印到 PDF”等虚拟打印机使用
        public string JobName = "PurePic";
        public PrintPageSetup Setup = new PrintPageSetup();
        public PrintMatrix Matrix = new PrintMatrix();
    }

    public sealed class PrintImage
    {
        public BitmapSource Bitmap;
        public int RotationCW;
        public double DpiX;                        // 原始图片 DPI（用于“实际大小”/自定义缩放）
        public double DpiY;
        public int SourceWidth;                    // 原始显示像素宽（未含当前旋转；0 表示取位图尺寸）
        public int SourceHeight;
    }

    public static class PrintService
    {
        private const int HORZRES = 8;
        private const int VERTRES = 10;
        private const int LOGPIXELSX = 88;
        private const int LOGPIXELSY = 90;
        private const int PHYSICALWIDTH = 110;
        private const int PHYSICALHEIGHT = 111;
        private const int PHYSX = 112;
        private const int PHYSY = 113;
        private const int STRETCH_HALFTONE = 4;
        private const int PRINT_MAX_SIDE = 5000;

        private const int DM_ORIENTATION = 0x0001;
        private const int DM_PAPERSIZE = 0x0002;
        private const int DM_PAPERLENGTH = 0x0004;
        private const int DM_PAPERWIDTH = 0x0008;
        private const int DM_DUPLEX = 0x1000;

        // DEVMODE 固定字段偏移（按 ANSI/Unicode 结构对齐：Unicode dmDeviceName 32 字符 = 64 字节）
        private const int DM_OFF_FIELDS = 72;
        private const int DM_OFF_ORIENTATION = 76;
        private const int DM_OFF_PAPERSIZE = 78;
        private const int DM_OFF_PAPERLENGTH = 80;
        private const int DM_OFF_PAPERWIDTH = 82;
        private const int DM_OFF_DUPLEX = 94;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DOCINFOW
        {
            public int cbSize;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszDocName;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszOutput;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszDatatype;
            public int fwType;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PRINTER_INFO_4
        {
            public IntPtr pPrinterName;
            public IntPtr pServerName;
            public int Attributes;
        }

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "EnumPrintersW")]
        private static extern bool EnumPrinters(int flags, string name, int level, IntPtr pPrinterEnum, int cbBuf, out int pcbNeeded, out int pcReturned);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetDefaultPrinterW")]
        private static extern bool GetDefaultPrinter(StringBuilder pszBuffer, ref int pcchBuffer);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateDCW")]
        private static extern IntPtr CreateDC(string driver, string device, string output, IntPtr initData);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "StartDocW")]
        private static extern int StartDoc(IntPtr hdc, ref DOCINFOW di);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern int StartPage(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern int EndPage(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern int EndDoc(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern int AbortDoc(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern int GetDeviceCaps(IntPtr hdc, int index);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern int SetStretchBltMode(IntPtr hdc, int mode);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern int StretchDIBits(IntPtr hdc, int xDest, int yDest, int wDest, int hDest,
            int xSrc, int ySrc, int wSrc, int hSrc, byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint iUsage, uint rop);

        public static List<string> ListPrinters(out string defaultPrinter)
        {
            List<string> names = new List<string>();
            defaultPrinter = "";
            IntPtr buffer = IntPtr.Zero;
            try
            {
                int needed = 0, returned = 0;
                const int flags = 2 | 4; // PRINTER_ENUM_LOCAL | PRINTER_ENUM_CONNECTIONS
                EnumPrinters(flags, null, 4, IntPtr.Zero, 0, out needed, out returned);
                if (needed > 0)
                {
                    buffer = Marshal.AllocHGlobal(needed);
                    if (EnumPrinters(flags, null, 4, buffer, needed, out needed, out returned))
                    {
                        int size = Marshal.SizeOf(typeof(PRINTER_INFO_4));
                        for (int i = 0; i < returned; i++)
                        {
                            IntPtr item = new IntPtr(buffer.ToInt64() + i * size);
                            PRINTER_INFO_4 pi = (PRINTER_INFO_4)Marshal.PtrToStructure(item, typeof(PRINTER_INFO_4));
                            string n = pi.pPrinterName != IntPtr.Zero ? Marshal.PtrToStringUni(pi.pPrinterName) : null;
                            if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
                        }
                    }
                }
                int len = 512;
                StringBuilder sb = new StringBuilder(len);
                if (GetDefaultPrinter(sb, ref len)) defaultPrinter = sb.ToString();
            }
            catch { }
            finally
            {
                if (buffer != IntPtr.Zero) { try { Marshal.FreeHGlobal(buffer); } catch { } }
            }
            return names;
        }

        // 用 Windows 自带的 printui 入口打开“打印机属性”页（与资源管理器/设置使用同一系统界面）。
        // PrinterProperties API 需要管理员级 PRINTER_ALL_ACCESS，普通账户会失败，因此走系统 Shell 入口。
        public static bool ShowPrinterProperties(Window owner, string printer)
        {
            if (string.IsNullOrEmpty(printer)) return false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "rundll32.exe";
                psi.Arguments = "printui.dll,PrintUIEntry /p /n \"" + printer.Replace("\"", "") + "\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        public static List<PaperOption> GetPaperOptions(string printer)
        {
            List<PaperOption> list = new List<PaperOption>();
            try
            {
                if (!string.IsNullOrEmpty(printer))
                {
                    PrinterSettings ps = new PrinterSettings();
                    ps.PrinterName = printer;
                    if (ps.IsValid)
                    {
                        HashSet<string> seen = new HashSet<string>();
                        foreach (PaperSize p in ps.PaperSizes)
                        {
                            if (p == null) continue;
                            // 只列标准纸张：驱动私有自定义规格无法通过 DEVMODE 可靠重放，避免用户选中后实际仍按默认纸打印。
                            if (p.Kind == PaperKind.Custom) continue;
                            double w = p.Width * 0.254;
                            double h = p.Height * 0.254;
                            if (w <= 1 || h <= 1) continue;
                            string nm = (p.PaperName ?? "").Trim();
                            if (nm.Length == 0) nm = string.Format("{0:0.#} × {1:0.#} mm", w, h);
                            string key = nm + "|" + Math.Round(w, 1).ToString("0.0") + "|" + Math.Round(h, 1).ToString("0.0");
                            if (!seen.Add(key)) continue;
                            PaperOption po = new PaperOption();
                            po.Code = p.Kind == PaperKind.Custom ? (short)0 : (short)(int)p.Kind;
                            po.Name = nm;
                            po.WidthMm = w;
                            po.HeightMm = h;
                            list.Add(po);
                        }
                    }
                }
            }
            catch { }
            if (list.Count == 0) list = GetFallbackPaperOptions();
            return list;
        }

        public static List<PaperOption> GetFallbackPaperOptions()
        {
            List<PaperOption> list = new List<PaperOption>();
            list.Add(MakePaper(9, "A4", 210.0, 297.0));
            list.Add(MakePaper(8, "A3", 297.0, 420.0));
            list.Add(MakePaper(11, "A5", 148.0, 210.0));
            list.Add(MakePaper(1, "Letter", 215.9, 279.4));
            list.Add(MakePaper(5, "Legal", 215.9, 355.6));
            list.Add(MakePaper(13, "B5 (JIS)", 182.0, 257.0));
            list.Add(MakePaper(0, "16 开", 184.0, 260.0));
            return list;
        }

        private static PaperOption MakePaper(short code, string name, double w, double h)
        {
            PaperOption p = new PaperOption();
            p.Code = code; p.Name = name; p.WidthMm = w; p.HeightMm = h;
            return p;
        }

        private static void PatchDevMode(IntPtr p, PrintPageSetup setup)
        {
            PrintPageSetup s = setup ?? new PrintPageSetup();
            int fields = Marshal.ReadInt32(p, DM_OFF_FIELDS);
            fields |= DM_ORIENTATION;
            Marshal.WriteInt16(p, DM_OFF_ORIENTATION, (short)(s.Landscape ? 2 : 1));
            if (s.PaperCode > 0)
            {
                fields |= DM_PAPERSIZE;
                fields &= ~(DM_PAPERLENGTH | DM_PAPERWIDTH);
                Marshal.WriteInt16(p, DM_OFF_PAPERSIZE, s.PaperCode);
            }
            else
            {
                fields &= ~DM_PAPERSIZE;
                fields |= DM_PAPERLENGTH | DM_PAPERWIDTH;
                Marshal.WriteInt16(p, DM_OFF_PAPERSIZE, 0);
                Marshal.WriteInt16(p, DM_OFF_PAPERLENGTH, (short)Math.Max(1, Math.Min(32767, Math.Round(s.PaperHeightMm * 10.0))));
                Marshal.WriteInt16(p, DM_OFF_PAPERWIDTH, (short)Math.Max(1, Math.Min(32767, Math.Round(s.PaperWidthMm * 10.0))));
            }
            fields |= DM_DUPLEX;
            Marshal.WriteInt16(p, DM_OFF_DUPLEX, (short)(s.Duplex == PrintDuplex.LongEdge ? 2 : (s.Duplex == PrintDuplex.ShortEdge ? 3 : 1)));
            Marshal.WriteInt32(p, DM_OFF_FIELDS, fields);
        }

        // 通过 .NET PrinterSettings.GetHdevmode 取得含驱动私有数据的 HGLOBAL(DEVMODE)，
        // 锁定后修改纸张/方向/双面字段并交给 CreateDCW；必须等 DC 用完后再解锁释放。
        private static IntPtr CreateConfiguredDC(string printer, PrintPageSetup setup, out IntPtr devModeHandle)
        {
            devModeHandle = IntPtr.Zero;
            IntPtr hDevMode = IntPtr.Zero;
            IntPtr pDevMode = IntPtr.Zero;
            try
            {
                PrinterSettings ps = new PrinterSettings();
                ps.PrinterName = printer;
                if (!ps.IsValid) return IntPtr.Zero;
                PageSettings pg = new PageSettings(ps);
                hDevMode = ps.GetHdevmode(pg);
                if (hDevMode == IntPtr.Zero) return IntPtr.Zero;
                pDevMode = GlobalLock(hDevMode);
                if (pDevMode == IntPtr.Zero)
                {
                    GlobalFree(hDevMode);
                    return IntPtr.Zero;
                }
                PatchDevMode(pDevMode, setup);
                devModeHandle = hDevMode;
                IntPtr hdc = CreateDC("WINSPOOL", printer, null, pDevMode);
                int err = Marshal.GetLastWin32Error();
                Diag.Log("DEVMODE locked={0} hdc={1} err={2}", pDevMode, hdc, err);
                if (hdc == IntPtr.Zero)
                {
                    GlobalUnlock(hDevMode);
                    GlobalFree(hDevMode);
                    devModeHandle = IntPtr.Zero;
                }
                return hdc;
            }
            catch
            {
                if (hDevMode != IntPtr.Zero)
                {
                    if (pDevMode != IntPtr.Zero) { try { GlobalUnlock(hDevMode); } catch { } }
                    try { GlobalFree(hDevMode); } catch { }
                }
                devModeHandle = IntPtr.Zero;
                return IntPtr.Zero;
            }
        }

        private static void ReleaseDc(IntPtr hdc, IntPtr devModeHandle)
        {
            if (hdc != IntPtr.Zero) { try { DeleteDC(hdc); } catch { } }
            if (devModeHandle != IntPtr.Zero)
            {
                try { GlobalUnlock(devModeHandle); } catch { }
                try { GlobalFree(devModeHandle); } catch { }
            }
        }

        private static PrintPageMetrics ReadMetrics(IntPtr hdc, PrintPageSetup setup, out double dpiX, out double dpiY, out int offx, out int offy, out int horz, out int vert)
        {
            PrintPageSetup s = setup ?? new PrintPageSetup();
            dpiX = Math.Max(1, GetDeviceCaps(hdc, LOGPIXELSX));
            dpiY = Math.Max(1, GetDeviceCaps(hdc, LOGPIXELSY));
            offx = Math.Max(0, GetDeviceCaps(hdc, PHYSX));
            offy = Math.Max(0, GetDeviceCaps(hdc, PHYSY));
            horz = GetDeviceCaps(hdc, HORZRES);
            vert = GetDeviceCaps(hdc, VERTRES);
            int physW = GetDeviceCaps(hdc, PHYSICALWIDTH);
            int physH = GetDeviceCaps(hdc, PHYSICALHEIGHT);

            PrintPageMetrics m = new PrintPageMetrics();
            double fallbackW = s.Landscape ? s.PaperHeightMm : s.PaperWidthMm;
            double fallbackH = s.Landscape ? s.PaperWidthMm : s.PaperHeightMm;
            if (fallbackW <= 1) fallbackW = 210.0;
            if (fallbackH <= 1) fallbackH = 297.0;
            m.PaperWidthMm = physW > 0 ? physW * 25.4 / dpiX : fallbackW;
            m.PaperHeightMm = physH > 0 ? physH * 25.4 / dpiY : fallbackH;
            if (horz > 0 && vert > 0)
            {
                m.PrintableLeftMm = offx * 25.4 / dpiX;
                m.PrintableTopMm = offy * 25.4 / dpiY;
                m.PrintableWidthMm = horz * 25.4 / dpiX;
                m.PrintableHeightMm = vert * 25.4 / dpiY;
            }
            else
            {
                double ml = Math.Min(8.0, Math.Min(m.PaperWidthMm * 0.08, 8.0));
                double mt = Math.Min(8.0, Math.Min(m.PaperHeightMm * 0.08, 8.0));
                if (m.PaperWidthMm > 40) ml = Math.Max(0, Math.Min(ml, (m.PaperWidthMm - 20) / 2.0));
                if (m.PaperHeightMm > 40) mt = Math.Max(0, Math.Min(mt, (m.PaperHeightMm - 20) / 2.0));
                m.PrintableLeftMm = ml;
                m.PrintableTopMm = mt;
                m.PrintableWidthMm = Math.Max(10, m.PaperWidthMm - 2 * ml);
                m.PrintableHeightMm = Math.Max(10, m.PaperHeightMm - 2 * mt);
            }
            return m;
        }

        private static PrintPageMetrics FallbackMetrics(PrintPageSetup setup)
        {
            PrintPageSetup s = setup ?? new PrintPageSetup();
            double w = s.Landscape ? s.PaperHeightMm : s.PaperWidthMm;
            double h = s.Landscape ? s.PaperWidthMm : s.PaperHeightMm;
            if (w <= 1) w = 210.0;
            if (h <= 1) h = 297.0;
            PrintPageMetrics m = new PrintPageMetrics();
            m.PaperWidthMm = w; m.PaperHeightMm = h;
            double ml = Math.Min(6.0, w * 0.06), mt = Math.Min(6.0, h * 0.06);
            m.PrintableLeftMm = ml; m.PrintableTopMm = mt;
            m.PrintableWidthMm = Math.Max(10, w - 2 * ml);
            m.PrintableHeightMm = Math.Max(10, h - 2 * mt);
            return m;
        }

        // 读取实际打印 DC 的纸张/可打印区域（毫米）；失败时按纸张规格估算。
        public static PrintPageMetrics GetPageMetrics(string printer, PrintPageSetup setup)
        {
            if (string.IsNullOrEmpty(printer)) return FallbackMetrics(setup);
            IntPtr devBuf = IntPtr.Zero;
            IntPtr hdc = IntPtr.Zero;
            try
            {
                hdc = CreateConfiguredDC(printer, setup, out devBuf);
                Diag.Log("METRICS CreateDC hdc={0} devBuf={1}", hdc, devBuf);
                if (hdc == IntPtr.Zero) return FallbackMetrics(setup);
                double dx, dy; int ox, oy, hz, vt;
                return ReadMetrics(hdc, setup, out dx, out dy, out ox, out oy, out hz, out vt);
            }
            catch { return FallbackMetrics(setup); }
            finally { ReleaseDc(hdc, devBuf); }
        }

        // 计算图片在纸张（毫米坐标，原点为纸张左上角）上的放置位置；同 PrintPages 与预览共用，保证预览=打印。
        public static PrintPlacement ComputePlacement(PrintPageMetrics m, PrintPageSetup setup, PrintImage img, int orientedPw, int orientedPh)
        {
            PrintPageSetup s = setup ?? new PrintPageSetup();
            double pw = Math.Max(1.0, m.PrintableWidthMm), ph = Math.Max(1.0, m.PrintableHeightMm);
            double wmm = 1, hmm = 1;
            if (s.ScaleMode == PrintScaleMode.Fit)
            {
                double sc = Math.Min(pw / Math.Max(1, orientedPw), ph / Math.Max(1, orientedPh));
                wmm = Math.Max(0.1, orientedPw * sc);
                hmm = Math.Max(0.1, orientedPh * sc);
            }
            else
            {
                int rot = img != null ? (((img.RotationCW % 360) + 360) % 360) : 0;
                bool swap = rot == 90 || rot == 270;
                int sw = img != null && img.SourceWidth > 0 ? img.SourceWidth : orientedPw;
                int sh = img != null && img.SourceHeight > 0 ? img.SourceHeight : orientedPh;
                double dx = img != null && img.DpiX > 0.5 ? img.DpiX : 96.0;
                double dy = img != null && img.DpiY > 0.5 ? img.DpiY : 96.0;
                double ow = swap ? sh : sw;
                double oh = swap ? sw : sh;
                double dpiW = swap ? dy : dx;
                double dpiH = swap ? dx : dy;
                double factor = s.ScaleMode == PrintScaleMode.Custom ? Math.Max(1.0, Math.Min(2000.0, s.CustomScalePercent)) / 100.0 : 1.0;
                wmm = ow / dpiW * 25.4 * factor;
                hmm = oh / dpiH * 25.4 * factor;
                if (wmm < 0.1) wmm = 0.1;
                if (hmm < 0.1) hmm = 0.1;
            }
            PrintPlacement p = new PrintPlacement();
            p.WMm = wmm; p.HMm = hmm;
            p.XMm = m.PrintableLeftMm + (pw - wmm) / 2.0;
            p.YMm = m.PrintableTopMm + (ph - hmm) / 2.0;
            return p;
        }

        // ============================================================ 矩阵打印布局
        public static int ClampMatrixRows(PrintMatrix mx) { return mx == null ? 2 : Math.Max(1, Math.Min(12, mx.Rows)); }
        public static int ClampMatrixCols(PrintMatrix mx) { return mx == null ? 2 : Math.Max(1, Math.Min(12, mx.Cols)); }
        public static int MatrixCells(PrintMatrix mx) { return ClampMatrixRows(mx) * ClampMatrixCols(mx); }

        public static int MatrixSheetCount(int itemCount, PrintMatrix mx)
        {
            if (itemCount <= 0) return 0;
            int cells = MatrixCells(mx);
            return (itemCount + cells - 1) / cells;
        }

        // 计算矩阵可用区域与单元格尺寸（毫米）。边距从纸张四周留白；同时不侵入打印机硬件不可打印边。
        public static PrintMatrixLayout ComputeMatrixLayout(PrintPageMetrics m, PrintMatrix mx, out string error)
        {
            error = null;
            if (m == null) { error = "缺少页面尺寸信息。"; return null; }
            PrintMatrix mat = mx ?? new PrintMatrix();
            int rows = ClampMatrixRows(mat);
            int cols = ClampMatrixCols(mat);
            double margin = mat.MarginMm;
            double gap = mat.GapMm;
            if (double.IsNaN(margin) || double.IsInfinity(margin) || margin < 0 || margin > 120)
            {
                error = "边距请输入 0 – 120 mm 之间的数字。";
                return null;
            }
            if (double.IsNaN(gap) || double.IsInfinity(gap) || gap < 0 || gap > 120)
            {
                error = "间距请输入 0 – 120 mm 之间的数字。";
                return null;
            }
            double pL = m.PrintableLeftMm, pT = m.PrintableTopMm;
            double pR = pL + Math.Max(1, m.PrintableWidthMm), pB = pT + Math.Max(1, m.PrintableHeightMm);
            double left = Math.Max(pL, margin);
            double top = Math.Max(pT, margin);
            double right = Math.Min(pR, m.PaperWidthMm - margin);
            double bottom = Math.Min(pB, m.PaperHeightMm - margin);
            double aw = right - left, ah = bottom - top;
            if (aw < 8 || ah < 8)
            {
                error = "边距过大，纸张剩余空间不足。";
                return null;
            }
            double cw = (aw - gap * (cols - 1)) / cols;
            double ch = (ah - gap * (rows - 1)) / rows;
            if (cw < 4 || ch < 4)
            {
                error = "行数、列数或间距过大，单元格空间不足。";
                return null;
            }
            PrintMatrixLayout l = new PrintMatrixLayout();
            l.Rows = rows; l.Cols = cols;
            l.AreaLeftMm = left; l.AreaTopMm = top;
            l.AreaWidthMm = aw; l.AreaHeightMm = ah;
            l.CellWidthMm = cw; l.CellHeightMm = ch;
            l.GapMm = gap;
            return l;
        }

        // 矩阵模式每张图片在对应单元格内等比居中、自动适应单元格大小（忽略页面缩放模式）。
        public static PrintPlacement ComputeMatrixPlacement(PrintMatrixLayout layout, int row, int col, int orientedPw, int orientedPh)
        {
            PrintPlacement cell = layout != null ? layout.CellRect(row, col) : new PrintPlacement();
            double pw = Math.Max(1, orientedPw), ph = Math.Max(1, orientedPh);
            double sc = Math.Min(cell.WMm / pw, cell.HMm / ph);
            double w = Math.Max(0.1, pw * sc), h = Math.Max(0.1, ph * sc);
            PrintPlacement p = new PrintPlacement();
            p.WMm = w; p.HMm = h;
            p.XMm = cell.XMm + (cell.WMm - w) / 2.0;
            p.YMm = cell.YMm + (cell.HMm - h) / 2.0;
            return p;
        }

        public static PrintPlacement ComputeMatrixPlacement(PrintPageMetrics metrics, PrintMatrix matrix, int row, int col, int orientedPw, int orientedPh)
        {
            string err;
            PrintMatrixLayout l = ComputeMatrixLayout(metrics, matrix, out err);
            if (l == null) return new PrintPlacement();
            return ComputeMatrixPlacement(l, row, col, orientedPw, orientedPh);
        }

        public sealed class MatrixSheetPreview
        {
            public BitmapSource Bitmap;
            public int FilledCells;
            public int TotalCells;
            public string LayoutError;
            public List<string> Errors = new List<string>();
        }

        // 将一张矩阵纸预览渲染成位图（白底，按毫米坐标逐张绘制，内存只保留这一张合成图）；打印预览与矩阵设置窗口共用。
        public static MatrixSheetPreview RenderMatrixSheetPreview(PrintPageMetrics metrics, PrintPageSetup setup, PrintMatrix matrix,
            IList<int> pageList, int sheetIndex, Func<int, PrintImage> getImage, int maxSidePx)
        {
            MatrixSheetPreview result = new MatrixSheetPreview();
            string err;
            PrintMatrixLayout layout = ComputeMatrixLayout(metrics, matrix, out err);
            PrintMatrix mat = matrix ?? new PrintMatrix();
            result.TotalCells = MatrixCells(mat);
            if (layout == null || metrics == null || metrics.PaperWidthMm <= 1 || metrics.PaperHeightMm <= 1)
            {
                result.LayoutError = err ?? "页面尺寸无效。";
                return result;
            }
            if (pageList == null || pageList.Count == 0)
            {
                result.LayoutError = "没有可预览的图片。";
                return result;
            }
            if (getImage == null)
            {
                result.LayoutError = "当前环境不支持打印预览。";
                return result;
            }
            int maxPx = Math.Max(480, Math.Min(1800, maxSidePx));
            double pxPerMm = maxPx / Math.Max(metrics.PaperWidthMm, metrics.PaperHeightMm);
            int pw = Math.Max(1, (int)Math.Ceiling(metrics.PaperWidthMm * pxPerMm));
            int ph = Math.Max(1, (int)Math.Ceiling(metrics.PaperHeightMm * pxPerMm));
            double kx = pw / metrics.PaperWidthMm;
            double ky = ph / metrics.PaperHeightMm;

            int cells = layout.Rows * layout.Cols;
            int start = Math.Max(0, sheetIndex) * cells;
            DrawingVisual dv = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(0, 0, pw, ph));
                for (int j = 0; j < cells; j++)
                {
                    int pos = start + j;
                    if (pos >= pageList.Count) break;
                    int imageIndex = pageList[pos];
                    int row = j / layout.Cols, col = j % layout.Cols;
                    PrintImage pi = null;
                    try { pi = getImage(imageIndex); }
                    catch (Exception ex)
                    {
                        result.Errors.Add("第 " + (imageIndex + 1) + " 张读取失败：" + ex.Message);
                        continue;
                    }
                    if (pi == null || pi.Bitmap == null)
                    {
                        result.Errors.Add("第 " + (imageIndex + 1) + " 张没有可显示的内容");
                        continue;
                    }
                    BitmapSource bmp = pi.Bitmap;
                    int rot = ((pi.RotationCW % 360) + 360) % 360;
                    bool swap = rot == 90 || rot == 270;
                    int ow = swap ? bmp.PixelHeight : bmp.PixelWidth;
                    int oh = swap ? bmp.PixelWidth : bmp.PixelHeight;
                    PrintPlacement pl = ComputeMatrixPlacement(layout, row, col, ow, oh);
                    Rect ir = new Rect(pl.XMm * kx, pl.YMm * ky, Math.Max(0.5, pl.WMm * kx), Math.Max(0.5, pl.HMm * ky));
                    if (rot == 0)
                    {
                        dc.DrawImage(bmp, ir);
                    }
                    else
                    {
                        Point c = new Point(ir.X + ir.Width / 2.0, ir.Y + ir.Height / 2.0);
                        dc.PushTransform(new TranslateTransform(c.X, c.Y));
                        dc.PushTransform(new RotateTransform(rot));
                        double uw = swap ? ir.Height : ir.Width;
                        double uh = swap ? ir.Width : ir.Height;
                        dc.DrawImage(bmp, new Rect(-uw / 2.0, -uh / 2.0, uw, uh));
                        dc.Pop();
                        dc.Pop();
                    }
                    result.FilledCells++;
                }
            }
            RenderTargetBitmap rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            if (rtb.CanFreeze) rtb.Freeze();
            result.Bitmap = rtb;
            return result;
        }

        // 把图片栅格化为适合打印的 32 位 BGRA（白底、包含当前旋转），长边限制在 5000 像素内以控制内存。
        public static void PreparePixels(BitmapSource src, int rotationCW, out byte[] pixels, out int width, out int height)
        {
            if (src == null) throw new PrintException("图片没有内容");
            int rot = ((rotationCW % 360) + 360) % 360;
            rot = (int)(Math.Round(rot / 90.0) * 90) % 360;
            int sw = src.PixelWidth, sh = src.PixelHeight;
            bool swap = rot == 90 || rot == 270;
            int outW = swap ? sh : sw;
            int outH = swap ? sw : sh;
            if (outW <= 0 || outH <= 0) throw new PrintException("图片尺寸无效");
            double scale = Math.Min(1.0, (double)PRINT_MAX_SIDE / Math.Max(outW, outH));
            int dw = Math.Max(1, (int)Math.Round(outW * scale));
            int dh = Math.Max(1, (int)Math.Round(outH * scale));

            DrawingVisual dv = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(0, 0, dw, dh));
                if (rot == 0)
                {
                    dc.DrawImage(src, new Rect(0, 0, dw, dh));
                }
                else
                {
                    dc.PushTransform(new TranslateTransform(dw / 2.0, dh / 2.0));
                    dc.PushTransform(new RotateTransform(rot));
                    double uw = swap ? dh : dw;
                    double uh = swap ? dw : dh;
                    dc.DrawImage(src, new Rect(-uw / 2.0, -uh / 2.0, uw, uh));
                    dc.Pop();
                    dc.Pop();
                }
            }
            RenderTargetBitmap rtb = new RenderTargetBitmap(dw, dh, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            FormatConvertedBitmap conv = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
            if (conv.CanFreeze) conv.Freeze();
            byte[] buf = new byte[dw * dh * 4];
            conv.CopyPixels(buf, dw * 4, 0);
            pixels = buf;
            width = dw;
            height = dh;
        }

        private static int DrawPixels(IntPtr hdc, byte[] bits, int bw, int bh, PrintPlacement pl, double dpiX, double dpiY,
            out int dx, out int dy, out int dw, out int dh)
        {
            dw = Math.Max(1, (int)Math.Round(pl.WMm * dpiX / 25.4));
            dh = Math.Max(1, (int)Math.Round(pl.HMm * dpiY / 25.4));
            dx = (int)Math.Round(pl.XMm * dpiX / 25.4);
            dy = (int)Math.Round(pl.YMm * dpiY / 25.4);
            BITMAPINFOHEADER bmi = new BITMAPINFOHEADER();
            bmi.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.biWidth = bw;
            bmi.biHeight = -bh;
            bmi.biPlanes = 1;
            bmi.biBitCount = 32;
            bmi.biCompression = 0;
            bmi.biSizeImage = bits.Length;
            return StretchDIBits(hdc, dx, dy, dw, dh, 0, 0, bw, bh, bits, ref bmi, 0, 0x00CC0020);
        }

        public static void PrintPages(PrintRequest req, Func<int, PrintImage> getImage, Action<int, int> progress)
        {
            if (req == null) throw new PrintException("打印请求无效");
            if (string.IsNullOrEmpty(req.Printer)) throw new PrintException("没有选择打印机");
            if (req.Pages == null || req.Pages.Count == 0) throw new PrintException("没有可打印的图片");
            int copies = Math.Max(1, Math.Min(99, req.Copies));
            int perCopy = req.Pages.Count;
            PrintPageSetup setup = req.Setup ?? new PrintPageSetup();
            PrintMatrix matrix = req.Matrix;
            bool matrixMode = matrix != null && matrix.Enabled;

            IntPtr devBuf = IntPtr.Zero;
            IntPtr hdc = CreateConfiguredDC(req.Printer, setup, out devBuf);
            if (hdc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                throw new PrintException("无法打开打印机「" + req.Printer + "」：" + Win32ErrorText(err));
            }
            bool docStarted = false;
            try
            {
                double dpiX, dpiY; int offx, offy, pw, ph;
                PrintPageMetrics metrics = ReadMetrics(hdc, setup, out dpiX, out dpiY, out offx, out offy, out pw, out ph);
                if (pw <= 0 || ph <= 0) throw new PrintException("读不到打印机的纸张尺寸");
                PrintMatrixLayout ml = null;
                if (matrixMode)
                {
                    string mxErr;
                    ml = ComputeMatrixLayout(metrics, matrix, out mxErr);
                    if (ml == null) throw new PrintException(mxErr ?? "矩阵参数无效");
                }
                int cells = matrixMode ? ml.Rows * ml.Cols : 1;
                int sheetsPerCopy = matrixMode ? (int)Math.Ceiling((double)perCopy / cells) : perCopy;
                int total = sheetsPerCopy * copies;
                Diag.Log("PRINT_METRICS printer=\"{0}\" paper={1:0.0}x{2:0.0}mm printable={3:0.0}x{4:0.0}mm dpi={5:0}x{6:0} scale={7} custom={8:0.##} orientation={9} duplex={10} matrix={11}",
                    req.Printer, metrics.PaperWidthMm, metrics.PaperHeightMm, metrics.PrintableWidthMm, metrics.PrintableHeightMm,
                    dpiX, dpiY, setup.ScaleMode, setup.CustomScalePercent, setup.Landscape ? "Landscape" : "Portrait", setup.Duplex,
                    matrixMode ? (ml.Rows + "x" + ml.Cols + " margin=" + matrix.MarginMm.ToString("0.##") + " gap=" + matrix.GapMm.ToString("0.##")) : "off");

                DOCINFOW di = new DOCINFOW();
                di.cbSize = Marshal.SizeOf(typeof(DOCINFOW));
                di.lpszDocName = string.IsNullOrEmpty(req.JobName) ? "PurePic" : req.JobName;
                if (!string.IsNullOrEmpty(req.OutputPath))
                {
                    di.lpszOutput = req.OutputPath;
                    di.lpszDatatype = "RAW";
                }
                int job = StartDoc(hdc, ref di);
                if (job <= 0) throw new PrintException("打印机拒绝了打印任务：" + Win32ErrorText());
                docStarted = true;
                try
                {
                    SetStretchBltMode(hdc, STRETCH_HALFTONE);
                    for (int k = 0; k < total; k++)
                    {
                        if (progress != null) progress(k, total);
                        if (StartPage(hdc) <= 0) throw new PrintException("开始打印页失败：" + Win32ErrorText());
                        if (matrixMode)
                        {
                            int sheetIdx = k % sheetsPerCopy;
                            int start = sheetIdx * cells;
                            Diag.Log("PRINT_MATRIX_SHEET sheet={0}/{1} cells={2} ({3}x{4}) area_mm=({5:0.0},{6:0.0}) {7:0.0}x{8:0.0} cell={9:0.0}x{10:0.0} gap={11:0.0}",
                                sheetIdx + 1, sheetsPerCopy, cells, ml.Rows, ml.Cols, ml.AreaLeftMm, ml.AreaTopMm, ml.AreaWidthMm, ml.AreaHeightMm,
                                ml.CellWidthMm, ml.CellHeightMm, ml.GapMm);
                            for (int j = 0; j < cells; j++)
                            {
                                int pos = start + j;
                                if (pos >= perCopy) break;
                                int pageIndex = req.Pages[pos];
                                PrintImage pi;
                                try { pi = getImage(pageIndex); }
                                catch (Exception ex) { throw new PrintException("读取第 " + (pageIndex + 1) + " 张图片失败：" + ex.Message); }
                                if (pi == null || pi.Bitmap == null) throw new PrintException("第 " + (pageIndex + 1) + " 张图片没有可打印的内容");
                                byte[] bits;
                                int bw, bh;
                                try { PreparePixels(pi.Bitmap, pi.RotationCW, out bits, out bw, out bh); }
                                catch (OutOfMemoryException) { throw new PrintException("第 " + (pageIndex + 1) + " 张图片过大，内存不足，无法打印"); }
                                catch (Exception ex) { throw new PrintException("准备第 " + (pageIndex + 1) + " 张图片失败：" + ex.Message); }
                                int row = j / ml.Cols, col = j % ml.Cols;
                                PrintPlacement pl = ComputeMatrixPlacement(ml, row, col, bw, bh);
                                int dx, dy, dw, dh;
                                int rc = DrawPixels(hdc, bits, bw, bh, pl, dpiX, dpiY, out dx, out dy, out dw, out dh);
                                if (rc <= 0) throw new PrintException("页面绘制失败：" + Win32ErrorText());
                                Diag.Log("PRINT_PAGE matrix=1 sheet={0} cell=({1},{2}) idx={3} img={4}x{5}px place_mm=({6:0.0},{7:0.0}) {8:0.0}x{9:0.0} dev=({10},{11}) {12}x{13}",
                                    sheetIdx + 1, row, col, pageIndex, bw, bh, pl.XMm, pl.YMm, pl.WMm, pl.HMm, dx, dy, dw, dh);
                            }
                        }
                        else
                        {
                            int pageIndex = req.Pages[k % perCopy];
                            PrintImage pi;
                            try { pi = getImage(pageIndex); }
                            catch (Exception ex) { throw new PrintException("读取第 " + (pageIndex + 1) + " 张图片失败：" + ex.Message); }
                            if (pi == null || pi.Bitmap == null) throw new PrintException("第 " + (pageIndex + 1) + " 张图片没有可打印的内容");
                            byte[] bits;
                            int bw, bh;
                            try { PreparePixels(pi.Bitmap, pi.RotationCW, out bits, out bw, out bh); }
                            catch (OutOfMemoryException) { throw new PrintException("第 " + (pageIndex + 1) + " 张图片过大，内存不足，无法打印"); }
                            catch (Exception ex) { throw new PrintException("准备第 " + (pageIndex + 1) + " 张图片失败：" + ex.Message); }
                            PrintPlacement pl = ComputePlacement(metrics, setup, pi, bw, bh);
                            int dx, dy, dw, dh;
                            int rc = DrawPixels(hdc, bits, bw, bh, pl, dpiX, dpiY, out dx, out dy, out dw, out dh);
                            if (rc <= 0) throw new PrintException("页面绘制失败：" + Win32ErrorText());
                            Diag.Log("PRINT_PAGE idx={0} img={1}x{2}px paper_mm={3:0.0}x{4:0.0} place_mm=({5:0.0},{6:0.0}) {7:0.0}x{8:0.0} dev=({9},{10}) {11}x{12}",
                                pageIndex, bw, bh, metrics.PaperWidthMm, metrics.PaperHeightMm, pl.XMm, pl.YMm, pl.WMm, pl.HMm, dx, dy, dw, dh);
                        }
                        if (EndPage(hdc) <= 0) throw new PrintException("结束打印页失败：" + Win32ErrorText());
                    }
                    if (EndDoc(hdc) <= 0) throw new PrintException("结束打印任务失败：" + Win32ErrorText());
                    docStarted = false;
                }
                catch
                {
                    if (docStarted) { try { AbortDoc(hdc); } catch { } docStarted = false; }
                    throw;
                }
            }
            finally
            {
                if (docStarted) { try { AbortDoc(hdc); } catch { } }
                ReleaseDc(hdc, devBuf);
            }
        }

        public static bool IsPdfPrinter(string printer)
        {
            return !string.IsNullOrEmpty(printer) && printer.IndexOf("print to pdf", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string Win32ErrorText()
        {
            return Win32ErrorText(Marshal.GetLastWin32Error());
        }

        private static string Win32ErrorText(int code)
        {
            if (code == 0) return "未知错误";
            try { return new Win32Exception(code).Message + "（错误 " + code + "）"; }
            catch { return "错误 " + code; }
        }
    }
}

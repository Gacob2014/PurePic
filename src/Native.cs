using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PreviewLite
{
    public static class Native
    {
        public const int GWL_STYLE = -16;
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x00000080;

        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWMWA_BORDER_COLOR = 34;
        public const int DWMWA_CAPTION_COLOR = 35;
        public const int DWMWCP_DONOTROUND = 1;
        public const int DWMWCP_ROUND = 2;
        public const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);
        // Windows 11 系统原生窗口圆角半径（DIP）；窗口 Region 与内容圆角必须使用同一半径，系统投影才能贴合。
        public const double SystemCornerRadiusDip = 8.0;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

        [DllImport("user32.dll")]
        private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessageRaw(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int StrCmpLogicalW(string x, string y);

        public static bool TryGetWindowRect(IntPtr hwnd, out RECT rect)
        {
            rect = new RECT();
            try { return hwnd != IntPtr.Zero && GetWindowRect(hwnd, out rect) && rect.Width > 0 && rect.Height > 0; }
            catch { return false; }
        }

        public static bool TryGetCursorPos(out POINT p)
        {
            return GetCursorPos(out p);
        }

        private static void SetDwmInt(IntPtr hwnd, int attr, int value)
        {
            try
            {
                int v = value;
                DwmSetWindowAttribute(hwnd, attr, ref v, 4);
            }
            catch { }
        }

        public static void ApplyWindowChromeLook(IntPtr hwnd, bool dark)
        {
            if (hwnd == IntPtr.Zero) return;
            SetDwmInt(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, dark ? 1 : 0);
            // 使用 Windows 11 系统原生圆角（半径 8 DIP），窗口 Region/内容圆角与系统投影保持同一半径。
            SetDwmInt(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND);
            SetDwmInt(hwnd, DWMWA_BORDER_COLOR, DWMWA_COLOR_NONE);
            SetDwmInt(hwnd, DWMWA_CAPTION_COLOR, 0x0012100E);
            // 窗口投影与圆角由 DWM 原生绘制，不占用程序自身渲染/CPU 资源。
        }

        public static void SetDwmCornerRounded(IntPtr hwnd, bool rounded)
        {
            if (hwnd == IntPtr.Zero) return;
            // Win11 DWM 只有在允许系统圆角时才会按圆角轮廓绘制系统投影；仅靠 SetWindowRgn 时投影仍是矩形，四角会露出直角。
            SetDwmInt(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, rounded ? DWMWCP_ROUND : DWMWCP_DONOTROUND);
        }

        public static void TryGetMonitorRect(IntPtr hwnd, bool workArea, out RECT rect)
        {
            rect = new RECT();
            try
            {
                IntPtr hmon = MonitorFromWindow(hwnd, 2);
                if (hmon == IntPtr.Zero) return;
                MONITORINFO mi = new MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                if (!GetMonitorInfo(hmon, ref mi)) return;
                rect = workArea ? mi.rcWork : mi.rcMonitor;
            }
            catch { }
        }

        // 按与 DWM 系统圆角相同的物理像素半径裁剪窗口四角（Win10 也保留圆角）；enable=false 时恢复矩形。
        public static void SetRoundRegion(IntPtr hwnd, int pixelWidth, int pixelHeight, int radiusPx, bool enable)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return;
                if (!enable)
                {
                    SetWindowRgn(hwnd, IntPtr.Zero, true);
                    return;
                }
                if (pixelWidth <= 0 || pixelHeight <= 0) return;
                int d = Math.Max(0, radiusPx) * 2;
                IntPtr rgn = CreateRoundRectRgn(0, 0, pixelWidth + 1, pixelHeight + 1, d, d);
                SetWindowRgn(hwnd, rgn, true);
            }
            catch { }
        }

        // 交给系统移动循环拖动窗口：自带贴边吸附与跨屏 DPI 处理
        public static void BeginSystemMove(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return;
                POINT cp;
                if (!GetCursorPos(out cp)) return;
                int lp = ((cp.Y & 0xFFFF) << 16) | (cp.X & 0xFFFF);
                SendMessageRaw(hwnd, 0x00A1 /* WM_NCLBUTTONDOWN */, new IntPtr(2 /* HTCAPTION */), new IntPtr(lp));
            }
            catch { }
        }

        public sealed class NaturalStringComparer : IComparer<string>
        {
            public int Compare(string x, string y)
            {
                if (ReferenceEquals(x, y)) return 0;
                if (x == null) return -1;
                if (y == null) return 1;
                try { return StrCmpLogicalW(x, y); }
                catch { return string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase); }
            }
        }
    }

    // 仅在设置环境变量 PREVIEWLITE_LOG 时写入诊断日志；正常使用零开销。
    public static class Diag
    {
        private static readonly object Sync = new object();
        private static StreamWriter _writer;
        private static bool _inited;

        private static void EnsureInit()
        {
            if (_inited) return;
            _inited = true;
            try
            {
                string path = Environment.GetEnvironmentVariable("PREVIEWLITE_LOG");
                if (string.IsNullOrEmpty(path)) return;
                _writer = new StreamWriter(path, true, new UTF8Encoding(false));
                _writer.AutoFlush = true;
            }
            catch { _writer = null; }
        }

        public static void Log(string fmt, params object[] args)
        {
            EnsureInit();
            if (_writer == null) return;
            lock (Sync)
            {
                try
                {
                    string msg = args != null && args.Length > 0 ? string.Format(fmt, args) : fmt;
                    _writer.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg);
                }
                catch { }
            }
        }
    }
}
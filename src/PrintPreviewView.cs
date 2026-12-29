using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PreviewLite
{
    // 打印预览画布：按与 PrintService.PrintPages 完全相同的毫米布局绘制纸张、可打印区域与图片（含旋转/裁剪）。
    public sealed class PrintPreviewView : FrameworkElement
    {
        private static readonly Brush StageBrush = new SolidColorBrush(Color.FromRgb(10, 13, 18));
        private static readonly Brush PaperBrush = Brushes.White;
        private static readonly Brush ShadowBrush = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0));
        private static readonly Pen PaperPen = new Pen(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), 1.0);
        private static readonly Pen PrintAreaPen;
        private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(112, 128, 143));

        public PrintImage Print;
        public BitmapSource SheetBitmap;          // 矩阵打印：整张纸的合成预览（白底、按毫米版面绘制）
        public PrintMatrix SheetMatrix;
        public PrintPageSetup Setup;
        public PrintPageMetrics Metrics;
        public string EmptyText = "无预览";
        private static readonly Pen MatrixCellPen;
        private static readonly Brush MatrixBlankBrush = new SolidColorBrush(Color.FromArgb(12, 120, 140, 165));
        private bool HasSheet { get { return SheetBitmap != null; } }

        static PrintPreviewView()
        {
            PrintAreaPen = new Pen(new SolidColorBrush(Color.FromArgb(90, 120, 135, 155)), 1.0);
            PrintAreaPen.DashStyle = new DashStyle(new double[] { 4, 3 }, 0);
            MatrixCellPen = new Pen(new SolidColorBrush(Color.FromArgb(80, 120, 135, 155)), 1.0);
            StageBrush.Freeze(); ShadowBrush.Freeze(); PaperPen.Freeze(); MutedBrush.Freeze(); PrintAreaPen.Freeze();
            MatrixCellPen.Freeze(); MatrixBlankBrush.Freeze();
        }

        public void Update(PrintImage print, PrintPageSetup setup, PrintPageMetrics metrics, string emptyText)
        {
            Print = print;
            SheetBitmap = null;
            SheetMatrix = null;
            Setup = setup;
            Metrics = metrics;
            if (emptyText != null) EmptyText = emptyText;
            InvalidateVisual();
        }

        // 矩阵预览：直接绘制已按毫米版面合成的整张纸位图，并叠加可打印区虚线与单元格网格。
        public void UpdateSheet(BitmapSource sheetBitmap, PrintPageSetup setup, PrintPageMetrics metrics, PrintMatrix matrix, string emptyText)
        {
            Print = null;
            SheetBitmap = sheetBitmap;
            SheetMatrix = matrix;
            Setup = setup;
            Metrics = metrics;
            if (emptyText != null) EmptyText = emptyText;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            dc.DrawRectangle(StageBrush, null, new Rect(0, 0, w, h));

            if ((!HasSheet && (Print == null || Print.Bitmap == null)) || Setup == null || Metrics == null
                || Metrics.PaperWidthMm <= 1 || Metrics.PaperHeightMm <= 1)
            {
                double dpi = 1.0;
                try { dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch { }
                FormattedText ft = new FormattedText(EmptyText ?? "无预览", CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 12, MutedBrush, dpi);
                dc.DrawText(ft, new Point((w - ft.Width) / 2.0, (h - ft.Height) / 2.0));
                return;
            }

            double pad = 22.0;
            double availW = Math.Max(20, w - pad * 2), availH = Math.Max(20, h - pad * 2);
            double scale = Math.Min(availW / Metrics.PaperWidthMm, availH / Metrics.PaperHeightMm);
            double pw = Metrics.PaperWidthMm * scale, ph = Metrics.PaperHeightMm * scale;
            double left = (w - pw) / 2.0, top = (h - ph) / 2.0;

            // 纸张与轻微硬阴影（仅预览内部绘制，不参与功能界面）
            dc.DrawRoundedRectangle(ShadowBrush, null, new Rect(left + 3, top + 4, pw, ph), 2, 2);
            dc.DrawRectangle(PaperBrush, PaperPen, new Rect(left, top, pw, ph));

            Rect printable = new Rect(
                left + Metrics.PrintableLeftMm * scale,
                top + Metrics.PrintableTopMm * scale,
                Math.Max(1, Metrics.PrintableWidthMm * scale),
                Math.Max(1, Metrics.PrintableHeightMm * scale));

            if (HasSheet)
            {
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
                dc.DrawImage(SheetBitmap, new Rect(left, top, pw, ph));
                dc.DrawRectangle(null, PrintAreaPen, printable);
                if (SheetMatrix != null)
                {
                    string gridErr;
                    PrintMatrixLayout layout = PrintService.ComputeMatrixLayout(Metrics, SheetMatrix, out gridErr);
                    if (layout != null)
                    {
                        for (int r = 0; r < layout.Rows; r++)
                        {
                            for (int c = 0; c < layout.Cols; c++)
                            {
                                PrintPlacement cell = layout.CellRect(r, c);
                                Rect cr = new Rect(left + cell.XMm * scale, top + cell.YMm * scale,
                                    Math.Max(0.5, cell.WMm * scale), Math.Max(0.5, cell.HMm * scale));
                                dc.DrawRectangle(null, MatrixCellPen, cr);
                            }
                        }
                    }
                }
                dc.DrawRectangle(null, PrintAreaPen, printable);
                return;
            }

            dc.DrawRectangle(PaperBrush, PrintAreaPen, printable);

            BitmapSource bmp = Print.Bitmap;
            int rot = ((Print.RotationCW % 360) + 360) % 360;
            bool swap = rot == 90 || rot == 270;
            int orientedW = swap ? bmp.PixelHeight : bmp.PixelWidth;
            int orientedH = swap ? bmp.PixelWidth : bmp.PixelHeight;
            PrintPlacement pl = PrintService.ComputePlacement(Metrics, Setup, Print, orientedW, orientedH);
            Rect ir = new Rect(left + pl.XMm * scale, top + pl.YMm * scale,
                Math.Max(0.5, pl.WMm * scale), Math.Max(0.5, pl.HMm * scale));

            dc.PushClip(new RectangleGeometry(printable));
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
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
            dc.Pop();

            dc.DrawRectangle(null, PrintAreaPen, printable);
        }
    }
}
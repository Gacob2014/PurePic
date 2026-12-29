using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace PreviewLite
{
    public enum IconKind
    {
        RotateCW, Info, Fullscreen, ExitFullscreen, Minimize, Maximize, Restore, Close,
        Plus, Minus, MousePage, MouseZoom, Fit, Actual, Folder, ChevronDown, Warning, Check, Print,
        TextSelect, Copy
    }

    public static class Ui
    {
        public static readonly FontFamily FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
        public static readonly Typeface Regular = new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        public static readonly Typeface Medium = new Typeface(FontFamily, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
        public static readonly Typeface SemiBold = new Typeface(FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        public static readonly Typeface Bold = new Typeface(FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        public static readonly Color ColBg = Color.FromRgb(6, 8, 12);
        public static readonly Color ColPanel = Color.FromRgb(18, 21, 27);
        public static readonly Color ColAccent = Color.FromRgb(255, 178, 38);
        public static readonly Color ColAccent2 = Color.FromRgb(255, 139, 31);
        public static readonly Color ColText = Color.FromRgb(244, 246, 250);
        public static readonly Color ColText2 = Color.FromRgb(160, 171, 187);
        public static readonly Color ColText3 = Color.FromRgb(112, 123, 139);
        public static readonly Color ColDanger = Color.FromRgb(255, 107, 94);

        public static readonly SolidColorBrush BrBg = Frozen(ColBg);
        public static readonly SolidColorBrush BrPanel = Frozen(ColPanel);
        public static readonly SolidColorBrush BrAccent = Frozen(ColAccent);
        public static readonly SolidColorBrush BrAccent2 = Frozen(ColAccent2);
        public static readonly SolidColorBrush BrText = Frozen(ColText);
        public static readonly SolidColorBrush BrText2 = Frozen(ColText2);
        public static readonly SolidColorBrush BrText3 = Frozen(ColText3);
        public static readonly SolidColorBrush BrWhite = Frozen(Colors.White);
        public static readonly SolidColorBrush BrDanger = Frozen(ColDanger);
        public static readonly SolidColorBrush BrTransparent = Frozen(Colors.Transparent);

        public static SolidColorBrush Frozen(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public static SolidColorBrush AlphaBrush(Color c, byte a)
        {
            SolidColorBrush b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        public static LinearGradientBrush MakeLinear(double x1, double y1, double x2, double y2, params GradientStop[] stops)
        {
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(x1, y1);
            b.EndPoint = new Point(x2, y2);
            for (int i = 0; i < stops.Length; i++) b.GradientStops.Add(stops[i]);
            b.Freeze();
            return b;
        }

        public static LinearGradientBrush AccentGradient()
        {
            return MakeLinear(0.1, 0, 0.9, 1,
                new GradientStop(Color.FromRgb(255, 194, 62), 0),
                new GradientStop(Color.FromRgb(255, 139, 31), 1));
        }

        public static LinearGradientBrush AccentGradientHover()
        {
            return MakeLinear(0.1, 0, 0.9, 1,
                new GradientStop(Color.FromRgb(255, 207, 92), 0),
                new GradientStop(Color.FromRgb(255, 158, 54), 1));
        }

        public static Color WithAlpha(Color c, byte a)
        {
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        public static double PxPerDip(Visual v)
        {
            try
            {
                double p = VisualTreeHelper.GetDpi(v).PixelsPerDip;
                if (p > 0.1) return p;
            }
            catch { }
            return 1.0;
        }

        public static FormattedText MakeText(Visual visual, string text, double fontSize, Brush brush, Typeface typeface)
        {
            return MakeText(visual, text ?? "", fontSize, brush, typeface, 0, TextAlignment.Left, false, false);
        }

        public static FormattedText MakeText(Visual visual, string text, double fontSize, Brush brush, Typeface typeface,
            double maxWidth, TextAlignment align, bool trim, bool wrap)
        {
            FormattedText ft = new FormattedText(
                text ?? "",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface ?? Regular,
                fontSize,
                brush ?? BrText,
                PxPerDip(visual));
            if (maxWidth > 0)
            {
                ft.MaxTextWidth = maxWidth;
                ft.TextAlignment = align;
            }
            ft.Trimming = trim ? TextTrimming.CharacterEllipsis : TextTrimming.None;
            ft.MaxLineCount = wrap ? 20 : 1;
            return ft;
        }

        public static void DrawText(DrawingContext dc, Visual visual, string text, double x, double y, double fontSize, Brush brush, Typeface typeface)
        {
            FormattedText ft = MakeText(visual, text, fontSize, brush, typeface);
            dc.DrawText(ft, new Point(x, y));
        }

        public static DrawingBrush MakeDottedBrush()
        {
            DrawingBrush b = new DrawingBrush();
            b.TileMode = TileMode.Tile;
            b.Viewport = new Rect(0, 0, 24, 24);
            b.ViewportUnits = BrushMappingMode.Absolute;
            b.Stretch = Stretch.None;
            DrawingGroup dg = new DrawingGroup();
            using (DrawingContext dc = dg.Open())
            {
                dc.DrawEllipse(AlphaBrush(Colors.White, 22), null, new Point(12, 12), 0.85, 0.85);
            }
            b.Drawing = dg;
            b.Freeze();
            return b;
        }

        public static Style CreateDarkScrollBarStyle()
        {
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type ScrollBar}'>" +
                "<Setter Property='Width' Value='8'/>" +
                "<Setter Property='MinWidth' Value='8'/>" +
                "<Setter Property='Background' Value='Transparent'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='{x:Type ScrollBar}'>" +
                "<Grid Background='Transparent'>" +
                "<Track x:Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True' Focusable='False' " +
                "Minimum='{TemplateBinding Minimum}' Maximum='{TemplateBinding Maximum}' ViewportSize='{TemplateBinding ViewportSize}' " +
                "Value='{Binding Value, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}'>" +
                "<Track.Thumb><Thumb Focusable='False'><Thumb.Template><ControlTemplate TargetType='{x:Type Thumb}'>" +
                "<Border Background='#4AFFFFFF' CornerRadius='3' Margin='1'/>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "</Track></Grid></ControlTemplate>" +
                "</Setter.Value></Setter></Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }
    }

    public static class IconPainter
    {
        private static void Polyline(DrawingContext dc, Pen p, bool closed, params Point[] pts)
        {
            if (pts == null || pts.Length < 2) return;
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext gc = g.Open())
            {
                gc.BeginFigure(pts[0], false, closed);
                for (int i = 1; i < pts.Length; i++) gc.LineTo(pts[i], true, true);
            }
            g.Freeze();
            dc.DrawGeometry(null, p, g);
        }

        public static void Draw(DrawingContext dc, IconKind kind, Brush brush, double thickness, Visual visual)
        {
            Pen p = new Pen(brush, thickness);
            p.StartLineCap = PenLineCap.Round;
            p.EndLineCap = PenLineCap.Round;
            p.LineJoin = PenLineJoin.Round;
            switch (kind)
            {
                case IconKind.RotateCW:
                    {
                        double cx = 12, cy = 12, r = 7.1;
                        double startDeg = -25, sweep = 300;
                        double a0 = startDeg * Math.PI / 180.0;
                        double a1 = (startDeg + sweep) * Math.PI / 180.0;
                        Point pt0 = new Point(cx + r * Math.Cos(a0), cy + r * Math.Sin(a0));
                        Point pt1 = new Point(cx + r * Math.Cos(a1), cy + r * Math.Sin(a1));
                        StreamGeometry g = new StreamGeometry();
                        using (StreamGeometryContext gc = g.Open())
                        {
                            gc.BeginFigure(pt0, false, false);
                            gc.ArcTo(pt1, new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
                        }
                        g.Freeze();
                        dc.DrawGeometry(null, p, g);
                        double dirX = -Math.Sin(a1), dirY = Math.Cos(a1);
                        double perpX = -dirY, perpY = dirX;
                        double back = 3.4, wing = 2.0;
                        Point w1 = new Point(pt1.X - dirX * back + perpX * wing, pt1.Y - dirY * back + perpY * wing);
                        Point w2 = new Point(pt1.X - dirX * back - perpX * wing, pt1.Y - dirY * back - perpY * wing);
                        dc.DrawLine(p, pt1, w1);
                        dc.DrawLine(p, pt1, w2);
                    }
                    break;
                case IconKind.Info:
                    dc.DrawEllipse(null, p, new Point(12, 12), 7.8, 7.8);
                    dc.DrawEllipse(brush, null, new Point(12, 7.75), 1.05, 1.05);
                    dc.DrawLine(p, new Point(12, 11.1), new Point(12, 16.4));
                    break;
                case IconKind.Fullscreen:
                    Polyline(dc, p, false, new Point(4.5, 9), new Point(4.5, 4.5), new Point(9, 4.5));
                    Polyline(dc, p, false, new Point(15, 4.5), new Point(19.5, 4.5), new Point(19.5, 9));
                    Polyline(dc, p, false, new Point(19.5, 15), new Point(19.5, 19.5), new Point(15, 19.5));
                    Polyline(dc, p, false, new Point(9, 19.5), new Point(4.5, 19.5), new Point(4.5, 15));
                    break;
                case IconKind.ExitFullscreen:
                    dc.DrawLine(p, new Point(4.6, 4.6), new Point(9.5, 9.5));
                    Polyline(dc, p, false, new Point(5.8, 9.5), new Point(9.5, 9.5), new Point(9.5, 5.8));
                    dc.DrawLine(p, new Point(19.4, 4.6), new Point(14.5, 9.5));
                    Polyline(dc, p, false, new Point(18.2, 9.5), new Point(14.5, 9.5), new Point(14.5, 5.8));
                    dc.DrawLine(p, new Point(4.6, 19.4), new Point(9.5, 14.5));
                    Polyline(dc, p, false, new Point(5.8, 14.5), new Point(9.5, 14.5), new Point(9.5, 18.2));
                    dc.DrawLine(p, new Point(19.4, 19.4), new Point(14.5, 14.5));
                    Polyline(dc, p, false, new Point(18.2, 14.5), new Point(14.5, 14.5), new Point(14.5, 18.2));
                    break;
                case IconKind.Minimize:
                    dc.DrawLine(p, new Point(5.5, 12.2), new Point(18.5, 12.2));
                    break;
                case IconKind.Maximize:
                    dc.DrawRoundedRectangle(null, new Pen(brush, Math.Max(1.25, thickness - 0.3)), new Rect(5.6, 5.6, 12.8, 12.8), 1.2, 1.2);
                    break;
                case IconKind.Restore:
                    dc.DrawRoundedRectangle(null, new Pen(brush, Math.Max(1.25, thickness - 0.3)), new Rect(4.8, 8.2, 10.6, 10.2), 1.1, 1.1);
                    Polyline(dc, p, false, new Point(8, 5.4), new Point(18.8, 5.4), new Point(18.8, 15.8));
                    break;
                case IconKind.Close:
                    dc.DrawLine(p, new Point(6, 6), new Point(18, 18));
                    dc.DrawLine(p, new Point(18, 6), new Point(6, 18));
                    break;
                case IconKind.Plus:
                    dc.DrawLine(p, new Point(12, 5.5), new Point(12, 18.5));
                    dc.DrawLine(p, new Point(5.5, 12), new Point(18.5, 12));
                    break;
                case IconKind.Minus:
                    dc.DrawLine(p, new Point(5.5, 12), new Point(18.5, 12));
                    break;
                case IconKind.MousePage:
                    dc.DrawRoundedRectangle(null, p, new Rect(5.2, 3.2, 9.0, 17.2), 4.5, 4.5);
                    dc.DrawLine(p, new Point(9.7, 3.4), new Point(9.7, 8.6));
                    dc.DrawLine(p, new Point(18.6, 6.2), new Point(18.6, 18.0));
                    Polyline(dc, p, false, new Point(16.8, 8.0), new Point(18.6, 6.0), new Point(20.4, 8.0));
                    Polyline(dc, p, false, new Point(16.8, 16.2), new Point(18.6, 18.2), new Point(20.4, 16.2));
                    break;
                case IconKind.MouseZoom:
                    dc.DrawEllipse(null, p, new Point(10.4, 10.4), 5.9, 5.9);
                    dc.DrawLine(p, new Point(14.8, 14.8), new Point(19.8, 19.8));
                    dc.DrawLine(p, new Point(7.7, 10.4), new Point(13.1, 10.4));
                    dc.DrawLine(p, new Point(10.4, 7.7), new Point(10.4, 13.1));
                    break;
                case IconKind.Fit:
                    Polyline(dc, p, false, new Point(4.5, 8.5), new Point(4.5, 4.5), new Point(8.5, 4.5));
                    Polyline(dc, p, false, new Point(15.5, 4.5), new Point(19.5, 4.5), new Point(19.5, 8.5));
                    Polyline(dc, p, false, new Point(19.5, 15.5), new Point(19.5, 19.5), new Point(15.5, 19.5));
                    Polyline(dc, p, false, new Point(8.5, 19.5), new Point(4.5, 19.5), new Point(4.5, 15.5));
                    dc.DrawRoundedRectangle(null, new Pen(brush, Math.Max(1.1, thickness - 0.45)), new Rect(8.3, 8.3, 7.4, 7.4), 1.4, 1.4);
                    break;
                case IconKind.Actual:
                    {
                        FormattedText ft = Ui.MakeText(visual, "1:1", 10.2, brush, Ui.Bold);
                        dc.DrawText(ft, new Point((24 - ft.Width) / 2.0, (24 - ft.Height) / 2.0 + 0.3));
                    }
                    break;
                case IconKind.Folder:
                    {
                        StreamGeometry g = new StreamGeometry();
                        using (StreamGeometryContext gc = g.Open())
                        {
                            gc.BeginFigure(new Point(3.4, 7.4), false, true);
                            gc.LineTo(new Point(3.4, 5.8), true, true);
                            gc.QuadraticBezierTo(new Point(3.4, 4.9), new Point(4.3, 4.9), true, true);
                            gc.LineTo(new Point(9.0, 4.9), true, true);
                            gc.LineTo(new Point(11.0, 7.1), true, true);
                            gc.LineTo(new Point(19.3, 7.1), true, true);
                            gc.QuadraticBezierTo(new Point(20.6, 7.1), new Point(20.6, 8.4), true, true);
                            gc.LineTo(new Point(20.6, 17.2), true, true);
                            gc.QuadraticBezierTo(new Point(20.6, 18.6), new Point(19.2, 18.6), true, true);
                            gc.LineTo(new Point(4.9, 18.6), true, true);
                            gc.QuadraticBezierTo(new Point(3.4, 18.6), new Point(3.4, 17.2), true, true);
                            gc.LineTo(new Point(3.4, 7.4), true, true);
                        }
                        g.Freeze();
                        dc.DrawGeometry(null, p, g);
                    }
                    break;
                case IconKind.ChevronDown:
                    Polyline(dc, p, false, new Point(5.5, 9.2), new Point(12, 15.8), new Point(18.5, 9.2));
                    break;
                case IconKind.Warning:
                    {
                        StreamGeometry g = new StreamGeometry();
                        using (StreamGeometryContext gc = g.Open())
                        {
                            gc.BeginFigure(new Point(12, 4.0), false, true);
                            gc.LineTo(new Point(21.0, 19.6), true, true);
                            gc.LineTo(new Point(3.0, 19.6), true, true);
                        }
                        g.Freeze();
                        dc.DrawGeometry(null, p, g);
                        dc.DrawLine(p, new Point(12, 9.4), new Point(12, 14.2));
                        dc.DrawEllipse(brush, null, new Point(12, 17.0), 1.0, 1.0);
                    }
                    break;
                case IconKind.Check:
                    Polyline(dc, p, false, new Point(5, 12.5), new Point(10, 17.5), new Point(19, 7));
                    break;
                case IconKind.Print:
                    dc.DrawRoundedRectangle(null, p, new Rect(6.5, 8.2, 11, 7.6), 1.8, 1.8);
                    Polyline(dc, p, false, new Point(8.2, 8.2), new Point(8.2, 4.8), new Point(15.8, 4.8), new Point(15.8, 8.2));
                    Polyline(dc, p, false, new Point(8.2, 15.8), new Point(8.2, 19.4), new Point(15.8, 19.4), new Point(15.8, 15.8));
                    dc.DrawEllipse(brush, null, new Point(16.2, 11.3), 0.8, 0.8);
                    break;
                case IconKind.TextSelect:
                    Polyline(dc, p, false, new Point(4.8, 8.8), new Point(4.8, 4.8), new Point(8.8, 4.8));
                    Polyline(dc, p, false, new Point(15.2, 4.8), new Point(19.2, 4.8), new Point(19.2, 8.8));
                    Polyline(dc, p, false, new Point(19.2, 15.2), new Point(19.2, 19.2), new Point(15.2, 19.2));
                    Polyline(dc, p, false, new Point(8.8, 19.2), new Point(4.8, 19.2), new Point(4.8, 15.2));
                    dc.DrawLine(p, new Point(12, 7.2), new Point(12, 16.8));
                    dc.DrawLine(p, new Point(9.7, 7.2), new Point(14.3, 7.2));
                    dc.DrawLine(p, new Point(9.7, 16.8), new Point(14.3, 16.8));
                    break;
                case IconKind.Copy:
                    dc.DrawRoundedRectangle(null, p, new Rect(8.2, 4.2, 11.4, 11.8), 2.2, 2.2);
                    dc.DrawRoundedRectangle(null, p, new Rect(4.4, 8.0, 11.4, 11.8), 2.2, 2.2);
                    break;
            }
        }
    }
}
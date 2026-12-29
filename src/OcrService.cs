using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;
using Windows.Storage.Streams;

namespace PreviewLite
{
    public sealed class OcrWordBox
    {
        public string Text;
        public int Line;
        public Rect PixelRect; // 已映射到“当前旋转后”的原图像素坐标
    }

    // 按需调用 Windows 自带 OCR（Windows.Media.Ocr）；不点击“文字选择”不会触发任何识别或模型加载。
    public static class OcrService
    {
        private const int MaxSide = 5000;
        private const long MaxPixels = 16000000;
        private const int SmallSideTarget = 1000;

        private static readonly PropertyInfo WordRectProp = typeof(OcrWord).GetProperty("BoundingRect");

        public static bool HasRecognizer
        {
            get
            {
                try
                {
                    var langs = OcrEngine.AvailableRecognizerLanguages;
                    if (langs == null) return false;
                    foreach (var l in langs) return l != null;
                    return false;
                }
                catch { return false; }
            }
        }

        // 在 UI 线程把当前方向（含旋转、白底）的图渲染为 Bgra8 像素，供后台 OCR 使用。
        // OCR 位图会按需要缩放：小图放大以提高小字识别率，大图压缩到 5000 像素 / 1600 万像素内。
        public static void RenderForOcr(BitmapSource oriented, out byte[] bits, out int width, out int height)
        {
            if (oriented == null) throw new InvalidOperationException("没有可识别的图片");
            int ow = oriented.PixelWidth, oh = oriented.PixelHeight;
            if (ow <= 0 || oh <= 0) throw new InvalidOperationException("图片尺寸无效");
            int maxSide = Math.Max(ow, oh);
            double scale = 1.0;
            if (maxSide > MaxSide) scale = (double)MaxSide / maxSide;
            long pixels = (long)ow * (long)oh;
            if (pixels > MaxPixels)
            {
                double byPixels = Math.Sqrt((double)MaxPixels / pixels);
                if (byPixels < scale) scale = byPixels;
            }
            if (maxSide < SmallSideTarget && maxSide > 0)
            {
                double up = (double)SmallSideTarget / maxSide;
                if (up > 3.0) up = 3.0;
                if (up > scale) scale = up;
            }
            width = Math.Max(1, (int)Math.Round(ow * scale));
            height = Math.Max(1, (int)Math.Round(oh * scale));
            if (width > MaxSide) width = MaxSide;
            if (height > MaxSide) height = MaxSide;

            DrawingVisual dv = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
                dc.DrawImage(oriented, new Rect(0, 0, width, height));
            }
            RenderTargetBitmap rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            FormatConvertedBitmap conv = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
            if (conv.CanFreeze) conv.Freeze();
            byte[] buf = new byte[width * height * 4];
            conv.CopyPixels(buf, width * 4, 0);
            bits = buf;
        }

        // 后台线程执行识别；完成/失败回调在线程池线程触发，调用方自行切回 UI 线程。
        public static void RecognizeAsync(byte[] bits, int bmpW, int bmpH, int orientedW, int orientedH,
            Action<List<OcrWordBox>> onDone, Action<string> onFail)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<OcrWordBox> words = Recognize(bits, bmpW, bmpH, orientedW, orientedH);
                    if (onDone != null) onDone(words);
                }
                catch (Exception ex)
                {
                    if (onFail != null) onFail(ex.Message);
                }
            });
        }

        private static OcrEngine CreateEngine(out string langTag)
        {
            langTag = "";
            OcrEngine eng = null;
            try { eng = OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN")); } catch { eng = null; }
            if (eng == null)
            {
                try { eng = OcrEngine.TryCreateFromUserProfileLanguages(); } catch { eng = null; }
            }
            if (eng == null)
            {
                try
                {
                    var langs = OcrEngine.AvailableRecognizerLanguages;
                    if (langs != null)
                    {
                        foreach (var l in langs)
                        {
                            if (l == null) continue;
                            eng = OcrEngine.TryCreateFromLanguage(l);
                            if (eng != null) break;
                        }
                    }
                }
                catch { eng = null; }
            }
            if (eng == null) throw new InvalidOperationException("当前系统没有可用的 OCR 语言包");
            try { langTag = eng.RecognizerLanguage.LanguageTag; } catch { }
            return eng;
        }

        private static double RectValue(object rect, string name)
        {
            PropertyInfo p = rect.GetType().GetProperty(name);
            if (p == null) return 0;
            object v = p.GetValue(rect, null);
            if (v == null) return 0;
            return Convert.ToDouble(v);
        }

        private static List<OcrWordBox> Recognize(byte[] bits, int bmpW, int bmpH, int orientedW, int orientedH)
        {
            string langTag;
            OcrEngine eng = CreateEngine(out langTag);
            if (bmpW < 1 || bmpH < 1 || bits == null) throw new InvalidOperationException("图片尺寸无效");
            if (Math.Min(bmpW, bmpH) < 40)
                throw new InvalidOperationException("图片太小，无法识别文字");

            List<OcrWordBox> result = new List<OcrWordBox>();
            IBuffer buffer = CryptographicBuffer.CreateFromByteArray(bits);
            using (SoftwareBitmap sb = SoftwareBitmap.CreateCopyFromBuffer(buffer, BitmapPixelFormat.Bgra8, bmpW, bmpH, BitmapAlphaMode.Premultiplied))
            {
                Windows.Foundation.IAsyncOperation<OcrResult> op = eng.RecognizeAsync(sb);
                ManualResetEventSlim wait = new ManualResetEventSlim(false);
                Windows.Foundation.AsyncStatus status = op.Status;
                op.Completed = delegate(Windows.Foundation.IAsyncOperation<OcrResult> o, Windows.Foundation.AsyncStatus s)
                {
                    status = s;
                    wait.Set();
                };
                Windows.Foundation.AsyncStatus nowStatus = op.Status;
                if (nowStatus == Windows.Foundation.AsyncStatus.Completed || nowStatus == Windows.Foundation.AsyncStatus.Error || nowStatus == Windows.Foundation.AsyncStatus.Canceled)
                {
                    status = nowStatus;
                    wait.Set();
                }
                if (!wait.Wait(20000)) throw new InvalidOperationException("文字识别超时");
                wait.Dispose();
                if (status != Windows.Foundation.AsyncStatus.Completed) throw new InvalidOperationException("文字识别未完成");
                OcrResult ocr = op.GetResults();
                if (ocr == null || ocr.Lines == null) return result;

                double sx = orientedW / (double)bmpW;
                double sy = orientedH / (double)bmpH;
                int lineIndex = 0;
                foreach (OcrLine line in ocr.Lines)
                {
                    if (line.Words == null) { lineIndex++; continue; }
                    foreach (OcrWord word in line.Words)
                    {
                        string text = word.Text;
                        if (string.IsNullOrEmpty(text)) continue;
                        object rectObj = WordRectProp != null ? WordRectProp.GetValue(word, null) : null;
                        if (rectObj == null) continue;
                        double rx = RectValue(rectObj, "X");
                        double ry = RectValue(rectObj, "Y");
                        double rw = RectValue(rectObj, "Width");
                        double rh = RectValue(rectObj, "Height");
                        if (rw <= 0 || rh <= 0) continue;
                        OcrWordBox box = new OcrWordBox();
                        box.Text = text;
                        box.Line = lineIndex;
                        box.PixelRect = new Rect(rx * sx, ry * sy, rw * sx, rh * sy);
                        result.Add(box);
                    }
                    lineIndex++;
                }
            }
            return result;
        }

        // 把 OCR 词序列拼成连续文本：中文直接相连，英文单词之间保留空格，换行不打断。
        public static string JoinWords(IList<OcrWordBox> words, int fromIndex, int toIndex)
        {
            if (words == null || words.Count == 0) return "";
            if (fromIndex < 0) fromIndex = 0;
            if (toIndex >= words.Count) toIndex = words.Count - 1;
            if (toIndex < fromIndex) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = fromIndex; i <= toIndex; i++)
            {
                string t = words[i].Text;
                if (string.IsNullOrEmpty(t)) continue;
                AppendSmart(sb, t);
            }
            return sb.ToString();
        }

        private static bool IsAsciiWordChar(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
        }

        private static bool IsAsciiPunct(char c)
        {
            return (c >= '!' && c <= '/') || (c >= ':' && c <= '@') || (c >= '[' && c <= '`') || (c >= '{' && c <= '~');
        }

        private static bool IsCjk(char c)
        {
            return (c >= 0x4E00 && c <= 0x9FFF) || (c >= 0x3400 && c <= 0x4DBF) || (c >= 0xF900 && c <= 0xFAFF);
        }

        private static bool IsCjkPunct(char c)
        {
            return (c >= 0x3000 && c <= 0x303F) || (c >= 0xFF01 && c <= 0xFF0F) || (c >= 0xFF1A && c <= 0xFF20)
                || (c >= 0xFF3B && c <= 0xFF40) || (c >= 0xFF5B && c <= 0xFF65)
                || c == '，' || c == '。' || c == '、' || c == '；' || c == '：' || c == '？' || c == '！'
                || c == '“' || c == '”' || c == '‘' || c == '’' || c == '（' || c == '）' || c == '《' || c == '》' || c == '…' || c == '—';
        }

        public static void AppendSmart(System.Text.StringBuilder sb, string next)
        {
            if (string.IsNullOrEmpty(next)) return;
            if (sb.Length == 0) { sb.Append(next); return; }
            char a = sb[sb.Length - 1];
            char b = next[0];
            bool aWord = IsAsciiWordChar(a), bWord = IsAsciiWordChar(b);
            bool aCjk = IsCjk(a), bCjk = IsCjk(b);
            if (!IsCjkPunct(a) && !IsCjkPunct(b))
            {
                if (aWord && bWord) sb.Append(' ');
                else if ((aWord && bCjk) || (aCjk && bWord)) sb.Append(' ');
                else if (IsAsciiPunct(a) && bWord && a != '(' && a != '[' && a != '{' && a != '/' && a != '-' && a != '\'' && a != '"') sb.Append(' ');
            }
            sb.Append(next);
        }
    }
}
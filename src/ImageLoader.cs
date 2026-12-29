using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PreviewLite
{
    public sealed class ImageLoadException : Exception
    {
        public ImageLoadException(string message) : base(message) { }
    }

    public sealed class ImageInfo
    {
        public string FilePath;
        public string FileName;
        public string Extension;
        public string FormatLabel;
        public string FormatFriendly;
        public long FileSize;
        public DateTime Modified;
        public int PixelWidth;
        public int PixelHeight;
        public int RawPixelWidth;
        public int RawPixelHeight;
        // 超大图会等比缩小后解码查看：Original 保存原图显示尺寸（已按 EXIF 摆正），PixelWidth/Height 为实际解码尺寸。
        public bool IsDownscaled;
        public int OriginalPixelWidth;
        public int OriginalPixelHeight;
        public int BitsPerPixel;
        public string PixelText;
        public bool HasAlpha;
        public int FrameCount;
        public double DpiX;
        public double DpiY;
        public int ExifOrientation;
        public string CodecName;
        public BitmapSource Bitmap;
        public List<KeyValuePair<string, string>> Exif = new List<KeyValuePair<string, string>>();

        public double AspectRatio
        {
            get { return PixelHeight > 0 ? (double)PixelWidth / (double)PixelHeight : 1.0; }
        }
    }

    public static class ImageFormats
    {
        public static readonly string[] Extensions = new string[]
        {
            "jpg", "jpeg", "jpe", "jfif", "jif",
            "png", "apng",
            "webp",
            "avif",
            "heic", "heif", "hif",
            "jxl",
            "jxr", "wdp", "hdp",
            "bmp", "dib",
            "gif",
            "tif", "tiff",
            "ico", "cur",
            "dds",
            "tga",
            "qoi",
            "ppm", "pgm", "pbm", "pnm",
            "ff",
            "dng", "cr2", "nef", "arw", "orf", "rw2", "raf", "pef", "srw"
        };

        private static readonly HashSet<string> ExtSet = BuildSet();

        private static HashSet<string> BuildSet()
        {
            HashSet<string> s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Extensions.Length; i++) s.Add(Extensions[i]);
            return s;
        }

        public static string BuildOpenFilter()
        {
            string[] patterns = new string[Extensions.Length];
            for (int i = 0; i < Extensions.Length; i++) patterns[i] = "*." + Extensions[i];
            return "图片文件|" + string.Join(";", patterns);
        }

        public static bool IsSupportedExt(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return false;
            return ExtSet.Contains(ext.TrimStart('.'));
        }

        public static bool IsSupportedPath(string path)
        {
            return !string.IsNullOrEmpty(path) && IsSupportedExt(Path.GetExtension(path));
        }

        public static List<string> ScanFolder(string folder, string includePath)
        {
            List<string> list = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                {
                    string[] all = Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly);
                    for (int i = 0; i < all.Length; i++)
                    {
                        string f = all[i];
                        if (!IsSupportedExt(Path.GetExtension(f))) continue;
                        string full = SafeFullPath(f);
                        if (seen.Add(full)) list.Add(full);
                    }
                }
            }
            catch { }
            if (!string.IsNullOrEmpty(includePath) && IsSupportedExt(Path.GetExtension(includePath)))
            {
                string full = SafeFullPath(includePath);
                if (seen.Add(full)) list.Add(full);
            }
            Native.NaturalStringComparer cmp = new Native.NaturalStringComparer();
            list.Sort(delegate(string a, string b)
            {
                int c = cmp.Compare(Path.GetFileName(a), Path.GetFileName(b));
                if (c != 0) return c;
                return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        public static string SafeFullPath(string path)
        {
            try { return Path.GetFullPath(path); }
            catch { return path; }
        }
    }

    public static class FormatUtil
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Bytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes < 1024) return bytes.ToString(Inv) + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024) return kb.ToString("0.#", Inv) + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString("0.#", Inv) + " MB";
            double gb = mb / 1024.0;
            return gb.ToString("0.##", Inv) + " GB";
        }

        public static string Number(double v, string fmt)
        {
            return v.ToString(fmt, Inv);
        }

        public static string DateTimeText(DateTime dt)
        {
            return dt.ToString("yyyy-MM-dd HH:mm", Inv);
        }

        public static string Percent(double pct)
        {
            if (pct >= 99.95) return Math.Round(pct).ToString("0", Inv) + "%";
            if (pct >= 9.95) return Math.Round(pct).ToString("0", Inv) + "%";
            double r = Math.Round(pct, 1);
            if (Math.Abs(r - Math.Round(r)) < 0.05) return Math.Round(r).ToString("0", Inv) + "%";
            return r.ToString("0.#", Inv) + "%";
        }
    }

    public static class ImageLoader
    {
        private const long MaxPixels = 220000000L; // 全分辨率解码上限（约 2.2 亿像素），避免损坏文件导致内存失控
        private const long MaxScaledDecodePixels = 48000000L; // 超大图等比缩小到约 4800 万像素内解码查看
        private const long MaxSourcePixels = 2000000000L; // 源图元数据尺寸超过 20 亿像素时拒绝，防止异常文件

        public static ImageInfo Load(string path)
        {
            if (string.IsNullOrEmpty(path)) throw new ImageLoadException("没有指定图片文件");
            string full;
            try { full = Path.GetFullPath(path); }
            catch { full = path; }
            if (!File.Exists(full)) throw new ImageLoadException("文件不存在或已被移动");
            if (!ImageFormats.IsSupportedExt(Path.GetExtension(full))) throw new ImageLoadException("这不是受支持的图片格式");
            FileInfo fi;
            try { fi = new FileInfo(full); }
            catch { throw new ImageLoadException("无法访问此文件"); }
            long fileSize = 0;
            DateTime modified = DateTime.MinValue;
            try { fileSize = fi.Length; modified = fi.LastWriteTime; } catch { }

            string ext = Path.GetExtension(full).ToLowerInvariant();
            try
            {
                ImageInfo info;
                if (ext == ".qoi") info = DecodeQoi(full);
                else if (ext == ".ff") info = DecodeFarbfeld(full);
                else if (ext == ".ppm" || ext == ".pgm" || ext == ".pbm" || ext == ".pnm") info = DecodePnm(full);
                else if (ext == ".tga") info = DecodeTga(full);
                else info = DecodeWic(full);
                info.FilePath = full;
                info.FileName = Path.GetFileName(full);
                info.Extension = ext.TrimStart('.');
                info.FileSize = fileSize;
                info.Modified = modified;
                if (info.OriginalPixelWidth <= 0 || info.OriginalPixelHeight <= 0)
                {
                    info.OriginalPixelWidth = info.PixelWidth;
                    info.OriginalPixelHeight = info.PixelHeight;
                }
                return info;
            }
            catch (ImageLoadException) { throw; }
            catch (OutOfMemoryException)
            {
                Diag.Log("LOAD_OOM {0}", full);
                throw new ImageLoadException("图片尺寸过大，内存不足");
            }
            catch (UnauthorizedAccessException)
            {
                Diag.Log("LOAD_DENIED {0}", full);
                throw new ImageLoadException("没有权限读取此文件");
            }
            catch (IOException ex)
            {
                Diag.Log("LOAD_IO {0} {1}", full, ex.Message);
                throw new ImageLoadException("读取文件失败，文件可能正被占用或已损坏");
            }
            catch (Exception ex)
            {
                Diag.Log("LOAD_FAIL {0} {1}: {2}", full, ex.GetType().Name, ex.Message);
                throw new ImageLoadException("无法解码这张图片，文件可能已损坏或格式不受支持");
            }
        }

        // ============================================================ WIC / WPF 系统解码
        private static bool IsJpegExt(string ext)
        {
            return ext == ".jpg" || ext == ".jpeg" || ext == ".jpe" || ext == ".jfif" || ext == ".jif";
        }

        private static BitmapFrame SelectWicFrame(BitmapDecoder decoder, string ext)
        {
            BitmapFrame frame = decoder.Frames[0];
            if (ext == ".ico" || ext == ".cur")
            {
                long bestArea = 0;
                for (int i = 0; i < decoder.Frames.Count; i++)
                {
                    BitmapFrame f = decoder.Frames[i];
                    long area = (long)f.PixelWidth * f.PixelHeight;
                    if (area > bestArea || i == 0 && bestArea == 0)
                    {
                        bestArea = area;
                        frame = f;
                    }
                }
            }
            return frame;
        }

        // 以 OnDemand 方式探测尺寸/元数据（不解码整幅像素）；JPEG 元数据头损坏时剥离有问题的 APP 段后重试。
        private static BitmapDecoder OpenProbeDecoder(string full, string ext, out Stream stream, out byte[] sanitizedBytes)
        {
            sanitizedBytes = null;
            Stream s = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, FileOptions.SequentialScan);
            try
            {
                BitmapDecoder decoder = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
                stream = s;
                return decoder;
            }
            catch (Exception ex)
            {
                s.Dispose();
                Diag.Log("WIC_CREATE_FAIL {0} {1}: {2}", ext, ex.GetType().Name, ex.Message);
                Exception first = ex;
                if (IsJpegExt(ext))
                {
                    for (int level = 1; level <= 2; level++)
                    {
                        byte[] clean = BuildSanitizedJpeg(full, level);
                        if (clean == null) continue;
                        MemoryStream ms = new MemoryStream(clean, false);
                        try
                        {
                            BitmapDecoder decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
                            sanitizedBytes = clean;
                            stream = ms;
                            Diag.Log("WIC_SANITIZE_OK ext={0} level={1} bytes={2}", ext, level, clean.Length);
                            return decoder;
                        }
                        catch (Exception ex2)
                        {
                            ms.Dispose();
                            Diag.Log("WIC_SANITIZE_FAIL level={0} {1}: {2}", level, ex2.GetType().Name, ex2.Message);
                        }
                    }
                }
                throw MapWicException(first);
            }
        }

        // 生成去掉可疑元数据段的 JPEG 内存副本：level 1 去掉 Photoshop APP13 / COM（常见空 Photoshop 头导致 WIC 报元数据损坏）；
        // level 2 再去掉所有 APPn。保留图像数据与 EXIF（level 1）。
        private static byte[] BuildSanitizedJpeg(string full, int level)
        {
            byte[] d;
            try { d = File.ReadAllBytes(full); }
            catch { return null; }
            if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8) return null;
            bool dropped = false;
            MemoryStream ms = new MemoryStream(d.Length);
            try
            {
                ms.WriteByte(0xFF); ms.WriteByte(0xD8);
                int p = 2;
                while (p < d.Length - 1)
                {
                    if (d[p] != 0xFF) return null;
                    int start = p;
                    while (p < d.Length && d[p] == 0xFF) p++;
                    if (p >= d.Length) return null;
                    byte m = d[p]; p++;
                    if (m == 0x00) return null;
                    if (m == 0xDA)
                    {
                        if (p + 2 > d.Length) return null;
                        int sosLen = (d[p] << 8) | d[p + 1];
                        if (sosLen < 2 || p + sosLen > d.Length) return null;
                        ms.Write(d, start, d.Length - start);
                        if (!dropped) return null;
                        return ms.ToArray();
                    }
                    if (m == 0xD8 || m == 0xD9 || (m >= 0xD0 && m <= 0xD7))
                    {
                        ms.Write(d, start, p - start);
                        continue;
                    }
                    if (p + 2 > d.Length) return null;
                    int len = (d[p] << 8) | d[p + 1];
                    if (len < 2 || p + len > d.Length) return null;
                    bool drop = (level == 1) ? (m == 0xED || m == 0xFE) : ((m >= 0xE0 && m <= 0xEF) || m == 0xFE);
                    if (drop) dropped = true;
                    else ms.Write(d, start, p + len - start);
                    p += len;
                }
                return null;
            }
            catch { return null; }
            finally { ms.Dispose(); }
        }

        private static BitmapDecoder CreateLoadedDecoder(string full, byte[] sanitizedBytes)
        {
            try
            {
                if (sanitizedBytes != null)
                {
                    using (MemoryStream ms = new MemoryStream(sanitizedBytes, false))
                    {
                        return BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    }
                }
                using (FileStream fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, FileOptions.SequentialScan))
                {
                    return BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                }
            }
            catch (Exception ex)
            {
                Diag.Log("WIC_LOADED_FAIL {0}: {1}", ex.GetType().Name, ex.Message);
                throw MapWicException(ex);
            }
        }

        private static BitmapDecoder CreateLoadedDecoderSmart(string full, string ext, ref byte[] sanitizedBytes)
        {
            try { return CreateLoadedDecoder(full, sanitizedBytes); }
            catch (ImageLoadException)
            {
                if (sanitizedBytes == null && IsJpegExt(ext))
                {
                    for (int level = 1; level <= 2; level++)
                    {
                        byte[] clean = BuildSanitizedJpeg(full, level);
                        if (clean == null) continue;
                        try
                        {
                            BitmapDecoder d = CreateLoadedDecoder(full, clean);
                            sanitizedBytes = clean;
                            Diag.Log("WIC_SANITIZE_OK ext={0} level={1} bytes={2}", ext, level, clean.Length);
                            return d;
                        }
                        catch (ImageLoadException) { }
                    }
                }
                throw;
            }
        }

        // 超大图走 BitmapImage + DecodePixelWidth，由 WIC 直接按目标尺寸解码，避免先展开整幅原图占满内存。
        private static BitmapSource DecodeScaledBitmap(string full, byte[] sanitizedBytes, int targetWidth)
        {
            string ext = Path.GetExtension(full).ToLowerInvariant();
            Stream src = null;
            try
            {
                if (sanitizedBytes != null) src = new MemoryStream(sanitizedBytes, false);
                else src = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, FileOptions.SequentialScan);
                return DecodeScaledOnce(src, targetWidth);
            }
            catch (OutOfMemoryException)
            {
                throw new ImageLoadException("图片尺寸过大，内存不足");
            }
            catch (Exception ex)
            {
                Diag.Log("WIC_DOWNSCALE_FAIL {0}: {1}", ex.GetType().Name, ex.Message);
                if (sanitizedBytes == null && IsJpegExt(ext))
                {
                    for (int level = 1; level <= 2; level++)
                    {
                        byte[] clean = BuildSanitizedJpeg(full, level);
                        if (clean == null) continue;
                        try
                        {
                            using (MemoryStream ms = new MemoryStream(clean, false))
                            {
                                BitmapSource bs = DecodeScaledOnce(ms, targetWidth);
                                Diag.Log("WIC_SANITIZE_OK ext={0} level={1} bytes={2}", ext, level, clean.Length);
                                return bs;
                            }
                        }
                        catch (Exception) { }
                    }
                }
                throw MapWicException(ex);
            }
            finally
            {
                if (src != null) src.Dispose();
            }
        }

        private static BitmapSource DecodeScaledOnce(Stream src, int targetWidth)
        {
            BitmapImage bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.StreamSource = src;
            bi.DecodePixelWidth = Math.Max(1, targetWidth);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }

        private static ImageInfo DecodeWic(string full)
        {
            string ext = Path.GetExtension(full).ToLowerInvariant();
            Stream probeStream = null;
            BitmapDecoder probe = null;
            byte[] sanitizedBytes = null;
            try
            {
                probe = OpenProbeDecoder(full, ext, out probeStream, out sanitizedBytes);
                if (probe.Frames == null || probe.Frames.Count == 0) throw new ImageLoadException("图片中没有可显示的图像帧");
                int frameCount = probe.Frames.Count;
                BitmapFrame probeFrame = SelectWicFrame(probe, ext);
                int rawW = probeFrame.PixelWidth, rawH = probeFrame.PixelHeight;
                if (rawW <= 0 || rawH <= 0) throw new ImageLoadException("图片尺寸无效");
                long totalPixels = (long)rawW * rawH;
                if (totalPixels > MaxSourcePixels) throw new ImageLoadException("图片尺寸过大，无法在当前内存中查看");
                bool downscaled = totalPixels > MaxPixels;

                BitmapMetadata md = probeFrame.Metadata as BitmapMetadata;
                int orientation = 1;
                if (md != null)
                {
                    object ov = QueryRoot(md, 274);
                    orientation = (int)Math.Round(ObjToDouble(ov, 1.0));
                    if (orientation < 1 || orientation > 8) orientation = 1;
                }
                double dpiX = 0, dpiY = 0;
                try { dpiX = probeFrame.DpiX; dpiY = probeFrame.DpiY; } catch { }
                if (dpiX <= 0.5 || dpiX > 100000) dpiX = 0;
                if (dpiY <= 0.5 || dpiY > 100000) dpiY = 0;
                string codecName = "";
                try { if (probe.CodecInfo != null) codecName = probe.CodecInfo.FriendlyName ?? ""; } catch { }
                string sanitizedNote = sanitizedBytes != null ? "（已自动跳过损坏的元数据段）" : "";

                if (!downscaled)
                {
                    // 常规尺寸：关闭探测流，以 OnLoad 正式解码当前帧
                    probeStream.Dispose(); probeStream = null;
                    BitmapDecoder decoder = CreateLoadedDecoderSmart(full, ext, ref sanitizedBytes);
                    if (decoder.Frames == null || decoder.Frames.Count == 0) throw new ImageLoadException("图片中没有可显示的图像帧");
                    sanitizedNote = sanitizedBytes != null ? "（已自动跳过损坏的元数据段）" : "";
                    frameCount = decoder.Frames.Count;
                    BitmapFrame frame = SelectWicFrame(decoder, ext);
                    md = frame.Metadata as BitmapMetadata;
                    BitmapSource normalized = ApplyOrientation(frame, orientation);
                    try { normalized.Freeze(); } catch { }

                    ImageInfo info = new ImageInfo();
                    info.Bitmap = normalized;
                    info.PixelWidth = normalized.PixelWidth;
                    info.PixelHeight = normalized.PixelHeight;
                    info.RawPixelWidth = rawW;
                    info.RawPixelHeight = rawH;
                    info.BitsPerPixel = frame.Format.BitsPerPixel;
                    info.HasAlpha = IsAlphaFormat(frame.Format);
                    info.PixelText = DescribePixelFormat(frame.Format);
                    info.FrameCount = frameCount;
                    info.DpiX = dpiX;
                    info.DpiY = dpiY;
                    info.ExifOrientation = orientation;
                    info.CodecName = codecName;
                    info.FormatLabel = FormatLabel(ext, codecName);
                    info.FormatFriendly = FormatFriendly(ext, codecName, info.FormatLabel);
                    if (md != null) ExtractExif(md, info);
                    Diag.Log("WIC_OK ext={0} codec=\"{1}\" raw={2}x{3} view={4}x{5} ori={6} fmt={7} frames={8}{9}",
                        ext, codecName, rawW, rawH, info.PixelWidth, info.PixelHeight, orientation, info.PixelText, frameCount, sanitizedNote);
                    return info;
                }
                else
                {
                    // 超大图：按面积等比缩小到约 4800 万像素内，由 WIC 直接缩放到目标宽度解码
                    double scale = Math.Sqrt((double)MaxScaledDecodePixels / (double)totalPixels);
                    int targetW = Math.Max(1, (int)Math.Round(rawW * scale));
                    BitmapSource scaled = DecodeScaledBitmap(full, sanitizedBytes, targetW);
                    int decW = scaled.PixelWidth, decH = scaled.PixelHeight;
                    BitmapSource normalized = ApplyOrientation(scaled, orientation);
                    try { normalized.Freeze(); } catch { }

                    ImageInfo info = new ImageInfo();
                    info.Bitmap = normalized;
                    info.PixelWidth = normalized.PixelWidth;
                    info.PixelHeight = normalized.PixelHeight;
                    info.RawPixelWidth = rawW;
                    info.RawPixelHeight = rawH;
                    info.IsDownscaled = true;
                    info.OriginalPixelWidth = (orientation >= 5 ? rawH : rawW);
                    info.OriginalPixelHeight = (orientation >= 5 ? rawW : rawH);
                    info.BitsPerPixel = scaled.Format.BitsPerPixel;
                    info.HasAlpha = IsAlphaFormat(scaled.Format);
                    info.PixelText = DescribePixelFormat(scaled.Format);
                    info.FrameCount = frameCount;
                    info.DpiX = dpiX;
                    info.DpiY = dpiY;
                    info.ExifOrientation = orientation;
                    info.CodecName = codecName;
                    info.FormatLabel = FormatLabel(ext, codecName);
                    info.FormatFriendly = FormatFriendly(ext, codecName, info.FormatLabel);
                    if (md != null) ExtractExif(md, info);
                    Diag.Log("WIC_OK ext={0} codec=\"{1}\" raw={2}x{3} view={4}x{5} ori={6} fmt={7} frames={8}{9}",
                        ext, codecName, rawW, rawH, info.PixelWidth, info.PixelHeight, orientation, info.PixelText, frameCount, sanitizedNote);
                    Diag.Log("WIC_DOWNSCALE ext={0} raw={1}x{2} decoded={3}x{4} targetW={5} pixels={6:0.0}MP->{7:0.0}MP",
                        ext, rawW, rawH, decW, decH, targetW, totalPixels / 1000000.0, (double)decW * decH / 1000000.0);
                    probeStream.Dispose(); probeStream = null;
                    return info;
                }
            }
            finally
            {
                if (probeStream != null) try { probeStream.Dispose(); } catch { }
            }
        }

        private static ImageLoadException MapWicException(Exception ex)
        {
            if (ex is FileNotFoundException || ex is DirectoryNotFoundException) return new ImageLoadException("文件不存在或已被移动");
            if (ex is UnauthorizedAccessException) return new ImageLoadException("没有权限读取此文件");
            if (ex is OutOfMemoryException) return new ImageLoadException("图片尺寸过大，内存不足");
            if (ex is NotSupportedException) return new ImageLoadException("系统缺少这种图片格式的解码组件，或文件已损坏");
            if (ex is FileFormatException) return new ImageLoadException("图片文件已损坏或不是有效的图片");
            return new ImageLoadException("无法解码这张图片，系统可能缺少该格式的解码组件");
        }

        private static BitmapSource ApplyOrientation(BitmapSource src, int o)
        {
            if (o <= 1 || o > 8) return src;
            double w = src.PixelWidth, h = src.PixelHeight;
            Matrix m;
            switch (o)
            {
                case 2: m = new Matrix(-1, 0, 0, 1, w, 0); break;
                case 3: m = new Matrix(-1, 0, 0, -1, w, h); break;
                case 4: m = new Matrix(1, 0, 0, -1, 0, h); break;
                case 5: m = new Matrix(0, 1, 1, 0, 0, 0); break;
                case 6: m = new Matrix(0, 1, -1, 0, h, 0); break;
                case 7: m = new Matrix(0, -1, -1, 0, h, w); break;
                case 8: m = new Matrix(0, -1, 1, 0, 0, w); break;
                default: return src;
            }
            TransformedBitmap tb = new TransformedBitmap(src, new MatrixTransform(m));
            tb.Freeze();
            return tb;
        }

        private static bool IsAlphaFormat(PixelFormat f)
        {
            string n = f.ToString();
            return n.IndexOf("Bgra", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Rgba", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Prgba", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Argb", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("RgbA", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string DescribePixelFormat(PixelFormat fmt)
        {
            string n = fmt.ToString();
            int bpp = fmt.BitsPerPixel;
            if (n.StartsWith("Indexed", StringComparison.OrdinalIgnoreCase)) return "索引色 " + bpp + " 位";
            if (n == "BlackWhite") return "黑白 1 位";
            if (n == "Gray8") return "灰度 8 位";
            if (n == "Gray16") return "灰度 16 位";
            if (n == "Gray32Float") return "灰度 32 位浮点";
            if (n == "Bgr24") return "RGB 24 位";
            if (n == "Bgr32") return "RGB 32 位";
            if (n == "Bgra32" || n == "Pbgra32") return "RGBA 32 位";
            if (n == "Rgb48") return "RGB 48 位";
            if (n == "Rgba64" || n == "Prgba64") return "RGBA 64 位";
            if (n == "Rgba128Float" || n == "Prgba128Float") return "RGBA 128 位浮点";
            if (n == "Rgb128Float") return "RGB 128 位浮点";
            if (n == "Cmyk32") return "CMYK 32 位";
            if (IsAlphaFormat(fmt)) return n + " · " + bpp + " 位";
            return n + " · " + bpp + " 位";
        }

        private static string FormatLabel(string ext, string codecName)
        {
            ext = ext.TrimStart('.').ToLowerInvariant();
            switch (ext)
            {
                case "jpg": case "jpeg": case "jpe": case "jfif": case "jif": return "JPEG";
                case "png": return "PNG";
                case "apng": return "APNG";
                case "webp": return "WebP";
                case "avif": return "AVIF";
                case "heic": case "heif": case "hif": return "HEIC";
                case "jxl": return "JXL";
                case "jxr": case "wdp": case "hdp": return "JPEG XR";
                case "bmp": case "dib": return "BMP";
                case "gif": return "GIF";
                case "tif": case "tiff": return "TIFF";
                case "ico": return "ICO";
                case "cur": return "CUR";
                case "dds": return "DDS";
                case "dng": return "DNG";
                case "cr2": return "CR2";
                case "nef": return "NEF";
                case "arw": return "ARW";
                case "orf": return "ORF";
                case "rw2": return "RW2";
                case "raf": return "RAF";
                case "pef": return "PEF";
                case "srw": return "SRW";
            }
            if (!string.IsNullOrEmpty(codecName))
            {
                string c = codecName.Replace("Microsoft", "").Replace("Decoder", "").Trim();
                if (c.Length > 0) return c.ToUpperInvariant();
            }
            return ext.ToUpperInvariant();
        }

        private static string FormatFriendly(string ext, string codecName, string label)
        {
            ext = ext.TrimStart('.').ToLowerInvariant();
            switch (ext)
            {
                case "jpg": case "jpeg": case "jpe": case "jfif": case "jif": return "JPEG 图像";
                case "png": return "PNG 图像";
                case "apng": return "APNG 动图（显示首帧）";
                case "webp": return "WebP 图像";
                case "avif": return "AVIF 图像";
                case "heic": case "heif": case "hif": return "HEIF / HEIC 图像";
                case "jxl": return "JPEG XL 图像";
                case "jxr": case "wdp": case "hdp": return "JPEG XR 图像";
                case "bmp": case "dib": return "Windows 位图";
                case "gif": return "GIF 图像（显示首帧）";
                case "tif": case "tiff": return "TIFF 图像";
                case "ico": return "Windows 图标";
                case "cur": return "Windows 光标";
                case "dds": return "DirectDraw Surface";
                case "dng": return "Adobe DNG 原始图像";
                case "cr2": return "Canon CR2 原始图像";
                case "nef": return "Nikon NEF 原始图像";
                case "arw": return "Sony ARW 原始图像";
                case "orf": return "Olympus ORF 原始图像";
                case "rw2": return "Panasonic RW2 原始图像";
                case "raf": return "Fujifilm RAF 原始图像";
                case "pef": return "Pentax PEF 原始图像";
                case "srw": return "Samsung SRW 原始图像";
            }
            if (!string.IsNullOrEmpty(codecName)) return codecName + "（" + label + "）";
            return label + " 图像";
        }

        // ============================================================ EXIF
        private static object Query(BitmapMetadata md, params string[] paths)
        {
            if (md == null) return null;
            for (int i = 0; i < paths.Length; i++)
            {
                try
                {
                    object v = md.GetQuery(paths[i]);
                    if (v != null) return v;
                }
                catch { }
            }
            return null;
        }

        private static object QueryRoot(BitmapMetadata md, int tag)
        {
            return Query(md,
                "/app1/ifd/{ushort=" + tag + "}",
                "/ifd/{ushort=" + tag + "}",
                "/{ushort=" + tag + "}");
        }

        private static object QueryExif(BitmapMetadata md, int tag)
        {
            return Query(md,
                "/app1/ifd/exif/{ushort=" + tag + "}",
                "/ifd/exif/{ushort=" + tag + "}",
                "/exif/{ushort=" + tag + "}");
        }

        private static string CleanText(object v)
        {
            string s = v as string;
            if (s == null) return null;
            s = s.Replace("\0", "").Trim();
            return s.Length == 0 ? null : s;
        }

        private static string CleanDateTime(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = s.Trim().Replace("\0", "");
            if (s.Length >= 10 && s[4] == ':' && s[7] == ':')
                s = s.Substring(0, 4) + "-" + s.Substring(5, 2) + "-" + s.Substring(8);
            if (s.StartsWith("0000", StringComparison.Ordinal)) return null;
            return s;
        }

        private static double[] NumericArray(object v)
        {
            if (v == null) return null;
            if (v is ushort[])
            {
                ushort[] a = (ushort[])v; double[] r = new double[a.Length];
                for (int i = 0; i < a.Length; i++) r[i] = a[i];
                return r;
            }
            if (v is int[])
            {
                int[] a = (int[])v; double[] r = new double[a.Length];
                for (int i = 0; i < a.Length; i++) r[i] = a[i];
                return r;
            }
            if (v is uint[])
            {
                uint[] a = (uint[])v; double[] r = new double[a.Length];
                for (int i = 0; i < a.Length; i++) r[i] = a[i];
                return r;
            }
            if (v is long[])
            {
                long[] a = (long[])v; double[] r = new double[a.Length];
                for (int i = 0; i < a.Length; i++) r[i] = a[i];
                return r;
            }
            if (v is ulong[])
            {
                ulong[] a = (ulong[])v; double[] r = new double[a.Length];
                for (int i = 0; i < a.Length; i++) r[i] = a[i];
                return r;
            }
            if (v is float[])
            {
                float[] a = (float[])v; double[] r = new double[a.Length];
                for (int i = 0; i < a.Length; i++) r[i] = a[i];
                return r;
            }
            if (v is double[])
            {
                double[] a = (double[])v; double[] r = new double[a.Length];
                Array.Copy(a, r, a.Length);
                return r;
            }
            if (v is byte[])
            {
                byte[] a = (byte[])v; double[] r = new double[a.Length];
                for (int i = 0; i < a.Length; i++) r[i] = a[i];
                return r;
            }
            if (v is IConvertible)
            {
                try { return new double[] { Convert.ToDouble(v, CultureInfo.InvariantCulture) }; }
                catch { return null; }
            }
            return null;
        }

        private static double ObjToDouble(object v, double fallback)
        {
            double[] a = NumericArray(v);
            if (a == null || a.Length == 0) return fallback;
            if (a.Length >= 2 && (v is Array))
            {
                // 单值有理数（例如 1/250）以 [分子, 分母] 返回；整型数组表示多个值
                bool rational = !(v is byte[]);
                if (rational && !(v is float[]) && !(v is double[]))
                {
                    if (a.Length == 2)
                    {
                        if (a[1] == 0) return fallback;
                        // ISO 等可能在部分解码器里也返回两元素，但本方法只用于标量/有理数
                        return a[0] / a[1];
                    }
                    return a[0];
                }
            }
            return a[0];
        }

        private static double RationalValue(object v, double fallback)
        {
            double[] a = NumericArray(v);
            if (a == null || a.Length == 0) return fallback;
            if (a.Length >= 2)
            {
                if (a[1] == 0) return fallback;
                return a[0] / a[1];
            }
            return a[0];
        }

        private static long FirstLong(object v, long fallback)
        {
            double[] a = NumericArray(v);
            if (a == null || a.Length == 0) return fallback;
            return (long)Math.Round(a[0]);
        }

        private static void ExtractExif(BitmapMetadata md, ImageInfo info)
        {
            List<KeyValuePair<string, string>> rows = info.Exif;
            CultureInfo inv = CultureInfo.InvariantCulture;
            try
            {
                string make = CleanText(QueryRoot(md, 271));
                string model = CleanText(QueryRoot(md, 272));
                string camera = null;
                if (!string.IsNullOrEmpty(make) && !string.IsNullOrEmpty(model))
                {
                    if (model.StartsWith(make, StringComparison.OrdinalIgnoreCase)) camera = model;
                    else camera = make + " " + model;
                }
                else if (!string.IsNullOrEmpty(model)) camera = model;
                else if (!string.IsNullOrEmpty(make)) camera = make;
                if (camera != null) rows.Add(new KeyValuePair<string, string>("相机", camera));

                string lens = CleanText(QueryExif(md, 42036));
                if (!string.IsNullOrEmpty(lens)) rows.Add(new KeyValuePair<string, string>("镜头", lens));

                string date = CleanDateTime(CleanText(QueryExif(md, 36867)));
                if (string.IsNullOrEmpty(date)) date = CleanDateTime(CleanText(QueryExif(md, 36868)));
                if (string.IsNullOrEmpty(date)) date = CleanDateTime(CleanText(QueryRoot(md, 306)));
                if (!string.IsNullOrEmpty(date)) rows.Add(new KeyValuePair<string, string>("拍摄时间", date));

                object expObj = QueryExif(md, 33434);
                double exp = RationalValue(expObj, -1);
                if (exp > 0)
                {
                    string s;
                    if (exp >= 1.0) s = exp.ToString("0.##", inv) + " s";
                    else s = "1/" + Math.Max(1, (int)Math.Round(1.0 / exp)).ToString(inv) + " s";
                    rows.Add(new KeyValuePair<string, string>("曝光时间", s));
                }

                double fnum = RationalValue(QueryExif(md, 33437), -1);
                if (fnum > 0) rows.Add(new KeyValuePair<string, string>("光圈", "f/" + fnum.ToString("0.#", inv)));

                object isoObj = QueryExif(md, 34855);
                if (isoObj != null)
                {
                    double[] isoArr = NumericArray(isoObj);
                    if (isoArr != null && isoArr.Length > 0)
                    {
                        double iso = isoArr[0];
                        if (isoArr.Length == 2 && isoArr[1] > 0 && isoArr[0] > 100) iso = isoArr[0] / isoArr[1];
                        rows.Add(new KeyValuePair<string, string>("ISO", Math.Round(iso).ToString("0", inv)));
                    }
                }

                double focal = RationalValue(QueryExif(md, 37386), -1);
                if (focal > 0) rows.Add(new KeyValuePair<string, string>("焦距", focal.ToString("0.#", inv) + " mm"));

                long focal35 = FirstLong(QueryExif(md, 41989), -1);
                if (focal35 > 0) rows.Add(new KeyValuePair<string, string>("等效焦距", focal35.ToString(inv) + " mm"));

                object biasObj = QueryExif(md, 37380);
                if (biasObj != null)
                {
                    double[] ba = NumericArray(biasObj);
                    double bias = ba != null && ba.Length >= 2 && ba[1] != 0 ? ba[0] / ba[1] : (ba != null && ba.Length > 0 ? ba[0] : 0);
                    if (Math.Abs(bias) > 1e-6)
                    {
                        string bs = bias.ToString("0.#", inv) + " EV";
                        if (bias > 0) bs = "+" + bs;
                        rows.Add(new KeyValuePair<string, string>("曝光补偿", bs));
                    }
                    else if (ba != null) rows.Add(new KeyValuePair<string, string>("曝光补偿", "0 EV"));
                }

                long wb = FirstLong(QueryExif(md, 41987), -1);
                if (wb == 0) rows.Add(new KeyValuePair<string, string>("白平衡", "自动"));
                else if (wb == 1) rows.Add(new KeyValuePair<string, string>("白平衡", "手动"));

                long flash = FirstLong(QueryExif(md, 37385), -1);
                if (flash >= 0) rows.Add(new KeyValuePair<string, string>("闪光灯", (flash & 1) != 0 ? "已闪光" : "未闪光"));

                long cs = FirstLong(QueryExif(md, 40961), -1);
                if (cs == 1) rows.Add(new KeyValuePair<string, string>("色彩空间", "sRGB"));
                else if (cs == 2) rows.Add(new KeyValuePair<string, string>("色彩空间", "Adobe RGB"));
                else if (cs == 65535) rows.Add(new KeyValuePair<string, string>("色彩空间", "未校准"));

                string software = CleanText(QueryRoot(md, 305));
                if (!string.IsNullOrEmpty(software)) rows.Add(new KeyValuePair<string, string>("处理软件", software));
            }
            catch (Exception ex)
            {
                Diag.Log("EXIF_ERR {0}: {1}", ex.GetType().Name, ex.Message);
            }
        }

        // ============================================================ 自研轻量解码：QOI / FARBFELD / PNM / TGA
        private static ImageInfo MakeCustomInfo(string path, BitmapSource bmp, string label, string friendly, string pixelText, int bpp, bool hasAlpha, double dpi)
        {
            ImageInfo info = new ImageInfo();
            info.Bitmap = bmp;
            info.PixelWidth = bmp.PixelWidth;
            info.PixelHeight = bmp.PixelHeight;
            info.RawPixelWidth = bmp.PixelWidth;
            info.RawPixelHeight = bmp.PixelHeight;
            info.BitsPerPixel = bpp;
            info.PixelText = pixelText;
            info.HasAlpha = hasAlpha;
            info.FrameCount = 1;
            info.DpiX = dpi;
            info.DpiY = dpi;
            info.ExifOrientation = 1;
            info.FormatLabel = label;
            info.FormatFriendly = friendly;
            info.CodecName = "PurePic 内置解码";
            info.FilePath = path;
            return info;
        }

        private static BitmapSource MakeBgra(byte[] pixels, int w, int h)
        {
            BitmapSource bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            bmp.Freeze();
            return bmp;
        }

        private static int ReadBE32(byte[] d, int o)
        {
            return (d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3];
        }

        private static int ReadLE16(byte[] d, int o)
        {
            return d[o] | (d[o + 1] << 8);
        }

        private static void ValidateDims(long w, long h)
        {
            if (w <= 0 || h <= 0 || w > 100000 || h > 100000 || w * h > MaxPixels)
                throw new ImageLoadException("图片尺寸无效或过大");
        }

        private static ImageInfo DecodeQoi(string path)
        {
            byte[] d = File.ReadAllBytes(path);
            if (d.Length < 22 || d[0] != 'q' || d[1] != 'o' || d[2] != 'i' || d[3] != 'f')
                throw new ImageLoadException("QOI 图片文件损坏");
            int w = ReadBE32(d, 4), h = ReadBE32(d, 8);
            ValidateDims(w, h);
            int channels = d[12];
            if (channels != 3 && channels != 4) throw new ImageLoadException("QOI 图片文件损坏");
            long total = (long)w * h;
            byte[] px = new byte[total * 4];
            byte[] index = new byte[64 * 4];
            int cr = 0, cg = 0, cb = 0, ca = 255;
            int p = 14;
            int run = 0;
            long di = 0;
            byte[] cur = new byte[4];
            for (long i = 0; i < total; i++)
            {
                if (run > 0)
                {
                    run--;
                }
                else
                {
                    if (p >= d.Length) throw new ImageLoadException("QOI 图片数据不完整");
                    int b1 = d[p++];
                    if (b1 == 0xFE)
                    {
                        if (p + 3 > d.Length) throw new ImageLoadException("QOI 图片数据不完整");
                        cr = d[p++]; cg = d[p++]; cb = d[p++];
                    }
                    else if (b1 == 0xFF)
                    {
                        if (p + 4 > d.Length) throw new ImageLoadException("QOI 图片数据不完整");
                        cr = d[p++]; cg = d[p++]; cb = d[p++]; ca = d[p++];
                    }
                    else
                    {
                        int tag = b1 >> 6;
                        if (tag == 0)
                        {
                            int idx = (b1 & 63) * 4;
                            cr = index[idx]; cg = index[idx + 1]; cb = index[idx + 2]; ca = index[idx + 3];
                        }
                        else if (tag == 1)
                        {
                            cr = (cr + ((b1 >> 4) & 3) - 2) & 255;
                            cg = (cg + ((b1 >> 2) & 3) - 2) & 255;
                            cb = (cb + (b1 & 3) - 2) & 255;
                        }
                        else if (tag == 2)
                        {
                            if (p >= d.Length) throw new ImageLoadException("QOI 图片数据不完整");
                            int b2 = d[p++];
                            int vg = (b1 & 63) - 32;
                            cr = (cr + vg + ((b2 >> 4) & 15) - 8) & 255;
                            cg = (cg + vg) & 255;
                            cb = (cb + vg + (b2 & 15) - 8) & 255;
                        }
                        else
                        {
                            run = b1 & 63;
                        }
                    }
                    int hash = ((cr * 3) + (cg * 5) + (cb * 7) + (ca * 11)) % 64;
                    index[hash * 4] = (byte)cr; index[hash * 4 + 1] = (byte)cg;
                    index[hash * 4 + 2] = (byte)cb; index[hash * 4 + 3] = (byte)ca;
                }
                px[di] = (byte)cb; px[di + 1] = (byte)cg; px[di + 2] = (byte)cr;
                px[di + 3] = channels == 4 ? (byte)ca : (byte)255;
                di += 4;
            }
            BitmapSource bmp = MakeBgra(px, w, h);
            Diag.Log("QOI_OK {0}x{1} ch={2}", w, h, channels);
            return MakeCustomInfo(path, bmp, "QOI", "Quite OK Image", channels == 4 ? "RGBA 32 位" : "RGB 24 位", channels * 8, channels == 4, 0);
        }

        private static ImageInfo DecodeFarbfeld(string path)
        {
            byte[] d = File.ReadAllBytes(path);
            if (d.Length < 16 || d[0] != 'f' || d[1] != 'a' || d[2] != 'r' || d[3] != 'b' || d[4] != 'f' || d[5] != 'e' || d[6] != 'l' || d[7] != 'd')
                throw new ImageLoadException("FARBFELD 图片文件损坏");
            int w = ReadBE32(d, 8), h = ReadBE32(d, 12);
            ValidateDims(w, h);
            long total = (long)w * h;
            if (d.Length < 16 + total * 8) throw new ImageLoadException("FARBFELD 图片数据不完整");
            byte[] px = new byte[total * 4];
            long si = 16, di = 0;
            for (long i = 0; i < total; i++, si += 8, di += 4)
            {
                px[di] = d[si + 4];     // B high byte
                px[di + 1] = d[si + 2]; // G
                px[di + 2] = d[si];     // R
                px[di + 3] = d[si + 6]; // A
            }
            BitmapSource bmp = MakeBgra(px, w, h);
            Diag.Log("FF_OK {0}x{1}", w, h);
            return MakeCustomInfo(path, bmp, "FARBFELD", "Farbfeld 图像", "RGBA 64 位（显示为 8 位）", 64, true, 0);
        }

        private sealed class PnmReader
        {
            private readonly byte[] _d;
            private int _p;
            public PnmReader(byte[] d) { _d = d; }

            private static bool IsWs(byte b) { return b == 32 || b == 9 || b == 10 || b == 13 || b == 11 || b == 12; }

            public string NextToken()
            {
                while (_p < _d.Length)
                {
                    byte b = _d[_p];
                    if (IsWs(b)) { _p++; continue; }
                    if (b == '#') { while (_p < _d.Length && _d[_p] != 10 && _d[_p] != 13) _p++; continue; }
                    break;
                }
                if (_p >= _d.Length) return null;
                int s = _p;
                while (_p < _d.Length && !IsWs(_d[_p]) && _d[_p] != '#') _p++;
                return System.Text.Encoding.ASCII.GetString(_d, s, _p - s);
            }

            public char NextBitChar()
            {
                while (_p < _d.Length)
                {
                    byte b = _d[_p];
                    if (IsWs(b)) { _p++; continue; }
                    if (b == '#') { while (_p < _d.Length && _d[_p] != 10 && _d[_p] != 13) _p++; continue; }
                    _p++;
                    return (char)b;
                }
                return '\0';
            }

            public void SkipSingleWhitespace()
            {
                if (_p >= _d.Length) return;
                if (_d[_p] == 13)
                {
                    _p++;
                    if (_p < _d.Length && _d[_p] == 10) _p++;
                }
                else if (_d[_p] == 10 || _d[_p] == 32 || _d[_p] == 9) _p++;
            }

            public int ReadByte() { if (_p >= _d.Length) throw new ImageLoadException("PNM 图片数据不完整"); return _d[_p++]; }
            public int ReadBE16() { int hi = ReadByte(); int lo = ReadByte(); return (hi << 8) | lo; }
        }

        private static ImageInfo DecodePnm(string path)
        {
            byte[] d = File.ReadAllBytes(path);
            PnmReader r = new PnmReader(d);
            string magic = r.NextToken();
            if (magic == null || magic.Length != 2 || magic[0] != 'P') throw new ImageLoadException("PNM 图片文件损坏");
            int type = magic[1] - '0';
            if (type < 1 || type > 6) throw new ImageLoadException("PNM 图片文件损坏");
            int w = ParseAsciiInt(r.NextToken(), "PNM 宽度");
            int h = ParseAsciiInt(r.NextToken(), "PNM 高度");
            ValidateDims(w, h);
            int maxval = 1;
            if (type != 1 && type != 4)
            {
                maxval = ParseAsciiInt(r.NextToken(), "PNM 色深");
                if (maxval < 1 || maxval > 65535) throw new ImageLoadException("PNM 图片色深无效");
            }
            bool color = type == 3 || type == 6;
            byte[] px = new byte[(long)w * h * 4];
            int len = w * h;
            if (type == 1)
            {
                for (int i = 0; i < len; i++)
                {
                    char c;
                    do { c = r.NextBitChar(); } while (c != '0' && c != '1' && c != '\0');
                    if (c == '\0') throw new ImageLoadException("PNM 图片数据不完整");
                    byte v = c == '1' ? (byte)0 : (byte)255;
                    int di = i * 4; px[di] = px[di + 1] = px[di + 2] = v; px[di + 3] = 255;
                }
            }
            else if (type == 2 || type == 3)
            {
                for (int i = 0; i < len; i++)
                {
                    int di = i * 4;
                    if (color)
                    {
                        px[di + 2] = ScaleSample(ParseAsciiInt(r.NextToken(), "PNM 像素"), maxval);
                        px[di + 1] = ScaleSample(ParseAsciiInt(r.NextToken(), "PNM 像素"), maxval);
                        px[di] = ScaleSample(ParseAsciiInt(r.NextToken(), "PNM 像素"), maxval);
                    }
                    else
                    {
                        byte v = ScaleSample(ParseAsciiInt(r.NextToken(), "PNM 像素"), maxval);
                        px[di] = px[di + 1] = px[di + 2] = v;
                    }
                    px[di + 3] = 255;
                }
            }
            else if (type == 4)
            {
                r.SkipSingleWhitespace();
                int rowBytes = (w + 7) / 8;
                int baseOff = 0;
                for (int y = 0; y < h; y++)
                {
                    for (int xb = 0; xb < rowBytes; xb++)
                    {
                        int bb = r.ReadByte();
                        int bits = Math.Min(8, w - xb * 8);
                        for (int k = 0; k < bits; k++)
                        {
                            int bit = (bb >> (7 - k)) & 1;
                            byte v = bit == 1 ? (byte)0 : (byte)255;
                            int x = xb * 8 + k;
                            int di = baseOff + x * 4;
                            px[di] = px[di + 1] = px[di + 2] = v; px[di + 3] = 255;
                        }
                    }
                    baseOff += w * 4;
                }
            }
            else // P5 / P6
            {
                r.SkipSingleWhitespace();
                bool two = maxval > 255;
                for (int i = 0; i < len; i++)
                {
                    int di = i * 4;
                    if (color)
                    {
                        int sr = two ? r.ReadBE16() : r.ReadByte();
                        int sg = two ? r.ReadBE16() : r.ReadByte();
                        int sb = two ? r.ReadBE16() : r.ReadByte();
                        px[di + 2] = ScaleSample(sr, maxval);
                        px[di + 1] = ScaleSample(sg, maxval);
                        px[di] = ScaleSample(sb, maxval);
                    }
                    else
                    {
                        int sg = two ? r.ReadBE16() : r.ReadByte();
                        byte v = ScaleSample(sg, maxval);
                        px[di] = px[di + 1] = px[di + 2] = v;
                    }
                    px[di + 3] = 255;
                }
            }
            BitmapSource bmp = MakeBgra(px, w, h);
            string friendly = color ? (type == 6 ? "PNM 真彩色（二进制 P6）" : "PNM 真彩色（ASCII P3）")
                : (type == 1 ? "PNM 位图（ASCII P1）" : type == 4 ? "PNM 位图（二进制 P4）" : type == 5 ? "PNM 灰度（二进制 P5）" : "PNM 灰度（ASCII P2）");
            Diag.Log("PNM_OK type={0} {1}x{2} max={3}", type, w, h, maxval);
            return MakeCustomInfo(path, bmp, "PNM", friendly, color ? "RGB 24 位" : "灰度 8 位", color ? 24 : 8, false, 0);
        }

        private static int ParseAsciiInt(string s, string what)
        {
            if (string.IsNullOrEmpty(s)) throw new ImageLoadException("PNM 图片数据不完整");
            int v;
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) throw new ImageLoadException("PNM 图片数据损坏");
            return v;
        }

        private static byte ScaleSample(int v, int maxval)
        {
            if (v < 0) v = 0;
            if (v > maxval) v = maxval;
            if (maxval == 255) return (byte)v;
            return (byte)Math.Min(255, (int)Math.Round(v * 255.0 / maxval));
        }

        private static ImageInfo DecodeTga(string path)
        {
            byte[] d = File.ReadAllBytes(path);
            if (d.Length < 18) throw new ImageLoadException("TGA 图片文件损坏");
            int idLen = d[0];
            int cmapType = d[1];
            int type = d[2];
            int cmapFirst = ReadLE16(d, 3);
            int cmapLen = ReadLE16(d, 5);
            int cmapDepth = d[7];
            int w = ReadLE16(d, 12);
            int h = ReadLE16(d, 14);
            int depth = d[16];
            int desc = d[17];
            if (type != 1 && type != 2 && type != 3 && type != 9 && type != 10 && type != 11)
                throw new ImageLoadException("不支持这种 TGA 子格式");
            ValidateDims(w, h);
            bool rle = type == 9 || type == 10 || type == 11;
            int baseType = rle ? type - 8 : type;
            if (cmapType != 0 && cmapType != 1) throw new ImageLoadException("TGA 图片文件损坏");
            int cmapEntryBytes = (cmapDepth + 7) / 8;
            int p = 18 + idLen;
            byte[] palette = null;
            if (cmapType == 1)
            {
                if (cmapLen <= 0 || cmapDepth == 0 || p + cmapLen * cmapEntryBytes > d.Length) throw new ImageLoadException("TGA 图片调色板损坏");
                palette = new byte[cmapLen * 4];
                for (int i = 0; i < cmapLen; i++)
                {
                    int o = p + i * cmapEntryBytes;
                    ConvertTgaColor(d, o, cmapDepth, palette, i * 4, true);
                }
                p += cmapLen * cmapEntryBytes;
            }
            else if (baseType == 1)
            {
                throw new ImageLoadException("TGA 图片缺少调色板");
            }
            int blockBytes;
            if (baseType == 1)
            {
                if (depth != 8 && depth != 16) throw new ImageLoadException("不支持这种 TGA 调色板索引位数");
                blockBytes = depth / 8;
            }
            else if (baseType == 2)
            {
                if (depth != 15 && depth != 16 && depth != 24 && depth != 32) throw new ImageLoadException("不支持这种 TGA 像素位数");
                blockBytes = (depth + 7) / 8;
                if (depth == 15) blockBytes = 2;
            }
            else
            {
                if (depth != 8 && depth != 16) throw new ImageLoadException("不支持这种 TGA 灰度位数");
                blockBytes = depth / 8;
            }

            bool topOrigin = (desc & 0x20) != 0;
            bool rightToLeft = (desc & 0x10) != 0;
            bool hasAlphaBits = (baseType == 2 && depth == 32) || (baseType == 3 && depth == 16) || (baseType == 2 && depth == 16 && (desc & 1) != 0) || (baseType == 1 && cmapDepth == 32);
            long total = (long)w * h;
            byte[] px = new byte[total * 4];
            byte[] tmp = new byte[4];
            byte[] cached = new byte[4];
            long produced = 0;
            while (produced < total)
            {
                int count = 1;
                bool repeat = false;
                if (rle)
                {
                    if (p >= d.Length) throw new ImageLoadException("TGA 图片数据不完整");
                    int hdr = d[p++];
                    count = (hdr & 127) + 1;
                    repeat = (hdr & 128) != 0;
                }
                if (repeat)
                {
                    ReadTgaBlock(d, ref p, blockBytes, baseType, depth, palette, cmapFirst, tmp);
                    int repeatCount = (int)Math.Min(count, total - produced);
                    for (int k = 0; k < repeatCount; k++)
                    {
                        WriteTgaPixel(px, w, h, produced, tmp, topOrigin, rightToLeft);
                        produced++;
                    }
                }
                else
                {
                    for (int k = 0; k < count && produced < total; k++)
                    {
                        ReadTgaBlock(d, ref p, blockBytes, baseType, depth, palette, cmapFirst, tmp);
                        WriteTgaPixel(px, w, h, produced, tmp, topOrigin, rightToLeft);
                        produced++;
                    }
                }
            }
            bool allAlphaZero = hasAlphaBits;
            if (hasAlphaBits)
            {
                long alphaNonZero = 0;
                for (long i = 3; i < total * 4; i += 4) if (px[i] != 0) { alphaNonZero++; break; }
                allAlphaZero = alphaNonZero == 0;
                if (allAlphaZero) for (long i = 3; i < total * 4; i += 4) px[i] = 255;
            }
            else
            {
                // 无 Alpha 通道的 TGA（如 16 位 5-5-5）一律按不透明处理
                for (long i = 3; i < total * 4; i += 4) px[i] = 255;
            }
            BitmapSource bmp = MakeBgra(px, w, h);
            string pixelText = baseType == 3 ? (depth == 16 ? "灰度 + Alpha 16 位" : "灰度 8 位")
                : (hasAlphaBits && !allAlphaZero ? "RGBA 32 位" : "RGB 24 位");
            bool alpha = hasAlphaBits && !allAlphaZero;
            Diag.Log("TGA_OK type={0} {1}x{2} depth={3} rle={4}", type, w, h, depth, rle);
            return MakeCustomInfo(path, bmp, "TGA", "Truevision TGA", pixelText, depth, alpha, 0);
        }

        private static void ReadTgaBlock(byte[] d, ref int p, int blockBytes, int baseType, int depth, byte[] palette, int cmapFirst, byte[] outPx)
        {
            if (p + blockBytes > d.Length) throw new ImageLoadException("TGA 图片数据不完整");
            if (baseType == 1)
            {
                int idx = blockBytes == 2 ? ReadLE16(d, p) : d[p];
                p += blockBytes;
                idx -= cmapFirst;
                if (palette == null || idx < 0 || idx * 4 + 3 >= palette.Length) throw new ImageLoadException("TGA 调色板索引无效");
                outPx[0] = palette[idx * 4]; outPx[1] = palette[idx * 4 + 1];
                outPx[2] = palette[idx * 4 + 2]; outPx[3] = palette[idx * 4 + 3];
            }
            else
            {
                ConvertTgaColor(d, p, depth, outPx, 0, baseType == 3);
                p += blockBytes;
            }
        }

        // 将 TGA 像素块转为 BGRA（out 为 4 字节）
        private static void ConvertTgaColor(byte[] d, int o, int depth, byte[] outBuf, int outOff, bool gray)
        {
            if (gray)
            {
                if (depth == 8)
                {
                    byte g = d[o]; outBuf[outOff] = g; outBuf[outOff + 1] = g; outBuf[outOff + 2] = g; outBuf[outOff + 3] = 255;
                }
                else
                {
                    byte g = d[o]; byte a = d[o + 1];
                    outBuf[outOff] = g; outBuf[outOff + 1] = g; outBuf[outOff + 2] = g; outBuf[outOff + 3] = a;
                }
                return;
            }
            if (depth == 15 || depth == 16)
            {
                int v = d[o] | (d[o + 1] << 8);
                int r = (v >> 10) & 31, g = (v >> 5) & 31, b = v & 31;
                outBuf[outOff] = (byte)((b << 3) | (b >> 2));
                outBuf[outOff + 1] = (byte)((g << 3) | (g >> 2));
                outBuf[outOff + 2] = (byte)((r << 3) | (r >> 2));
                outBuf[outOff + 3] = depth == 16 && ((v & 0x8000) != 0) ? (byte)255 : (byte)(depth == 16 ? 0 : 255);
                if (depth == 16) outBuf[outOff + 3] = (v & 0x8000) != 0 ? (byte)255 : (byte)0;
            }
            else if (depth == 24)
            {
                outBuf[outOff] = d[o]; outBuf[outOff + 1] = d[o + 1]; outBuf[outOff + 2] = d[o + 2]; outBuf[outOff + 3] = 255;
            }
            else if (depth == 32)
            {
                outBuf[outOff] = d[o]; outBuf[outOff + 1] = d[o + 1]; outBuf[outOff + 2] = d[o + 2]; outBuf[outOff + 3] = d[o + 3];
            }
            else
            {
                outBuf[outOff] = 0; outBuf[outOff + 1] = 0; outBuf[outOff + 2] = 0; outBuf[outOff + 3] = 255;
            }
        }

        private static void WriteTgaPixel(byte[] px, int w, int h, long produced, byte[] bgra, bool topOrigin, bool rightToLeft)
        {
            int row = (int)(produced / w);
            int col = (int)(produced % w);
            int fy = topOrigin ? row : (h - 1 - row);
            int fx = rightToLeft ? (w - 1 - col) : col;
            int di = (fy * w + fx) * 4;
            px[di] = bgra[0]; px[di + 1] = bgra[1]; px[di + 2] = bgra[2]; px[di + 3] = bgra[3];
        }
    }
}
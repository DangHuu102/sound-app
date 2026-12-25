using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace soundapp
{
    public readonly struct AmbientPalette
    {
        public Color PrimaryAccent { get; init; }
        public Color GlowTint { get; init; }
        public Color DeepBackdrop { get; init; }

        public static AmbientPalette Default => new()
        {
            PrimaryAccent = Color.FromRgb(0x38, 0xBD, 0xF8),   // Ice Cyan
            GlowTint      = Color.FromArgb(0x42, 0x38, 0xBD, 0xF8),
            DeepBackdrop  = Color.FromRgb(0x10, 0x16, 0x24)
        };
    }

    /// <summary>
    /// Trích xuất bảng màu chủ đạo sống động từ ảnh bìa bài hát (tương tự Plexamp / Apple Music)
    /// và tự động cân chỉnh độ bão hòa + độ sáng để nền kính tối luôn đọc rõ chữ.
    /// </summary>
    public static class AmbientColorExtractor
    {
        public static AmbientPalette Extract(BitmapSource? source)
        {
            if (source == null) return AmbientPalette.Default;

            try
            {
                // Chuẩn hóa sang Bgra32 để đọc pixel an toàn mọi định dạng ảnh
                BitmapSource src = source.Format == PixelFormats.Bgra32
                    ? source
                    : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

                int width = src.PixelWidth;
                int height = src.PixelHeight;
                if (width < 4 || height < 4) return AmbientPalette.Default;

                int stride = width * 4;
                byte[] pixels = new byte[height * stride];
                src.CopyPixels(pixels, stride, 0);

                int stepX = Math.Max(1, width / 28);
                int stepY = Math.Max(1, height / 28);

                double weightedR = 0, weightedG = 0, weightedB = 0, totalWeight = 0;

                for (int y = 0; y < height; y += stepY)
                {
                    int rowOffset = y * stride;
                    for (int x = 0; x < width; x += stepX)
                    {
                        int idx = rowOffset + x * 4;
                        byte b = pixels[idx];
                        byte g = pixels[idx + 1];
                        byte r = pixels[idx + 2];
                        byte a = pixels[idx + 3];
                        if (a < 140) continue;

                        RgbToHsl(r, g, b, out _, out double s, out double l);
                        // Loại bỏ pixel quá tối, quá chói trắng hoặc xám xỉn
                        if (l < 0.12 || l > 0.88) continue;

                        double weight = 0.25 + (s * s * 3.8) * (1.0 - Math.Abs(l - 0.52) * 1.4);
                        if (weight <= 0.05) continue;

                        weightedR += r * weight;
                        weightedG += g * weight;
                        weightedB += b * weight;
                        totalWeight += weight;
                    }
                }

                if (totalWeight < 1.0) return AmbientPalette.Default;

                byte avgR = (byte)Math.Clamp(weightedR / totalWeight, 0, 255);
                byte avgG = (byte)Math.Clamp(weightedG / totalWeight, 0, 255);
                byte avgB = (byte)Math.Clamp(weightedB / totalWeight, 0, 255);

                RgbToHsl(avgR, avgG, avgB, out double h, out double sat, out double lum);

                // Tạo màu nhấn tươi sáng, sạch sẽ cho biểu tượng/phổ FFT
                double accentS = Math.Clamp(sat < 0.22 ? 0.45 : sat * 1.15, 0.38, 0.85);
                double accentL = Math.Clamp(lum, 0.56, 0.68);
                Color accent = HslToRgb(h, accentS, accentL);

                // Tạo hào quang nền nhẹ phía sau ảnh bìa
                Color glow = Color.FromArgb(0x4A, accent.R, accent.G, accent.B);

                // Tạo sắc nền trầm sâu hài hòa với Obsidian
                Color deep = HslToRgb(h, Math.Clamp(accentS * 0.55, 0.18, 0.45), 0.125);

                return new AmbientPalette
                {
                    PrimaryAccent = accent,
                    GlowTint = glow,
                    DeepBackdrop = deep
                };
            }
            catch
            {
                return AmbientPalette.Default;
            }
        }

        private static void RgbToHsl(byte rByte, byte gByte, byte bByte, out double h, out double s, out double l)
        {
            double r = rByte / 255.0;
            double g = gByte / 255.0;
            double b = bByte / 255.0;

            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            l = (max + min) * 0.5;

            if (Math.Abs(max - min) < 1e-6)
            {
                h = 0;
                s = 0;
                return;
            }

            double d = max - min;
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);

            if (max == r)
                h = (g - b) / d + (g < b ? 6.0 : 0.0);
            else if (max == g)
                h = (b - r) / d + 2.0;
            else
                h = (r - g) / d + 4.0;

            h /= 6.0;
        }

        private static Color HslToRgb(double h, double s, double l)
        {
            double r, g, b;
            if (s <= 1e-6)
            {
                r = g = b = l;
            }
            else
            {
                double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
                double p = 2 * l - q;
                r = HueToRgb(p, q, h + 1.0 / 3.0);
                g = HueToRgb(p, q, h);
                b = HueToRgb(p, q, h - 1.0 / 3.0);
            }

            return Color.FromRgb(
                (byte)Math.Clamp(Math.Round(r * 255), 0, 255),
                (byte)Math.Clamp(Math.Round(g * 255), 0, 255),
                (byte)Math.Clamp(Math.Round(b * 255), 0, 255));
        }

        private static double HueToRgb(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
            if (t < 1.0 / 2.0) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
            return p;
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace soundapp
{
    public static class ArtworkLoader
    {
        private const int MaxCacheEntries = 180;

        private static readonly HttpClient _http = new()
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        private static readonly ConcurrentDictionary<string, BitmapImage> _cache = new(StringComparer.OrdinalIgnoreCase);

        static ArtworkLoader()
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) SoundStudio/2.0");
        }

        // Attached Property: local:ArtworkLoader.SourceUrl="{Binding SafeThumbnailUrl}"
        public static readonly DependencyProperty SourceUrlProperty =
            DependencyProperty.RegisterAttached(
                "SourceUrl",
                typeof(string),
                typeof(ArtworkLoader),
                new PropertyMetadata(null, OnSourceUrlChanged));

        public static string? GetSourceUrl(DependencyObject obj) => (string?)obj.GetValue(SourceUrlProperty);
        public static void SetSourceUrl(DependencyObject obj, string? value) => obj.SetValue(SourceUrlProperty, value);

        public static readonly DependencyProperty DecodeWidthProperty =
            DependencyProperty.RegisterAttached(
                "DecodeWidth",
                typeof(int),
                typeof(ArtworkLoader),
                new PropertyMetadata(120));

        public static int GetDecodeWidth(DependencyObject obj) => (int)obj.GetValue(DecodeWidthProperty);
        public static void SetDecodeWidth(DependencyObject obj, int value) => obj.SetValue(DecodeWidthProperty, value);

        private static void OnSourceUrlChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not Image image) return;

            string? rawUrl = e.NewValue as string;
            string? normalized = NormalizeUrl(rawUrl);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                image.Source = null;
                return;
            }

            int decodeWidth = Math.Clamp(GetDecodeWidth(image), 40, 640);
            string cacheKey = $"{decodeWidth}|{normalized}";
            if (_cache.TryGetValue(cacheKey, out var cached))
            {
                image.Source = cached;
                return;
            }

            image.Source = null;
            _ = LoadIntoImageAsync(image, rawUrl!, normalized, decodeWidth);
        }

        private static async Task LoadIntoImageAsync(Image image, string expectedRawUrl, string normalized, int decodeWidth)
        {
            var bmp = await LoadAsync(normalized, decodeWidth);
            if (bmp == null) return;

            await image.Dispatcher.InvokeAsync(() =>
            {
                if (string.Equals(GetSourceUrl(image), expectedRawUrl, StringComparison.Ordinal))
                    image.Source = bmp;
            });
        }

        /// <summary>
        /// Converts YouTube WebP URLs (which WPF cannot decode natively) into guaranteed JPG URLs.
        /// </summary>
        public static string? NormalizeUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            url = url.Trim();

            var webpMatch = Regex.Match(url, @"i\.ytimg\.com/vi_webp/([^/?]+)/", RegexOptions.IgnoreCase);
            if (webpMatch.Success)
                return $"https://i.ytimg.com/vi/{webpMatch.Groups[1].Value}/hqdefault.jpg";

            if (url.Contains("i.ytimg.com/vi/", StringComparison.OrdinalIgnoreCase) &&
                url.Contains(".webp", StringComparison.OrdinalIgnoreCase))
            {
                var idMatch = Regex.Match(url, @"i\.ytimg\.com/vi/([^/?]+)/", RegexOptions.IgnoreCase);
                if (idMatch.Success)
                    return $"https://i.ytimg.com/vi/{idMatch.Groups[1].Value}/hqdefault.jpg";
            }

            return url;
        }

        /// <summary>
        /// Downloads a remote image off the UI thread, caches it in RAM, and returns a frozen BitmapImage.
        /// Automatically falls back to hqdefault.jpg if a YouTube maxresdefault.jpg returns 404.
        /// </summary>
        public static async Task<BitmapImage?> LoadAsync(string? url, int decodePixelWidth = 360)
        {
            string? normalized = NormalizeUrl(url);
            if (string.IsNullOrWhiteSpace(normalized)) return null;

            string cacheKey = $"{decodePixelWidth}|{normalized}";
            if (_cache.TryGetValue(cacheKey, out var cached))
                return cached;

            BitmapImage? img = await TryFetchBitmapAsync(normalized, decodePixelWidth);
            if (img == null)
            {
                var ytMatch = Regex.Match(normalized, @"i\.ytimg\.com/vi/([^/?]+)/", RegexOptions.IgnoreCase);
                if (ytMatch.Success)
                {
                    string fallback = $"https://i.ytimg.com/vi/{ytMatch.Groups[1].Value}/hqdefault.jpg";
                    if (!string.Equals(fallback, normalized, StringComparison.OrdinalIgnoreCase))
                        img = await TryFetchBitmapAsync(fallback, decodePixelWidth);
                }
            }

            if (img != null)
            {
                if (_cache.Count >= MaxCacheEntries)
                {
                    int removed = 0;
                    foreach (var k in _cache.Keys)
                    {
                        if (_cache.TryRemove(k, out _) && ++removed >= 45)
                            break;
                    }
                }
                _cache[cacheKey] = img;
            }

            return img;
        }

        private static async Task<BitmapImage?> TryFetchBitmapAsync(string url, int decodePixelWidth)
        {
            try
            {
                byte[]? bytes;
                bool isLocalArt = url.StartsWith("localart://", StringComparison.OrdinalIgnoreCase);
                bool isHttp = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                           || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

                if (isLocalArt)
                {
                    string audioPath = url.Substring("localart://".Length);
                    bytes = LocalMetadataReader.ExtractEmbeddedCoverBytes(audioPath);
                    if (bytes == null) return null;
                }
                else if (!isHttp && File.Exists(url))
                {
                    bytes = await File.ReadAllBytesAsync(url);
                }
                else if (isHttp)
                {
                    using var resp = await _http.GetAsync(url);
                    if (!resp.IsSuccessStatusCode) return null;
                    bytes = await resp.Content.ReadAsByteArrayAsync();
                }
                else
                {
                    return null;
                }

                if (bytes == null || bytes.Length == 0) return null;

                using var ms = new MemoryStream(bytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = decodePixelWidth;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }
    }
}

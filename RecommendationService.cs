using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using YoutubeExplode;
using YoutubeExplode.Common;

namespace soundapp
{
    public class TrackItem
    {
        public string Title { get; set; } = "";
        public string ArtistName { get; set; } = "";
        public string YoutubeUrl { get; set; } = "";
        public string ThumbnailUrl { get; set; } = "";

        public string DisplayArtist =>
            string.IsNullOrWhiteSpace(ArtistName) || ArtistName == "Unknown Artist"
                ? "Nghệ sĩ chưa rõ"
                : ArtistName;

        public string? SafeThumbnailUrl => ArtworkLoader.NormalizeUrl(ThumbnailUrl);
    }

    public static class RecommendationService
    {
        private static readonly YoutubeClient _youtube = new YoutubeClient();

        public static async Task<List<TrackItem>> GetRecommendationsAsync(string currentTitle, string currentArtist)
        {
            var results = new List<TrackItem>();
            try
            {
                // Khai báo thư viện các Vibe/Genre hiện đại
                string[] knownVibes = new[] 
                { 
                    "remix", "lofi", "vinahouse", "nonstop", "mashup", 
                    "phonk", "trap", "drill", "edm", "house", 
                    "acoustic", "chill", "synthwave", "cyberpunk", 
                    "slowed", "reverb", "sped up", "nightcore", "tiktok", "cover",
                    "piano", "guitar", "violin", "instrumental", "orchestral", "karaoke", "beat", "không lời"
                };

                // Trích xuất tất cả các vibe có xuất hiện trong tiêu đề
                string lowerTitle = currentTitle.ToLower();
                var detectedVibes = knownVibes.Where(v => lowerTitle.Contains(v)).ToList();
                string specialVibe = string.Join(" ", detectedVibes);

                // Xây dựng query thông minh
                string searchQuery = "";
                if (string.IsNullOrWhiteSpace(currentArtist) || currentArtist == "Unknown Artist")
                {
                    searchQuery = $"{currentTitle} {specialVibe} audio";
                }
                else
                {
                    // Nếu là nhạc đặc thù thì tìm "Ca sĩ + Thể loại", nếu không thì tìm "Ca sĩ + bài hát tương tự"
                    searchQuery = string.IsNullOrEmpty(specialVibe) 
                        ? $"{currentArtist} official audio playlist" 
                        : $"{currentArtist} {specialVibe} track";
                }

                // Sử dụng YoutubeExplode Search để lấy các bài liên quan
                var searchResults = await _youtube.Search.GetVideosAsync(searchQuery).CollectAsync(15);
                
                foreach (var video in searchResults)
                {
                    // Bỏ qua video quá dài (podcast/livestream)
                    if (video.Duration.HasValue && video.Duration.Value.TotalMinutes > 10) continue;
                    
                    var meta = DatabaseManager.ParseMetadata(video.Title);
                    
                    // Bỏ qua nếu là chính bài đang nghe
                    if (meta.SongTitle.Equals(currentTitle, StringComparison.OrdinalIgnoreCase)) continue;

                    var bestThumb = video.Thumbnails
                        .Where(t => !t.Url.Contains(".webp", StringComparison.OrdinalIgnoreCase)
                                 && !t.Url.Contains("/vi_webp/", StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(t => t.Resolution.Area)
                        .FirstOrDefault()?.Url
                        ?? $"https://i.ytimg.com/vi/{video.Id}/hqdefault.jpg";

                    results.Add(new TrackItem
                    {
                        Title = meta.SongTitle,
                        ArtistName = meta.Artist,
                        YoutubeUrl = video.Url,
                        ThumbnailUrl = bestThumb
                    });

                    if (results.Count >= 10) break; // Lấy 10 bài
                }
            }
            catch { }
            return results;
        }
    }
}

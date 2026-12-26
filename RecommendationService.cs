using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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
        public string DurationText { get; set; } = "";
        public string Reason { get; set; } = "";

        public string DisplayArtist =>
            string.IsNullOrWhiteSpace(ArtistName) || ArtistName == "Unknown Artist"
                ? "Nghệ sĩ chưa rõ"
                : ArtistName;

        public string? SafeThumbnailUrl => ArtworkLoader.NormalizeUrl(ThumbnailUrl);
    }

    public class HybridRecommendationResult
    {
        public List<TrackItem> Tracks { get; set; } = new();
        public string Summary { get; set; } = "";
        public bool UsedOllamaAi { get; set; }
        public string ModelName { get; set; } = "";
    }

    public static class RecommendationService
    {
        private static readonly YoutubeClient _youtube = new YoutubeClient();

        private static readonly string[] KnownVibes =
        {
            "remix", "lofi", "vinahouse", "nonstop", "mashup",
            "phonk", "trap", "drill", "edm", "house",
            "acoustic", "chill", "synthwave", "cyberpunk",
            "slowed", "reverb", "sped up", "nightcore", "tiktok", "cover",
            "piano", "guitar", "violin", "instrumental", "orchestral", "karaoke", "beat", "không lời"
        };

        /// <summary>
        /// Hàm tương thích nhanh dùng cho Auto-Recommend trong Hàng chờ.
        /// </summary>
        public static async Task<List<TrackItem>> GetRecommendationsAsync(
            string currentTitle,
            string currentArtist,
            int? userIdOverride = null,
            CancellationToken ct = default)
        {
            var res = await GetPersonalRecommendationsAsync(currentTitle, currentArtist, userIdOverride, ct);
            return res.Tracks;
        }

        /// <summary>
        /// Gợi ý theo gu cá nhân (Hybrid): Ưu tiên Ollama cục bộ dựa trên Hồ sơ gu nhạc + bài đang nghe;
        /// tự động lùi về Local Taste Engine nếu Ollama đang tắt.
        /// </summary>
        public static async Task<HybridRecommendationResult> GetPersonalRecommendationsAsync(
            string? seedTitle,
            string? seedArtist,
            int? userIdOverride = null,
            CancellationToken ct = default)
        {
            var profile = DatabaseManager.BuildUserTasteProfile(userIdOverride);

            // 1. Thử gọi Ollama cục bộ trước
            if (OllamaAiService.IsEnabled)
            {
                var aiRes = await OllamaAiService.SuggestPersonalMixAsync(profile, seedTitle, seedArtist, count: 8, ct);
                if (aiRes != null && aiRes.Tracks.Count > 0)
                {
                    var resolved = await ResolveSuggestedTracksAsync(aiRes.Tracks, seedTitle, profile.AvoidArtists, ct);
                    if (resolved.Count >= 3)
                    {
                        return new HybridRecommendationResult
                        {
                            Tracks = resolved,
                            Summary = string.IsNullOrWhiteSpace(aiRes.VibeSummary)
                                ? "Danh sách nhạc tuyển chọn riêng theo gu nghe của bạn"
                                : aiRes.VibeSummary,
                            UsedOllamaAi = true,
                            ModelName = aiRes.ModelUsed
                        };
                    }
                }
            }

            // 2. Fallback: Local Taste Engine (học từ Top nghệ sĩ + Yêu thích + Seed track + lọc nghệ sĩ hay bỏ qua)
            var localTracks = await GetLocalTasteFallbackAsync(profile, seedTitle, seedArtist, ct);
            string topSummary = profile.TopArtists.Count > 0
                ? $"Gợi ý nội bộ dựa trên gu của bạn ({string.Join(", ", profile.TopArtists.Take(3))})"
                : (!string.IsNullOrWhiteSpace(seedTitle)
                    ? $"Gợi ý tương tự bài '{seedTitle}'"
                    : "Gợi ý âm nhạc cho bạn");

            return new HybridRecommendationResult
            {
                Tracks = localTracks,
                Summary = topSummary,
                UsedOllamaAi = false,
                ModelName = "Local Taste Engine"
            };
        }

        /// <summary>
        /// Tìm nhạc theo tâm trạng / mô tả tự nhiên bằng Ollama kết hợp Hồ sơ gu cá nhân.
        /// </summary>
        public static async Task<HybridRecommendationResult> SearchByAiMoodAsync(
            string naturalPrompt,
            int? userIdOverride = null,
            CancellationToken ct = default)
        {
            var profile = DatabaseManager.BuildUserTasteProfile(userIdOverride);

            if (OllamaAiService.IsEnabled)
            {
                var aiRes = await OllamaAiService.SuggestByMoodOrQueryAsync(naturalPrompt, profile, count: 8, ct);
                if (aiRes != null && aiRes.Tracks.Count > 0)
                {
                    var resolved = await ResolveSuggestedTracksAsync(aiRes.Tracks, null, profile.AvoidArtists, ct);
                    if (resolved.Count > 0)
                    {
                        return new HybridRecommendationResult
                        {
                            Tracks = resolved,
                            Summary = string.IsNullOrWhiteSpace(aiRes.VibeSummary)
                                ? $"AI tuyển chọn cho yêu cầu: \"{naturalPrompt}\""
                                : aiRes.VibeSummary,
                            UsedOllamaAi = true,
                            ModelName = aiRes.ModelUsed
                        };
                    }
                }
            }

            // Fallback thông minh khi Ollama chưa chạy
            var fallbackTracks = await SearchYoutubeQueryTracksAsync($"{naturalPrompt} music audio", null, profile.AvoidArtists, 10, ct);
            return new HybridRecommendationResult
            {
                Tracks = fallbackTracks,
                Summary = $"Ollama chưa phản hồi — hiển thị kết quả thông minh cho \"{naturalPrompt}\"",
                UsedOllamaAi = false,
                ModelName = "Local Fallback"
            };
        }

        private static async Task<List<TrackItem>> ResolveSuggestedTracksAsync(
            List<AiSuggestedTrack> suggestions,
            string? excludeTitle,
            List<string> avoidArtists,
            CancellationToken ct)
        {
            using var sem = new SemaphoreSlim(4);
            var tasks = suggestions.Select(async s =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    string q = string.IsNullOrWhiteSpace(s.Artist)
                        ? $"{s.Title} official audio"
                        : $"{s.Title} {s.Artist} official audio";

                    await foreach (var video in _youtube.Search.GetVideosAsync(q, ct))
                    {
                        if (video.Duration.HasValue && video.Duration.Value.TotalMinutes > 12) continue;

                        var meta = DatabaseManager.ParseMetadata(video.Title);
                        string song = !string.IsNullOrWhiteSpace(s.Title) ? s.Title : meta.SongTitle;
                        string artist = !string.IsNullOrWhiteSpace(s.Artist)
                            ? s.Artist
                            : (meta.Artist != "Unknown Artist" ? meta.Artist : video.Author.ChannelTitle);

                        if (!string.IsNullOrWhiteSpace(excludeTitle) &&
                            song.Equals(excludeTitle, StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (avoidArtists.Any(a => artist.Contains(a, StringComparison.OrdinalIgnoreCase)))
                            continue;

                        return new TrackItem
                        {
                            Title = song,
                            ArtistName = artist,
                            YoutubeUrl = video.Url,
                            ThumbnailUrl = PickBestThumbnail(video),
                            DurationText = video.Duration.HasValue ? MainWindow.FormatTime(video.Duration.Value) : "",
                            Reason = s.Reason
                        };
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch { }
                finally
                {
                    sem.Release();
                }
                return null;
            }).ToList();

            var resolved = await Task.WhenAll(tasks);
            var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return resolved
                .Where(t => t != null && seenUrls.Add(t.YoutubeUrl))
                .Cast<TrackItem>()
                .ToList();
        }

        private static async Task<List<TrackItem>> GetLocalTasteFallbackAsync(
            UserTasteProfile profile,
            string? seedTitle,
            string? seedArtist,
            CancellationToken ct)
        {
            var queries = new List<string>();

            if (!string.IsNullOrWhiteSpace(seedTitle))
            {
                string lowerTitle = seedTitle.ToLowerInvariant();
                string specialVibe = string.Join(" ", KnownVibes.Where(v => lowerTitle.Contains(v)));
                if (string.IsNullOrWhiteSpace(seedArtist) || seedArtist == "Unknown Artist")
                    queries.Add($"{seedTitle} {specialVibe} audio");
                else
                    queries.Add(string.IsNullOrEmpty(specialVibe)
                        ? $"{seedArtist} official audio playlist"
                        : $"{seedArtist} {specialVibe} track");
            }

            foreach (var artist in profile.TopArtists.Take(2))
            {
                if (!queries.Any(q => q.Contains(artist, StringComparison.OrdinalIgnoreCase)))
                    queries.Add($"{artist} best songs official audio");
            }

            if (queries.Count == 0)
                queries.Add("top chill music playlist audio");

            var combined = new List<TrackItem>();
            var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var q in queries.Take(2))
            {
                if (ct.IsCancellationRequested) break;
                var found = await SearchYoutubeQueryTracksAsync(q, seedTitle, profile.AvoidArtists, 8, ct);
                foreach (var t in found)
                {
                    if (seenUrls.Add(t.YoutubeUrl))
                        combined.Add(t);
                    if (combined.Count >= 10) break;
                }
                if (combined.Count >= 10) break;
            }

            // Ưu tiên đẩy các bài chưa nghe lên đầu để danh sách mới mẻ hơn
            return combined
                .OrderBy(t => profile.HeardUrls.Contains(t.YoutubeUrl) ? 1 : 0)
                .Take(10)
                .ToList();
        }

        private static async Task<List<TrackItem>> SearchYoutubeQueryTracksAsync(
            string searchQuery,
            string? excludeTitle,
            List<string> avoidArtists,
            int maxItems,
            CancellationToken ct)
        {
            var results = new List<TrackItem>();
            try
            {
                int scanned = 0;
                await foreach (var video in _youtube.Search.GetVideosAsync(searchQuery, ct))
                {
                    scanned++;
                    if (scanned > maxItems * 2) break;
                    if (video.Duration.HasValue && video.Duration.Value.TotalMinutes > 12) continue;

                    var meta = DatabaseManager.ParseMetadata(video.Title);
                    string song = string.IsNullOrWhiteSpace(meta.SongTitle) ? video.Title : meta.SongTitle;
                    string artist = meta.Artist != "Unknown Artist" ? meta.Artist : video.Author.ChannelTitle;

                    if (!string.IsNullOrWhiteSpace(excludeTitle) &&
                        song.Equals(excludeTitle, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (avoidArtists.Any(a => artist.Contains(a, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    results.Add(new TrackItem
                    {
                        Title = song,
                        ArtistName = artist,
                        YoutubeUrl = video.Url,
                        ThumbnailUrl = PickBestThumbnail(video),
                        DurationText = video.Duration.HasValue ? MainWindow.FormatTime(video.Duration.Value) : ""
                    });

                    if (results.Count >= maxItems) break;
                }
            }
            catch { }
            return results;
        }

        private static string PickBestThumbnail(YoutubeExplode.Search.VideoSearchResult video)
        {
            return video.Thumbnails
                .Where(t => !t.Url.Contains(".webp", StringComparison.OrdinalIgnoreCase)
                         && !t.Url.Contains("/vi_webp/", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(t => t.Resolution.Area)
                .FirstOrDefault()?.Url
                ?? $"https://i.ytimg.com/vi/{video.Id}/hqdefault.jpg";
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace soundapp
{
    public sealed class LyricLine
    {
        public TimeSpan Timestamp { get; init; }
        public string Text { get; set; } = "";
        public bool HasTimestamp { get; init; }
        public bool IsActive { get; set; }
        public bool IsPast { get; set; }
        public string TimeBadge => HasTimestamp ? MainWindow.FormatTime(Timestamp) : "";
    }

    public sealed class LyricsResult
    {
        public bool Found { get; init; }
        public bool IsSynced { get; init; }
        public bool IsInstrumental { get; init; }
        public string Source { get; init; } = "";
        public List<LyricLine> Lines { get; init; } = new();
    }

    /// <summary>
    /// Dịch vụ Lời bài hát đồng bộ (Synced Lyrics) độc lập 100%:
    /// Ưu tiên 1: Tệp .lrc cạnh file nhạc trên máy
    /// Ưu tiên 2: Bộ nhớ đệm SQLite (LyricsCache) tức thì
    /// Ưu tiên 3: API mở LRCLIB (lrclib.net — hoàn toàn miễn phí, không cần API key).
    /// </summary>
    public static class LyricsService
    {
        private static readonly HttpClient _http = new()
        {
            Timeout = TimeSpan.FromSeconds(8)
        };

        private static readonly Regex LrcTimestampRegex =
            new(@"\[(\d{1,2}):(\d{2})(?:[\.:](\d{1,3}))?\]", RegexOptions.Compiled);
        private static readonly Regex LrcOffsetTagRegex =
            new(@"\[offset\s*:\s*([+-]?\d+)\s*\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex LrcMetaTagRegex =
            new(@"^\[(ti|ar|al|by|au|re|ve|length|offset)\s*:[^\]]*\]$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        static LyricsService()
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("SoundStudio/3.2 (https://github.com/DangHuu102/sound-app)");
        }

        public static async Task<LyricsResult> GetLyricsAsync(
            string songTitle,
            string artistName,
            string? sourceUrlOrPath,
            TimeSpan duration,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(songTitle))
                return EmptyResult();

            // 1. Kiểm tra tệp .lrc cục bộ nằm cạnh tệp nhạc trên máy
            if (!string.IsNullOrWhiteSpace(sourceUrlOrPath) && File.Exists(sourceUrlOrPath))
            {
                try
                {
                    string lrcPath = Path.ChangeExtension(sourceUrlOrPath, ".lrc");
                    if (File.Exists(lrcPath))
                    {
                        string rawLrc = await File.ReadAllTextAsync(lrcPath, ct);
                        var parsed = ParseLrcOrPlain(rawLrc, "Tệp .lrc cục bộ");
                        if (parsed.Found) return parsed;
                    }
                }
                catch { }
            }

            string cleanTitle = CleanSongTitleForLyrics(songTitle);
            string cleanArtist = CleanArtistForLyrics(artistName);
            string cacheKey = $"{cleanTitle.ToLowerInvariant()}|{cleanArtist.ToLowerInvariant()}";

            // 2. Kiểm tra SQLite LyricsCache
            var cached = DatabaseManager.GetCachedLyrics(cacheKey);
            if (cached != null)
            {
                if (cached.IsInstrumental)
                {
                    return new LyricsResult
                    {
                        Found = true,
                        IsInstrumental = true,
                        Source = "Nhạc không lời (Cache)"
                    };
                }

                if (!string.IsNullOrWhiteSpace(cached.SyncedLrc))
                    return ParseLrcOrPlain(cached.SyncedLrc, "LRCLIB (Đã lưu đệm)");
                if (!string.IsNullOrWhiteSpace(cached.PlainLyrics))
                    return ParseLrcOrPlain(cached.PlainLyrics, "LRCLIB (Đã lưu đệm)");
            }

            // 3. Tra cứu từ LRCLIB (miễn phí, không cần khóa API)
            try
            {
                var found = await TryLrclibExactAsync(cleanTitle, cleanArtist, duration, ct)
                         ?? await TryLrclibSearchAsync(cleanTitle, cleanArtist, duration, ct);

                if (found != null)
                {
                    DatabaseManager.SaveCachedLyrics(cacheKey, found.Value.Synced, found.Value.Plain, found.Value.Instrumental);
                    if (found.Value.Instrumental)
                    {
                        return new LyricsResult
                        {
                            Found = true,
                            IsInstrumental = true,
                            Source = "LRCLIB (Không lời)"
                        };
                    }
                    if (!string.IsNullOrWhiteSpace(found.Value.Synced))
                        return ParseLrcOrPlain(found.Value.Synced, "LRCLIB Đồng bộ");
                    if (!string.IsNullOrWhiteSpace(found.Value.Plain))
                        return ParseLrcOrPlain(found.Value.Plain, "LRCLIB Văn bản");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch { }

            return EmptyResult();
        }

        private static async Task<(string? Synced, string? Plain, bool Instrumental)?> TryLrclibExactAsync(
            string title,
            string artist,
            TimeSpan duration,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist))
                return null;

            string url = $"https://lrclib.net/api/get?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";
            if (duration.TotalSeconds > 15)
                url += $"&duration={(int)Math.Round(duration.TotalSeconds)}";

            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;

            string body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            return ExtractLrclibRecord(doc.RootElement);
        }

        private static async Task<(string? Synced, string? Plain, bool Instrumental)?> TryLrclibSearchAsync(
            string title,
            string artist,
            TimeSpan duration,
            CancellationToken ct)
        {
            var queries = new List<string>();
            if (!string.IsNullOrWhiteSpace(artist))
                queries.Add($"{title} {artist}");
            queries.Add(title);

            foreach (var q in queries.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string url = $"https://lrclib.net/api/search?q={Uri.EscapeDataString(q)}";
                using var resp = await _http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) continue;

                string body = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                    continue;

                JsonElement? best = null;
                double bestScore = double.MinValue;

                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    bool hasSynced = el.TryGetProperty("syncedLyrics", out var sy) && sy.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(sy.GetString());
                    bool hasPlain = el.TryGetProperty("plainLyrics", out var pl) && pl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(pl.GetString());
                    bool isInst = el.TryGetProperty("instrumental", out var inst) && inst.ValueKind == JsonValueKind.True;

                    if (!hasSynced && !hasPlain && !isInst) continue;

                    string recTrack = el.TryGetProperty("trackName", out var tn) ? (tn.GetString() ?? "") : "";
                    string recArtist = el.TryGetProperty("artistName", out var an) ? (an.GetString() ?? "") : "";
                    double recDur = el.TryGetProperty("duration", out var du) && du.ValueKind == JsonValueKind.Number ? du.GetDouble() : 0;

                    double score = 0;
                    if (hasSynced) score += 60;
                    else if (hasPlain) score += 25;
                    else if (isInst) score -= 10;

                    if (recTrack.Contains("instrumental", StringComparison.OrdinalIgnoreCase))
                        score -= 45;

                    if (recTrack.Equals(title, StringComparison.OrdinalIgnoreCase)) score += 35;
                    else if (recTrack.Contains(title, StringComparison.OrdinalIgnoreCase) || title.Contains(recTrack, StringComparison.OrdinalIgnoreCase)) score += 18;

                    if (!string.IsNullOrWhiteSpace(artist) &&
                        (recArtist.Contains(artist, StringComparison.OrdinalIgnoreCase) || artist.Contains(recArtist, StringComparison.OrdinalIgnoreCase)))
                        score += 25;

                    if (duration.TotalSeconds > 15 && recDur > 15)
                    {
                        double diff = Math.Abs(duration.TotalSeconds - recDur);
                        if (diff <= 3) score += 25;
                        else if (diff <= 10) score += 12;
                        else if (diff > 35) score -= 15;
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = el;
                    }
                }

                if (best.HasValue)
                {
                    var extracted = ExtractLrclibRecord(best.Value);
                    if (extracted != null) return extracted;
                }
            }

            return null;
        }

        private static (string? Synced, string? Plain, bool Instrumental)? ExtractLrclibRecord(JsonElement el)
        {
            string? synced = el.TryGetProperty("syncedLyrics", out var sy) && sy.ValueKind == JsonValueKind.String ? sy.GetString() : null;
            string? plain = el.TryGetProperty("plainLyrics", out var pl) && pl.ValueKind == JsonValueKind.String ? pl.GetString() : null;
            bool instrumental = el.TryGetProperty("instrumental", out var inst) && inst.ValueKind == JsonValueKind.True;

            if (string.IsNullOrWhiteSpace(synced) && string.IsNullOrWhiteSpace(plain) && !instrumental)
                return null;
            return (synced, plain, instrumental);
        }

        public static LyricsResult ParseLrcOrPlain(string rawText, string source)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return EmptyResult();

            var syncedLines = new List<LyricLine>();
            var rawLines = rawText.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            int lrcOffsetMs = 0;

            foreach (var raw in rawLines)
            {
                var offMatch = LrcOffsetTagRegex.Match(raw);
                if (offMatch.Success && int.TryParse(offMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedOff))
                    lrcOffsetMs = Math.Clamp(parsedOff, -15000, 15000);

                var matches = LrcTimestampRegex.Matches(raw);
                if (matches.Count == 0) continue;

                string text = LrcTimestampRegex.Replace(raw, "").Trim();
                foreach (Match m in matches)
                {
                    int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    int ms = 0;
                    if (m.Groups[3].Success)
                    {
                        string frac = m.Groups[3].Value;
                        ms = frac.Length switch
                        {
                            1 => int.Parse(frac, CultureInfo.InvariantCulture) * 100,
                            2 => int.Parse(frac, CultureInfo.InvariantCulture) * 10,
                            _ => int.Parse(frac.Substring(0, 3), CultureInfo.InvariantCulture)
                        };
                    }

                    // Theo chuẩn LRC: offset dương dịch timestamp sớm hơn, offset âm dịch muộn hơn
                    TimeSpan ts = new TimeSpan(0, 0, min, sec, ms) - TimeSpan.FromMilliseconds(lrcOffsetMs);
                    if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;

                    syncedLines.Add(new LyricLine
                    {
                        Timestamp = ts,
                        Text = string.IsNullOrWhiteSpace(text) ? "♪  ♪  ♪" : text,
                        HasTimestamp = true
                    });
                }
            }

            if (syncedLines.Count >= 2)
            {
                syncedLines = syncedLines.OrderBy(l => l.Timestamp).ToList();
                return new LyricsResult
                {
                    Found = true,
                    IsSynced = true,
                    Source = source,
                    Lines = syncedLines
                };
            }

            var plainLines = rawLines
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrWhiteSpace(l) && !LrcMetaTagRegex.IsMatch(l))
                .Select(l => new LyricLine
                {
                    Timestamp = TimeSpan.Zero,
                    Text = l,
                    HasTimestamp = false
                })
                .ToList();

            if (plainLines.Count == 0) return EmptyResult();

            return new LyricsResult
            {
                Found = true,
                IsSynced = false,
                Source = source,
                Lines = plainLines
            };
        }

        public static int FindActiveLineIndex(IReadOnlyList<LyricLine> lines, TimeSpan currentPosition, double offsetSeconds)
        {
            if (lines == null || lines.Count == 0) return -1;
            TimeSpan adjusted = currentPosition + TimeSpan.FromSeconds(offsetSeconds);
            int active = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (!lines[i].HasTimestamp) continue;
                if (lines[i].Timestamp <= adjusted)
                    active = i;
                else
                    break;
            }
            return active;
        }

        public static string CleanSongTitleForLyrics(string rawTitle)
        {
            string s = rawTitle ?? "";
            s = Regex.Replace(s, @"\s*[\(\[](?:official|music\s*video|lyric|mv|hd|4k|audio|visualizer|live|remix|prod\.?.*?)[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+(?:ft\.?|feat\.?|featuring)\s+.*$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s*\|.*$", "");
            return s.Trim(' ', '-', '–', '"', '\'');
        }

        public static string CleanArtistForLyrics(string? rawArtist)
        {
            if (string.IsNullOrWhiteSpace(rawArtist)) return "";
            string a = rawArtist.Trim();
            if (a.Equals("Sound Studio", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("Nhạc trên máy", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("Nghệ sĩ chưa rõ", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("Unknown Artist", StringComparison.OrdinalIgnoreCase))
                return "";

            a = Regex.Replace(a, @"\s*-\s*Topic$", "", RegexOptions.IgnoreCase);
            a = Regex.Replace(a, @"VEVO$", "", RegexOptions.IgnoreCase);
            return a.Trim();
        }

        private static LyricsResult EmptyResult() => new() { Found = false, IsSynced = false };
    }
}

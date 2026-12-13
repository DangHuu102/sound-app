using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace soundapp
{
    public class AiSuggestedTrack
    {
        [JsonPropertyName("title")]
        public string Title { get; set; } = "";

        [JsonPropertyName("artist")]
        public string Artist { get; set; } = "";

        [JsonPropertyName("reason")]
        public string Reason { get; set; } = "";
    }

    public class AiMusicSuggestionResult
    {
        [JsonPropertyName("vibeSummary")]
        public string VibeSummary { get; set; } = "";

        [JsonPropertyName("tracks")]
        public List<AiSuggestedTrack> Tracks { get; set; } = new();

        public string ModelUsed { get; set; } = "";
    }

    /// <summary>
    /// Kết nối trực tiếp tới Ollama chạy cục bộ trên máy (mặc định http://localhost:11434, model qwen3.5:4b).
    /// Tối ưu riêng cho model cục bộ nhỏ (num_ctx=2048, keep_alive=15m, think=false, định dạng dòng siêu nhanh).
    /// </summary>
    public static class OllamaAiService
    {
        public const string DefaultEndpoint = "http://localhost:11434";
        public const string DefaultModel = "qwen3.5:4b";

        private static readonly HttpClient _http = new()
        {
            Timeout = TimeSpan.FromSeconds(55)
        };

        private static readonly HttpClient _pingHttp = new()
        {
            Timeout = TimeSpan.FromSeconds(4)
        };

        private static readonly JsonSerializerOptions _jsonOpts = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public static bool IsEnabled =>
            !string.Equals(DatabaseManager.GetSetting("OllamaEnabled", "true"), "false", StringComparison.OrdinalIgnoreCase);

        public static string Endpoint =>
            NormalizeEndpoint(DatabaseManager.GetSetting("OllamaEndpoint", DefaultEndpoint));

        public static string ModelName =>
            DatabaseManager.GetSetting("OllamaModel", DefaultModel);

        public static string NormalizeEndpoint(string? raw)
        {
            string url = string.IsNullOrWhiteSpace(raw) ? DefaultEndpoint : raw.Trim();
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "http://" + url;
            }
            return url.TrimEnd('/');
        }

        public static async Task<(bool Online, List<string> Models, string StatusMessage)> CheckConnectionAsync(
            string? endpointOverride = null,
            CancellationToken ct = default)
        {
            string baseUrl = NormalizeEndpoint(endpointOverride ?? Endpoint);
            try
            {
                using var resp = await _pingHttp.GetAsync($"{baseUrl}/api/tags", ct);
                if (!resp.IsSuccessStatusCode)
                    return (false, new List<string>(), $"Ollama phản hồi mã lỗi {(int)resp.StatusCode}.");

                string json = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);
                var models = new List<string>();
                if (doc.RootElement.TryGetProperty("models", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in arr.EnumerateArray())
                    {
                        if (m.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                        {
                            string? name = n.GetString();
                            if (!string.IsNullOrWhiteSpace(name))
                                models.Add(name);
                        }
                    }
                }

                string msg = models.Count > 0
                    ? $"Ollama sẵn sàng — tìm thấy {models.Count} model cục bộ ({string.Join(", ", models.Take(3))})."
                    : "Ollama đang chạy nhưng chưa có model nào (hãy chạy 'ollama pull qwen3.5:4b').";
                return (true, models, msg);
            }
            catch (TaskCanceledException)
            {
                return (false, new List<string>(), $"Không kết nối được tới {baseUrl} (hết thời gian chờ). Hãy kiểm tra Ollama đã bật chưa.");
            }
            catch (Exception ex)
            {
                return (false, new List<string>(), $"Không kết nối được Ollama tại {baseUrl}: {ex.Message}");
            }
        }

        public static async Task<AiMusicSuggestionResult?> SuggestByMoodOrQueryAsync(
            string userPrompt,
            UserTasteProfile profile,
            int count = 8,
            CancellationToken ct = default)
        {
            if (!IsEnabled || string.IsNullOrWhiteSpace(userPrompt))
                return null;

            string systemPrompt =
                "You are Sound Studio AI DJ. Recommend REAL, well-known songs matching the user's mood/request and listening taste.\n" +
                "Reply ONLY using these two line prefixes (no numbering, no markdown, no intro/outro text):\n" +
                "VIBE: <1 short Vietnamese sentence summarizing the vibe>\n" +
                "TRACK: Song Title | Artist Name | Short Vietnamese reason (<= 8 words)\n\n" +
                "Format example (do NOT copy these example songs unless explicitly requested):\n" +
                "VIBE: Nhạc nhẹ nhàng giúp tập trung làm việc đêm khuya\n" +
                "TRACK: Sunset Lover | Petit Biscuit | Giai điệu êm dịu dễ tập trung\n" +
                "TRACK: Lạc Trôi | Sơn Tùng M-TP | Giai điệu bắt tai cực cuốn";

            string userMsg =
                $"Yêu cầu tìm nhạc: {userPrompt.Trim()}\n" +
                $"Hồ sơ gu người dùng:\n{profile.ToPromptSummary()}\n" +
                $"Hãy gợi ý đúng {count} bài hát THẬT mới (không dùng lại bài trong ví dụ, không trùng lặp).";

            return await CallOllamaChatAsync(systemPrompt, userMsg, ct);
        }

        public static async Task<AiMusicSuggestionResult?> SuggestPersonalMixAsync(
            UserTasteProfile profile,
            string? seedTitle,
            string? seedArtist,
            int count = 8,
            CancellationToken ct = default)
        {
            if (!IsEnabled)
                return null;

            string systemPrompt =
                "You are Sound Studio's personalized AI DJ. Analyze the user's listening taste (favorite artists, liked songs, recent history, time of day, and current track) to suggest REAL songs: 60% matching their favorite style/artists and 40% fresh discoveries with a similar vibe. Avoid repeating the currently playing song and avoid artists in the skipped list.\n" +
                "Reply ONLY using these two line prefixes (no numbering, no markdown, no intro/outro text):\n" +
                "VIBE: <1 short Vietnamese sentence summarizing their personalized mix>\n" +
                "TRACK: Song Title | Artist Name | Short Vietnamese reason (<= 8 words)\n\n" +
                "Format example (do NOT copy these example songs):\n" +
                "VIBE: Tuyển tập giai điệu cuốn hút dành riêng cho buổi tối của bạn\n" +
                "TRACK: Sunset Lover | Petit Biscuit | Giai điệu êm dịu thư giãn\n" +
                "TRACK: Lạc Trôi | Sơn Tùng M-TP | Giai điệu bắt tai cực cuốn";

            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(seedTitle))
                sb.AppendLine($"Bài đang phát: {seedTitle}" + (!string.IsNullOrWhiteSpace(seedArtist) ? $" - {seedArtist}" : ""));
            sb.AppendLine("Hồ sơ gu người dùng:");
            sb.AppendLine(profile.ToPromptSummary());
            sb.AppendLine($"Hãy gợi ý đúng {count} bài hát THẬT chuẩn gu (không dùng lại bài trong ví dụ, không trùng lặp).");

            return await CallOllamaChatAsync(systemPrompt, sb.ToString(), ct);
        }

        private static async Task<AiMusicSuggestionResult?> CallOllamaChatAsync(
            string systemPrompt,
            string userMessage,
            CancellationToken ct)
        {
            string baseUrl = Endpoint;
            string model = ModelName;

            try
            {
                var check = await CheckConnectionAsync(baseUrl, ct);
                if (!check.Online)
                    return null;

                if (check.Models.Count > 0 &&
                    !check.Models.Any(m => string.Equals(m, model, StringComparison.OrdinalIgnoreCase)))
                {
                    model = check.Models[0];
                }

                // Lưu ý quan trọng: KHÔNG đặt format="json" vì qwen3.5:4b dễ bị kẹt grammar constraint;
                // dùng num_ctx=2048 + keep_alive="15m" + think=false cho tốc độ phản hồi tối ưu trên GPU!
                var payload = new
                {
                    model,
                    stream = false,
                    think = false,
                    keep_alive = "15m",
                    options = new
                    {
                        temperature = 0.65,
                        num_ctx = 2048,
                        num_predict = 420
                    },
                    messages = new object[]
                    {
                        new { role = "system", content = systemPrompt },
                        new { role = "user", content = userMessage }
                    }
                };

                string reqJson = JsonSerializer.Serialize(payload);
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/chat")
                {
                    Content = new StringContent(reqJson, Encoding.UTF8, "application/json")
                };

                using var resp = await _http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode)
                    return null;

                string respBody = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(respBody);

                string? content = null;
                if (doc.RootElement.TryGetProperty("message", out var msgEl) &&
                    msgEl.TryGetProperty("content", out var contentEl))
                {
                    content = contentEl.GetString();
                }

                if (string.IsNullOrWhiteSpace(content))
                    return null;

                var parsed = ParseFlexibleResponse(content);
                if (parsed == null || parsed.Tracks.Count == 0)
                    return null;

                parsed.ModelUsed = model;
                return parsed;
            }
            catch
            {
                return null;
            }
        }

        private static AiMusicSuggestionResult? ParseFlexibleResponse(string rawContent)
        {
            string cleaned = Regex.Replace(rawContent, @"<think>[\s\S]*?</think>", "", RegexOptions.IgnoreCase)
                .Replace("```json", "", StringComparison.OrdinalIgnoreCase)
                .Replace("```", "")
                .Trim();

            var result = new AiMusicSuggestionResult();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Ưu tiên đọc định dạng siêu gọn VIBE: / TRACK: Title | Artist | Reason
            var lines = cleaned.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                string line = rawLine.Trim().TrimStart('-', '*', '•', ' ');
                if (string.IsNullOrWhiteSpace(line)) continue;

                if (line.StartsWith("VIBE:", StringComparison.OrdinalIgnoreCase))
                {
                    result.VibeSummary = line.Substring(5).Trim().Trim('"');
                    continue;
                }

                if (line.StartsWith("TRACK:", StringComparison.OrdinalIgnoreCase) || line.Contains('|'))
                {
                    string body = line.StartsWith("TRACK:", StringComparison.OrdinalIgnoreCase)
                        ? line.Substring(6).Trim()
                        : Regex.Replace(line, @"^\d+[\.\)]\s*", "");

                    var parts = body.Split('|').Select(p => p.Trim().Trim('"', '*')).ToArray();
                    if (parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[0]))
                    {
                        string title = parts[0];
                        string artist = parts[1];
                        string reason = parts.Length >= 3 ? parts[2] : "";
                        if (seen.Add($"{title}|{artist}"))
                        {
                            result.Tracks.Add(new AiSuggestedTrack
                            {
                                Title = title,
                                Artist = artist,
                                Reason = reason
                            });
                        }
                    }
                }
            }

            if (result.Tracks.Count > 0)
            {
                result.Tracks = result.Tracks.Take(10).ToList();
                return result;
            }

            // 2. Fallback: nếu model trả về JSON
            try
            {
                int firstBrace = cleaned.IndexOf('{');
                int lastBrace = cleaned.LastIndexOf('}');
                if (firstBrace >= 0 && lastBrace > firstBrace)
                {
                    string jsonBlock = cleaned.Substring(firstBrace, lastBrace - firstBrace + 1);
                    var jsonParsed = JsonSerializer.Deserialize<AiMusicSuggestionResult>(jsonBlock, _jsonOpts);
                    if (jsonParsed != null && jsonParsed.Tracks.Count > 0)
                    {
                        jsonParsed.Tracks = jsonParsed.Tracks
                            .Where(t => t != null && !string.IsNullOrWhiteSpace(t.Title))
                            .Select(t => new AiSuggestedTrack
                            {
                                Title = t.Title.Trim(),
                                Artist = (t.Artist ?? "").Trim(),
                                Reason = (t.Reason ?? "").Trim()
                            })
                            .Where(t => seen.Add($"{t.Title}|{t.Artist}"))
                            .Take(10)
                            .ToList();
                        return jsonParsed;
                    }
                }
            }
            catch { }

            return null;
        }
    }
}

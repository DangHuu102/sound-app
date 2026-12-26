using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace soundapp
{
    public sealed class ImportedPlaylistTrack
    {
        public string SongTitle { get; set; } = "";
        public string ArtistName { get; set; } = "Sound Studio";
        public string UrlOrPath { get; set; } = "";
        public string ThumbnailUrl { get; set; } = "";
    }

    /// <summary>
    /// Xuất / Nhập danh sách phát định dạng chuẩn quốc tế M3U8 (tương thích MusicBee, Foobar2000, VLC...).
    /// </summary>
    public static class PlaylistSerializer
    {
        public static void ExportToM3U8(string filePath, string playlistName, IEnumerable<DisplayTrackRow> tracks)
        {
            var sb = new StringBuilder();
            sb.AppendLine("#EXTM3U");
            sb.AppendLine($"#PLAYLIST:{playlistName}");

            foreach (var t in tracks)
            {
                if (string.IsNullOrWhiteSpace(t.UrlOrQuery)) continue;
                string display = string.IsNullOrWhiteSpace(t.ArtistName) || t.ArtistName == "Nghệ sĩ chưa rõ"
                    ? t.SongTitle
                    : $"{t.ArtistName} - {t.SongTitle}";
                sb.AppendLine($"#EXTINF:-1,{display}");
                if (!string.IsNullOrWhiteSpace(t.SafeThumbnailUrl))
                    sb.AppendLine($"#EXTIMG:{t.SafeThumbnailUrl}");
                sb.AppendLine(t.UrlOrQuery);
            }

            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        public static (string SuggestedName, List<ImportedPlaylistTrack> Tracks) ImportFromM3U8(string filePath)
        {
            string suggestedName = Path.GetFileNameWithoutExtension(filePath);
            string baseDir = Path.GetDirectoryName(filePath) ?? "";
            var result = new List<ImportedPlaylistTrack>();
            var lines = File.ReadAllLines(filePath, Encoding.UTF8);

            string? pendingTitle = null;
            string? pendingThumb = null;

            foreach (var raw in lines)
            {
                string line = raw.Trim();
                if (string.IsNullOrWhiteSpace(line)) continue;

                if (line.StartsWith("#PLAYLIST:", StringComparison.OrdinalIgnoreCase))
                {
                    string plName = line.Substring("#PLAYLIST:".Length).Trim();
                    if (!string.IsNullOrWhiteSpace(plName)) suggestedName = plName;
                    continue;
                }

                if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = line.IndexOf(',');
                    if (comma >= 0 && comma + 1 < line.Length)
                        pendingTitle = line.Substring(comma + 1).Trim();
                    continue;
                }

                if (line.StartsWith("#EXTIMG:", StringComparison.OrdinalIgnoreCase))
                {
                    pendingThumb = line.Substring("#EXTIMG:".Length).Trim();
                    continue;
                }

                if (line.StartsWith("#")) continue;

                string target = line;
                bool isHttp = target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                           || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

                if (!isHttp && !Path.IsPathRooted(target) && !string.IsNullOrEmpty(baseDir))
                {
                    try { target = Path.GetFullPath(Path.Combine(baseDir, target)); } catch { }
                }

                if (!isHttp && !File.Exists(target))
                {
                    pendingTitle = null;
                    pendingThumb = null;
                    continue;
                }

                string titleText = !string.IsNullOrWhiteSpace(pendingTitle)
                    ? pendingTitle
                    : (isHttp ? target : Path.GetFileNameWithoutExtension(target));

                var parsed = DatabaseManager.ParseMetadata(titleText);
                string song = string.IsNullOrWhiteSpace(parsed.SongTitle) ? titleText : parsed.SongTitle;
                string artist = parsed.Artist != "Unknown Artist" ? parsed.Artist : (isHttp ? "Sound Studio" : "Nhạc trên máy");
                string thumb = !string.IsNullOrWhiteSpace(pendingThumb)
                    ? pendingThumb
                    : (!isHttp ? LocalMetadataReader.BuildLocalArtUri(target) : "");

                result.Add(new ImportedPlaylistTrack
                {
                    SongTitle = song,
                    ArtistName = artist,
                    UrlOrPath = target,
                    ThumbnailUrl = thumb
                });

                pendingTitle = null;
                pendingThumb = null;
            }

            return (suggestedName, result);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace soundapp
{
    public sealed class BackupTrackDto
    {
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Url { get; set; } = "";
        public string ThumbnailUrl { get; set; } = "";
    }

    public sealed class BackupPlaylistDto
    {
        public string Name { get; set; } = "";
        public List<BackupTrackDto> Tracks { get; set; } = new();
    }

    public sealed class BackupEqPresetDto
    {
        public string Name { get; set; } = "";
        public string GainsCsv { get; set; } = "";
        public float PreAmpDb { get; set; }
        public float StereoWidth { get; set; } = 1.0f;
    }

    public sealed class SoundStudioBackupBundle
    {
        public string App { get; set; } = "Sound Studio";
        public string Version { get; set; } = "3.2";
        public DateTime ExportedAtUtc { get; set; } = DateTime.UtcNow;
        public string OwnerDisplayName { get; set; } = "Guest";
        public List<BackupPlaylistDto> Playlists { get; set; } = new();
        public List<BackupTrackDto> Favorites { get; set; } = new();
        public List<BackupEqPresetDto> CustomEqPresets { get; set; } = new();
        public List<string> LocalFolders { get; set; } = new();
    }

    /// <summary>
    /// Sao lưu & khôi phục toàn bộ thư viện cá nhân của người dùng (Playlist, Yêu thích, Cấu hình EQ cá nhân, Thư mục nhạc máy)
    /// sang tệp JSON chuẩn mở, không phụ thuộc dịch vụ đám mây bên thứ ba.
    /// </summary>
    public static class LibraryBackupService
    {
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public static (int Playlists, int Favorites, int EqPresets) ExportUserLibraryToFile(string filePath)
        {
            var bundle = new SoundStudioBackupBundle
            {
                OwnerDisplayName = App.CurrentUser?.DisplayName ?? "Khách"
            };

            var playlists = DatabaseManager.GetPlaylists();
            foreach (var pl in playlists)
            {
                var dto = new BackupPlaylistDto { Name = pl.Name };
                foreach (var item in DatabaseManager.GetPlaylistItems(pl.Id))
                {
                    dto.Tracks.Add(new BackupTrackDto
                    {
                        Title = item.SongTitle,
                        Artist = item.ArtistName,
                        Url = item.Url,
                        ThumbnailUrl = item.ThumbnailUrl ?? ""
                    });
                }
                bundle.Playlists.Add(dto);
            }

            foreach (var fav in DatabaseManager.GetFavorites())
            {
                bundle.Favorites.Add(new BackupTrackDto
                {
                    Title = fav.SongTitle,
                    Artist = fav.ArtistName,
                    Url = fav.Url,
                    ThumbnailUrl = fav.ThumbnailUrl ?? ""
                });
            }

            foreach (var eq in DatabaseManager.GetCustomEqPresets())
            {
                bundle.CustomEqPresets.Add(new BackupEqPresetDto
                {
                    Name = eq.Name,
                    GainsCsv = eq.GainsCsv,
                    PreAmpDb = eq.PreAmpDb,
                    StereoWidth = eq.StereoWidth
                });
            }

            foreach (var folder in DatabaseManager.GetLocalFolders())
                bundle.LocalFolders.Add(folder.FolderPath);

            string json = JsonSerializer.Serialize(bundle, JsonOpts);
            File.WriteAllText(filePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            return (bundle.Playlists.Count, bundle.Favorites.Count, bundle.CustomEqPresets.Count);
        }

        public static (int PlaylistsAdded, int TracksAdded, int FavoritesAdded, int EqAdded) ImportUserLibraryFromFile(string filePath)
        {
            string json = File.ReadAllText(filePath, Encoding.UTF8);
            var bundle = JsonSerializer.Deserialize<SoundStudioBackupBundle>(json, JsonOpts)
                ?? throw new InvalidDataException("Tệp sao lưu không đúng định dạng JSON của Sound Studio.");

            int plAdded = 0, tracksAdded = 0, favAdded = 0, eqAdded = 0;

            if (bundle.Playlists != null)
            {
                foreach (var pl in bundle.Playlists)
                {
                    string name = (pl.Name ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    if (!DatabaseManager.PlaylistExists(name))
                    {
                        DatabaseManager.CreatePlaylist(name);
                        plAdded++;
                    }

                    var target = DatabaseManager.GetPlaylists()
                        .FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (target == null || pl.Tracks == null) continue;

                    foreach (var t in pl.Tracks)
                    {
                        if (string.IsNullOrWhiteSpace(t.Url)) continue;
                        string recTitle = $"{(t.Title ?? "").Trim()}\n{(t.Artist ?? "Sound Studio").Trim()}";
                        if (DatabaseManager.AddTrackToPlaylist(target.Id, recTitle, t.Url, t.ThumbnailUrl ?? ""))
                            tracksAdded++;
                    }
                }
            }

            if (bundle.Favorites != null)
            {
                var existingFavs = DatabaseManager.GetFavoriteUrlSet();
                foreach (var f in bundle.Favorites)
                {
                    if (string.IsNullOrWhiteSpace(f.Url) || existingFavs.Contains(f.Url)) continue;
                    DatabaseManager.ToggleFavorite(f.Title ?? "", f.Artist ?? "Sound Studio", f.Url, f.ThumbnailUrl ?? "");
                    existingFavs.Add(f.Url);
                    favAdded++;
                }
            }

            if (bundle.CustomEqPresets != null)
            {
                foreach (var eq in bundle.CustomEqPresets)
                {
                    if (string.IsNullOrWhiteSpace(eq.Name) || string.IsNullOrWhiteSpace(eq.GainsCsv)) continue;
                    var parts = eq.GainsCsv.Split(',');
                    if (parts.Length != 10) continue;
                    float[] gains = new float[10];
                    bool valid = true;
                    for (int i = 0; i < 10; i++)
                    {
                        if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out gains[i]))
                        {
                            valid = false;
                            break;
                        }
                    }
                    if (valid && DatabaseManager.SaveCustomEqPreset(eq.Name, gains, eq.PreAmpDb, eq.StereoWidth).Ok)
                        eqAdded++;
                }
            }

            if (bundle.LocalFolders != null)
            {
                foreach (var dir in bundle.LocalFolders)
                {
                    if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                        DatabaseManager.AddLocalFolder(dir);
                }
            }

            return (plAdded, tracksAdded, favAdded, eqAdded);
        }
    }
}

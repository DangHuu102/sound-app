using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dapper;
using Microsoft.Data.Sqlite;

namespace soundapp
{
    public class PlayHistory
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string Title { get; set; } = "";
        public string DisplayTitle => Title.Replace("\n", " - ");
        public string Url { get; set; } = "";
        public string ThumbnailUrl { get; set; } = "";
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public string SongTitle
        {
            get
            {
                var parts = Title.Split('\n', 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 1 && !string.IsNullOrWhiteSpace(parts[0]))
                    return parts[0].Trim();
                return DatabaseManager.ParseMetadata(Title).SongTitle;
            }
        }

        public string ArtistName
        {
            get
            {
                var parts = Title.Split('\n', 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[1]))
                    return parts[1].Trim() == "Unknown Artist" ? "Nghệ sĩ chưa rõ" : parts[1].Trim();
                var parsed = DatabaseManager.ParseMetadata(Title);
                return parsed.Artist == "Unknown Artist" ? "Nghệ sĩ chưa rõ" : parsed.Artist;
            }
        }

        public string? SafeThumbnailUrl => ArtworkLoader.NormalizeUrl(ThumbnailUrl);
        public bool IsCurrentlyPlaying { get; set; }
    }

    public class Playlist
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string Name { get; set; } = "";
        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }

    public class User
    {
        public int Id { get; set; }
        public string Email { get; set; } = "";
        public string PasswordHash { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string University { get; set; } = "";
        public string StudentId { get; set; } = "";
        public string Role { get; set; } = "User";
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public bool IsAdmin => string.Equals(Role, "Admin", StringComparison.OrdinalIgnoreCase);
        public string RoleDisplay => IsAdmin ? "ADMIN" : "USER";
        public bool CanDelete => !IsAdmin;
    }

    public class StreamCacheItem
    {
        public string StreamUrl { get; set; } = "";
        public DateTime ExpiresAt { get; set; }
    }

    public class PlaylistSummary
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int TrackCount { get; set; }
        public string? CoverUrl { get; set; }
    }

    public static class DatabaseManager
    {
        private static readonly object _initLock = new();
        private static bool _isDbInitialized = false;
        private static bool _isPlaylistsInitialized = false;

        private static string GetDbPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "soundapp.db");
        }

        private static string GetConnectionString()
        {
            return $"Data Source={GetDbPath()};Default Timeout=5;";
        }

        private static int CurrentUserId => App.CurrentUser?.Id ?? 0;

        public static void InitializeDatabase()
        {
            if (_isDbInitialized) return;
            lock (_initLock)
            {
                if (_isDbInitialized) return;
                using (var connection = new SqliteConnection(GetConnectionString()))
                {
                    connection.Open();
                    connection.Execute("PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;");

                    connection.Execute(@"
                        CREATE TABLE IF NOT EXISTS Users (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            Email TEXT NOT NULL UNIQUE,
                            PasswordHash TEXT NOT NULL,
                            DisplayName TEXT NOT NULL,
                            University TEXT,
                            StudentId TEXT,
                            Role TEXT NOT NULL DEFAULT 'User',
                            CreatedAt DATETIME DEFAULT CURRENT_TIMESTAMP
                        );
                        CREATE TABLE IF NOT EXISTS Tracks (
                            Id TEXT PRIMARY KEY,
                            Title TEXT NOT NULL,
                            ArtistName TEXT,
                            YoutubeUrl TEXT UNIQUE,
                            ThumbnailUrl TEXT
                        );
                        CREATE TABLE IF NOT EXISTS StreamCache (
                            YoutubeUrl TEXT PRIMARY KEY,
                            StreamUrl TEXT NOT NULL,
                            ExpiresAt DATETIME NOT NULL
                        );
                        CREATE TABLE IF NOT EXISTS PlayHistory (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            UserId INTEGER NOT NULL DEFAULT 0,
                            Title TEXT NOT NULL,
                            Url TEXT NOT NULL,
                            ThumbnailUrl TEXT NOT NULL,
                            CreatedAt DATETIME DEFAULT CURRENT_TIMESTAMP
                        );");

                    // Cố gắng thêm cột nếu bảng đã tồn tại từ bản cũ
                    try { connection.Execute("ALTER TABLE Users ADD COLUMN University TEXT;"); } catch { }
                    try { connection.Execute("ALTER TABLE Users ADD COLUMN StudentId TEXT;"); } catch { }
                    try { connection.Execute("ALTER TABLE Users ADD COLUMN Role TEXT NOT NULL DEFAULT 'User';"); } catch { }

                    // Seed tài khoản Admin mặc định (nếu chưa tồn tại) và đảm bảo luôn mang vai trò Admin
                    var adminExists = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM Users WHERE LOWER(Email) = 'admin@soundstudio.com'");
                    if (adminExists == 0)
                    {
                        connection.Execute(
                            "INSERT INTO Users (Email, PasswordHash, DisplayName, University, StudentId, Role) VALUES (@Email, @Hash, @Name, @Uni, @StudentId, 'Admin')",
                            new { Email = "admin@soundstudio.com", Hash = HashPassword("admin"), Name = "admin", Uni = "System", StudentId = "000000" });
                    }
                    else
                    {
                        connection.Execute("UPDATE Users SET Role = 'Admin' WHERE LOWER(Email) = 'admin@soundstudio.com'");
                    }

                    // Di trú bảng PlayHistory cũ (chưa có cột UserId) -> gán dữ liệu cũ cho tài khoản admin
                    bool migratedHistoryUserId = false;
                    try
                    {
                        connection.Execute("ALTER TABLE PlayHistory ADD COLUMN UserId INTEGER NOT NULL DEFAULT 0;");
                        migratedHistoryUserId = true;
                    }
                    catch { }

                    if (migratedHistoryUserId)
                    {
                        var adminId = connection.QueryFirstOrDefault<int>("SELECT Id FROM Users WHERE LOWER(Email) = 'admin@soundstudio.com' LIMIT 1");
                        if (adminId > 0)
                            connection.Execute("UPDATE PlayHistory SET UserId = @AdminId WHERE UserId = 0", new { AdminId = adminId });
                    }

                    // Chỉ dọn các bản ghi StreamCache đã hết hạn
                    connection.Execute("DELETE FROM StreamCache WHERE ExpiresAt <= @Now", new { Now = DateTime.UtcNow });
                }
                _isDbInitialized = true;
            }
        }

        public static (string Artist, string SongTitle) ParseMetadata(string youtubeTitle)
        {
            // 1. Loại bỏ các noise tags: (Official Music Video), [MV], (Lyric Video), 4K...
            string cleaned = System.Text.RegularExpressions.Regex.Replace(
                youtubeTitle, 
                @"\s*[\[\(](official.*?|audio|mv|lyrics?|visualizer|live|4k|hd)[\)\]]", 
                "", 
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            cleaned = System.Text.RegularExpressions.Regex.Replace(
                cleaned, 
                @"\s*(?://|\||-)\s*(?:OFFICIAL.*?|MV|LYRIC.*?)$", 
                "", 
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            // 2. Tách theo dấu " - ", " – ", " | "
            var parts = cleaned.Split(new[] { " - ", " – ", " | " }, 2, StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length == 2)
            {
                return (parts[0].Trim(), parts[1].Trim());
            }
            return ("Unknown Artist", cleaned.Trim());
        }

        public static string? GetValidStreamUrl(string youtubeUrl)
        {
            using (var connection = new SqliteConnection(GetConnectionString()))
            {
                var cache = connection.QueryFirstOrDefault<StreamCacheItem>("SELECT StreamUrl, ExpiresAt FROM StreamCache WHERE YoutubeUrl = @Url", new { Url = youtubeUrl });
                if (cache != null && cache.ExpiresAt > DateTime.UtcNow)
                {
                    return cache.StreamUrl;
                }
                return null;
            }
        }

        public static void SaveStreamUrl(string youtubeUrl, string streamUrl)
        {
            using (var connection = new SqliteConnection(GetConnectionString()))
            {
                var expiresAt = DateTime.UtcNow.AddHours(4); // Hạn của Youtube thường là 6h, đặt 4h cho an toàn
                connection.Execute(@"
                    INSERT OR REPLACE INTO StreamCache (YoutubeUrl, StreamUrl, ExpiresAt) 
                    VALUES (@YoutubeUrl, @StreamUrl, @ExpiresAt)", 
                    new { YoutubeUrl = youtubeUrl, StreamUrl = streamUrl, ExpiresAt = expiresAt });
            }
        }

        // Hash mật khẩu đơn giản (production nên dùng BCrypt)
        private static string HashPassword(string password)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var bytes = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(password + "soundstudio_salt"));
            return Convert.ToHexString(bytes);
        }

        public static bool Register(string email, string password, string displayName, string university, string studentId)
        {
            try
            {
                using var connection = new SqliteConnection(GetConnectionString());
                // Mọi tài khoản tạo qua đăng ký OTP luôn là Người dùng phổ thông (Role = 'User')
                connection.Execute(
                    "INSERT INTO Users (Email, PasswordHash, DisplayName, University, StudentId, Role) VALUES (@Email, @Hash, @Name, @Uni, @StudentId, 'User')",
                    new { Email = email.ToLower(), Hash = HashPassword(password), Name = displayName, Uni = university, StudentId = studentId });
                return true;
            }
            catch { return false; } // Email đã tồn tại
        }

        public static List<User> GetAllUsers()
        {
            if (App.CurrentUser?.IsAdmin != true)
                return new List<User>();

            using var connection = new SqliteConnection(GetConnectionString());
            return connection.Query<User>("SELECT * FROM Users ORDER BY CASE WHEN Role = 'Admin' THEN 0 ELSE 1 END, CreatedAt DESC").ToList();
        }

        public static bool DeleteUserAccount(int userId)
        {
            if (App.CurrentUser?.IsAdmin != true)
                return false;

            using var connection = new SqliteConnection(GetConnectionString());
            connection.Open();
            using var tran = connection.BeginTransaction();
            try
            {
                var target = connection.QueryFirstOrDefault<User>("SELECT * FROM Users WHERE Id = @Id", new { Id = userId }, tran);
                if (target == null || target.IsAdmin)
                {
                    tran.Rollback();
                    return false;
                }

                connection.Execute("DELETE FROM PlaylistItems WHERE PlaylistId IN (SELECT Id FROM Playlists WHERE UserId = @Id)", new { Id = userId }, tran);
                connection.Execute("DELETE FROM Playlists WHERE UserId = @Id", new { Id = userId }, tran);
                connection.Execute("DELETE FROM Favorites WHERE UserId = @Id", new { Id = userId }, tran);
                connection.Execute("DELETE FROM PlayHistory WHERE UserId = @Id", new { Id = userId }, tran);
                connection.Execute("DELETE FROM Users WHERE Id = @Id", new { Id = userId }, tran);
                tran.Commit();
                return true;
            }
            catch
            {
                tran.Rollback();
                return false;
            }
        }

        public static (int TotalUsers, int TotalPlaylists, int TotalHistory) GetSystemStats()
        {
            if (App.CurrentUser?.IsAdmin != true)
                return (0, 0, 0);

            using var connection = new SqliteConnection(GetConnectionString());
            int users = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM Users");
            int playlists = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM Playlists");
            int history = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM PlayHistory");
            return (users, playlists, history);
        }

        public static User? Login(string emailOrUsername, string password)
        {
            using var connection = new SqliteConnection(GetConnectionString());
            // Cho phép đăng nhập bằng email HOẶC username (DisplayName)
            return connection.QueryFirstOrDefault<User>(
                @"SELECT * FROM Users 
                  WHERE (LOWER(Email) = LOWER(@Input) OR LOWER(DisplayName) = LOWER(@Input))
                  AND PasswordHash = @Hash",
                new { Input = emailOrUsername.Trim(), Hash = HashPassword(password) });
        }

        public static void AddHistory(string title, string url, string thumbnailUrl)
        {
            var meta = ParseMetadata(title);
            AddHistory(meta.SongTitle, meta.Artist, url, thumbnailUrl);
        }

        public static void AddHistory(string songTitle, string artistName, string url, string thumbnailUrl, int? userIdOverride = null)
        {
            string cleanSong = string.IsNullOrWhiteSpace(songTitle) ? "Bài hát chưa rõ tên" : songTitle.Trim();
            string cleanArtist = string.IsNullOrWhiteSpace(artistName) ? "Sound Studio" : artistName.Trim();
            int uid = userIdOverride ?? CurrentUserId;

            using (var connection = new SqliteConnection(GetConnectionString()))
            {
                connection.Open();
                using var tran = connection.BeginTransaction();
                try
                {
                    connection.Execute(@"
                        INSERT OR IGNORE INTO Tracks (Id, Title, ArtistName, YoutubeUrl, ThumbnailUrl)
                        VALUES (@Id, @Title, @ArtistName, @YoutubeUrl, @ThumbnailUrl)",
                        new { Id = Guid.NewGuid().ToString(), Title = cleanSong, ArtistName = cleanArtist, YoutubeUrl = url, ThumbnailUrl = thumbnailUrl }, tran);

                    connection.Execute("DELETE FROM PlayHistory WHERE Url = @Url AND UserId = @UserId",
                        new { Url = url, UserId = uid }, tran);
                    
                    connection.Execute(@"
                        INSERT INTO PlayHistory (UserId, Title, Url, ThumbnailUrl, CreatedAt)
                        VALUES (@UserId, @Title, @Url, @ThumbnailUrl, @CreatedAt)",
                        new { UserId = uid, Title = cleanSong + "\n" + cleanArtist, Url = url, ThumbnailUrl = thumbnailUrl, CreatedAt = DateTime.Now }, tran);
                        
                    tran.Commit();
                }
                catch { tran.Rollback(); }
            }
        }

        public static List<PlayHistory> GetHistory()
        {
            using (var connection = new SqliteConnection(GetConnectionString()))
            {
                return connection.Query<PlayHistory>(
                    "SELECT * FROM PlayHistory WHERE UserId = @UserId ORDER BY CreatedAt DESC LIMIT 50",
                    new { UserId = CurrentUserId }).ToList();
            }
        }

        public static void ClearHistory()
        {
            using (var connection = new SqliteConnection(GetConnectionString()))
            {
                connection.Execute("DELETE FROM PlayHistory WHERE UserId = @UserId", new { UserId = CurrentUserId });
            }
        }

        public static void InitializePlaylists()
        {
            if (_isPlaylistsInitialized) return;
            lock (_initLock)
            {
                if (_isPlaylistsInitialized) return;
                using (var connection = new SqliteConnection(GetConnectionString()))
                {
                    connection.Open();
                    connection.Execute(@"
                        CREATE TABLE IF NOT EXISTS Playlists (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            UserId INTEGER NOT NULL DEFAULT 0,
                            Name TEXT NOT NULL,
                            CreatedAt DATETIME DEFAULT CURRENT_TIMESTAMP
                        );
                        CREATE TABLE IF NOT EXISTS PlaylistItems (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            PlaylistId INTEGER,
                            Title TEXT,
                            Url TEXT,
                            ThumbnailUrl TEXT,
                            CreatedAt DATETIME DEFAULT CURRENT_TIMESTAMP,
                            FOREIGN KEY(PlaylistId) REFERENCES Playlists(Id)
                        );
                        CREATE TABLE IF NOT EXISTS Favorites (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            UserId INTEGER NOT NULL DEFAULT 0,
                            Title TEXT NOT NULL,
                            Url TEXT NOT NULL,
                            ThumbnailUrl TEXT NOT NULL,
                            CreatedAt DATETIME DEFAULT CURRENT_TIMESTAMP
                        );");

                    // Di trú bảng Playlists cũ -> chuyển toàn bộ playlist tạo trước đó (như KDA) về riêng tài khoản admin
                    bool migratedPlaylistUserId = false;
                    try
                    {
                        connection.Execute("ALTER TABLE Playlists ADD COLUMN UserId INTEGER NOT NULL DEFAULT 0;");
                        migratedPlaylistUserId = true;
                    }
                    catch { }

                    if (migratedPlaylistUserId)
                    {
                        var adminId = connection.QueryFirstOrDefault<int>("SELECT Id FROM Users WHERE LOWER(Email) = 'admin@soundstudio.com' LIMIT 1");
                        if (adminId > 0)
                            connection.Execute("UPDATE Playlists SET UserId = @AdminId WHERE UserId = 0", new { AdminId = adminId });
                    }
                }
                _isPlaylistsInitialized = true;
            }
        }

        public static List<PlaylistSummary> GetPlaylistsWithSummary()
        {
            using var connection = new SqliteConnection(GetConnectionString());
            return connection.Query<PlaylistSummary>(
                @"SELECT p.Id,
                         p.Name,
                         (SELECT COUNT(1) FROM PlaylistItems pi WHERE pi.PlaylistId = p.Id) AS TrackCount,
                         (SELECT pi.ThumbnailUrl FROM PlaylistItems pi
                          WHERE pi.PlaylistId = p.Id AND pi.ThumbnailUrl IS NOT NULL AND TRIM(pi.ThumbnailUrl) <> ''
                          ORDER BY pi.CreatedAt ASC LIMIT 1) AS CoverUrl
                  FROM Playlists p
                  WHERE p.UserId = @UserId
                  ORDER BY p.CreatedAt DESC",
                new { UserId = CurrentUserId }).ToList();
        }

        public static List<Playlist> GetPlaylists()
        {
            using (var connection = new SqliteConnection(GetConnectionString()))
            {
                return connection.Query<Playlist>(
                    "SELECT * FROM Playlists WHERE UserId = @UserId ORDER BY CreatedAt DESC",
                    new { UserId = CurrentUserId }).ToList();
            }
        }

        public static List<PlayHistory> GetPlaylistItems(int playlistId)
        {
            using (var connection = new SqliteConnection(GetConnectionString()))
            {
                return connection.Query<PlayHistory>(
                    @"SELECT pi.Id, p.UserId, pi.Title, pi.Url, pi.ThumbnailUrl, pi.CreatedAt
                      FROM PlaylistItems pi
                      INNER JOIN Playlists p ON p.Id = pi.PlaylistId
                      WHERE pi.PlaylistId = @PlaylistId AND p.UserId = @UserId
                      ORDER BY pi.CreatedAt ASC",
                    new { PlaylistId = playlistId, UserId = CurrentUserId }).ToList();
            }
        }

        public static void CreatePlaylist(string name)
        {
            using (var connection = new SqliteConnection(GetConnectionString()))
            {
                connection.Execute(
                    "INSERT INTO Playlists (Name, UserId) VALUES (@Name, @UserId)",
                    new { Name = name, UserId = CurrentUserId });
            }
        }

        public static bool PlaylistExists(string name)
        {
            using var connection = new SqliteConnection(GetConnectionString());
            return connection.QueryFirstOrDefault<int>(
                "SELECT COUNT(1) FROM Playlists WHERE LOWER(Name) = LOWER(@Name) AND UserId = @UserId",
                new { Name = name.Trim(), UserId = CurrentUserId }) > 0;
        }

        public static void DeletePlaylist(int playlistId)
        {
            using var connection = new SqliteConnection(GetConnectionString());
            connection.Open();
            using var tran = connection.BeginTransaction();
            try
            {
                int owned = connection.QueryFirstOrDefault<int>(
                    "SELECT COUNT(1) FROM Playlists WHERE Id = @Id AND UserId = @UserId",
                    new { Id = playlistId, UserId = CurrentUserId }, tran);

                if (owned > 0)
                {
                    connection.Execute("DELETE FROM PlaylistItems WHERE PlaylistId = @Id", new { Id = playlistId }, tran);
                    connection.Execute("DELETE FROM Playlists WHERE Id = @Id AND UserId = @UserId",
                        new { Id = playlistId, UserId = CurrentUserId }, tran);
                }
                tran.Commit();
            }
            catch { tran.Rollback(); }
        }

        public static void RemovePlaylistItem(int itemId)
        {
            using var connection = new SqliteConnection(GetConnectionString());
            connection.Execute(
                @"DELETE FROM PlaylistItems
                  WHERE Id = @Id
                    AND PlaylistId IN (SELECT Id FROM Playlists WHERE UserId = @UserId)",
                new { Id = itemId, UserId = CurrentUserId });
        }

        public static bool UserExistsByEmail(string email)
        {
            using var connection = new SqliteConnection(GetConnectionString());
            return connection.QueryFirstOrDefault<int>(
                "SELECT COUNT(1) FROM Users WHERE LOWER(Email) = LOWER(@Email)",
                new { Email = email.Trim() }) > 0;
        }

        public static bool UserExistsByDisplayName(string displayName)
        {
            using var connection = new SqliteConnection(GetConnectionString());
            return connection.QueryFirstOrDefault<int>(
                "SELECT COUNT(1) FROM Users WHERE LOWER(DisplayName) = LOWER(@Name)",
                new { Name = displayName.Trim() }) > 0;
        }

        public static bool UpdatePassword(string email, string newPassword)
        {
            using var connection = new SqliteConnection(GetConnectionString());
            int rows = connection.Execute(
                "UPDATE Users SET PasswordHash = @Hash WHERE LOWER(Email) = LOWER(@Email)",
                new { Email = email.Trim(), Hash = HashPassword(newPassword) });
            return rows > 0;
        }

        private static string GetSessionFilePath() =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "session.dat");

        public static void SaveRememberedUser(int userId)
        {
            try { File.WriteAllText(GetSessionFilePath(), userId.ToString()); } catch { }
        }

        public static User? LoadRememberedUser()
        {
            try
            {
                string path = GetSessionFilePath();
                if (!File.Exists(path)) return null;
                if (!int.TryParse(File.ReadAllText(path).Trim(), out int userId)) return null;
                using var connection = new SqliteConnection(GetConnectionString());
                return connection.QueryFirstOrDefault<User>("SELECT * FROM Users WHERE Id = @Id", new { Id = userId });
            }
            catch { return null; }
        }

        public static void ClearRememberedUser()
        {
            try
            {
                string path = GetSessionFilePath();
                if (File.Exists(path)) File.Delete(path);
            }
            catch { }
        }

        public static bool AddTrackToPlaylist(int playlistId, string title, string url, string thumbUrl)
        {
            using (var connection = new SqliteConnection(GetConnectionString()))
            {
                var ownsPlaylist = connection.QueryFirstOrDefault<int>(
                    "SELECT COUNT(1) FROM Playlists WHERE Id = @PlaylistId AND UserId = @UserId",
                    new { PlaylistId = playlistId, UserId = CurrentUserId });
                if (ownsPlaylist == 0) return false;

                // Tránh thêm trùng bài hát vào cùng 1 playlist
                var exists = connection.QueryFirstOrDefault<int>(
                    "SELECT COUNT(1) FROM PlaylistItems WHERE PlaylistId = @PlaylistId AND Url = @Url",
                    new { PlaylistId = playlistId, Url = url });

                if (exists == 0)
                {
                    connection.Execute(
                        "INSERT INTO PlaylistItems (PlaylistId, Title, Url, ThumbnailUrl) VALUES (@PlaylistId, @Title, @Url, @ThumbnailUrl)",
                        new { PlaylistId = playlistId, Title = title, Url = url, ThumbnailUrl = thumbUrl });
                    return true;
                }
                return false;
            }
        }

        public static bool IsFavorite(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            using var connection = new SqliteConnection(GetConnectionString());
            return connection.QueryFirstOrDefault<int>(
                "SELECT COUNT(1) FROM Favorites WHERE UserId = @UserId AND Url = @Url",
                new { UserId = CurrentUserId, Url = url }) > 0;
        }

        public static bool ToggleFavorite(string songTitle, string artistName, string url, string thumbnailUrl)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            string cleanSong = string.IsNullOrWhiteSpace(songTitle) ? "Bài hát chưa rõ tên" : songTitle.Trim();
            string cleanArtist = string.IsNullOrWhiteSpace(artistName) ? "Sound Studio" : artistName.Trim();
            int uid = CurrentUserId;

            using var connection = new SqliteConnection(GetConnectionString());
            int exists = connection.QueryFirstOrDefault<int>(
                "SELECT COUNT(1) FROM Favorites WHERE UserId = @UserId AND Url = @Url",
                new { UserId = uid, Url = url });

            if (exists > 0)
            {
                connection.Execute("DELETE FROM Favorites WHERE UserId = @UserId AND Url = @Url",
                    new { UserId = uid, Url = url });
                return false;
            }

            connection.Execute(
                "INSERT INTO Favorites (UserId, Title, Url, ThumbnailUrl, CreatedAt) VALUES (@UserId, @Title, @Url, @ThumbnailUrl, @CreatedAt)",
                new { UserId = uid, Title = cleanSong + "\n" + cleanArtist, Url = url, ThumbnailUrl = thumbnailUrl ?? "", CreatedAt = DateTime.Now });
            return true;
        }

        public static List<PlayHistory> GetFavorites()
        {
            using var connection = new SqliteConnection(GetConnectionString());
            return connection.Query<PlayHistory>(
                "SELECT Id, UserId, Title, Url, ThumbnailUrl, CreatedAt FROM Favorites WHERE UserId = @UserId ORDER BY CreatedAt DESC",
                new { UserId = CurrentUserId }).ToList();
        }

        public static HashSet<string> GetFavoriteUrlSet()
        {
            using var connection = new SqliteConnection(GetConnectionString());
            var urls = connection.Query<string>(
                "SELECT Url FROM Favorites WHERE UserId = @UserId",
                new { UserId = CurrentUserId });
            return new HashSet<string>(urls, StringComparer.OrdinalIgnoreCase);
        }

        public static void RemoveFavoriteById(int favId)
        {
            using var connection = new SqliteConnection(GetConnectionString());
            connection.Execute("DELETE FROM Favorites WHERE Id = @Id AND UserId = @UserId",
                new { Id = favId, UserId = CurrentUserId });
        }

        public static string? SearchLocalTrack(string query)
        {
            using (var connection = new SqliteConnection(GetConnectionString()))
            {
                var sql = @"
                    SELECT t.YoutubeUrl 
                    FROM Tracks t
                    WHERE (t.Title LIKE @Query OR t.ArtistName LIKE @Query)
                      AND EXISTS (SELECT 1 FROM PlayHistory h WHERE h.Url = t.YoutubeUrl AND h.UserId = @UserId)
                    ORDER BY (SELECT COUNT(*) FROM PlayHistory h WHERE h.Url = t.YoutubeUrl AND h.UserId = @UserId) DESC
                    LIMIT 1";
                
                return connection.QueryFirstOrDefault<string>(sql, new { Query = $"%{query}%", UserId = CurrentUserId });
            }
        }
    }
}

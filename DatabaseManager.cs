using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using AdysTech.CredentialManager;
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
        public bool IsManager => string.Equals(Role, "Manager", StringComparison.OrdinalIgnoreCase);
        public bool IsSelf => App.CurrentUser != null && App.CurrentUser.Id == Id;
        public bool IsSystemRootAdmin => string.Equals(Email, "admin@soundstudio.com", StringComparison.OrdinalIgnoreCase);
        public bool CanAccessManagement => IsAdmin || IsManager;
        public string RoleDisplay => IsAdmin ? "ADMIN" : (IsManager ? "MANAGER" : "USER");
        public string RoleDescription => IsAdmin
            ? "Toàn quyền hệ thống — Cấu hình SMTP, AI Ollama, cấp quyền & quản lý toàn bộ"
            : (IsManager
                ? "Quản lý ứng dụng — Kiểm duyệt Playlist, dọn bộ nhớ đệm & quản lý User"
                : "Người dùng phổ thông — Nghe nhạc, Playlist, Yêu thích & AI DJ cá nhân");
        public bool CanDelete =>
            (App.CurrentUser?.IsAdmin == true && !IsAdmin && !IsSelf && !IsSystemRootAdmin) ||
            (App.CurrentUser?.IsManager == true && !IsAdmin && !IsManager && !IsSelf);
        public bool CanChangeRole => App.CurrentUser?.IsAdmin == true && !IsSelf && !IsSystemRootAdmin;
        public bool CanGrantAdmin => CanChangeRole && !IsAdmin;
        public bool CanGrantManager => CanChangeRole && !IsManager;
        public bool CanSetUser => CanChangeRole && (IsAdmin || IsManager);
    }

    public class ManagedPlaylistItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string OwnerName { get; set; } = "Khách";
        public string OwnerEmail { get; set; } = "";
        public int TrackCount { get; set; }
    }

    public class UserTasteProfile
    {
        public List<string> TopArtists { get; set; } = new();
        public List<string> AvoidArtists { get; set; } = new();
        public List<string> FavoriteSongs { get; set; } = new();
        public List<string> RecentSongs { get; set; } = new();
        public HashSet<string> HeardUrls { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public string TimeOfDayMood { get; set; } = "buổi tối";

        public bool HasData => TopArtists.Count > 0 || FavoriteSongs.Count > 0 || RecentSongs.Count > 0;

        public string ToPromptSummary()
        {
            var parts = new List<string>();
            parts.Add($"Khung giờ hiện tại: {TimeOfDayMood}");
            if (TopArtists.Count > 0)
                parts.Add($"Nghệ sĩ yêu thích nhất: {string.Join(", ", TopArtists.Take(6))}");
            if (FavoriteSongs.Count > 0)
                parts.Add($"Bài đã thả tim: {string.Join("; ", FavoriteSongs.Take(6))}");
            if (RecentSongs.Count > 0)
                parts.Add($"Bài nghe gần đây: {string.Join("; ", RecentSongs.Take(6))}");
            if (AvoidArtists.Count > 0)
                parts.Add($"Nghệ sĩ hay bỏ qua (tránh gợi ý): {string.Join(", ", AvoidArtists.Take(4))}");
            return string.Join("\n", parts);
        }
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

    public class CachedLyricsItem
    {
        public string CacheKey { get; set; } = "";
        public string? SyncedLrc { get; set; }
        public string? PlainLyrics { get; set; }
        public bool IsInstrumental { get; set; }
    }

    public class SearchHistoryItem
    {
        public int Id { get; set; }
        public string Query { get; set; } = "";
        public bool IsAiMode { get; set; }
        public string ModeBadge => IsAiMode ? "AI" : "";
    }

    public class CustomEqPresetItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string GainsCsv { get; set; } = "";
        public float PreAmpDb { get; set; }
        public float StereoWidth { get; set; } = 1.0f;
    }

    public class InsightBarItem
    {
        public int Rank { get; set; }
        public string Title { get; set; } = "";
        public string Subtitle { get; set; } = "";
        public int Value { get; set; }
        public string ValueLabel { get; set; } = "";
        public double FillPercent { get; set; } // 0..100
        public double BarPixelWidth { get; set; } // precomputed clean pixel width for smooth bar layout
    }

    public class ListeningInsights
    {
        public List<InsightBarItem> TopArtists { get; set; } = new();
        public List<InsightBarItem> TopSongs { get; set; } = new();
        public List<InsightBarItem> TimeSlots { get; set; } = new();
        public int TotalEvents { get; set; }
        public string PeakSummary { get; set; } = "Hãy nghe thêm nhạc để khám phá chân dung âm nhạc của bạn!";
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
                        );
                        CREATE TABLE IF NOT EXISTS UserTasteSignals (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            UserId INTEGER NOT NULL DEFAULT 0,
                            ArtistName TEXT NOT NULL,
                            SongTitle TEXT NOT NULL,
                            Url TEXT NOT NULL,
                            SignalType TEXT NOT NULL,
                            HourOfDay INTEGER NOT NULL DEFAULT 0,
                            CreatedAt DATETIME DEFAULT CURRENT_TIMESTAMP
                        );
                        CREATE TABLE IF NOT EXISTS AppSettings (
                            Key TEXT PRIMARY KEY,
                            Value TEXT NOT NULL
                        );
                        CREATE TABLE IF NOT EXISTS LyricsCache (
                            CacheKey TEXT PRIMARY KEY,
                            SyncedLrc TEXT,
                            PlainLyrics TEXT,
                            IsInstrumental INTEGER NOT NULL DEFAULT 0,
                            UpdatedAt DATETIME DEFAULT CURRENT_TIMESTAMP
                        );
                        CREATE TABLE IF NOT EXISTS LocalFolders (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            UserId INTEGER NOT NULL DEFAULT 0,
                            FolderPath TEXT NOT NULL,
                            CreatedAt DATETIME DEFAULT CURRENT_TIMESTAMP
                        );
                        CREATE TABLE IF NOT EXISTS SearchHistory (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            UserId INTEGER NOT NULL DEFAULT 0,
                            Query TEXT NOT NULL,
                            IsAiMode INTEGER NOT NULL DEFAULT 0,
                            UpdatedAt DATETIME DEFAULT CURRENT_TIMESTAMP
                        );
                        CREATE TABLE IF NOT EXISTS CustomEqPresets (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            UserId INTEGER NOT NULL DEFAULT 0,
                            Name TEXT NOT NULL,
                            GainsCsv TEXT NOT NULL,
                            PreAmpDb REAL NOT NULL DEFAULT 0,
                            StereoWidth REAL NOT NULL DEFAULT 1,
                            CreatedAt DATETIME DEFAULT CURRENT_TIMESTAMP
                        );
                        CREATE TABLE IF NOT EXISTS SavedQueue (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            UserId INTEGER NOT NULL DEFAULT 0,
                            SortOrder INTEGER NOT NULL DEFAULT 0,
                            Title TEXT NOT NULL,
                            ArtistName TEXT,
                            Url TEXT NOT NULL,
                            ThumbnailUrl TEXT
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

                    // Seed tài khoản Manager mặc định (chỉ có quyền quản lý ứng dụng, không sửa cấu hình hệ thống/SMTP)
                    var managerExists = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM Users WHERE LOWER(Email) = 'manager@soundstudio.com'");
                    if (managerExists == 0)
                    {
                        connection.Execute(
                            "INSERT INTO Users (Email, PasswordHash, DisplayName, University, StudentId, Role) VALUES (@Email, @Hash, @Name, @Uni, @StudentId, 'Manager')",
                            new { Email = "manager@soundstudio.com", Hash = HashPassword("manager"), Name = "manager", Uni = "App Management", StudentId = "000001" });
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

        public static void RemoveStreamCache(string youtubeUrl)
        {
            if (string.IsNullOrWhiteSpace(youtubeUrl)) return;
            try
            {
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Execute("DELETE FROM StreamCache WHERE YoutubeUrl = @Url", new { Url = youtubeUrl });
            }
            catch { }
        }

        // Băm mật khẩu chuẩn bảo mật PBKDF2-SHA256 có muối ngẫu nhiên từng tài khoản
        // (tương thích ngược và tự nâng cấp dần các tài khoản SHA-256 cũ khi đăng nhập)
        private const int Pbkdf2Iterations = 100_000;
        private const string SessionCredentialKey = "SoundStudio_Session";

        private static string HashPassword(string password)
        {
            byte[] salt = RandomNumberGenerator.GetBytes(16);
            byte[] key = Rfc2898DeriveBytes.Pbkdf2(
                password,
                salt,
                Pbkdf2Iterations,
                HashAlgorithmName.SHA256,
                32);
            return $"pbkdf2${Pbkdf2Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
        }

        private static string LegacyHashPassword(string password)
        {
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(password + "soundstudio_salt"));
            return Convert.ToHexString(bytes);
        }

        private static bool VerifyPassword(string password, string storedHash, out bool needsUpgrade)
        {
            needsUpgrade = false;
            if (string.IsNullOrEmpty(storedHash)) return false;

            if (storedHash.StartsWith("pbkdf2$", StringComparison.Ordinal))
            {
                var parts = storedHash.Split('$');
                if (parts.Length == 4 && int.TryParse(parts[1], out int iterations))
                {
                    try
                    {
                        byte[] salt = Convert.FromBase64String(parts[2]);
                        byte[] expected = Convert.FromBase64String(parts[3]);
                        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(
                            password,
                            salt,
                            iterations,
                            HashAlgorithmName.SHA256,
                            expected.Length);
                        return CryptographicOperations.FixedTimeEquals(actual, expected);
                    }
                    catch { return false; }
                }
                return false;
            }

            // Tương thích ngược với tài khoản SHA-256 cũ
            string legacy = LegacyHashPassword(password);
            bool match = string.Equals(storedHash, legacy, StringComparison.OrdinalIgnoreCase);
            if (match) needsUpgrade = true;
            return match;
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
            if (App.CurrentUser?.CanAccessManagement != true)
                return new List<User>();

            using var connection = new SqliteConnection(GetConnectionString());
            return connection.Query<User>(
                @"SELECT * FROM Users
                  ORDER BY CASE WHEN Role = 'Admin' THEN 0 WHEN Role = 'Manager' THEN 1 ELSE 2 END, CreatedAt DESC").ToList();
        }

        public static bool UpdateUserRole(int userId, string newRole)
        {
            // Chỉ Admin mới có quyền cấp/thay đổi vai trò (User / Manager / Admin)
            if (App.CurrentUser?.IsAdmin != true)
                return false;

            // Không cho tự hạ quyền chính mình để tránh mất quyền Admin
            if (App.CurrentUser.Id == userId)
                return false;

            string normalizedRole;
            if (string.Equals(newRole, "Admin", StringComparison.OrdinalIgnoreCase))
                normalizedRole = "Admin";
            else if (string.Equals(newRole, "Manager", StringComparison.OrdinalIgnoreCase))
                normalizedRole = "Manager";
            else if (string.Equals(newRole, "User", StringComparison.OrdinalIgnoreCase))
                normalizedRole = "User";
            else
                return false;

            using var connection = new SqliteConnection(GetConnectionString());
            var target = connection.QueryFirstOrDefault<User>("SELECT * FROM Users WHERE Id = @Id", new { Id = userId });
            if (target == null || target.IsSystemRootAdmin)
                return false;

            int rows = connection.Execute("UPDATE Users SET Role = @Role WHERE Id = @Id", new { Role = normalizedRole, Id = userId });
            return rows > 0;
        }

        public static User? GetUserById(int userId)
        {
            using var connection = new SqliteConnection(GetConnectionString());
            return connection.QueryFirstOrDefault<User>("SELECT * FROM Users WHERE Id = @Id", new { Id = userId });
        }

        public static (int Playlists, int Favorites, int HistoryCount) GetUserPersonalStats(int userId)
        {
            using var connection = new SqliteConnection(GetConnectionString());
            int playlists = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM Playlists WHERE UserId = @Id", new { Id = userId });
            int favorites = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM Favorites WHERE UserId = @Id", new { Id = userId });
            int history = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM PlayHistory WHERE UserId = @Id", new { Id = userId });
            return (playlists, favorites, history);
        }

        public static (int Playlists, int Favorites, int HistoryCount, int LocalFolders, int CompletedPlays) GetUserExtendedStats(int userId)
        {
            using var connection = new SqliteConnection(GetConnectionString());
            int playlists = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM Playlists WHERE UserId = @Id", new { Id = userId });
            int favorites = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM Favorites WHERE UserId = @Id", new { Id = userId });
            int history = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM PlayHistory WHERE UserId = @Id", new { Id = userId });
            int folders = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM LocalFolders WHERE UserId = @Id", new { Id = userId });
            int completed = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM UserTasteSignals WHERE UserId = @Id AND SignalType = 'complete'", new { Id = userId });
            return (playlists, favorites, history, folders, completed);
        }

        public static bool ResetOwnTasteProfile(int userId)
        {
            if (App.CurrentUser == null || App.CurrentUser.Id != userId)
                return false;
            try
            {
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Execute("DELETE FROM UserTasteSignals WHERE UserId = @Id", new { Id = userId });
                return true;
            }
            catch { return false; }
        }

        public static (bool Ok, string Message) UpdateOwnProfile(int userId, string displayName, string university, string studentId)
        {
            if (App.CurrentUser == null || App.CurrentUser.Id != userId)
                return (false, "Bạn chỉ có thể chỉnh sửa hồ sơ của chính tài khoản đang đăng nhập.");

            string cleanName = (displayName ?? "").Trim();
            string cleanUni = (university ?? "").Trim();
            string cleanSid = (studentId ?? "").Trim();

            if (string.IsNullOrWhiteSpace(cleanName))
                return (false, "Tên hiển thị không được để trống.");

            if (!App.CurrentUser.CanAccessManagement &&
                (cleanName.Equals("admin", StringComparison.OrdinalIgnoreCase) ||
                 cleanName.Equals("administrator", StringComparison.OrdinalIgnoreCase) ||
                 cleanName.Equals("manager", StringComparison.OrdinalIgnoreCase)))
            {
                return (false, "Tên hiển thị này thuộc nhóm quản trị/quản lý hệ thống.");
            }

            using var connection = new SqliteConnection(GetConnectionString());
            int duplicate = connection.QueryFirstOrDefault<int>(
                "SELECT COUNT(1) FROM Users WHERE LOWER(DisplayName) = LOWER(@Name) AND Id <> @Id",
                new { Name = cleanName, Id = userId });
            if (duplicate > 0)
                return (false, "Tên hiển thị này đã có người khác sử dụng.");

            connection.Execute(
                "UPDATE Users SET DisplayName = @Name, University = @Uni, StudentId = @Sid WHERE Id = @Id",
                new { Name = cleanName, Uni = cleanUni, Sid = cleanSid, Id = userId });

            var refreshed = GetUserById(userId);
            if (refreshed != null) App.CurrentUser = refreshed;
            return (true, "Đã cập nhật thông tin tài khoản thành công!");
        }

        public static (bool Ok, string Message) ChangeOwnPassword(int userId, string currentPassword, string newPassword)
        {
            if (App.CurrentUser == null || App.CurrentUser.Id != userId)
                return (false, "Bạn chỉ có thể đổi mật khẩu của chính mình.");

            if (string.IsNullOrWhiteSpace(currentPassword))
                return (false, "Vui lòng nhập mật khẩu hiện tại.");

            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
                return (false, "Mật khẩu mới phải có ít nhất 6 ký tự.");

            using var connection = new SqliteConnection(GetConnectionString());
            var user = connection.QueryFirstOrDefault<User>("SELECT * FROM Users WHERE Id = @Id", new { Id = userId });
            if (user == null)
                return (false, "Không tìm thấy tài khoản.");

            if (!VerifyPassword(currentPassword, user.PasswordHash, out _))
                return (false, "Mật khẩu hiện tại không chính xác.");

            connection.Execute("UPDATE Users SET PasswordHash = @Hash WHERE Id = @Id",
                new { Hash = HashPassword(newPassword), Id = userId });

            var refreshed = GetUserById(userId);
            if (refreshed != null) App.CurrentUser = refreshed;
            return (true, "Đã đổi mật khẩu thành công!");
        }

        public static bool DeleteUserAccount(int userId)
        {
            if (App.CurrentUser?.CanAccessManagement != true)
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

                // Manager chỉ được xóa tài khoản User phổ thông, không được xóa Manager khác
                if (!App.CurrentUser.IsAdmin && target.IsManager)
                {
                    tran.Rollback();
                    return false;
                }

                connection.Execute("DELETE FROM PlaylistItems WHERE PlaylistId IN (SELECT Id FROM Playlists WHERE UserId = @Id)", new { Id = userId }, tran);
                connection.Execute("DELETE FROM Playlists WHERE UserId = @Id", new { Id = userId }, tran);
                connection.Execute("DELETE FROM Favorites WHERE UserId = @Id", new { Id = userId }, tran);
                connection.Execute("DELETE FROM PlayHistory WHERE UserId = @Id", new { Id = userId }, tran);
                connection.Execute("DELETE FROM UserTasteSignals WHERE UserId = @Id", new { Id = userId }, tran);
                connection.Execute("DELETE FROM LocalFolders WHERE UserId = @Id", new { Id = userId }, tran);
                connection.Execute("DELETE FROM SearchHistory WHERE UserId = @Id", new { Id = userId }, tran);
                connection.Execute("DELETE FROM CustomEqPresets WHERE UserId = @Id", new { Id = userId }, tran);
                connection.Execute("DELETE FROM SavedQueue WHERE UserId = @Id", new { Id = userId }, tran);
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

        public static (int TotalUsers, int TotalPlaylists, int TotalHistory, int CachedStreams) GetSystemStats()
        {
            if (App.CurrentUser?.CanAccessManagement != true)
                return (0, 0, 0, 0);

            using var connection = new SqliteConnection(GetConnectionString());
            int users = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM Users");
            int playlists = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM Playlists");
            int history = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM PlayHistory");
            int streams = connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM StreamCache");
            return (users, playlists, history, streams);
        }

        public static List<ManagedPlaylistItem> GetAllPlaylistsForManagement()
        {
            if (App.CurrentUser?.CanAccessManagement != true)
                return new List<ManagedPlaylistItem>();

            using var connection = new SqliteConnection(GetConnectionString());
            return connection.Query<ManagedPlaylistItem>(
                @"SELECT p.Id,
                         p.Name,
                         COALESCE(u.DisplayName, 'Khách') AS OwnerName,
                         COALESCE(u.Email, 'guest') AS OwnerEmail,
                         (SELECT COUNT(1) FROM PlaylistItems pi WHERE pi.PlaylistId = p.Id) AS TrackCount
                  FROM Playlists p
                  LEFT JOIN Users u ON u.Id = p.UserId
                  ORDER BY p.CreatedAt DESC").ToList();
        }

        public static bool DeletePlaylistByManagement(int playlistId)
        {
            if (App.CurrentUser?.CanAccessManagement != true)
                return false;

            using var connection = new SqliteConnection(GetConnectionString());
            connection.Open();
            using var tran = connection.BeginTransaction();
            try
            {
                connection.Execute("DELETE FROM PlaylistItems WHERE PlaylistId = @Id", new { Id = playlistId }, tran);
                int rows = connection.Execute("DELETE FROM Playlists WHERE Id = @Id", new { Id = playlistId }, tran);
                tran.Commit();
                return rows > 0;
            }
            catch
            {
                tran.Rollback();
                return false;
            }
        }

        public static int ClearAllStreamCache()
        {
            if (App.CurrentUser?.CanAccessManagement != true)
                return 0;

            using var connection = new SqliteConnection(GetConnectionString());
            return connection.Execute("DELETE FROM StreamCache");
        }

        public static int GetLyricsCacheCount()
        {
            if (App.CurrentUser?.CanAccessManagement != true)
                return 0;
            try
            {
                using var connection = new SqliteConnection(GetConnectionString());
                return connection.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM LyricsCache");
            }
            catch { return 0; }
        }

        public static int ClearAllLyricsCache()
        {
            if (App.CurrentUser?.CanAccessManagement != true)
                return 0;
            try
            {
                using var connection = new SqliteConnection(GetConnectionString());
                return connection.Execute("DELETE FROM LyricsCache");
            }
            catch { return 0; }
        }

        public static User? Login(string emailOrUsername, string password)
        {
            using var connection = new SqliteConnection(GetConnectionString());
            // Cho phép đăng nhập bằng email HOẶC username (DisplayName)
            var user = connection.QueryFirstOrDefault<User>(
                @"SELECT * FROM Users 
                  WHERE LOWER(Email) = LOWER(@Input) OR LOWER(DisplayName) = LOWER(@Input)",
                new { Input = emailOrUsername.Trim() });

            if (user == null || !VerifyPassword(password, user.PasswordHash, out bool needsUpgrade))
                return null;

            if (needsUpgrade)
            {
                try
                {
                    string upgradedHash = HashPassword(password);
                    connection.Execute("UPDATE Users SET PasswordHash = @Hash WHERE Id = @Id",
                        new { Hash = upgradedHash, Id = user.Id });
                    user.PasswordHash = upgradedHash;
                }
                catch { }
            }

            return user;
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

        public static (bool Ok, string Message) RenamePlaylist(int playlistId, string newName)
        {
            string clean = (newName ?? "").Trim();
            if (string.IsNullOrWhiteSpace(clean))
                return (false, "Tên playlist không được để trống.");
            if (clean.Length > 50)
                clean = clean.Substring(0, 50);

            using var connection = new SqliteConnection(GetConnectionString());
            int duplicate = connection.QueryFirstOrDefault<int>(
                "SELECT COUNT(1) FROM Playlists WHERE LOWER(Name) = LOWER(@Name) AND UserId = @UserId AND Id <> @Id",
                new { Name = clean, UserId = CurrentUserId, Id = playlistId });
            if (duplicate > 0)
                return (false, "Bạn đã có một playlist khác trùng tên này.");

            int rows = connection.Execute(
                "UPDATE Playlists SET Name = @Name WHERE Id = @Id AND UserId = @UserId",
                new { Name = clean, Id = playlistId, UserId = CurrentUserId });
            return rows > 0
                ? (true, $"Đã đổi tên playlist thành '{clean}'")
                : (false, "Không tìm thấy playlist để đổi tên.");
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

        /// <summary>
        /// Quét và xóa các bài hát trùng lặp (trùng URL hoặc trùng Tên bài + Nghệ sĩ) trong 1 Playlist, giữ lại bản đầu tiên.
        /// </summary>
        public static int RemoveDuplicateTracksFromPlaylist(int playlistId)
        {
            try
            {
                InitializePlaylists();
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Open();

                int owned = connection.QueryFirstOrDefault<int>(
                    "SELECT COUNT(1) FROM Playlists WHERE Id = @Id AND UserId = @Uid",
                    new { Id = playlistId, Uid = CurrentUserId });
                if (owned == 0) return 0;

                var items = connection.Query<PlayHistory>(
                    "SELECT Id, Title, Url FROM PlaylistItems WHERE PlaylistId = @Pid ORDER BY Id ASC",
                    new { Pid = playlistId }).ToList();

                var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var duplicateIds = new List<int>();

                foreach (var it in items)
                {
                    string urlKey = (it.Url ?? "").Trim();
                    string normTitle = $"{it.SongTitle.Trim().ToLowerInvariant()}|{it.ArtistName.Trim().ToLowerInvariant()}";

                    bool dupUrl = !string.IsNullOrEmpty(urlKey) && !seenUrls.Add(urlKey);
                    bool dupTitle = !string.IsNullOrEmpty(it.SongTitle) && !seenKeys.Add(normTitle);
                    if (dupUrl || dupTitle)
                        duplicateIds.Add(it.Id);
                }

                if (duplicateIds.Count == 0) return 0;
                connection.Execute("DELETE FROM PlaylistItems WHERE Id IN @Ids", new { Ids = duplicateIds });
                return duplicateIds.Count;
            }
            catch { return 0; }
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

        private static string GetLegacySessionFilePath() =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "session.dat");

        public static void SaveRememberedUser(int userId)
        {
            try
            {
                try { CredentialManager.RemoveCredentials(SessionCredentialKey); } catch { }
                var cred = new NetworkCredential($"uid:{userId}", $"{userId}:{Environment.MachineName}");
                CredentialManager.SaveCredentials(SessionCredentialKey, cred);

                // Dọn tệp session.dat dạng văn bản thuần cũ nếu còn tồn tại
                string legacyPath = GetLegacySessionFilePath();
                if (File.Exists(legacyPath)) File.Delete(legacyPath);
            }
            catch { }
        }

        public static User? LoadRememberedUser()
        {
            try
            {
                int userId = 0;

                // 1. Đọc từ Windows Credential Manager (mã hóa DPAPI)
                try
                {
                    var cred = CredentialManager.GetCredentials(SessionCredentialKey);
                    if (cred != null && !string.IsNullOrWhiteSpace(cred.UserName) && cred.UserName.StartsWith("uid:", StringComparison.Ordinal))
                        int.TryParse(cred.UserName.Substring(4), out userId);
                }
                catch { }

                // 2. Tự động di trú tệp session.dat cũ sang Credential Manager rồi xóa
                if (userId <= 0)
                {
                    string legacyPath = GetLegacySessionFilePath();
                    if (File.Exists(legacyPath) && int.TryParse(File.ReadAllText(legacyPath).Trim(), out int legacyId) && legacyId > 0)
                    {
                        userId = legacyId;
                        SaveRememberedUser(legacyId);
                    }
                }

                if (userId <= 0) return null;
                using var connection = new SqliteConnection(GetConnectionString());
                return connection.QueryFirstOrDefault<User>("SELECT * FROM Users WHERE Id = @Id", new { Id = userId });
            }
            catch { return null; }
        }

        public static void ClearRememberedUser()
        {
            try { CredentialManager.RemoveCredentials(SessionCredentialKey); } catch { }
            try
            {
                string legacyPath = GetLegacySessionFilePath();
                if (File.Exists(legacyPath)) File.Delete(legacyPath);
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

        // =====================================================================
        // APP SETTINGS (OLLAMA AI CONFIG — ADMIN ONLY WRITE) & USER TASTE ENGINE
        // =====================================================================
        public static string GetSetting(string key, string defaultValue = "")
        {
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                var val = connection.QueryFirstOrDefault<string>("SELECT Value FROM AppSettings WHERE Key = @Key", new { Key = key });
                return string.IsNullOrWhiteSpace(val) ? defaultValue : val;
            }
            catch { return defaultValue; }
        }

        public static bool SetSetting(string key, string value)
        {
            if (App.CurrentUser?.IsAdmin != true)
                return false;

            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Execute(
                    "INSERT OR REPLACE INTO AppSettings (Key, Value) VALUES (@Key, @Value)",
                    new { Key = key, Value = value ?? "" });
                return true;
            }
            catch { return false; }
        }

        // Tùy chọn cá nhân cục bộ (âm lượng, EQ, thiết bị đầu ra, chế độ lặp) — mọi người dùng đều lưu được
        public static string GetUserPref(string key, string defaultValue = "")
        {
            return GetSetting("pref_" + key, defaultValue);
        }

        public static void SetUserPref(string key, string value)
        {
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Execute(
                    "INSERT OR REPLACE INTO AppSettings (Key, Value) VALUES (@Key, @Value)",
                    new { Key = "pref_" + key, Value = value ?? "" });
            }
            catch { }
        }

        public static void SaveLastTrackForUser(string url, string title, string artist, string thumbUrl, double positionSeconds, int? userIdOverride = null)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            int uid = userIdOverride ?? CurrentUserId;
            string prefix = $"last_{uid}_";
            SetUserPref(prefix + "url", url);
            SetUserPref(prefix + "title", title ?? "");
            SetUserPref(prefix + "artist", artist ?? "");
            SetUserPref(prefix + "thumb", thumbUrl ?? "");
            SetUserPref(prefix + "pos", Math.Max(0, positionSeconds).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        }

        public static (string Url, string Title, string Artist, string ThumbUrl, double PositionSeconds)? LoadLastTrackForUser(int? userIdOverride = null)
        {
            int uid = userIdOverride ?? CurrentUserId;
            string prefix = $"last_{uid}_";
            string url = GetUserPref(prefix + "url", "");
            if (string.IsNullOrWhiteSpace(url)) return null;
            string title = GetUserPref(prefix + "title", "");
            string artist = GetUserPref(prefix + "artist", "Sound Studio");
            string thumb = GetUserPref(prefix + "thumb", "");
            double.TryParse(GetUserPref(prefix + "pos", "0"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pos);
            return (url, title, artist, thumb, Math.Max(0, pos));
        }

        // Bộ nhớ đệm Lời bài hát (LyricsCache)
        public static CachedLyricsItem? GetCachedLyrics(string cacheKey)
        {
            if (string.IsNullOrWhiteSpace(cacheKey)) return null;
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                return connection.QueryFirstOrDefault<CachedLyricsItem>(
                    "SELECT CacheKey, SyncedLrc, PlainLyrics, IsInstrumental FROM LyricsCache WHERE CacheKey = @Key",
                    new { Key = cacheKey });
            }
            catch { return null; }
        }

        public static void SaveCachedLyrics(string cacheKey, string? syncedLrc, string? plainLyrics, bool isInstrumental)
        {
            if (string.IsNullOrWhiteSpace(cacheKey)) return;
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Execute(
                    @"INSERT OR REPLACE INTO LyricsCache (CacheKey, SyncedLrc, PlainLyrics, IsInstrumental, UpdatedAt)
                      VALUES (@Key, @Synced, @Plain, @Inst, @Now)",
                    new
                    {
                        Key = cacheKey,
                        Synced = syncedLrc,
                        Plain = plainLyrics,
                        Inst = isInstrumental ? 1 : 0,
                        Now = DateTime.UtcNow
                    });
            }
            catch { }
        }

        public static void DeleteCachedLyrics(string cacheKey)
        {
            if (string.IsNullOrWhiteSpace(cacheKey)) return;
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Execute("DELETE FROM LyricsCache WHERE CacheKey = @Key", new { Key = cacheKey });
            }
            catch { }
        }

        // Thư mục Nhạc máy (Local Vault) tách biệt theo từng UserId
        public static List<LocalMusicFolder> GetLocalFolders()
        {
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                return connection.Query<LocalMusicFolder>(
                    "SELECT Id, UserId, FolderPath FROM LocalFolders WHERE UserId = @UserId ORDER BY CreatedAt DESC",
                    new { UserId = CurrentUserId }).ToList();
            }
            catch { return new List<LocalMusicFolder>(); }
        }

        public static bool AddLocalFolder(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                return false;
            string normalized = Path.GetFullPath(folderPath).TrimEnd('\\', '/');
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                int exists = connection.QueryFirstOrDefault<int>(
                    "SELECT COUNT(1) FROM LocalFolders WHERE UserId = @UserId AND LOWER(FolderPath) = LOWER(@Path)",
                    new { UserId = CurrentUserId, Path = normalized });
                if (exists > 0) return false;

                connection.Execute(
                    "INSERT INTO LocalFolders (UserId, FolderPath) VALUES (@UserId, @Path)",
                    new { UserId = CurrentUserId, Path = normalized });
                return true;
            }
            catch { return false; }
        }

        public static void RemoveLocalFolder(int folderId)
        {
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Execute(
                    "DELETE FROM LocalFolders WHERE Id = @Id AND UserId = @UserId",
                    new { Id = folderId, UserId = CurrentUserId });
            }
            catch { }
        }

        // =====================================================================
        // PER-USER SPOTLIGHT SEARCH HISTORY (MAX 8 RECENT QUERIES)
        // =====================================================================
        public static void AddSearchHistory(string query, bool isAiMode)
        {
            string clean = (query ?? "").Trim();
            if (clean.Length < 2 || clean.Length > 180) return;
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Open();
                int uid = CurrentUserId;
                connection.Execute(
                    "DELETE FROM SearchHistory WHERE UserId = @Uid AND LOWER(Query) = LOWER(@Q)",
                    new { Uid = uid, Q = clean });
                connection.Execute(
                    "INSERT INTO SearchHistory (UserId, Query, IsAiMode, UpdatedAt) VALUES (@Uid, @Q, @Ai, @Now)",
                    new { Uid = uid, Q = clean, Ai = isAiMode ? 1 : 0, Now = DateTime.Now });
                connection.Execute(
                    @"DELETE FROM SearchHistory
                      WHERE UserId = @Uid
                        AND Id NOT IN (SELECT Id FROM SearchHistory WHERE UserId = @Uid ORDER BY UpdatedAt DESC, Id DESC LIMIT 8)",
                    new { Uid = uid });
            }
            catch { }
        }

        public static List<SearchHistoryItem> GetSearchHistory()
        {
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                return connection.Query<SearchHistoryItem>(
                    "SELECT Id, Query, IsAiMode FROM SearchHistory WHERE UserId = @Uid ORDER BY UpdatedAt DESC, Id DESC LIMIT 8",
                    new { Uid = CurrentUserId }).ToList();
            }
            catch { return new List<SearchHistoryItem>(); }
        }

        public static void RemoveSearchHistory(int id)
        {
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Execute("DELETE FROM SearchHistory WHERE Id = @Id AND UserId = @Uid",
                    new { Id = id, Uid = CurrentUserId });
            }
            catch { }
        }

        public static void ClearSearchHistory()
        {
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Execute("DELETE FROM SearchHistory WHERE UserId = @Uid", new { Uid = CurrentUserId });
            }
            catch { }
        }

        // =====================================================================
        // CUSTOM USER EQ PRESETS (PER-USER SAVED SOUND PROFILES)
        // =====================================================================
        public static List<CustomEqPresetItem> GetCustomEqPresets()
        {
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                return connection.Query<CustomEqPresetItem>(
                    "SELECT Id, Name, GainsCsv, PreAmpDb, StereoWidth FROM CustomEqPresets WHERE UserId = @Uid ORDER BY CreatedAt DESC",
                    new { Uid = CurrentUserId }).ToList();
            }
            catch { return new List<CustomEqPresetItem>(); }
        }

        public static (bool Ok, string Message) SaveCustomEqPreset(string name, float[] gainsDb, float preAmpDb, float stereoWidth)
        {
            string clean = (name ?? "").Trim();
            if (clean.Length < 1 || clean.Length > 36)
                return (false, "Tên cấu hình EQ phải từ 1 đến 36 ký tự.");
            if (gainsDb == null || gainsDb.Length != 10)
                return (false, "Dữ liệu 10 dải tần EQ không hợp lệ.");

            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                string csv = string.Join(",", gainsDb.Select(g => Math.Clamp(g, -12f, 12f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));
                int uid = CurrentUserId;

                int existingId = connection.QueryFirstOrDefault<int>(
                    "SELECT Id FROM CustomEqPresets WHERE UserId = @Uid AND LOWER(Name) = LOWER(@Name) LIMIT 1",
                    new { Uid = uid, Name = clean });

                if (existingId > 0)
                {
                    connection.Execute(
                        "UPDATE CustomEqPresets SET GainsCsv = @Csv, PreAmpDb = @Pre, StereoWidth = @Width WHERE Id = @Id",
                        new { Csv = csv, Pre = preAmpDb, Width = stereoWidth, Id = existingId });
                    return (true, $"Đã cập nhật cấu hình EQ cá nhân '{clean}'!");
                }

                connection.Execute(
                    "INSERT INTO CustomEqPresets (UserId, Name, GainsCsv, PreAmpDb, StereoWidth) VALUES (@Uid, @Name, @Csv, @Pre, @Width)",
                    new { Uid = uid, Name = clean, Csv = csv, Pre = preAmpDb, Width = stereoWidth });
                return (true, $"Đã lưu cấu hình EQ cá nhân '{clean}'!");
            }
            catch (Exception ex)
            {
                return (false, $"Lỗi lưu cấu hình EQ: {ex.Message}");
            }
        }

        public static void DeleteCustomEqPreset(int presetId)
        {
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Execute("DELETE FROM CustomEqPresets WHERE Id = @Id AND UserId = @Uid",
                    new { Id = presetId, Uid = CurrentUserId });
            }
            catch { }
        }

        // =====================================================================
        // PERSISTENT PER-USER PLAYBACK QUEUE (SURVIVES APP RESTART & ACCOUNT SWITCH)
        // =====================================================================
        public static void SaveQueueForUser(IEnumerable<TrackItem> items, int? userIdOverride = null)
        {
            int uid = userIdOverride ?? CurrentUserId;
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Open();
                using var tran = connection.BeginTransaction();
                connection.Execute("DELETE FROM SavedQueue WHERE UserId = @Uid", new { Uid = uid }, tran);
                int order = 0;
                foreach (var item in items.Take(60))
                {
                    if (string.IsNullOrWhiteSpace(item.YoutubeUrl)) continue;
                    connection.Execute(
                        @"INSERT INTO SavedQueue (UserId, SortOrder, Title, ArtistName, Url, ThumbnailUrl)
                          VALUES (@Uid, @Order, @Title, @Artist, @Url, @Thumb)",
                        new
                        {
                            Uid = uid,
                            Order = order++,
                            Title = item.Title ?? "",
                            Artist = item.ArtistName ?? "",
                            Url = item.YoutubeUrl,
                            Thumb = item.ThumbnailUrl ?? ""
                        }, tran);
                }
                tran.Commit();
            }
            catch { }
        }

        public static List<TrackItem> LoadQueueForUser(int? userIdOverride = null)
        {
            int uid = userIdOverride ?? CurrentUserId;
            try
            {
                InitializeDatabase();
                using var connection = new SqliteConnection(GetConnectionString());
                return connection.Query<TrackItem>(
                    @"SELECT Title, ArtistName, Url AS YoutubeUrl, COALESCE(ThumbnailUrl, '') AS ThumbnailUrl
                      FROM SavedQueue
                      WHERE UserId = @Uid
                      ORDER BY SortOrder ASC
                      LIMIT 60",
                    new { Uid = uid }).ToList();
            }
            catch { return new List<TrackItem>(); }
        }

        public static void RecordTasteSignal(string songTitle, string artistName, string url, string signalType, int? userIdOverride = null)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            string cleanSong = string.IsNullOrWhiteSpace(songTitle) ? "" : songTitle.Trim();
            string cleanArtist = string.IsNullOrWhiteSpace(artistName) ? "" : artistName.Trim();
            if (string.IsNullOrWhiteSpace(cleanSong)) return;

            int uid = userIdOverride ?? CurrentUserId;
            try
            {
                using var connection = new SqliteConnection(GetConnectionString());
                connection.Execute(
                    @"INSERT INTO UserTasteSignals (UserId, ArtistName, SongTitle, Url, SignalType, HourOfDay, CreatedAt)
                      VALUES (@UserId, @ArtistName, @SongTitle, @Url, @SignalType, @Hour, @Now)",
                    new
                    {
                        UserId = uid,
                        ArtistName = cleanArtist,
                        SongTitle = cleanSong,
                        Url = url,
                        SignalType = signalType,
                        Hour = DateTime.Now.Hour,
                        Now = DateTime.Now
                    });

                // Giữ tối đa 300 tín hiệu gần nhất cho mỗi người dùng để DB luôn gọn nhẹ
                connection.Execute(
                    @"DELETE FROM UserTasteSignals
                      WHERE UserId = @UserId
                        AND Id NOT IN (SELECT Id FROM UserTasteSignals WHERE UserId = @UserId ORDER BY Id DESC LIMIT 300)",
                    new { UserId = uid });
            }
            catch { }
        }

        private class TasteSignalRow
        {
            public string ArtistName { get; set; } = "";
            public string SongTitle { get; set; } = "";
            public string Url { get; set; } = "";
            public string SignalType { get; set; } = "";
        }

        private static bool IsGenericArtist(string? artist)
        {
            if (string.IsNullOrWhiteSpace(artist)) return true;
            string a = artist.Trim();
            return a.Equals("Unknown Artist", StringComparison.OrdinalIgnoreCase)
                || a.Equals("Nghệ sĩ chưa rõ", StringComparison.OrdinalIgnoreCase)
                || a.Equals("Sound Studio", StringComparison.OrdinalIgnoreCase)
                || a.Equals("Nhạc trên máy", StringComparison.OrdinalIgnoreCase);
        }

        public static UserTasteProfile BuildUserTasteProfile(int? userIdOverride = null)
        {
            int uid = userIdOverride ?? CurrentUserId;
            var profile = new UserTasteProfile();

            int hour = DateTime.Now.Hour;
            profile.TimeOfDayMood = hour switch
            {
                >= 5 and < 12 => "buổi sáng (năng động, tươi mới)",
                >= 12 and < 18 => "buổi chiều (tập trung, nhẹ nhàng)",
                >= 18 and < 22 => "buổi tối (thư giãn, giải trí)",
                _ => "đêm khuya (chill, sâu lắng hoặc tập trung)"
            };

            try
            {
                var artistScores = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                void AddScore(string? artist, int delta)
                {
                    if (IsGenericArtist(artist)) return;
                    string key = artist!.Trim();
                    artistScores[key] = artistScores.TryGetValue(key, out int cur) ? cur + delta : delta;
                }

                using var connection = new SqliteConnection(GetConnectionString());

                // 1. Bài hát yêu thích (trọng số cao +5)
                var favs = connection.Query<PlayHistory>(
                    "SELECT Id, UserId, Title, Url, ThumbnailUrl, CreatedAt FROM Favorites WHERE UserId = @UserId ORDER BY CreatedAt DESC LIMIT 30",
                    new { UserId = uid }).ToList();
                foreach (var f in favs)
                {
                    profile.HeardUrls.Add(f.Url);
                    AddScore(f.ArtistName, 5);
                    if (profile.FavoriteSongs.Count < 8)
                        profile.FavoriteSongs.Add(IsGenericArtist(f.ArtistName) ? f.SongTitle : $"{f.SongTitle} - {f.ArtistName}");
                }

                // 2. Bài trong Playlist của người dùng (+3)
                var plTracks = connection.Query<PlayHistory>(
                    @"SELECT pi.Id, p.UserId, pi.Title, pi.Url, pi.ThumbnailUrl, pi.CreatedAt
                      FROM PlaylistItems pi
                      INNER JOIN Playlists p ON p.Id = pi.PlaylistId
                      WHERE p.UserId = @UserId
                      ORDER BY pi.CreatedAt DESC LIMIT 40",
                    new { UserId = uid }).ToList();
                foreach (var p in plTracks)
                {
                    profile.HeardUrls.Add(p.Url);
                    AddScore(p.ArtistName, 3);
                }

                // 3. Tín hiệu hành vi (Nghe trọn +3, Nghe +1, Skip sớm -2)
                var signals = connection.Query<TasteSignalRow>(
                    "SELECT ArtistName, SongTitle, Url, SignalType FROM UserTasteSignals WHERE UserId = @UserId ORDER BY Id DESC LIMIT 150",
                    new { UserId = uid }).ToList();
                foreach (var s in signals)
                {
                    profile.HeardUrls.Add(s.Url);
                    int delta = s.SignalType switch
                    {
                        "complete" => 3,
                        "skip" => -2,
                        _ => 1
                    };
                    AddScore(s.ArtistName, delta);
                }

                // 4. Lịch sử nghe gần đây (+1)
                var history = connection.Query<PlayHistory>(
                    "SELECT Id, UserId, Title, Url, ThumbnailUrl, CreatedAt FROM PlayHistory WHERE UserId = @UserId ORDER BY CreatedAt DESC LIMIT 25",
                    new { UserId = uid }).ToList();
                foreach (var h in history)
                {
                    profile.HeardUrls.Add(h.Url);
                    AddScore(h.ArtistName, 1);
                    if (profile.RecentSongs.Count < 8)
                        profile.RecentSongs.Add(IsGenericArtist(h.ArtistName) ? h.SongTitle : $"{h.SongTitle} - {h.ArtistName}");
                }

                profile.TopArtists = artistScores
                    .Where(kv => kv.Value > 0)
                    .OrderByDescending(kv => kv.Value)
                    .Take(8)
                    .Select(kv => kv.Key)
                    .ToList();

                profile.AvoidArtists = artistScores
                    .Where(kv => kv.Value <= -2)
                    .OrderBy(kv => kv.Value)
                    .Take(5)
                    .Select(kv => kv.Key)
                    .ToList();
            }
            catch { }

            return profile;
        }

        /// <summary>
        /// Phân tích chuyên sâu Chân dung âm nhạc (Taste DNA): Top nghệ sĩ, bài hát nghe nhiều nhất, và biểu đồ khung giờ nghe.
        /// </summary>
        public static ListeningInsights GetUserListeningInsights(int userId)
        {
            var res = new ListeningInsights();
            try
            {
                InitializeDatabase();
                InitializePlaylists();
                using var connection = new SqliteConnection(GetConnectionString());

                var artistScores = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var songCounts = new Dictionary<string, (string Title, string Artist, int Count)>(StringComparer.OrdinalIgnoreCase);
                int morning = 0, afternoon = 0, evening = 0, night = 0;

                void TallyHour(int h)
                {
                    if (h >= 5 && h < 12) morning++;
                    else if (h >= 12 && h < 18) afternoon++;
                    else if (h >= 18 && h < 22) evening++;
                    else night++;
                }

                void AddArtist(string? a, int w)
                {
                    if (IsGenericArtist(a)) return;
                    string k = a!.Trim();
                    artistScores[k] = artistScores.TryGetValue(k, out int cur) ? cur + w : w;
                }

                void AddSong(string? title, string? artist, int w)
                {
                    if (string.IsNullOrWhiteSpace(title)) return;
                    string cleanT = title.Trim();
                    string cleanA = IsGenericArtist(artist) ? "Sound Studio" : artist!.Trim();
                    string key = $"{cleanT}|{cleanA}";
                    if (songCounts.TryGetValue(key, out var cur))
                        songCounts[key] = (cur.Title, cur.Artist, cur.Count + w);
                    else
                        songCounts[key] = (cleanT, cleanA, w);
                }

                var signals = connection.Query<(string ArtistName, string SongTitle, string SignalType, int HourOfDay)>(
                    "SELECT ArtistName, SongTitle, SignalType, HourOfDay FROM UserTasteSignals WHERE UserId = @Uid ORDER BY Id DESC LIMIT 300",
                    new { Uid = userId }).ToList();

                foreach (var s in signals)
                {
                    if (s.SignalType == "skip") continue;
                    int w = s.SignalType == "complete" ? 2 : 1;
                    AddArtist(s.ArtistName, w);
                    if (s.SignalType == "play") AddSong(s.SongTitle, s.ArtistName, 1);
                    TallyHour(s.HourOfDay);
                    res.TotalEvents++;
                }

                var history = connection.Query<PlayHistory>(
                    "SELECT Id, UserId, Title, Url, ThumbnailUrl, CreatedAt FROM PlayHistory WHERE UserId = @Uid ORDER BY CreatedAt DESC LIMIT 50",
                    new { Uid = userId }).ToList();

                foreach (var h in history)
                {
                    AddArtist(h.ArtistName, 2);
                    AddSong(h.SongTitle, h.ArtistName, 1);
                    if (signals.Count == 0)
                    {
                        TallyHour(h.CreatedAt.Hour);
                        res.TotalEvents++;
                    }
                }

                var favs = connection.Query<PlayHistory>(
                    "SELECT Id, UserId, Title, Url, ThumbnailUrl, CreatedAt FROM Favorites WHERE UserId = @Uid LIMIT 40",
                    new { Uid = userId }).ToList();
                foreach (var f in favs)
                {
                    AddArtist(f.ArtistName, 4);
                    AddSong(f.SongTitle, f.ArtistName, 2);
                }

                var topArtists = artistScores.OrderByDescending(kv => kv.Value).Take(5).ToList();
                int maxArt = topArtists.Count > 0 ? Math.Max(1, topArtists[0].Value) : 1;
                int rank = 1;
                foreach (var kv in topArtists)
                {
                    double pct = kv.Value * 100.0 / maxArt;
                    res.TopArtists.Add(new InsightBarItem
                    {
                        Rank = rank++,
                        Title = kv.Key,
                        Value = kv.Value,
                        ValueLabel = $"{kv.Value} điểm gu",
                        FillPercent = pct,
                        BarPixelWidth = Math.Max(14, pct * 2.1)
                    });
                }

                var topSongs = songCounts.Values.OrderByDescending(x => x.Count).Take(5).ToList();
                int maxSong = topSongs.Count > 0 ? Math.Max(1, topSongs[0].Count) : 1;
                rank = 1;
                foreach (var s in topSongs)
                {
                    double pct = s.Count * 100.0 / maxSong;
                    res.TopSongs.Add(new InsightBarItem
                    {
                        Rank = rank++,
                        Title = s.Title,
                        Subtitle = s.Artist,
                        Value = s.Count,
                        ValueLabel = $"{s.Count} lượt",
                        FillPercent = pct,
                        BarPixelWidth = Math.Max(14, pct * 2.1)
                    });
                }

                int totalHours = Math.Max(1, morning + afternoon + evening + night);
                var rawSlots = new (string Name, string Range, int Count)[]
                {
                    ("Sáng", "5h–11h", morning),
                    ("Chiều", "12h–17h", afternoon),
                    ("Tối", "18h–21h", evening),
                    ("Đêm", "22h–4h", night)
                };
                int maxSlot = Math.Max(1, rawSlots.Max(x => x.Count));
                foreach (var sl in rawSlots)
                {
                    int pct = (morning + afternoon + evening + night) > 0 ? (int)Math.Round(sl.Count * 100.0 / totalHours) : 0;
                    res.TimeSlots.Add(new InsightBarItem
                    {
                        Title = sl.Name,
                        Subtitle = sl.Range,
                        Value = sl.Count,
                        ValueLabel = $"{pct}%",
                        FillPercent = sl.Count * 100.0 / maxSlot,
                        BarPixelWidth = Math.Max(4, (sl.Count * 42.0) / maxSlot) // vertical bar height in px
                    });
                }

                if (morning + afternoon + evening + night > 0)
                {
                    var best = rawSlots.OrderByDescending(x => x.Count).First();
                    res.PeakSummary = $"Bạn hay thưởng thức âm nhạc nhất vào buổi {best.Name} ({best.Range})";
                }
            }
            catch { }

            return res;
        }
    }
}

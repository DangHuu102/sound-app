<div align="center">
  <img src="Assets/app_logo.png" alt="Sound Studio Logo" width="88" height="88" />
  <h1>Sound Studio 3.0</h1>
  <p><strong>Ứng dụng nghe nhạc Desktop độc lập cho Windows (.NET 10 WPF)</strong><br/>
  Spatial Split-Stage &amp; Acoustic Console • Equalizer DSP 10 dải thực • Phổ FFT 20 cột thời gian thực • Lời bài hát đồng bộ (LRCLIB / .lrc) • Chọn thiết bị WASAPI • Ollama AI DJ cục bộ</p>
</div>

---

## Tính năng nổi bật (Sound Studio 3.0)

| Nhóm | Tính năng | Mô tả |
|---|---|---|
| **Engine Âm thanh & DSP** | **WasapiPlayer (Zero-Copy) + 10-Band Biquad EQ** | Xây dựng chuỗi `AudioDspPipeline` thời gian thực với **Equalizer 10 dải tần (`32Hz → 16kHz`)**, **8 Preset Studio**, **Soft-Clip Peak Limiter** chống vỡ tiếng và phát trực tiếp qua **`WasapiPlayer` (MMCSS / Event Sync)** chọn được từng loa / tai nghe trong app. |
| | **Phổ tần số FFT 20 cột & Stereo VU thực** | Phân tích trực tiếp luồng PCM bằng thuật toán **1024-point Hann-windowed FFT** hiển thị 20 dải tần số logarit mượt mà 30fps cùng thanh đo đỉnh **Stereo VU (L/R)** và dải trạng thái **Signal Path** (`AAC • 44.1kHz → EQ → WASAPI`). |
| | **Phát tức thì không đơ UI** | Khởi tạo `MediaFoundationReader` hoàn toàn trên luồng nền, bỏ qua cuộc gọi metadata trùng lặp khi phát từ cache/lịch sử/playlist, và tự động xóa/làm mới `StreamCache` khi luồng YouTube hết hạn. |
| | **Tải M4A gốc & Mã hóa MP3 192kbps chuẩn** | Tải bài hát đang phát từ YouTube thành `.m4a` nguyên bản hoặc mã hóa thành `.mp3` thật bằng `MediaFoundationEncoder` tích hợp sẵn trên Windows. |
| | **Hẹn giờ tắt nhạc & Lặp 3 chế độ** | Hỗ trợ **Sleep Timer** (`15 / 30 / 45 / 60 phút` hoặc `Hết bài này`) với hiệu ứng nhỏ dần êm ái 3 giây cuối; lặp 3 trạng thái (**Tắt → Lặp toàn hàng chờ → Lặp 1 bài**) và tự lưu âm lượng/EQ/thiết bị. |
| **Giao diện & Trải nghiệm** | **Bố cục Spatial Split-Stage & Acoustic Console** | Thiết kế nguyên bản tách biệt hoàn toàn khỏi bố cục truyền thống: **Cột trái cố định là Sân khấu Âm thanh Hi-Fi** với ảnh bìa Hero `238×238`, phổ FFT 20 cột, thanh tua và điều khiển; **Cột phải chiếm trọn 100% chiều cao** với 6 khu vực chuyên biệt (`Khám phá` \| `Lời bài hát` \| `Bộ sưu tập` \| `Hàng chờ` \| `Phòng âm thanh` \| `Nhạc máy`). |
| | **Ánh sáng nền thích ứng ảnh bìa (`AmbientColorExtractor`)** | Tự động trích xuất tông màu sống động từ ảnh bìa bài đang phát để nhuộm ánh sáng hào quang phía sau sân khấu và Mini Player mà vẫn bảo đảm chữ luôn sắc nét. |
| | **Lời bài hát đồng bộ (Kinetic Synced Lyrics)** | Tự động tải lời đồng bộ theo từng giây từ **tệp `.lrc` cục bộ**, bộ nhớ đệm SQLite hoặc thư viện mở **LRCLIB** (miễn phí, không cần API key); **bấm bất kỳ dòng lời nào để tua tới đúng giây đó**, tinh chỉnh lệch nhịp `-0.5s / +0.5s`, hỗ trợ **Chế độ Tập trung Zen (`F`)**. |
| | **Picture-in-Picture Mini Player** | Bấm **Minimize (`_`)** để thu gọn thành khung nổi **Always-on-Top** ở góc dưới phải với viền ánh sáng theo ảnh bìa, điều khiển nhanh, thanh tua, nút Yêu thích `♥` và cuộn chuột chỉnh âm lượng. |
| **AI DJ & Thư viện** | **AI DJ cục bộ (Ollama `qwen3.5:4b`) + 4 Thẻ Tâm Trạng** | Học gu nghe cá nhân từ bài thả tim `♥`, playlist, nghe trọn vs bỏ qua sớm và khung giờ; hỗ trợ **4 Thẻ Tâm Trạng 1 chạm** (*Chiến Game*, *Tập Trung*, *Chill Đêm Khuya*, *Acoustic*) và tìm kiếm ngôn ngữ tự nhiên `✨ AI`. |
| | **Bộ sưu tập, Hàng chờ & Kho nhạc máy** | Đổi tên Playlist, thêm bài vào Playlist ngay từ mọi dòng danh sách, lọc nhanh tức thì, **Đẩy lên/xuống** & **Lưu Hàng chờ thành Playlist**, cùng **Kho nhạc trên máy (`Nhạc máy`)** nhớ các thư mục `.mp3/.flac/.wav/.m4a/.aac/.ogg` riêng cho từng tài khoản. |
| **Tài khoản & Bảo mật** | **Phân quyền 3 cấp + PBKDF2 + DPAPI** | Tách biệt hoàn toàn dữ liệu theo `UserId` (`Admin` / `Manager` / `User`), có cửa sổ **Hồ sơ cá nhân** cho mọi tài khoản, xác thực **Email OTP**, mật khẩu băm **PBKDF2-SHA256 có muối ngẫu nhiên** và phiên đăng nhập mã hóa **DPAPI (Windows Credential Manager)**. |

---

## Phím tắt nhanh

| Phím tắt | Chức năng |
|---|---|
| `Space` | Phát / Tạm dừng bài hát |
| `Ctrl + F` hoặc `Ctrl + K` | Di chuyển nhanh vào thanh tìm kiếm Spotlight |
| `Ctrl + O` | Mở tệp nhạc từ máy tính |
| `F` | Bật / Tắt Chế độ Tập trung (Zen Lyrics + Sân khấu lớn) |
| `L` | Mở nhanh sân khấu Lời bài hát đồng bộ |
| `E` | Mở nhanh Phòng âm thanh (Equalizer 10 dải & WASAPI) |
| `←` / `→` | Tua lùi / Tua tới 5 giây |
| `Ctrl + ←` / `Ctrl + →` | Chuyển bài trước / Bài tiếp theo |
| `Ctrl + M` | Bật / Tắt tiếng ứng dụng |
| `Cuộn chuột` *(khu vực âm lượng / Mini Player)* | Tăng / Giảm âm lượng ứng dụng (±5%) |
| `Esc` | Thoát Chế độ Tập trung / Đóng Popup / Thoát ô tìm kiếm / Mở lại từ Mini Player |

---

## Công nghệ & Thư viện

Dự án xây dựng trên **.NET 10.0 (`net10.0-windows`) — WPF** hoàn toàn độc lập:

| Gói NuGet | Phiên bản | Vai trò |
|---|---|---|
| `NAudio` | `3.1.0` | `WasapiPlayer` (zero-copy/MMCSS), `MediaFoundationReader/Encoder`, `BiQuadFilter` 10-band EQ, `FastFourierTransform` FFT & `CoreAudioApi` |
| `YoutubeExplode` | `6.6.4` | Tìm kiếm bài hát, lấy luồng âm thanh `.m4a`/`.mp4` và hỗ trợ tải xuống |
| `Microsoft.Data.Sqlite` | `10.0.12` | Cơ sở dữ liệu SQLite cục bộ (`soundapp.db`, WAL: Users, Playlists, Favorites, PlayHistory, StreamCache, LyricsCache, LocalFolders) |
| `Dapper` | `2.1.79` | Micro-ORM ánh xạ dữ liệu tốc độ cao với SQLite |
| `AdysTech.CredentialManager` | `3.1.0` | Mã hóa DPAPI thông tin Gmail SMTP & phiên đăng nhập trong Windows Credential Manager |

---

## Cài đặt & Chạy

### Yêu cầu hệ thống
- Windows 10 / 11
- [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Khởi chạy từ mã nguồn

```bash
# 1. Clone dự án về máy
git clone https://github.com/DangHuu102/sound-app.git
cd sound-app

# 2. Biên dịch và chạy ứng dụng
dotnet build
dotnet run
```

### Tài khoản mặc định & Phân quyền
- **Admin (Toàn quyền hệ thống)**: `admin@soundstudio.com` (hoặc `admin`) / mật khẩu `admin`
- **Manager (Quản lý ứng dụng)**: `manager@soundstudio.com` (hoặc `manager`) / mật khẩu `manager`
- **User (Người dùng phổ thông)**: Đăng ký mới với xác thực mã OTP 6 số qua Email.

---

## Kiến trúc mã nguồn

```text
soundapp/
├── Assets/
│   ├── app_logo.png              # Logo ứng dụng độ phân giải cao
│   └── app_logo.ico              # Biểu tượng ứng dụng & System Tray đa kích thước
├── App.xaml / .cs                # Theme Obsidian Spatial 3.0, VerticalEqSlider, StudioComboBox & Icons
├── MainWindow.xaml / .cs         # Spatial Split-Stage UI, Acoustic Console, 6 Workspaces & Engine phát
├── AudioDspPipeline.cs           # 10-band Biquad EQ, Soft-Clip Limiter, 1024-pt FFT & Stereo VU
├── AudioDeviceService.cs         # Liệt kê & chuyển nóng thiết bị đầu ra WASAPI + Master Volume
├── LyricsService.cs              # Lời bài hát đồng bộ (.lrc cục bộ + SQLite Cache + LRCLIB mở)
├── AmbientColorExtractor.cs      # Trích xuất bảng màu chủ đạo từ ảnh bìa cho hiệu ứng Ambient Glow
├── MiniPlayerWindow.xaml / .cs   # Khung Picture-in-Picture nổi khi thu nhỏ (Minimize)
├── AdminPanelWindow.xaml / .cs   # Trung tâm Quản trị (SMTP, AI Ollama, cấp quyền 3 cấp & quản lý)
├── AccountProfileWindow.xaml/.cs # Hồ sơ cá nhân, thống kê gu nhạc & đổi mật khẩu cho mọi tài khoản
├── CreatePlaylistDialog.xaml/.cs # Hộp thoại tạo mới & đổi tên danh sách phát
├── LoginWindow.xaml / .cs        # Đăng nhập, Ghi nhớ (DPAPI) & Quên mật khẩu (OTP)
├── SignUpWindow.xaml / .cs       # Đăng ký tài khoản người dùng phổ thông (OTP)
├── VerifyOtpWindow.xaml / .cs    # Hộp thoại nhập mã OTP 6 số & đếm ngược gửi lại mã
├── ArtworkLoader.cs              # Tải ảnh bìa bất đồng bộ, chuẩn hóa WebP→JPG & RAM cache
├── DatabaseManager.cs            # SQLite WAL, PBKDF2-SHA256, DPAPI Session, LyricsCache & LocalFolders
├── EmailService.cs               # Gửi email OTP qua Gmail SMTP + Windows Credential Manager
├── OllamaAiService.cs            # Kết nối Ollama cục bộ (qwen3.5:4b) để tìm & gợi ý nhạc theo gu
├── RecommendationService.cs      # Động cơ gợi ý Hybrid (Ollama AI + Local Taste Profile)
├── TrackModels.cs                # Mô hình hiển thị LibraryItem, DisplayTrackRow & LocalMusicFolder
└── soundapp.csproj               # Cấu hình dự án .NET 10 WPF
```

---

*Developed by [DangHuu102](https://github.com/DangHuu102)*

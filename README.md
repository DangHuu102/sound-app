<div align="center">
  <img src="Assets/app_logo.png" alt="Sound Studio Logo" width="88" height="88" />
  <h1>Sound Studio 3.2</h1>
  <p><strong>Ứng dụng nghe nhạc Desktop độc lập chuẩn Phòng thu cho Windows (.NET 10 WPF)</strong><br/>
  Spatial Split-Stage &amp; Acoustic Console • DSP 32-bit thời gian thực (Paintable 10-Band EQ, Slowed+Reverb, Nightcore, Loudness -14dBFS, Bauer BS2B Crossfeed) • Phổ FFT 3 chế độ &amp; VU dBFS • Lời đồng bộ (LRCLIB / .lrc) • WASAPI Hot-Plug &amp; Anti-Blast • Ollama AI DJ cục bộ</p>
  <img src="preview.jpg" alt="Sound Studio 3.2 Interface Preview" width="880" />
</div>

---

## Tính năng nổi bật (Sound Studio 3.2)

| Nhóm | Tính năng | Mô tả |
|---|---|---|
| **Engine Âm thanh & DSP 32-bit** | **Paintable 10-Band Biquad EQ & Preset cá nhân** | Kéo trực tiếp lên **đường cong đáp tần Catmull-Rom** (kiểu FabFilter Pro-Q) hoặc chỉnh 10 thanh `32Hz → 16kHz`, 8 Preset Studio mặc định + lưu không giới hạn **Preset EQ cá nhân theo từng tài khoản**, bảo vệ bởi **Soft-Clip Peak Limiter**. |
| | **Spatial DSP, Loudness AGC & Crossfeed** | Tinh chỉnh **Pre-Amp (`-6..+6dB`)**, **Độ rộng Stereo M/S (`0–160%`)**, **Cân bằng Trái/Phải**, **Cân bằng âm lượng RMS tự động (`-14 dBFS` + Silence Gate)**, **Crossfeed Tai nghe Bauer BS2B (`700Hz` giảm mỏi tai)**, **Anti-Click 35ms** và **Zipper-Free Volume/Mute Glide (5ms)**. |
| | **Hiệu ứng Phòng thu (Varispeed & Schroeder Reverb)** | Đổi tốc độ/cao độ thời gian thực `0.75x–1.50x` (`VarispeedSampleProvider`) + **Stereo Schroeder Reverb** với 4 preset 1 chạm: **Chuẩn 1.0x**, **Slowed + Reverb**, **Nightcore 1.2x**, **Concert Hall**. |
| | **WASAPI Hot-Plug, Anti-Blast, Sleep/Wake & Thử kênh L/R** | Chọn trực tiếp từng loa / tai nghe qua **`WasapiPlayer` (Zero-Copy / MMCSS)**, tự chuyển nóng khi cắm Bluetooth, **tự tạm dừng (Anti-Blast)** khi rút tai nghe hoặc khi Windows vào chế độ ngủ (`Suspend/Resume`), và nút **Thử L/R** phát chuông kiểm tra hai kênh. |
| | **Phổ FFT 3 chế độ & Stereo VU dBFS** | Phân tích trực tiếp luồng PCM bằng **1024-point Hann-windowed FFT**: chạm vào khung phổ để chuyển **Cột phổ 20-Band → Sóng đối xứng → Đỉnh rơi Peak-Hold LED**, kèm **Stereo VU Meter hiển thị số dBFS** và **Lặp đoạn A-B** tập hát. |
| | **Phát mượt, Tự phục hồi luồng & Tải M4A/MP3** | Mở luồng hoàn toàn trên luồng nền (không đơ UI), **Tải trước luồng bài kế tiếp (Gapless Preloader)**, **Tự phục hồi luồng YouTube đứt giữa bài** tại đúng giây đang nghe, và tải xuống `.m4a` gốc hoặc mã hóa `.mp3` 192kbps chuẩn (có nút hủy tải `×`). |
| **Giao diện & Tích hợp Windows** | **Spatial Split-Stage & Acoustic Console** | Bố cục nguyên bản với **Cột trái cố định (Sân khấu Hi-Fi)** tích hợp ánh sáng nền thích ứng ảnh bìa (`AmbientColorExtractor`) và **Cột phải 6 khu vực chuyên biệt** (`Khám phá` \| `Lời bài hát` \| `Bộ sưu tập` \| `Hàng chờ` \| `Âm thanh EQ` \| `Nhạc máy`), tối ưu hiển thị mượt ở mọi kích thước (`1020×660` trở lên). |
| | **Lời bài hát đồng bộ & Chế độ Zen (`F`)** | Đọc `.lrc` cục bộ (hỗ trợ `[offset:±ms]`), SQLite Cache hoặc **LRCLIB** (miễn phí, không cần API key); **bấm từng dòng lời để tua tới đúng giây**, chỉnh lệch nhịp `-0.5s / +0.5s`, **Xuất tệp `.lrc` / Sao chép lời**. |
| | **Windows Native & Mini Player 3.2** | **Single-Instance Guard** (chống mở trùng), mở tệp từ **"Open With"**, **Kéo-thả cả tệp lẫn thư mục Album** (tự đọc ID3v2/FLAC/M4A & ảnh bìa), **Phím Media phần cứng toàn cục**, **Nút & Thanh tiến trình ngay trên Windows Taskbar Thumbnail**, **System Tray**, **Khôi phục bài nghe dở + Hàng chờ** và **Mini Player PiP** (FFT micro 5 cột + Volume OSD + chạy chữ Lyrics). |
| **AI DJ, Thư viện & Bảo mật** | **AI DJ cục bộ (Ollama `qwen3.5:4b`) & Taste DNA** | Tự học gu nghe từ thả tim `♥`, playlist, nghe trọn vs bỏ qua; **4 Thẻ Tâm Trạng 1 chạm**, **Lịch sử tìm kiếm Spotlight**, **Nhập nguyên YouTube Playlist URL** + lưu 1 chạm, và **Biểu đồ Gu nghe (Taste DNA)** trong Hồ sơ cá nhân. |
| | **Quản lý Thư viện mở & Sao lưu JSON/M3U8** | Trộn phát, Sắp xếp (`Mặc định / A–Z / Nghệ sĩ`), **Lọc bài trùng trong Playlist**, **Xem Thông số kỹ thuật bài hát**, **Xuất/Nhập Playlist `.m3u8`**, và **Sao lưu / Khôi phục toàn bộ thư viện dạng `.json`** không khóa nền tảng. |
| | **Phân quyền 3 cấp + PBKDF2 + DPAPI + Crypto OTP** | Tách biệt hoàn toàn dữ liệu theo từng `UserId` (`Admin` / `Manager` / `User`), mật khẩu băm **PBKDF2-SHA256 muối ngẫu nhiên**, phiên lưu **Windows Credential Manager (DPAPI)**, và OTP mật mã học (`RandomNumberGenerator`) hết hạn sau 10 phút / khóa sau 5 lần sai. |

---

## Phím tắt nhanh (Bấm `F1` trong app để xem bảng hướng dẫn)

| Phím tắt | Chức năng |
|---|---|
| `Space` | Phát / Tạm dừng bài hát |
| `Ctrl + F` hoặc `Ctrl + K` | Di chuyển nhanh vào thanh tìm kiếm Spotlight |
| `Ctrl + O` | Mở tệp nhạc từ máy tính |
| `F` | Bật / Tắt Chế độ Tập trung (Zen Lyrics + Sân khấu lớn) |
| `L` / `E` | Mở nhanh Lời bài hát / Phòng âm thanh EQ & DSP |
| `←` / `→` | Tua lùi / Tua tới 5 giây |
| `Ctrl + ←` / `Ctrl + →` | Chuyển bài trước / Bài tiếp theo |
| `↑` / `↓` | Tăng / Giảm âm lượng ứng dụng (±5%) |
| `M` hoặc `Ctrl + M` | Bật / Tắt tiếng ứng dụng (Zipper-Free) |
| `H` / `R` / `S` | Thả tim Yêu thích `♥` / Chuyển chế độ Lặp / Bật tắt Trộn phát |
| `[` / `]` | Đặt điểm bắt đầu `A` / điểm kết thúc `B` cho Vòng lặp A-B |
| `F1` | Mở / Đóng bảng Phím tắt nhanh |
| `Esc` | Thoát Zen Mode / Đóng hộp thoại & Popup / Mở lại từ Mini Player |

---

## Công nghệ & Thư viện

Dự án xây dựng trên **.NET 10.0 (`net10.0-windows`) — WPF** hoàn toàn độc lập:

| Gói NuGet | Phiên bản | Vai trò |
|---|---|---|
| `NAudio` | `3.1.0` | `WasapiPlayer` (Zero-Copy / MMCSS), `MMDeviceNotificationClient` Hot-Plug, `MediaFoundationReader/Encoder`, `BiQuadFilter` 10-band EQ & `FastFourierTransform` |
| `YoutubeExplode` | `6.6.4` | Tìm kiếm bài hát, nhập YouTube Playlist URL, trích xuất luồng âm thanh `.m4a`/`.mp4` & tải xuống |
| `Microsoft.Data.Sqlite` | `10.0.12` | Cơ sở dữ liệu SQLite WAL cục bộ (`soundapp.db`: Users, Playlists, Favorites, PlayHistory, StreamCache, LyricsCache, LocalFolders, SearchHistory, CustomEqPresets, SavedQueue) |
| `Dapper` | `2.1.79` | Micro-ORM ánh xạ dữ liệu tốc độ cao với SQLite |
| `AdysTech.CredentialManager` | `3.1.0` | Mã hóa DPAPI thông tin Gmail SMTP & phiên đăng nhập trong Windows Credential Manager |

---

## Cài đặt & Chạy

### Yêu cầu hệ thống
- Windows 10 / 11
- [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Tải nhanh bản vá / chạy ngay (.zip — Windows x64)

- **Bản phát hành mới nhất (`v3.2.0`, 2.97 MB)**: [SoundStudio-v3.2.0-win-x64.zip](releases/SoundStudio-v3.2.0-win-x64.zip) • [SHA256SUMS.txt](releases/SHA256SUMS.txt)
- Chỉ cần giải nén đè vào thư mục ứng dụng hiện tại (tệp dữ liệu `soundapp.db` của bạn không bị ghi đè) và chạy `soundapp.exe`.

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
│   ├── app_logo.png               # Logo ứng dụng độ phân giải cao
│   └── app_logo.ico               # Biểu tượng ứng dụng & System Tray đa kích thước
├── App.xaml / .cs                 # Theme Obsidian 3.2, Single-Instance Guard, CLI Open-With & Crash Shield
├── MainWindow.xaml / .cs          # Spatial Split-Stage UI, Acoustic Console, 6 Workspaces, Paintable EQ & Engine
├── AudioDspPipeline.cs            # 10-Band EQ, Pre-Amp, M/S Width, Loudness -14dBFS, Reverb, BS2B Crossfeed, Limiter & FFT
├── VarispeedSampleProvider.cs     # Real-Time Varispeed Tempo/Pitch DSP (Slowed + Reverb / Nightcore 0.75x–1.50x)
├── AudioDeviceService.cs          # Quản lý thiết bị WASAPI, Hot-Plug & phân biệt rút tai nghe Anti-Blast
├── StereoTestService.cs           # Phát âm chuông kiểm tra loa/tai nghe kênh Trái (440Hz) → Phải (554Hz)
├── LocalMetadataReader.cs         # Trình đọc tag & ảnh bìa nhúng không phụ thuộc (ID3v2.3/2.4, FLAC, M4A/MP4)
├── GlobalMediaKeyService.cs       # Đăng ký phím tắt Media toàn cục Windows (Play/Pause/Next/Prev/Stop)
├── LyricsService.cs               # Lời bài hát đồng bộ (.lrc + [offset:], SQLite Cache & LRCLIB mở)
├── AmbientColorExtractor.cs       # Trích xuất bảng màu thích ứng từ ảnh bìa cho hiệu ứng Ambient Glow
├── PlaylistSerializer.cs          # Xuất / Nhập danh sách phát chuẩn mở M3U8 (UTF-8)
├── LibraryBackupService.cs        # Sao lưu & Khôi phục toàn bộ thư viện cá nhân định dạng JSON (chống trùng lặp)
├── MiniPlayerWindow.xaml / .cs    # Khung Picture-in-Picture 3.2 (FFT 5 cột, Volume OSD & Karaoke Lyrics)
├── AdminPanelWindow.xaml / .cs    # Trung tâm Quản trị (SMTP, Ollama AI, LyricsCache, Phân quyền 3 cấp & Tìm user)
├── AccountProfileWindow.xaml/.cs  # Hồ sơ cá nhân, Biểu đồ Taste DNA, Sao lưu/Khôi phục JSON & Đặt lại gu AI
├── CreatePlaylistDialog.xaml/.cs  # Hộp thoại tái sử dụng (Tạo/Đổi tên Playlist & Lưu Custom EQ Preset)
├── LoginWindow.xaml / .cs         # Đăng nhập, Ghi nhớ (DPAPI) & Quên mật khẩu (Crypto OTP)
├── SignUpWindow.xaml / .cs        # Đăng ký tài khoản người dùng phổ thông (Crypto OTP)
├── VerifyOtpWindow.xaml / .cs     # Xác thực mã OTP 6 số, hạn 10 phút, khóa 5 lần sai & đếm ngược gửi lại
├── ArtworkLoader.cs               # Tải ảnh bìa bất đồng bộ, chuẩn hóa WebP→JPG, localart:// & RAM cache
├── DatabaseManager.cs             # SQLite WAL, PBKDF2-SHA256, DPAPI Session, Taste DNA & dữ liệu tách theo UserId
├── EmailService.cs                # Gửi email OTP giao diện Obsidian qua Gmail SMTP + Windows Credential Manager
├── OllamaAiService.cs             # Kết nối Ollama cục bộ (qwen3.5:4b) để tìm & phối nhạc theo tâm trạng
├── RecommendationService.cs       # Động cơ gợi ý Hybrid (Ollama AI + Local Taste Profile)
├── TrackModels.cs                 # Mô hình hiển thị Track, Playlist, LocalMusicFolder, Taste Insights & Backup
└── soundapp.csproj                # Cấu hình dự án .NET 10 WPF
```

---

*Developed by [DangHuu102](https://github.com/DangHuu102)*

<div align="center">
  <img src="Assets/app_logo.png" alt="Sound Studio Logo" width="88" height="88" />
  <h1>Sound Studio</h1>
  <p><strong>Ứng dụng nghe nhạc Desktop độc lập cho Windows (.NET 10 WPF)</strong><br/>
  Phát nhạc trực tuyến &amp; nội bộ • Bộ trộn âm lượng kép • Picture-in-Picture Mini Player • Phân quyền Admin/User &amp; xác thực Email OTP</p>
</div>

---

## Tính năng nổi bật

| Nhóm | Tính năng | Mô tả |
|---|---|---|
| **Phát nhạc & Tìm kiếm** | **NAudio DSP Engine** | Sử dụng `NAudio.Wave.WaveOut` kết hợp `MediaFoundationReader` và `VolumeSampleProvider` giúp phát luồng HTTPS & tệp nhạc nội bộ mượt mà, chỉnh âm lượng độc lập không phụ thuộc driver phần cứng. |
| | **Tìm kiếm trực tiếp & Phát URL** | Nhập tên bài hát/nghệ sĩ để hiển thị bảng **15 kết quả** có ảnh bìa và thời lượng để chọn phát; dán trực tiếp link YouTube, URL media hoặc mở tệp nhạc trên máy (`.mp3`, `.m4a`, `.wav`, `.mp4`, `.flac`, `.aac`, `.wma`, `.ogg`). |
| | **Kéo-thả tệp nhạc** | Hỗ trợ kéo-thả một hoặc nhiều tệp nhạc trực tiếp vào cửa sổ chính hoặc khung Mini Player để phát ngay và xếp hàng chờ tự động. |
| | **AI DJ & Tìm nhạc theo gu (Ollama)** | Tích hợp **AI cục bộ qua Ollama (`qwen3.5:4b`)** kết hợp **Hồ sơ gu nhạc nội bộ** (học từ bài yêu thích `♥`, playlist, nghe trọn bài vs bỏ qua sớm và khung giờ) để tìm nhạc theo tâm trạng tự nhiên hoặc tự tạo danh sách **AI DJ theo gu**. Tự động fallback mượt khi Ollama tắt. |
| | **Khám phá & Tự động gợi ý** | Phân tích hồ sơ gu cá nhân và bài đang nghe để nạp danh sách bài hát phù hợp vào **Hàng chờ**, hỗ trợ bật/tắt **Tự động phát gợi ý**, trộn bài (**Shuffle**) và lặp lại (**Repeat**). |
| | **Tải âm thanh về máy** | Hỗ trợ tải bài hát đang phát từ YouTube về máy dưới định dạng `.m4a` / `.mp3` kèm thanh tiến trình trực tiếp. |
| **Giao diện & Trải nghiệm** | **Bố cục Hi-Fi Top Master Deck (Arctic Graphite & Cobalt-Sky)** | Thiết kế nguyên bản mang phong cách bàn trộn Hi-Fi với bảng màu **Graphite lạnh (`#0B0D12` → `#151923`)** và điểm nhấn **Xanh Cobalt-Sky (`#6366F1` → `#38BDF8`)**: **bộ điều khiển phát nhạc nằm ngay trên đỉnh** kèm **EQ phổ âm thanh 7 cột sống động**, không còn thanh bên trái hay thanh phát đáy kiểu truyền thống. |
| | **Điều hướng phân đoạn & Bộ sưu tập toàn màn hình** | Thanh tab ngang phía trên (`Khám phá` \| `Bộ sưu tập` \| `AI DJ` \| `Nhạc máy`) kết hợp không gian **Bộ sưu tập 2 cột chuyên biệt** và ngăn **Hàng chờ phát** có thể đóng/mở linh hoạt. |
| | **Picture-in-Picture Mini Player** | Khi bấm nút **Minimize (`_`)**, ứng dụng tự động thu gọn thành khung nổi **Always-on-Top** ở góc dưới bên phải màn hình với ảnh bìa lớn, lớp điều khiển khi di chuột, thanh tua nhạc trực tiếp, nút Yêu thích `♥` và cuộn chuột chỉnh âm lượng. |
| | **Tối ưu ảnh bìa (`ArtworkLoader`)** | Tự động chuyển đổi ảnh WebP sang JPG, dự phòng khi link lỗi 404 và lưu đệm trong RAM giúp cuộn danh sách mượt và tiết kiệm bộ nhớ. |
| **Âm lượng & Hệ thống** | **Bộ trộn âm lượng kép (Dual Volume)** | Chỉnh độc lập **Âm lượng ứng dụng** ngay trên thanh phát (hoặc cuộn chuột ±5%) và đồng bộ **Âm lượng hệ thống Windows (Master Volume)** qua `CoreAudioApi` trong Audio Mixer. |
| | **Khay hệ thống (System Tray)** | Ẩn khung nổi xuống khay hệ thống để tiếp tục phát nhạc dưới nền; nhấp đúp biểu tượng khay để mở lại cửa sổ chính. |
| **Tài khoản & Bảo mật** | **Phân quyền 3 cấp (Admin / Manager / User)** | Tách biệt hoàn toàn **Playlist**, **Bài hát đã thích (`♥`)** và **Lịch sử nghe** theo từng tài khoản (`UserId`) trong SQLite. |
| | **Hồ sơ tài khoản cá nhân** | Mọi tài khoản đã đăng nhập (`Admin`, `Manager`, `User`) đều có thể bấm vào thẻ tên ở góc trên phải để xem thông tin cá nhân, vai trò, thống kê Playlist/Yêu thích/Lịch sử, gu nhạc AI, tự cập nhật hồ sơ và đổi mật khẩu. |
| | **Admin (Toàn quyền hệ thống)** | Toàn quyền cấu hình Gmail SMTP gửi mã OTP (mã hóa DPAPI trong **Windows Credential Manager**), cấu hình AI Ollama, cấp/thay đổi vai trò **`User` / `Manager` / `Admin`** cho tài khoản khác và quản lý toàn bộ dữ liệu. |
| | **Manager (Quản lý ứng dụng)** | Truy cập mục **Quản lý** để dọn bộ nhớ đệm phát nhạc (`StreamCache`), kiểm duyệt/xóa Playlist toàn ứng dụng và quản lý tài khoản người dùng phổ thông (không thể xem/sửa SMTP hay phân quyền). |
| | **Xác thực Email OTP & Quên mật khẩu** | Người dùng phổ thông đăng ký tài khoản hoặc đặt lại mật khẩu qua mã OTP 6 số gửi từ Gmail của hệ thống. |

---

## Phím tắt nhanh

| Phím tắt | Chức năng |
|---|---|
| `Space` | Phát / Tạm dừng bài hát |
| `Ctrl + F` hoặc `Ctrl + K` | Di chuyển nhanh vào ô tìm kiếm |
| `Ctrl + O` | Mở tệp nhạc từ máy tính |
| `←` / `→` | Tua lùi / Tua tới 5 giây |
| `Ctrl + ←` / `Ctrl + →` | Chuyển bài trước / Bài tiếp theo |
| `Ctrl + M` | Bật / Tắt tiếng ứng dụng |
| `Cuộn chuột` *(khu vực âm lượng / Mini Player)* | Tăng / Giảm âm lượng ứng dụng (±5%) |
| `Esc` | Đóng Mixer Popup / Thoát ô tìm kiếm / Mở lại cửa sổ chính từ Mini Player |

---

## Công nghệ & Thư viện

Dự án xây dựng trên **.NET 10.0 (`net10.0-windows`) — WPF** hoàn toàn độc lập:

| Gói NuGet | Phiên bản | Vai trò |
|---|---|---|
| `NAudio` | `3.1.0` | Engine phát âm thanh (`WaveOut`, `MediaFoundationReader`, `VolumeSampleProvider`) và đồng bộ `CoreAudioApi` Windows |
| `YoutubeExplode` | `6.6.4` | Tìm kiếm bài hát, lấy luồng âm thanh `.m4a`/`.mp4` và hỗ trợ tải xuống |
| `Microsoft.Data.Sqlite` | `10.0.12` | Cơ sở dữ liệu SQLite cục bộ (`soundapp.db`, chế độ WAL) |
| `Dapper` | `2.1.79` | Micro-ORM ánh xạ dữ liệu tốc độ cao với SQLite |
| `AdysTech.CredentialManager` | `3.1.0` | Lưu thông tin Gmail SMTP mã hóa DPAPI trong Windows Credential Manager |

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

### Phân quyền tài khoản & Cấu hình Email OTP
1. Lần chạy đầu tiên, ứng dụng tự động khởi tạo cơ sở dữ liệu `soundapp.db` và tạo sẵn 2 tài khoản quản trị/quản lý mặc định:
   - **Admin (Toàn quyền hệ thống)**: `admin@soundstudio.com` (hoặc `admin`) / mật khẩu `admin`
   - **Manager (Quản lý ứng dụng)**: `manager@soundstudio.com` (hoặc `manager`) / mật khẩu `manager`
2. Đăng nhập bằng tài khoản **Admin** → bấm nút **Quản trị** ở góc trên bên phải để:
   - Cấu hình địa chỉ Gmail và **App Password (16 ký tự)** gửi mã OTP cho người dùng phổ thông (lưu mã hóa DPAPI trong **Windows Credential Manager**, không bao giờ lưu văn bản thuần trong mã nguồn).
   - Cấp hoặc thu hồi quyền **Manager** cho bất kỳ tài khoản người dùng nào ngay trong tab **Quản lý Người dùng**.
3. Đăng nhập bằng tài khoản **Manager** → bấm nút **Quản lý** để quản lý bộ nhớ đệm luồng phát (`StreamCache`), kiểm duyệt Playlist toàn hệ thống và quản lý tài khoản **User** phổ thông (tự động ẩn hoàn toàn cấu hình SMTP và không thể thay đổi vai trò).

---

## Kiến trúc mã nguồn

```text
soundapp/
├── Assets/
│   ├── app_logo.png              # Logo ứng dụng độ phân giải cao
│   └── app_logo.ico              # Biểu tượng ứng dụng & System Tray đa kích thước
├── App.xaml / .cs                # Theme Dark Obsidian, ControlTemplates, Icons & Global State
├── MainWindow.xaml / .cs         # Giao diện chính, tìm kiếm, thư viện, NAudio & phím tắt
├── MiniPlayerWindow.xaml / .cs   # Khung Picture-in-Picture nổi khi thu nhỏ (Minimize)
├── AdminPanelWindow.xaml / .cs   # Bảng quản trị hệ thống (SMTP, AI Ollama, cấp quyền & quản lý)
├── AccountProfileWindow.xaml/.cs # Hồ sơ cá nhân, thống kê gu nhạc & đổi mật khẩu cho mọi tài khoản
├── LoginWindow.xaml / .cs        # Đăng nhập, Ghi nhớ đăng nhập & Quên mật khẩu (OTP)
├── SignUpWindow.xaml / .cs       # Đăng ký tài khoản người dùng phổ thông (OTP)
├── VerifyOtpWindow.xaml / .cs    # Hộp thoại nhập mã OTP 6 số & đếm ngược gửi lại mã
├── CreatePlaylistDialog.xaml/.cs # Hộp thoại tạo danh sách phát mới
├── ArtworkLoader.cs              # Tải ảnh bìa bất đồng bộ, chuẩn hóa WebP→JPG & RAM cache
├── DatabaseManager.cs            # Quản lý SQLite (Users, Playlists, Favorites, PlayHistory, StreamCache)
├── AudioDeviceService.cs         # Đồng bộ thiết bị đầu ra & Master Volume của Windows
├── EmailService.cs               # Gửi email OTP qua Gmail SMTP + Windows Credential Manager
├── OllamaAiService.cs            # Kết nối Ollama cục bộ (qwen3.5:4b) để tìm & gợi ý nhạc theo gu
├── RecommendationService.cs      # Động cơ gợi ý Hybrid (Ollama AI + Local Taste Profile)
├── TrackModels.cs                # Mô hình hiển thị LibraryItem & DisplayTrackRow
└── soundapp.csproj               # Cấu hình dự án .NET 10 WPF
```

---

*Developed by [DangHuu102](https://github.com/DangHuu102)*

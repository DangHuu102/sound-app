using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace soundapp
{
    public partial class AdminPanelWindow : Window
    {
        private int? _confirmDeleteUserId = null;
        private int? _confirmDeletePlaylistId = null;
        private CancellationTokenSource? _confirmCts;
        private readonly bool _isAdmin;
        private List<User> _allUsers = new();

        public AdminPanelWindow()
        {
            InitializeComponent();

            // Chặn cứng ở tầng code nếu không phải Admin hoặc Manager
            if (App.CurrentUser?.CanAccessManagement != true)
            {
                Loaded += (_, _) => Close();
                return;
            }

            _isAdmin = App.CurrentUser.IsAdmin;
            ConfigureRoleUI();
            LoadAdminData();

            MouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource is DependencyObject dep)
                {
                    var cur = dep;
                    while (cur != null)
                    {
                        if (cur is TextBox || cur is PasswordBox || cur is Button || cur is CheckBox) return;
                        cur = (cur is Visual || cur is System.Windows.Media.Media3D.Visual3D)
                            ? VisualTreeHelper.GetParent(cur)
                            : LogicalTreeHelper.GetParent(cur);
                    }
                }
                if (e.ButtonState == MouseButtonState.Pressed)
                    DragMove();
            };
        }

        private void ConfigureRoleUI()
        {
            if (_isAdmin)
            {
                Title = "Sound Studio — Quản trị hệ thống (Admin)";
                HeaderTitleText.Text = "Quản trị hệ thống";
                HeaderRoleText.Text = "ADMIN";
                HeaderSubtitleText.Text = "Toàn quyền cấu hình Email OTP, AI Ollama, phân quyền Manager và quản lý ứng dụng";
                TabSmtpBtn.Visibility = Visibility.Visible;
                TabAiBtn.Visibility = Visibility.Visible;
                SelectTab("smtp");
            }
            else
            {
                // Tài khoản Manager: CHỈ có quyền quản lý ứng dụng & người dùng phổ thông, ẩn hoàn toàn cấu hình hệ thống SMTP & AI
                Title = "Sound Studio — Quản lý ứng dụng (Manager)";
                HeaderTitleText.Text = "Quản lý ứng dụng";
                HeaderRoleText.Text = "MANAGER";
                HeaderRoleBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E10B981"));
                HeaderRoleText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34D399"));
                HeaderIconBox.Background = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#059669"),
                    (Color)ColorConverter.ConvertFromString("#10B981"), 45);
                HeaderSubtitleText.Text = "Quản lý danh sách phát, bộ nhớ đệm âm thanh và tài khoản người dùng phổ thông";
                TabSmtpBtn.Visibility = Visibility.Collapsed;
                TabAiBtn.Visibility = Visibility.Collapsed;
                SelectTab("app");
            }
        }

        private void SelectTab(string tabKey)
        {
            if ((tabKey == "smtp" || tabKey == "ai") && !_isAdmin) tabKey = "app";

            TabSmtpBtn.Tag = tabKey == "smtp" ? "active" : null;
            TabAiBtn.Tag = tabKey == "ai" ? "active" : null;
            TabAppBtn.Tag = tabKey == "app" ? "active" : null;
            TabUsersBtn.Tag = tabKey == "users" ? "active" : null;

            SmtpTabPanel.Visibility = tabKey == "smtp" ? Visibility.Visible : Visibility.Collapsed;
            AiTabPanel.Visibility = tabKey == "ai" ? Visibility.Visible : Visibility.Collapsed;
            AppTabPanel.Visibility = tabKey == "app" ? Visibility.Visible : Visibility.Collapsed;
            UsersTabPanel.Visibility = tabKey == "users" ? Visibility.Visible : Visibility.Collapsed;
        }

        private void LoadAdminData()
        {
            var stats = DatabaseManager.GetSystemStats();
            StatUsersText.Text = stats.TotalUsers.ToString();
            StatPlaylistsText.Text = stats.TotalPlaylists.ToString();
            StatHistoryText.Text = stats.TotalHistory.ToString();
            StatCacheText.Text = stats.CachedStreams.ToString();

            if (_isAdmin)
            {
                string currentSender = EmailService.GetConfiguredSenderEmail();
                SmtpEmailBox.Text = currentSender;

                if (EmailService.IsConfigured)
                {
                    SmtpStatusDot.Fill = (Brush)Application.Current.FindResource("SuccessBrush");
                    SmtpStatusText.Text = $"Đang hoạt động — Email gửi OTP cho người dùng: {currentSender}";
                }
                else
                {
                    SmtpStatusDot.Fill = (Brush)Application.Current.FindResource("WarningBrush");
                    SmtpStatusText.Text = "Chưa cấu hình email gửi OTP. Hãy nhập Gmail & App Password bên dưới.";
                }

                OllamaEndpointBox.Text = OllamaAiService.Endpoint;
                OllamaModelBox.Text = OllamaAiService.ModelName;
                OllamaEnabledCheckBox.IsChecked = OllamaAiService.IsEnabled;
            }

            var playlists = DatabaseManager.GetAllPlaylistsForManagement();
            ManagedPlaylistsList.ItemsSource = playlists;
            ManagedPlaylistsEmptyText.Visibility = playlists.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            int lyrCount = DatabaseManager.GetLyricsCacheCount();
            LyricsCacheDescText.Text = $"{lyrCount} lời bài hát đang lưu đệm";

            _allUsers = DatabaseManager.GetAllUsers();
            ApplyUserSearchFilter();
        }

        private void UserSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyUserSearchFilter();

        private void ApplyUserSearchFilter()
        {
            string q = UserSearchBox?.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(q))
            {
                UsersList.ItemsSource = _allUsers;
                return;
            }
            UsersList.ItemsSource = _allUsers
                .Where(u => u.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                         || u.Email.Contains(q, StringComparison.OrdinalIgnoreCase)
                         || u.RoleDisplay.Contains(q, StringComparison.OrdinalIgnoreCase)
                         || (u.University ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                         || (u.StudentId ?? "").Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        private void SwitchTab_Click(object sender, RoutedEventArgs e)
        {
            if (ReferenceEquals(sender, TabSmtpBtn))
                SelectTab("smtp");
            else if (ReferenceEquals(sender, TabAiBtn))
            {
                SelectTab("ai");
                _ = RefreshOllamaStatusAsync();
            }
            else if (ReferenceEquals(sender, TabAppBtn))
                SelectTab("app");
            else
                SelectTab("users");

            LoadAdminData();
        }

        private async Task RefreshOllamaStatusAsync()
        {
            if (!_isAdmin) return;
            ScanOllamaBtn.IsEnabled = false;
            OllamaStatusDot.Fill = (Brush)Application.Current.FindResource("WarningBrush");
            OllamaStatusText.Text = "Đang kiểm tra kết nối tới Ollama...";

            var check = await OllamaAiService.CheckConnectionAsync(OllamaEndpointBox.Text);
            ScanOllamaBtn.IsEnabled = true;

            OllamaStatusDot.Fill = (Brush)Application.Current.FindResource(check.Online ? "SuccessBrush" : "DangerBrush");
            OllamaStatusText.Text = check.StatusMessage;
            OllamaModelsChipList.ItemsSource = check.Models;
        }

        private async void ScanOllamaModels_Click(object sender, RoutedEventArgs e)
        {
            await RefreshOllamaStatusAsync();
        }

        private void PickOllamaModelChip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Content is string modelName && !string.IsNullOrWhiteSpace(modelName))
            {
                OllamaModelBox.Text = modelName;
                ShowOllamaFeedback($"Đã chọn model '{modelName}'. Bấm 'Lưu cấu hình AI' để áp dụng.", isError: false);
            }
        }

        private void SaveOllamaConfig_Click(object sender, RoutedEventArgs e)
        {
            if (!_isAdmin) return;

            string endpoint = OllamaAiService.NormalizeEndpoint(OllamaEndpointBox.Text);
            string model = string.IsNullOrWhiteSpace(OllamaModelBox.Text) ? OllamaAiService.DefaultModel : OllamaModelBox.Text.Trim();
            bool enabled = OllamaEnabledCheckBox.IsChecked == true;

            DatabaseManager.SetSetting("OllamaEndpoint", endpoint);
            DatabaseManager.SetSetting("OllamaModel", model);
            DatabaseManager.SetSetting("OllamaEnabled", enabled ? "true" : "false");

            OllamaEndpointBox.Text = endpoint;
            OllamaModelBox.Text = model;

            ShowOllamaFeedback(
                enabled
                    ? $"Đã lưu cấu hình AI Ollama ({model} tại {endpoint})."
                    : "Đã tắt Ollama AI — ứng dụng sẽ sử dụng bộ học gu nội bộ (Local Taste Engine).",
                isError: false);
            _ = RefreshOllamaStatusAsync();
        }

        private void ShowOllamaFeedback(string message, bool isError)
        {
            OllamaFeedbackText.Text = message;
            OllamaFeedbackText.Foreground = (Brush)Application.Current.FindResource(isError ? "DangerBrush" : "SuccessBrush");
            OllamaFeedbackText.Visibility = Visibility.Visible;
        }

        private void SaveSmtp_Click(object sender, RoutedEventArgs e)
        {
            if (!_isAdmin)
            {
                ShowFeedback("Chỉ tài khoản Admin mới có quyền chỉnh sửa cấu hình Email OTP.", isError: true);
                return;
            }

            string email = SmtpEmailBox.Text.Trim();
            string appPass = SmtpPasswordBox.Password.Trim();

            if (string.IsNullOrWhiteSpace(email) || !email.Contains("@"))
            {
                ShowFeedback("Vui lòng nhập địa chỉ Gmail hợp lệ.", isError: true);
                return;
            }

            if (string.IsNullOrWhiteSpace(appPass))
            {
                ShowFeedback("Vui lòng nhập Mật khẩu ứng dụng (App Password) của Gmail.", isError: true);
                return;
            }

            try
            {
                EmailService.SaveCredentials(email, appPass);
                SmtpPasswordBox.Password = "";
                LoadAdminData();
                ShowFeedback($"Đã lưu bảo mật cấu hình email gửi OTP ({email}) vào Windows Credential Manager!", isError: false);
            }
            catch (Exception ex)
            {
                ShowFeedback($"Lỗi lưu cấu hình: {ex.Message}", isError: true);
            }
        }

        private async void TestSmtp_Click(object sender, RoutedEventArgs e)
        {
            if (!_isAdmin) return;

            if (!EmailService.IsConfigured)
            {
                ShowFeedback("Hãy lưu cấu hình Gmail và App Password trước khi gửi thử.", isError: true);
                return;
            }

            string target = EmailService.GetConfiguredSenderEmail();
            TestSmtpBtn.IsEnabled = false;
            TestSmtpBtn.Content = "Đang gửi thử...";
            ShowFeedback($"Đang gửi email OTP kiểm thử đến {target}...", isError: false);

            bool ok = await EmailService.SendOtpEmailAsync(target, "888666");

            TestSmtpBtn.IsEnabled = true;
            TestSmtpBtn.Content = "Gửi mã OTP thử nghiệm";

            if (ok)
                ShowFeedback($"Gửi thử thành công! Kiểm tra hộp thư {target} (mã thử: 888666).", isError: false);
            else
                ShowFeedback("Gửi thử thất bại. Kiểm tra lại App Password 16 ký tự và kết nối mạng.", isError: true);
        }

        private void ClearStreamCache_Click(object sender, RoutedEventArgs e)
        {
            int cleared = DatabaseManager.ClearAllStreamCache();
            LoadAdminData();
            ShowAppFeedback($"Đã dọn sạch {cleared} luồng âm thanh trong bộ nhớ đệm.", isError: false);
        }

        private void ClearLyricsCache_Click(object sender, RoutedEventArgs e)
        {
            int cleared = DatabaseManager.ClearAllLyricsCache();
            LoadAdminData();
            ShowAppFeedback($"Đã dọn sạch {cleared} lời bài hát trong bộ nhớ đệm.", isError: false);
        }

        private void DeleteManagedPlaylist_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ManagedPlaylistItem pl)
            {
                if (_confirmDeletePlaylistId != pl.Id)
                {
                    _confirmDeletePlaylistId = pl.Id;
                    ShowAppFeedback($"Bấm lại biểu tượng xóa ở playlist '{pl.Name}' ({pl.OwnerName}) trong 3.5 giây để xác nhận xóa.", isError: true);

                    _confirmCts?.Cancel();
                    _confirmCts?.Dispose();
                    _confirmCts = new CancellationTokenSource();
                    var token = _confirmCts.Token;
                    _ = Task.Delay(3500, token).ContinueWith(t =>
                    {
                        if (!t.IsCanceled && !Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
                            _ = Dispatcher.InvokeAsync(() => _confirmDeletePlaylistId = null);
                    }, TaskScheduler.Default);
                    return;
                }

                _confirmCts?.Cancel();
                _confirmDeletePlaylistId = null;
                if (DatabaseManager.DeletePlaylistByManagement(pl.Id))
                {
                    LoadAdminData();
                    ShowAppFeedback($"Đã xóa playlist '{pl.Name}' khỏi ứng dụng.", isError: false);
                }
            }
        }

        private void GrantRole_Click(object sender, RoutedEventArgs e)
        {
            if (!_isAdmin) return;

            if (sender is FrameworkElement fe && fe.DataContext is User user && fe.Tag is string targetRole && user.CanChangeRole)
            {
                if (DatabaseManager.UpdateUserRole(user.Id, targetRole))
                {
                    LoadAdminData();
                    string label = targetRole.ToUpperInvariant();
                    ShowUsersFeedback($"Đã cấp quyền {label} cho tài khoản '{user.Email}'.", isError: false);
                }
            }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        }

        private void DeleteUser_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is User user && user.CanDelete)
            {
                if (_confirmDeleteUserId != user.Id)
                {
                    _confirmDeleteUserId = user.Id;
                    ShowUsersFeedback($"Bấm lại biểu tượng xóa ở '{user.Email}' trong 3.5 giây để xác nhận xóa vĩnh viễn tài khoản và toàn bộ dữ liệu.", isError: true);

                    _confirmCts?.Cancel();
                    _confirmCts?.Dispose();
                    _confirmCts = new CancellationTokenSource();
                    var token = _confirmCts.Token;
                    _ = Task.Delay(3500, token).ContinueWith(t =>
                    {
                        if (!t.IsCanceled && !Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
                            _ = Dispatcher.InvokeAsync(() => _confirmDeleteUserId = null);
                    }, TaskScheduler.Default);
                    return;
                }

                _confirmCts?.Cancel();
                _confirmDeleteUserId = null;
                if (DatabaseManager.DeleteUserAccount(user.Id))
                {
                    LoadAdminData();
                    ShowUsersFeedback($"Đã xóa tài khoản '{user.Email}' và toàn bộ dữ liệu liên quan.", isError: false);
                }
            }
        }

        private void ShowAppFeedback(string message, bool isError)
        {
            AppFeedbackText.Text = message;
            AppFeedbackText.Foreground = (Brush)Application.Current.FindResource(isError ? "WarningBrush" : "SuccessBrush");
            AppFeedbackText.Visibility = Visibility.Visible;
        }

        private void ShowUsersFeedback(string message, bool isError)
        {
            UsersFeedbackText.Text = message;
            UsersFeedbackText.Foreground = (Brush)Application.Current.FindResource(isError ? "WarningBrush" : "SuccessBrush");
            UsersFeedbackText.Visibility = Visibility.Visible;
        }

        private void ShowFeedback(string message, bool isError)
        {
            SmtpFeedbackText.Text = message;
            SmtpFeedbackText.Foreground = (Brush)Application.Current.FindResource(isError ? "DangerBrush" : "SuccessBrush");
            SmtpFeedbackText.Visibility = Visibility.Visible;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            _confirmCts?.Cancel();
            _confirmCts?.Dispose();
            _confirmCts = null;
            base.OnClosed(e);
        }
    }
}

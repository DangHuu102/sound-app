using System;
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
        private CancellationTokenSource? _confirmCts;
        public AdminPanelWindow()
        {
            InitializeComponent();

            // Chặn cứng ở tầng code nếu không phải tài khoản Admin
            if (App.CurrentUser?.IsAdmin != true)
            {
                Loaded += (_, _) => Close();
                return;
            }

            LoadAdminData();

            MouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource is DependencyObject dep)
                {
                    var cur = dep;
                    while (cur != null)
                    {
                        if (cur is TextBox || cur is PasswordBox || cur is Button) return;
                        cur = (cur is Visual || cur is System.Windows.Media.Media3D.Visual3D)
                            ? VisualTreeHelper.GetParent(cur)
                            : LogicalTreeHelper.GetParent(cur);
                    }
                }
                if (e.ButtonState == MouseButtonState.Pressed)
                    DragMove();
            };
        }

        private void LoadAdminData()
        {
            var stats = DatabaseManager.GetSystemStats();
            StatUsersText.Text = stats.TotalUsers.ToString();
            StatPlaylistsText.Text = stats.TotalPlaylists.ToString();
            StatHistoryText.Text = stats.TotalHistory.ToString();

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

            UsersList.ItemsSource = DatabaseManager.GetAllUsers();
        }

        private void SwitchTab_Click(object sender, RoutedEventArgs e)
        {
            bool showUsers = ReferenceEquals(sender, TabUsersBtn);
            TabSmtpBtn.Tag = showUsers ? null : "active";
            TabUsersBtn.Tag = showUsers ? "active" : null;
            SmtpTabPanel.Visibility = showUsers ? Visibility.Collapsed : Visibility.Visible;
            UsersTabPanel.Visibility = showUsers ? Visibility.Visible : Visibility.Collapsed;

            if (showUsers)
                UsersList.ItemsSource = DatabaseManager.GetAllUsers();
        }

        private void SaveSmtp_Click(object sender, RoutedEventArgs e)
        {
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
                    _confirmCts = new CancellationTokenSource();
                    var token = _confirmCts.Token;
                    _ = Task.Delay(3500, token).ContinueWith(t =>
                    {
                        if (!t.IsCanceled)
                            Dispatcher.Invoke(() => _confirmDeleteUserId = null);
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
            _confirmCts?.Cancel();
            Close();
        }
    }
}

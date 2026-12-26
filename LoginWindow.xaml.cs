using System;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace soundapp
{
    public partial class LoginWindow : Window
    {
        private bool _isSyncing = false;
        private bool _isPasswordVisible = false;
        private bool _isResetPasswordMode = false;

        public LoginWindow()
        {
            InitializeComponent();
            DatabaseManager.InitializeDatabase();

            Loaded += (_, _) => EmailBox.Focus();
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    Back_Click(this, new RoutedEventArgs());
                }
            };

            MouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource is DependencyObject depObj)
                {
                    var current = depObj;
                    while (current != null)
                    {
                        if (current is TextBox || current is PasswordBox || current is Button || current is CheckBox)
                            return;
                        current = (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
                            ? VisualTreeHelper.GetParent(current)
                            : LogicalTreeHelper.GetParent(current);
                    }
                }

                if (e.ButtonState == MouseButtonState.Pressed)
                    DragMove();
            };
        }

        private void UpdatePwdWatermark()
        {
            string currentPwd = _isPasswordVisible ? VisiblePasswordBox.Text : PasswordBox.Password;
            PwdWatermark.Visibility = !_isPasswordVisible && string.IsNullOrEmpty(currentPwd)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (!_isSyncing)
            {
                _isSyncing = true;
                VisiblePasswordBox.Text = PasswordBox.Password;
                _isSyncing = false;
            }
            UpdatePwdWatermark();
        }

        private void VisiblePasswordBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isSyncing)
            {
                _isSyncing = true;
                PasswordBox.Password = VisiblePasswordBox.Text;
                _isSyncing = false;
            }
            UpdatePwdWatermark();
        }

        private void TogglePassword_Click(object sender, RoutedEventArgs e)
        {
            _isPasswordVisible = !_isPasswordVisible;
            if (_isPasswordVisible)
            {
                PasswordBox.Visibility = Visibility.Collapsed;
                VisiblePasswordBox.Visibility = Visibility.Visible;
                TogglePwdIcon.Data = (Geometry)Application.Current.FindResource("IconEyeOff");
                VisiblePasswordBox.Focus();
                VisiblePasswordBox.Select(VisiblePasswordBox.Text.Length, 0);
            }
            else
            {
                VisiblePasswordBox.Visibility = Visibility.Collapsed;
                PasswordBox.Visibility = Visibility.Visible;
                TogglePwdIcon.Data = (Geometry)Application.Current.FindResource("IconEye");
                PasswordBox.Focus();
            }
            UpdatePwdWatermark();
        }

        private async void LoginBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isResetPasswordMode)
            {
                await ExecuteResetPasswordAsync();
                return;
            }

            string input = EmailBox.Text.Trim();
            string password = _isPasswordVisible ? VisiblePasswordBox.Text : PasswordBox.Password;

            if (string.IsNullOrWhiteSpace(input))
            {
                ShowError("Vui lòng nhập tên đăng nhập hoặc địa chỉ email.");
                EmailBox.Focus();
                return;
            }

            if (string.IsNullOrWhiteSpace(password))
            {
                ShowError("Vui lòng nhập mật khẩu.");
                if (_isPasswordVisible) VisiblePasswordBox.Focus(); else PasswordBox.Focus();
                return;
            }

            var user = DatabaseManager.Login(input, password);
            if (user == null)
            {
                ShowError("Tên đăng nhập/email hoặc mật khẩu không chính xác.");
                return;
            }

            App.CurrentUser = user;
            if (RememberMe.IsChecked == true)
                DatabaseManager.SaveRememberedUser(user.Id);
            else
                DatabaseManager.ClearRememberedUser();

            GoToMain();
        }

        private void ForgotPassword_Click(object sender, RoutedEventArgs e)
        {
            _isResetPasswordMode = !_isResetPasswordMode;
            ErrorText.Visibility = Visibility.Collapsed;

            _isSyncing = true;
            PasswordBox.Password = "";
            VisiblePasswordBox.Text = "";
            _isSyncing = false;
            UpdatePwdWatermark();

            if (_isResetPasswordMode)
            {
                TitleHeaderText.Text = "Đặt lại mật khẩu";
                SubtitleHeaderText.Text = "Nhập email đã đăng ký và mật khẩu mới để nhận mã xác thực OTP";
                EmailLabelText.Text = "Địa chỉ Email đã đăng ký";
                EmailBox.Tag = "example@gmail.com";
                EmailInputIcon.Data = (Geometry)Application.Current.FindResource("IconMail");
                PasswordLabelText.Text = "Mật khẩu mới (tối thiểu 6 ký tự)";
                PwdWatermark.Text = "Nhập mật khẩu mới";
                VisiblePasswordBox.Tag = "Nhập mật khẩu mới";
                LoginBtn.Content = "Gửi mã xác thực OTP";
                ForgotPwdBtn.Content = "Quay lại đăng nhập";
                RememberMe.Visibility = Visibility.Collapsed;
                if (string.IsNullOrWhiteSpace(EmailBox.Text))
                    EmailBox.Focus();
                else if (_isPasswordVisible)
                    VisiblePasswordBox.Focus();
                else
                    PasswordBox.Focus();
            }
            else
            {
                TitleHeaderText.Text = "Chào mừng trở lại";
                SubtitleHeaderText.Text = "Đăng nhập để tiếp tục trải nghiệm Sound Studio";
                EmailLabelText.Text = "Tên đăng nhập hoặc Email";
                EmailBox.Tag = "Nhập tên đăng nhập hoặc email";
                EmailInputIcon.Data = (Geometry)Application.Current.FindResource("IconUser");
                PasswordLabelText.Text = "Mật khẩu";
                PwdWatermark.Text = "Nhập mật khẩu của bạn";
                VisiblePasswordBox.Tag = "Nhập mật khẩu của bạn";
                LoginBtn.Content = "Đăng nhập";
                ForgotPwdBtn.Content = "Quên mật khẩu?";
                RememberMe.Visibility = Visibility.Visible;
                EmailBox.Focus();
            }
        }

        private async System.Threading.Tasks.Task ExecuteResetPasswordAsync()
        {
            string email = EmailBox.Text.Trim();
            string newPassword = _isPasswordVisible ? VisiblePasswordBox.Text : PasswordBox.Password;

            if (string.IsNullOrWhiteSpace(email) || !email.Contains("@"))
            {
                ShowError("Vui lòng nhập địa chỉ email tài khoản cần đặt lại mật khẩu.");
                EmailBox.Focus();
                return;
            }

            if (!DatabaseManager.UserExistsByEmail(email))
            {
                ShowError("Không tìm thấy tài khoản nào đăng ký với địa chỉ email này.");
                return;
            }

            if (newPassword.Length < 6)
            {
                ShowError("Mật khẩu mới phải có ít nhất 6 ký tự.");
                if (_isPasswordVisible) VisiblePasswordBox.Focus(); else PasswordBox.Focus();
                return;
            }

            if (!EmailService.IsConfigured)
            {
                ShowError("Chưa thiết lập email hệ thống gửi OTP. Quản trị viên vui lòng đăng nhập tài khoản Admin và mở mục 'Quản trị' để cấu hình Gmail SMTP.");
                return;
            }

            ForgotPwdBtn.IsEnabled = false;
            LoginBtn.IsEnabled = false;
            LoginBtn.Content = "Đang gửi mã xác thực...";
            ShowInfo($"Đang gửi mã xác thực đặt lại mật khẩu tới {email}...");

            string otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            bool sent = await EmailService.SendOtpEmailAsync(email, otp);

            ForgotPwdBtn.IsEnabled = true;
            LoginBtn.IsEnabled = true;
            LoginBtn.Content = "Gửi mã xác thực OTP";

            if (!sent)
            {
                ShowError("Không thể gửi mã xác thực. Vui lòng kiểm tra kết nối mạng và thử lại.");
                return;
            }

            ErrorText.Visibility = Visibility.Collapsed;
            var otpDialog = new VerifyOtpWindow(email, otp, showCode: false) { Owner = this };
            if (otpDialog.ShowDialog() == true)
            {
                DatabaseManager.UpdatePassword(email, newPassword);
                var user = DatabaseManager.Login(email, newPassword);
                if (user != null)
                {
                    App.CurrentUser = user;
                    DatabaseManager.SaveRememberedUser(user.Id);
                    GoToMain();
                }
            }
        }

        private void SignUpLink_Click(object sender, RoutedEventArgs e)
        {
            var signUp = new SignUpWindow();
            signUp.Show();
            Close();
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (_isResetPasswordMode)
            {
                ForgotPassword_Click(sender, e);
                return;
            }
            GoToMain();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            // Return safely to MainWindow so ongoing music playback is never killed!
            GoToMain();
        }

        private void GoToMain()
        {
            foreach (Window w in Application.Current.Windows)
            {
                if (w is MainWindow mw)
                {
                    mw.UpdateUserUI();
                    mw.Show();
                    if (mw.WindowState == WindowState.Minimized)
                        mw.WindowState = WindowState.Normal;
                    mw.Activate();
                    Close();
                    return;
                }
            }
            var main = new MainWindow();
            main.Show();
            Close();
        }

        private void ShowError(string message)
        {
            ErrorText.Foreground = (Brush)Application.Current.FindResource("DangerBrush");
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
        }

        private void ShowInfo(string message)
        {
            ErrorText.Foreground = (Brush)Application.Current.FindResource("BrandAccentHoverBrush");
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}

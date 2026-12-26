using System;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace soundapp
{
    public partial class SignUpWindow : Window
    {
        private bool _isSyncing = false;
        private bool _isPasswordVisible = false;

        public SignUpWindow()
        {
            InitializeComponent();
            DatabaseManager.InitializeDatabase();

            Loaded += (_, _) => NameBox.Focus();
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    GoToMain();
                }
            };

            MouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource is DependencyObject depObj)
                {
                    var current = depObj;
                    while (current != null)
                    {
                        if (current is TextBox || current is PasswordBox || current is Button)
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

        private async void SignUpBtn_Click(object sender, RoutedEventArgs e)
        {
            string name = NameBox.Text.Trim();
            string email = EmailBox.Text.Trim();
            string password = _isPasswordVisible ? VisiblePasswordBox.Text : PasswordBox.Password;
            string university = UniversityBox.Text.Trim();
            string studentId = StudentIdBox.Text.Trim();

            if (string.IsNullOrWhiteSpace(name))
            {
                ShowError("Vui lòng nhập tên hiển thị của bạn.");
                NameBox.Focus();
                return;
            }

            if (string.Equals(name, "admin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "administrator", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "manager", StringComparison.OrdinalIgnoreCase))
            {
                ShowError("Tên hiển thị này thuộc nhóm quản trị/quản lý hệ thống. Vui lòng chọn tên khác.");
                NameBox.Focus();
                return;
            }

            if (DatabaseManager.UserExistsByDisplayName(name))
            {
                ShowError("Tên hiển thị này đã có người sử dụng. Vui lòng chọn tên khác.");
                NameBox.Focus();
                return;
            }

            if (string.IsNullOrWhiteSpace(email) || !email.Contains("@") || !email.Contains("."))
            {
                ShowError("Vui lòng nhập địa chỉ email hợp lệ.");
                EmailBox.Focus();
                return;
            }

            if (DatabaseManager.UserExistsByEmail(email))
            {
                ShowError("Địa chỉ email này đã được đăng ký. Hãy chuyển sang Đăng nhập.");
                return;
            }

            if (password.Length < 6)
            {
                ShowError("Mật khẩu phải có ít nhất 6 ký tự.");
                if (_isPasswordVisible) VisiblePasswordBox.Focus(); else PasswordBox.Focus();
                return;
            }

            if (string.IsNullOrWhiteSpace(university))
            {
                ShowError("Vui lòng nhập tên Trường Đại học.");
                UniversityBox.Focus();
                return;
            }

            if (string.IsNullOrWhiteSpace(studentId))
            {
                ShowError("Vui lòng nhập Mã sinh viên.");
                StudentIdBox.Focus();
                return;
            }

            if (!EmailService.IsConfigured)
            {
                ShowError("Chưa thiết lập email hệ thống gửi OTP. Quản trị viên vui lòng đăng nhập tài khoản Admin và mở mục 'Quản trị' để cấu hình Gmail SMTP.");
                return;
            }

            string otpCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();

            ErrorText.Foreground = (Brush)Application.Current.FindResource("BrandAccentHoverBrush");
            ErrorText.Text = $"Đang gửi mã xác thực tới {email}...";
            ErrorText.Visibility = Visibility.Visible;
            SignUpBtn.IsEnabled = false;
            SignUpBtn.Content = "Đang gửi mã xác thực...";

            bool sent = await EmailService.SendOtpEmailAsync(email, otpCode);
            SignUpBtn.IsEnabled = true;
            SignUpBtn.Content = "Tạo tài khoản";
            ErrorText.Visibility = Visibility.Collapsed;

            if (!sent)
            {
                ShowError("Không gửi được email xác thực. Vui lòng kiểm tra lại kết nối mạng hoặc địa chỉ email.");
                return;
            }

            var otpDialog = new VerifyOtpWindow(email, otpCode, showCode: false) { Owner = this };
            if (otpDialog.ShowDialog() == true)
            {
                bool success = DatabaseManager.Register(email, password, name, university, studentId);
                if (!success)
                {
                    ShowError("Địa chỉ email này đã được đăng ký.");
                    return;
                }

                var user = DatabaseManager.Login(email, password);
                if (user != null)
                {
                    App.CurrentUser = user;
                    DatabaseManager.SaveRememberedUser(user.Id);
                }
                GoToMain();
            }
        }

        private void LoginLink_Click(object sender, RoutedEventArgs e)
        {
            var login = new LoginWindow();
            login.Show();
            Close();
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            GoToMain();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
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

        private void ShowError(string msg)
        {
            ErrorText.Foreground = (Brush)Application.Current.FindResource("DangerBrush");
            ErrorText.Text = msg;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}

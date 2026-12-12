using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace soundapp
{
    public partial class VerifyOtpWindow : Window
    {
        private readonly string _email;
        private string _expectedOtp;
        private int _cooldownSeconds = 60;
        private readonly DispatcherTimer _cooldownTimer;

        public VerifyOtpWindow(string email, string expectedOtp, bool showCode = false)
        {
            InitializeComponent();
            _email = email;
            _expectedOtp = expectedOtp;

            if (showCode)
                DescText.Text = $"Chế độ kiểm thử — Mã xác thực của bạn là:\n{expectedOtp}";
            else
                DescText.Text = $"Mã xác thực gồm 6 chữ số đã được gửi đến:\n{email}\nVui lòng kiểm tra hộp thư đến (hoặc mục Thư rác).";

            DataObject.AddPastingHandler(OtpBox, OtpBox_Pasting);

            _cooldownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _cooldownTimer.Tick += CooldownTimer_Tick;
            StartCooldown();

            Loaded += (_, _) => OtpBox.Focus();

            MouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource is DependencyObject dep)
                {
                    var cur = dep;
                    while (cur != null)
                    {
                        if (cur is TextBox || cur is Button) return;
                        cur = (cur is Visual || cur is System.Windows.Media.Media3D.Visual3D)
                            ? VisualTreeHelper.GetParent(cur)
                            : LogicalTreeHelper.GetParent(cur);
                    }
                }
                if (e.ButtonState == MouseButtonState.Pressed)
                    DragMove();
            };
        }

        private void StartCooldown()
        {
            _cooldownSeconds = 60;
            ResendBtn.IsEnabled = false;
            ResendBtn.Content = $"Gửi lại mã ({_cooldownSeconds}s)";
            _cooldownTimer.Start();
        }

        private void CooldownTimer_Tick(object? sender, EventArgs e)
        {
            _cooldownSeconds--;
            if (_cooldownSeconds <= 0)
            {
                _cooldownTimer.Stop();
                ResendBtn.IsEnabled = true;
                ResendBtn.Content = "Gửi lại mã";
            }
            else
            {
                ResendBtn.Content = $"Gửi lại mã ({_cooldownSeconds}s)";
            }
        }

        private void OtpBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !e.Text.All(char.IsDigit);
        }

        private void OtpBox_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (e.DataObject.GetDataPresent(typeof(string)))
            {
                string pasted = ((string)e.DataObject.GetData(typeof(string))).Trim();
                if (pasted.Length > 0 && pasted.Length <= 6 && pasted.All(char.IsDigit))
                {
                    OtpBox.Text = pasted;
                    OtpBox.CaretIndex = pasted.Length;
                }
            }
            e.CancelCommand();
        }

        private async void Resend_Click(object sender, RoutedEventArgs e)
        {
            ResendBtn.IsEnabled = false;
            ResendBtn.Content = "Đang gửi...";
            ErrorText.Visibility = Visibility.Collapsed;

            string nextOtp = new Random().Next(100000, 999999).ToString();
            bool sent = await EmailService.SendOtpEmailAsync(_email, nextOtp);
            if (sent)
            {
                _expectedOtp = nextOtp;
                OtpBox.Text = "";
                OtpBox.Focus();
                ErrorText.Foreground = (Brush)Application.Current.FindResource("SuccessBrush");
                ErrorText.Text = "Đã gửi mã xác thực mới vào hộp thư của bạn.";
                ErrorText.Visibility = Visibility.Visible;
                StartCooldown();
            }
            else
            {
                ErrorText.Foreground = (Brush)Application.Current.FindResource("DangerBrush");
                ErrorText.Text = "Không thể gửi lại mã lúc này. Vui lòng kiểm tra kết nối mạng.";
                ErrorText.Visibility = Visibility.Visible;
                ResendBtn.IsEnabled = true;
                ResendBtn.Content = "Gửi lại mã";
            }
        }

        private void Verify_Click(object sender, RoutedEventArgs e)
        {
            string code = OtpBox.Text.Trim();
            if (string.IsNullOrEmpty(code) || code.Length < 6)
            {
                ErrorText.Foreground = (Brush)Application.Current.FindResource("DangerBrush");
                ErrorText.Text = "Vui lòng nhập đủ 6 chữ số mã xác thực.";
                ErrorText.Visibility = Visibility.Visible;
                return;
            }

            if (code == _expectedOtp)
            {
                DialogResult = true;
                Close();
            }
            else
            {
                ErrorText.Foreground = (Brush)Application.Current.FindResource("DangerBrush");
                ErrorText.Text = "Mã xác thực không chính xác. Vui lòng kiểm tra và thử lại.";
                ErrorText.Visibility = Visibility.Visible;
                OtpBox.SelectAll();
                OtpBox.Focus();
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            _cooldownTimer.Stop();
        }
    }
}

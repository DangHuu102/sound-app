using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace soundapp
{
    public partial class AccountProfileWindow : Window
    {
        public bool ProfileUpdated { get; private set; }
        private bool _confirmingResetTaste = false;

        public AccountProfileWindow()
        {
            InitializeComponent();

            if (App.CurrentUser == null)
            {
                Loaded += (_, _) => Close();
                return;
            }

            LoadProfileData();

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

        private void LoadProfileData()
        {
            if (App.CurrentUser == null) return;

            // Làm mới thông tin mới nhất từ DB (phòng trường hợp Admin vừa cấp quyền mới)
            var fresh = DatabaseManager.GetUserById(App.CurrentUser.Id);
            if (fresh != null) App.CurrentUser = fresh;

            var user = App.CurrentUser;
            AvatarInitialText.Text = string.IsNullOrWhiteSpace(user.DisplayName)
                ? "U"
                : user.DisplayName.Trim().Substring(0, 1).ToUpperInvariant();
            ProfileDisplayNameText.Text = user.DisplayName;
            ProfileEmailText.Text = user.Email;
            ProfileCreatedText.Text = $"Tham gia từ {user.CreatedAt:dd/MM/yyyy} • ID #{user.Id}";

            RolePillText.Text = user.RoleDisplay;
            RoleDescText.Text = user.RoleDescription;

            if (user.IsAdmin)
            {
                RolePillBorder.Background = (Brush)Application.Current.FindResource("BrandAccentSubtleBrush");
                RolePillText.Foreground = (Brush)Application.Current.FindResource("BrandAccentHoverBrush");
            }
            else if (user.IsManager)
            {
                RolePillBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E10B981"));
                RolePillText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34D399"));
            }
            else
            {
                RolePillBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252D42"));
                RolePillText.Foreground = (Brush)Application.Current.FindResource("TextSecondaryBrush");
            }

            var stats = DatabaseManager.GetUserExtendedStats(user.Id);
            MyPlaylistsStatText.Text = stats.Playlists.ToString();
            MyFavoritesStatText.Text = stats.Favorites.ToString();
            MyHistoryStatText.Text = stats.HistoryCount.ToString();
            MyCompletedStatText.Text = $"{stats.CompletedPlays} / {stats.LocalFolders}";

            var taste = DatabaseManager.BuildUserTasteProfile(user.Id);
            TasteSummaryText.Text = taste.TopArtists.Count > 0
                ? $"Gu nghe nổi bật: {string.Join(", ", taste.TopArtists.Take(4))}"
                : "Gu nghe nổi bật: Hãy nghe và thả tim ♥ vài bài hát để AI ghi nhận gu của bạn.";

            DisplayNameBox.Text = user.DisplayName;
            UniversityBox.Text = user.University ?? "";
            StudentIdBox.Text = user.StudentId ?? "";

            // Tải biểu đồ Chân dung âm nhạc cá nhân (Taste DNA)
            var insights = DatabaseManager.GetUserListeningInsights(user.Id);
            InsightsPeakText.Text = insights.PeakSummary;
            TopArtistsInsightsList.ItemsSource = insights.TopArtists;
            TopArtistsEmptyText.Visibility = insights.TopArtists.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TopSongsInsightsList.ItemsSource = insights.TopSongs;
            TopSongsEmptyText.Visibility = insights.TopSongs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TimeSlotsInsightsList.ItemsSource = insights.TimeSlots;
        }

        private void SwitchTab_Click(object sender, RoutedEventArgs e)
        {
            string mode = ReferenceEquals(sender, TabPasswordBtn)
                ? "password"
                : (ReferenceEquals(sender, TabInsightsBtn) ? "insights" : "info");
            SelectProfileTab(mode);
        }

        public void SelectProfileTab(string mode)
        {
            TabInfoBtn.Tag = mode == "info" ? "active" : null;
            TabInsightsBtn.Tag = mode == "insights" ? "active" : null;
            TabPasswordBtn.Tag = mode == "password" ? "active" : null;

            InfoTabPanel.Visibility = mode == "info" ? Visibility.Visible : Visibility.Collapsed;
            InsightsTabPanel.Visibility = mode == "insights" ? Visibility.Visible : Visibility.Collapsed;
            PasswordTabPanel.Visibility = mode == "password" ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SaveProfile_Click(object sender, RoutedEventArgs e)
        {
            if (App.CurrentUser == null) return;
            var res = DatabaseManager.UpdateOwnProfile(
                App.CurrentUser.Id,
                DisplayNameBox.Text,
                UniversityBox.Text,
                StudentIdBox.Text);

            ProfileFeedbackText.Text = res.Message;
            ProfileFeedbackText.Foreground = (Brush)Application.Current.FindResource(res.Ok ? "SuccessBrush" : "DangerBrush");
            ProfileFeedbackText.Visibility = Visibility.Visible;

            if (res.Ok)
            {
                ProfileUpdated = true;
                LoadProfileData();
            }
        }

        private void SavePassword_Click(object sender, RoutedEventArgs e)
        {
            if (App.CurrentUser == null) return;
            string currentPwd = CurrentPwdBox.Password;
            string newPwd = NewPwdBox.Password;
            string confirmPwd = ConfirmPwdBox.Password;

            if (newPwd != confirmPwd)
            {
                PwdFeedbackText.Text = "Mật khẩu nhập lại không khớp.";
                PwdFeedbackText.Foreground = (Brush)Application.Current.FindResource("DangerBrush");
                PwdFeedbackText.Visibility = Visibility.Visible;
                return;
            }

            var res = DatabaseManager.ChangeOwnPassword(App.CurrentUser.Id, currentPwd, newPwd);
            PwdFeedbackText.Text = res.Message;
            PwdFeedbackText.Foreground = (Brush)Application.Current.FindResource(res.Ok ? "SuccessBrush" : "DangerBrush");
            PwdFeedbackText.Visibility = Visibility.Visible;

            if (res.Ok)
            {
                CurrentPwdBox.Password = "";
                NewPwdBox.Password = "";
                ConfirmPwdBox.Password = "";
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

        private void ResetTaste_Click(object sender, RoutedEventArgs e)
        {
            if (App.CurrentUser == null) return;
            if (!_confirmingResetTaste)
            {
                _confirmingResetTaste = true;
                ResetTasteBtn.Content = "Xác nhận đặt lại?";
                ProfileFeedbackText.Text = "Bấm 'Xác nhận đặt lại?' lần nữa để xóa dữ liệu học gu AI cá nhân.";
                ProfileFeedbackText.Foreground = (Brush)Application.Current.FindResource("WarningBrush");
                ProfileFeedbackText.Visibility = Visibility.Visible;
                return;
            }

            _confirmingResetTaste = false;
            ResetTasteBtn.Content = "Đặt lại gu AI";
            if (DatabaseManager.ResetOwnTasteProfile(App.CurrentUser.Id))
            {
                LoadProfileData();
                ProfileFeedbackText.Text = "Đã đặt lại hồ sơ tín hiệu gu nhạc AI — Sound Studio sẽ học lại từ đầu!";
                ProfileFeedbackText.Foreground = (Brush)Application.Current.FindResource("SuccessBrush");
                ProfileFeedbackText.Visibility = Visibility.Visible;
                ProfileUpdated = true;
            }
        }

        private void ExportLibraryBackup_Click(object sender, RoutedEventArgs e)
        {
            if (App.CurrentUser == null) return;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Sao lưu toàn bộ thư viện Sound Studio",
                Filter = "Bản sao lưu Sound Studio (*.json)|*.json",
                FileName = $"SoundStudio_Backup_{App.CurrentUser.DisplayName}_{DateTime.Now:yyyyMMdd}.json"
            };
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    var (pl, fav, eq) = LibraryBackupService.ExportUserLibraryToFile(dlg.FileName);
                    InsightsFeedbackText.Text = $"Đã sao lưu thành công {pl} playlist, {fav} bài yêu thích và {eq} cấu hình EQ cá nhân!";
                    InsightsFeedbackText.Foreground = (Brush)Application.Current.FindResource("SuccessBrush");
                    InsightsFeedbackText.Visibility = Visibility.Visible;
                }
                catch (Exception ex)
                {
                    InsightsFeedbackText.Text = $"Lỗi sao lưu: {ex.Message}";
                    InsightsFeedbackText.Foreground = (Brush)Application.Current.FindResource("DangerBrush");
                    InsightsFeedbackText.Visibility = Visibility.Visible;
                }
            }
        }

        private void ImportLibraryBackup_Click(object sender, RoutedEventArgs e)
        {
            if (App.CurrentUser == null) return;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Khôi phục thư viện Sound Studio (.json)",
                Filter = "Bản sao lưu Sound Studio (*.json)|*.json|Tất cả tệp (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    var (pl, tracks, fav, eq) = LibraryBackupService.ImportUserLibraryFromFile(dlg.FileName);
                    ProfileUpdated = true;
                    LoadProfileData();
                    InsightsFeedbackText.Text = $"Đã khôi phục: +{pl} playlist, +{tracks} bài hát, +{fav} yêu thích, +{eq} cấu hình EQ!";
                    InsightsFeedbackText.Foreground = (Brush)Application.Current.FindResource("SuccessBrush");
                    InsightsFeedbackText.Visibility = Visibility.Visible;
                }
                catch (Exception ex)
                {
                    InsightsFeedbackText.Text = $"Lỗi khôi phục bản sao lưu: {ex.Message}";
                    InsightsFeedbackText.Foreground = (Brush)Application.Current.FindResource("DangerBrush");
                    InsightsFeedbackText.Visibility = Visibility.Visible;
                }
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace soundapp
{
    public partial class CreatePlaylistDialog : Window
    {
        private readonly string? _originalName;
        private bool _skipPlaylistDuplicateCheck = false;
        public string PlaylistName { get; private set; } = "";

        public void ConfigureAsPrompt(string title, string subtitle, string fieldLabel, string placeholder, string confirmText, string? defaultText = null)
        {
            _skipPlaylistDuplicateCheck = true;
            Title = title;
            DialogTitleText.Text = title;
            DialogSubtitleText.Text = subtitle;
            FieldLabelText.Text = fieldLabel;
            NameBox.Tag = placeholder;
            ConfirmBtn.Content = confirmText;
            if (!string.IsNullOrWhiteSpace(defaultText))
                NameBox.Text = defaultText;
        }

        public CreatePlaylistDialog(string? existingName = null)
        {
            InitializeComponent();
            _originalName = existingName?.Trim();

            if (!string.IsNullOrWhiteSpace(_originalName))
            {
                Title = "Đổi tên danh sách phát";
                DialogTitleText.Text = "Đổi tên danh sách phát";
                DialogSubtitleText.Text = "Cập nhật tên gọi mới cho bộ sưu tập của bạn";
                ConfirmBtn.Content = "Lưu tên mới";
                NameBox.Text = _originalName;
            }

            Loaded += (_, _) =>
            {
                NameBox.Focus();
                if (!string.IsNullOrEmpty(NameBox.Text))
                    NameBox.SelectAll();
            };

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

        private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (ErrorText.Visibility == Visibility.Visible)
                ErrorText.Visibility = Visibility.Collapsed;
        }

        private void Create_Click(object sender, RoutedEventArgs e)
        {
            string trimmed = NameBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                ErrorText.Text = "Vui lòng nhập tên cho danh sách phát.";
                ErrorText.Visibility = Visibility.Visible;
                NameBox.Focus();
                return;
            }

            bool isSameAsOriginal = !string.IsNullOrWhiteSpace(_originalName) &&
                                    string.Equals(trimmed, _originalName, StringComparison.OrdinalIgnoreCase);

            if (!_skipPlaylistDuplicateCheck && !isSameAsOriginal && DatabaseManager.PlaylistExists(trimmed))
            {
                ErrorText.Text = $"Playlist '{trimmed}' đã tồn tại. Hãy chọn một tên khác.";
                ErrorText.Visibility = Visibility.Visible;
                NameBox.SelectAll();
                NameBox.Focus();
                return;
            }

            PlaylistName = trimmed;
            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}

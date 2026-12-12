using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace soundapp
{
    public partial class CreatePlaylistDialog : Window
    {
        public string PlaylistName { get; private set; } = "";

        public CreatePlaylistDialog()
        {
            InitializeComponent();
            Loaded += (_, _) => NameBox.Focus();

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

            if (DatabaseManager.PlaylistExists(trimmed))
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

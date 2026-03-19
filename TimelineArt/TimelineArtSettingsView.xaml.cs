using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TimelineArt.Setting; // Settingsへアクセスするため追加

namespace TimelineArt.View
{
    public partial class TimelineArtSettingsView : System.Windows.Controls.UserControl
    {
        public TimelineArtSettingsView()
        {
            InitializeComponent();
        }

        private void SelectImage_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "画像ファイル|*.png;*.jpg;*.jpeg;*.bmp;*.gif|すべてのファイル (*.*)|*.*" };
            if (dialog.ShowDialog() == true)
            {
                // 設定ファイルに選択したパスを反映
                TimelineArtSettings.Default.ImagePath = dialog.FileName;
            }
        }
    }
}
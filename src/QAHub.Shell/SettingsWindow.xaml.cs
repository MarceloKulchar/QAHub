using System.Windows;

namespace QAHub.Shell;

public partial class SettingsWindow : Window
{
    private readonly AppConfig _config;

    public SettingsWindow(AppConfig config)
    {
        InitializeComponent();
        _config = config;
        FullScreenHotkeyBox.Text = config.HotkeyFullScreen;
        RegionHotkeyBox.Text = config.HotkeyRegion;
        AnnotateAfterCaptureCheck.IsChecked = config.AnnotateAfterCapture;
        DarkModeCheck.IsChecked = config.DarkMode;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        string full = FullScreenHotkeyBox.Text.Trim();
        string region = RegionHotkeyBox.Text.Trim();

        if (!GlobalHotkeyManager.IsValidDefinition(full))
        {
            MessageBox.Show(this, "El atajo de pantalla completa no es válido.",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!GlobalHotkeyManager.IsValidDefinition(region))
        {
            MessageBox.Show(this, "El atajo de región no es válido.",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.Equals(full, region, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Los dos atajos no pueden ser iguales.",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _config.HotkeyFullScreen = full;
        _config.HotkeyRegion = region;
        _config.AnnotateAfterCapture = AnnotateAfterCaptureCheck.IsChecked == true;
        _config.DarkMode = DarkModeCheck.IsChecked == true;
        _config.Save();
        ThemeManager.Apply(_config.DarkMode); // aplica el tema en vivo (DynamicResource)
        DialogResult = true;
    }
}


using System.Windows;
using System.Windows.Controls;
using Selah.Services;

namespace Selah.Views;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
        SelectionStatusText.Text = GetSelectionMessage(ThemeManager.CurrentThemeId);
    }

    private void ThemeOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string themeId })
            return;

        ThemeManager.SetTheme(Application.Current, themeId);
        SelectionStatusText.Text = GetSelectionMessage(themeId);
    }

    private static string GetSelectionMessage(string themeId) =>
        themeId == "dynamic"
            ? "Selected: Dynamic · palette follows the current album artwork · Inter"
            : $"Selected: {ThemeCatalog.Find(themeId)?.Name} · palette and typography are applied.";
}

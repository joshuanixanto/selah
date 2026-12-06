using System.Windows;
using System.Windows.Controls;
using Selah.Services;

namespace Selah.Views;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
    }

    private void ThemeOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string themeId })
            return;

        ThemeManager.SetTheme(Application.Current, themeId);
    }
}

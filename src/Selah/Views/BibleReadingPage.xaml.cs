using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Selah.Services;

namespace Selah.Views;

public partial class BibleReadingPage : UserControl
{
    private readonly DailyVerseService _dailyVerseService = new();
    private bool _isLoading;
    private bool _hasLoaded;
    private string _selectedTranslation = "tb";

    public BibleReadingPage()
    {
        InitializeComponent();
        VerseDateText.Text = DateTime.Today.ToString("dddd, dd MMMM", CultureInfo.InvariantCulture).ToUpperInvariant();
        Loaded += BibleReadingPage_Loaded;
    }

    private async void BibleReadingPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (_hasLoaded)
            return;

        _hasLoaded = true;
        await LoadDailyVerseAsync();
    }

    private async void TranslationSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || TranslationSelector.SelectedItem is not ComboBoxItem item ||
            item.Tag is not string translation)
            return;

        if (_selectedTranslation == translation)
            return;

        _selectedTranslation = translation;
        await LoadDailyVerseAsync();
    }

    private async void RetryButton_Click(object sender, RoutedEventArgs e)
    {
        await LoadDailyVerseAsync(forceRefresh: true);
    }

    private async Task LoadDailyVerseAsync(bool forceRefresh = false)
    {
        if (_isLoading)
            return;

        _isLoading = true;
        RetryButton.IsEnabled = false;
        VerseStatusText.Text = "Loading today's verse…";

        try
        {
            var verse = await _dailyVerseService.GetDailyVerseAsync(
                DateOnly.FromDateTime(DateTime.Today),
                _selectedTranslation,
                forceRefresh);

            VerseText.Text = verse.Text;
            VerseReferenceText.Text = verse.Reference;
            VerseTranslationText.Text = verse.Translation == "niv"
                ? "  ·  NEW INTERNATIONAL VERSION"
                : "  ·  TERJEMAHAN BARU";
            VerseDateText.Text = verse.Date.ToDateTime(TimeOnly.MinValue)
                .ToString("dddd, dd MMMM", CultureInfo.InvariantCulture)
                .ToUpperInvariant();
            VerseStatusText.Text = "A moment in Scripture";
        }
        catch
        {
            VerseText.Text = "The daily verse could not be loaded. Check your connection and try again.";
            VerseReferenceText.Text = "UNAVAILABLE";
            VerseTranslationText.Text = string.Empty;
            VerseStatusText.Text = "Unable to reach the Bible service";
        }
        finally
        {
            RetryButton.IsEnabled = true;
            _isLoading = false;
        }
    }
}

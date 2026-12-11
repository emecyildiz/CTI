using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using CtiCore;

namespace CtiDesktop;

internal sealed partial class ReaderWindow
{
    private readonly Button lightModeButton = new() { Content = "Aydınlık" };
    private readonly Button darkModeButton = new() { Content = "Karanlık" };
    private readonly TextBox subtitleInput = new() { MaxLength = AppearanceSettings.MaxLabelLength };
    private readonly CheckBox showSubtitle = new() { Content = "Alt yazıyı göster" };
    private readonly Button saveSubtitle = new() { Content = "Kaydet" };
    private readonly Button resetSubtitle = new() { Content = "Varsayılana dön" };
    private Control[] settingsContent = [];

    private void ShowSettings()
    {
        status.Text = "Bu cihazdaki CTI tercihlerini düzenle.";
        var appearance = store.ReadAppearance();
        subtitleInput.Text = appearance.Label;
        showSubtitle.IsChecked = appearance.Visible;
        AutomationProperties.SetName(subtitleInput, "CTI alt yazısı");

        // Create handlers once; the controls are reused when leaving and returning.
        if (settingsContent.Length == 0)
        {
            var themes = ActionRow(lightModeButton, darkModeButton);
            lightModeButton.Click += (_, _) => SetTheme(false);
            darkModeButton.Click += (_, _) => SetTheme(true);
            var actions = ActionRow(saveSubtitle, resetSubtitle);
            saveSubtitle.Click += (_, _) => SaveSubtitle();
            resetSubtitle.Click += (_, _) => SaveSubtitle(useDefault: true);
            var subtitleCard = Card(Label("CTI alt yazısı", 17, bold: true),
                Label("Sol menüde CTI’nin altında görünen yazıyı değiştir veya gizle."),
                showSubtitle, subtitleInput, actions);
            settingsContent = [
                Card(Label("Tema", 17, bold: true), Label("Aydınlık veya karanlık görünümü seç."), themes),
                subtitleCard, GeminiCard(), ResetDataCard()
            ];
            if (OperatingSystem.IsWindows() && WindowsScheduledRefresh.IsInstalledApp())
                settingsContent = [..settingsContent, CreateWindowsStartupCard()];
        }
        UpdateGeminiControls();
        if (OperatingSystem.IsWindows() && WindowsScheduledRefresh.IsInstalledApp()) UpdateWindowsStartup();
        foreach (var card in settingsContent) stories.Children.Add(card);
    }

    private static StackPanel ActionRow(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
        foreach (var button in buttons) row.Children.Add(button);
        return row;
    }

    private void UpdateSidebarLabel(AppearanceSettings value)
    {
        sidebarLabel.Text = value.Label;
        sidebarLabel.IsVisible = value.Visible;
    }

    private void SaveSubtitle(bool useDefault = false)
    {
        var value = AppearanceSettings.Default;
        if (!useDefault)
        {
            if (!AppearanceSettings.TryNormalize(subtitleInput.Text ?? "", out var label))
            {
                status.Text = "Alt yazı 1–48 karakter olmalı. Gizlemek için kutunun işaretini kaldır.";
                return;
            }
            value = new(showSubtitle.IsChecked == true, label);
        }
        try { store.SaveAppearance(value); }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            status.Text = "Alt yazı kaydedilemedi. Biraz bekleyip tekrar dene.";
            return;
        }
        UpdateSidebarLabel(value);
        subtitleInput.Text = value.Label;
        showSubtitle.IsChecked = value.Visible;
        status.Text = useDefault ? "Varsayılan alt yazı geri yüklendi." : "Alt yazı kaydedildi.";
    }

    private bool CheckSettingsFixture()
    {
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Click(settingsButton);
        if (heading.Text != "Ayarlar" || options.IsVisible || stories.Children.Count != 4
            || subtitleInput.Text != "Test label" || showSubtitle.IsChecked != true) return false;
        subtitleInput.Text = " ";
        Click(saveSubtitle);
        if (store.ReadAppearance() != new AppearanceSettings(true, "Test label")) return false;
        subtitleInput.Text = "Atölye";
        showSubtitle.IsChecked = false;
        Click(saveSubtitle);
        if (sidebarLabel.IsVisible || store.ReadAppearance() != new AppearanceSettings(false, "Atölye")) return false;
        Click(darkModeButton);
        if (!store.ReadDesktopDarkMode() || themeGlyph.Data != Sun) return false;
        Click(lightModeButton);
        Click(newsButton);
        if (!options.IsVisible || heading.Text != "Haber arşivi" || stories.Children.Count != 12) return false;
        Click(settingsButton);
        if (subtitleInput.Text != "Atölye" || showSubtitle.IsChecked != false) return false;
        Click(resetSubtitle);
        return sidebarLabel.IsVisible && sidebarLabel.Text == "Emecworks";
    }
}

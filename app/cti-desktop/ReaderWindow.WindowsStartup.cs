using System.Runtime.Versioning;
using Avalonia.Controls;

namespace CtiDesktop;

internal sealed partial class ReaderWindow
{
    private readonly TextBlock windowsStartupStatus = Label("");
    private readonly CheckBox windowsStartupEnabled = new() { Content = "Oturum açınca arka planda başlat" };

    [SupportedOSPlatform("windows")]
    private Border CreateWindowsStartupCard()
    {
        windowsStartupEnabled.Click += (_, _) =>
        {
            try
            {
                WindowsScheduledRefresh.ForInstalledApp().SetPreference(windowsStartupEnabled.IsChecked == true);
                UpdateWindowsStartup();
            }
            catch (Exception ex) when (WindowsScheduledRefresh.IsExpectedFailure(ex))
            {
                UpdateWindowsStartup();
                windowsStartupStatus.Text += " Windows tercihi değiştiremedi.";
            }
        };
        return Card(Label("Windows başlangıcı", 17, bold: true),
            Label("Pencere kapalıyken yalnız günlük otomatik kontrolü açık olan kaynaklara bakar. Pilde başlamaz ve bilgisayarı uyandırmaz."),
            windowsStartupEnabled, windowsStartupStatus);
    }

    [SupportedOSPlatform("windows")]
    private void UpdateWindowsStartup()
    {
        try
        {
            bool enabled = WindowsScheduledRefresh.ForInstalledApp().IsEnabled();
            windowsStartupEnabled.IsChecked = enabled;
            windowsStartupEnabled.IsEnabled = true;
            windowsStartupStatus.Text = enabled ? "Arka plan görevi açık." : "Arka plan görevi kapalı.";
        }
        catch (Exception ex) when (WindowsScheduledRefresh.IsExpectedFailure(ex))
        {
            windowsStartupEnabled.IsChecked = null;
            windowsStartupEnabled.IsEnabled = false;
            windowsStartupStatus.Text = "Windows Görev Zamanlayıcı durumu okunamadı.";
        }
    }
}

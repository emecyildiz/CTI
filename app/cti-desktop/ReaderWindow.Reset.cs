using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using CtiCore;

namespace CtiDesktop;

internal sealed partial class ReaderWindow
{
    private Border ResetDataCard()
    {
        var button = new Button { Content = "Yerel verileri sıfırla…" };
        button.Click += async (_, _) => await OpenResetDialog();
        return Card(Label("Yerel verileri sıfırla", 17, bold: true),
            Label("Bu cihazdaki CTI haberlerini, özetlerini ve ayarlarını siler. İşlem geri alınamaz."), button);
    }

    private async Task OpenResetDialog()
    {
        if (refreshing.Count != 0 || summaryRequest is not null)
        {
            status.Text = "Haber veya özet alma işleminin bitmesini bekle. Veri silinmedi.";
            return;
        }
        var confirmation = await new ResetDataDialog().ShowDialog<string?>(this);
        if (confirmation is not null) ApplyLocalReset(confirmation);
    }

    private bool ApplyLocalReset(string confirmation)
    {
        if (!string.Equals(confirmation, ResetDataDialog.Confirmation, StringComparison.Ordinal)) return false;
        if (refreshing.Count != 0 || summaryRequest is not null)
        {
            status.Text = "Haber veya özet alma işleminin bitmesini bekle. Veri silinmedi.";
            return false;
        }
        var result = summaries.ResetLocalData();
        if (result != "done")
        {
            status.Text = result == "busy" ? "Bir özet hazırlanıyor. Bitince yeniden dene; veri silinmedi."
                : "Yerel arşiv sıfırlanamadı; veri silinmedi.";
            return false;
        }

        apiKeyInput.Text = "";
        sourceNotices.Clear();
        UpdateSidebarLabel(AppearanceSettings.Default);
        ApplyTheme(useDark: false);
        updating = true;
        search.Text = "";
        groups.SelectedItem = roots[0];
        ChangeGroup(preferred: NewsCategory.Security);
        status.Text = "Yerel veriler silindi ve varsayılan ayarlar geri yüklendi.";
        return true;
    }

    internal async Task<bool> CheckResetFixture()
    {
        ShowSection(Section.Settings);
        var source = FeedSource.BleepingComputer;
        var revision = store.ReadSource(source).Revision;
        store.SaveAppearance(new(false, "Test caption"));
        SetTheme(true);
        ConfigureGeminiForTest();
        var before = store.ReadNews(new(null, "", 1));
        if (before.Articles.Count != 12 || !summaries.Enabled || !store.ReadDesktopDarkMode()
            || ApplyLocalReset("yanlış") || store.ReadNews(new(null, "", 1)).TotalPages != before.TotalPages)
            return false;

        var cancelled = new ResetDataDialog();
        var cancelTask = cancelled.ShowDialog<string?>(this);
        cancelled.TestType("SIFIRL");
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (cancelled.TestCanConfirm) { cancelled.Close(); return false; }
        cancelled.TestCancel();
        if (await cancelTask is not null || !summaries.Enabled || !store.ReadDesktopDarkMode()
            || store.ReadNews(new(null, "", 1)).Articles.Count != before.Articles.Count) return false;

        var dialog = new ResetDataDialog();
        var confirmTask = dialog.ShowDialog<string?>(this);
        dialog.TestType(ResetDataDialog.Confirmation);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (!dialog.TestCanConfirm) { dialog.Close(); return false; }
        dialog.TestConfirm();
        var approval = await confirmTask;
        if (approval is null || !ApplyLocalReset(approval)) return false;
        return store.ReadNews(new(null, "", 1)).Articles.Count == 0
            && !summaries.Enabled && !store.ReadDesktopDarkMode() && ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light
            && store.ReadAppearance() == AppearanceSettings.Default && sidebarLabel.IsVisible
            && CategoriesAndSourcesAreDefault()
            && store.RecordCollection(source, revision, false, collectionClock.GetUtcNow(), []) is null;

        void ConfigureGeminiForTest()
        {
            apiKeyInput.Text = DesktopFixture.FakeKey;
            ConfigureGemini("connect");
        }

        bool CategoriesAndSourcesAreDefault() =>
            string.IsNullOrEmpty(search.Text) && Category == NewsCategory.Security && page == 1
            && FeedSource.Catalog.All(item => store.ReadSource(item) is { Automatic: false, LastAttempt: null } state
                && state.Enabled == item.EnabledByDefault);
    }
}

internal sealed class ResetDataDialog : Window
{
    internal const string Confirmation = "SIFIRLA";
    private readonly TextBox input = new() { PlaceholderText = Confirmation, MaxLength = Confirmation.Length };
    private readonly Button confirm = new() { Content = "Yerel verileri sil", IsEnabled = false };
    private readonly Button cancel = new() { Content = "Vazgeç", IsCancel = true };

    public ResetDataDialog()
    {
        Title = "CTI — Yerel verileri sıfırla";
        Icon = DesktopApp.LoadIcon();
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetName(input, "Onay için SIFIRLA yaz");
        input.TextChanged += (_, _) => confirm.IsEnabled = IsConfirmed();
        confirm.Click += (_, _) => { if (IsConfirmed()) Close(input.Text); };
        cancel.Click += (_, _) => Close(null);
        Content = new StackPanel
        {
            Margin = new Thickness(24), Spacing = 12,
            Children =
            {
                Text("Bu cihazdaki CTI verileri silinsin mi?", bold: true),
                Text("Haber arşivi, Türkçe özetler, kaynak tercihleri ve görünüm ayarları silinir. Gemini bu oturum için kapanır; otomatik haber toplama kapatılır."),
                Text("Aynı arşivi kullanan tarayıcı önizlemesi de etkilenir. Eski Self-Hosted kurulumları, sunucu ve yedekler değişmez."),
                Text("Bu işlem geri alınamaz."),
                Text("Onaylamak için SIFIRLA yaz."), input,
                new StackPanel { Spacing = 8, Orientation = Orientation.Horizontal, Children = { cancel, confirm } }
            }
        };
    }

    private bool IsConfirmed() => string.Equals(input.Text, Confirmation, StringComparison.Ordinal);
    private static TextBlock Text(string text, bool bold = false) => new()
    {
        Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        FontSize = bold ? 17 : 14, FontWeight = bold ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal
    };

    internal bool TestCanConfirm => confirm.IsEnabled;
    internal void TestType(string value) => input.Text = value;
    internal void TestCancel() => cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    internal void TestConfirm() => confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}

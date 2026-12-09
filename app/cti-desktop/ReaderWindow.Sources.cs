using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using CtiCore;

namespace CtiDesktop;

internal sealed partial class ReaderWindow
{
    private readonly CollectionCoordinator collection;
    private readonly CancellationTokenSource collectionLifetime = new();
    private readonly HashSet<string> refreshing = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> sourceNotices = new(StringComparer.Ordinal);

    private void RenderSources()
    {
        status.Text = "Yayıncıyı aç, ardından Haberleri getir’e bas. Kapatmak kayıtlı haberleri silmez.";
        foreach (var source in currentSources)
        {
            var state = store.ReadSource(source);
            var busy = refreshing.Contains(source.Id);
            var change = new Button { Content = state.Enabled ? "Kaynağı kapat" : "Kaynağı aç" };
            var fetch = new Button { Content = busy ? "Getiriliyor…" : "Haberleri getir", IsEnabled = state.Enabled && !busy };
            var automatic = new CheckBox
            {
                Content = "Günde bir kez otomatik kontrol", IsChecked = state.Automatic, IsEnabled = state.Enabled
            };
            AutomationProperties.SetName(change, $"{change.Content} — {source.Name}");
            AutomationProperties.SetName(fetch, $"Haberleri getir — {source.Name}");
            AutomationProperties.SetName(automatic, $"Günlük otomatik kontrol — {source.Name}");
            change.Click += (_, _) => ChangeSource(source);
            fetch.Click += async (_, _) => await RefreshSource(source);
            automatic.Click += (_, _) => ChangeAutomatic(source, automatic.IsChecked == true);
            var details = state.LastAttempt is { } time
                ? $"Son kontrol: {time.ToLocalTime():dd.MM.yyyy HH:mm} · " + (state.LastAttemptSucceeded == true
                    ? $"{state.LastAdded ?? 0} yeni haber" : "Haber alınamadı")
                : "Henüz kontrol edilmedi.";
            var descendants = new List<Control>
            {
                Label(source.Name, 17, bold: true),
                Label((state.Enabled ? "Açık" : "Kapalı") + " · " + details, 13),
                ActionRow(change, fetch),
                automatic
            };
            if (!busy && sourceNotices.TryGetValue(source.Id, out var notice)) descendants.Add(Label(notice, 13));
            var card = Card(descendants.ToArray());
            // Stable names also let the acceptance test exercise the real controls.
            card.Tag = source.Id;
            stories.Children.Add(card);
        }
    }

    private void ChangeSource(FeedSource source)
    {
        try
        {
            var state = store.ReadSource(source);
            store.SetCollectionPolicy(source, enabled: !state.Enabled, automatic: false);
            sourceNotices[source.Id] = state.Enabled ? "Kaynak kapatıldı; eski haberler korunuyor."
                : "Kaynak açıldı. Haberleri elle getirebilirsin.";
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { sourceNotices[source.Id] = "Kaynak tercihi kaydedilemedi."; }
        Render(preserveScroll: true);
    }

    private void ChangeAutomatic(FeedSource source, bool enabled)
    {
        try
        {
            var state = store.ReadSource(source);
            if (!state.Enabled) { Render(preserveScroll: true); return; }
            store.SetCollectionPolicy(source, enabled: true, automatic: enabled);
            sourceNotices[source.Id] = enabled
                ? "Uygulama açıkken günde en fazla bir otomatik kontrol yapılır."
                : "Otomatik kontrol kapalı. Haberleri elle getirebilirsin.";
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { sourceNotices[source.Id] = "Otomatik kontrol tercihi kaydedilemedi."; }
        Render(preserveScroll: true);
    }

    private async Task RefreshSource(FeedSource source)
    {
        if (!refreshing.Add(source.Id)) return;
        var token = collectionLifetime.Token;
        Render(preserveScroll: true);
        try
        {
            var result = await collection.Refresh(source, automatic: false, token);
            sourceNotices[source.Id] = result switch
            {
                "disabled" => "Önce kaynağı aç.",
                "changed" => "Kaynak ayarı değiştiği için bu sonuç kaydedilmedi.",
                "busy" => "Bu kaynak zaten kontrol ediliyor.",
                "storage" => "Haberler yerel arşive kaydedilemedi.",
                "failed" => "Yayıncıdan haber alınamadı. Daha sonra tekrar dene.",
                "0" => "Kontrol tamamlandı; yeni haber yok.",
                _ when int.TryParse(result, NumberStyles.None, CultureInfo.InvariantCulture, out var count) => $"{count} yeni haber eklendi.",
                _ => "Haberler getirilemedi."
            };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            refreshing.Remove(source.Id);
            if (!token.IsCancellationRequested && section == Section.Sources && IsVisible) Render(preserveScroll: true);
        }
    }

    internal async Task<bool> CheckSourceFixture(DesktopFixture fixture)
    {
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static bool Fail(string step)
        {
            Console.Error.WriteLine($"Desktop RSS smoke: {step}");
            return false;
        }
        Button FindButton(FeedSource source, string label)
        {
            var card = stories.Children.OfType<Border>().Single(b => Equals(b.Tag, source.Id));
            return ((StackPanel)card.Child!).Children.OfType<StackPanel>().SelectMany(c => c.Children).OfType<Button>()
                .Single(button => Equals(button.Content, label));
        }

        var source = FeedSource.BleepingComputer;
        Click(sourceButton);
        if (heading.Text != "Kaynakları yönet" || FindButton(source, "Haberleri getir").IsEnabled || fixture.FeedRequestCount != 0)
            return Fail("disabled source UI");
        // A disabled source must stay offline even if a request reaches the collection handler.
        await RefreshSource(source);
        if (fixture.FeedRequestCount != 0) return Fail("disabled source contacted");
        Click(FindButton(source, "Kaynağı aç"));
        if (!store.ReadSource(source).Enabled || !FindButton(source, "Haberleri getir").IsEnabled || fixture.FeedRequestCount != 0)
            return Fail("enabling source");

        await RefreshSource(source);
        if (fixture.FeedRequestCount != 1 || store.ReadSource(source) is not { LastAdded: 1, LastAttemptSucceeded: true })
            return Fail("first collection");
        await RefreshSource(source);
        if (fixture.FeedRequestCount != 2 || store.ReadSource(source).LastAdded != 0) return Fail("deduplication");
        Click(FindButton(source, "Kaynağı kapat"));
        await RefreshSource(source);
        if (fixture.FeedRequestCount != 2 || store.ReadSource(source).Enabled || FindButton(source, "Haberleri getir").IsEnabled)
            return Fail("disabling source");
        Click(newsButton);
        search.Text = "Desktop RSS fixture";
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
        var collected = store.ReadNews(new(source, "Desktop RSS fixture", 1)).Articles;
        return (stories.Children.Count == 1 && collected.Count == 1 && collected[0].Title == "Desktop RSS fixture")
            || Fail("retained article search");
    }
}

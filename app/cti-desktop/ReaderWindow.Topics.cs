using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using CtiCore;

namespace CtiDesktop;

internal sealed partial class ReaderWindow
{
    internal async Task OfferInitialTopics()
    {
        try
        {
            if (!store.NeedsDesktopTopicSetup()) return;
            var selection = await new TopicSetupDialog().ShowDialog<InitialTopics?>(this);
            if (selection is null) return;
            if (!store.FinishDesktopTopicSetup(selection.Groups))
            {
                Render();
                status.Text = "Mevcut kaynak ayarlarına dokunulmadı.";
                return;
            }
            if (selection.Groups is { Count: > 0 } groupsToOpen)
            {
                updating = true;
                groups.SelectedItem = roots.First(r => r.Value == groupsToOpen[0]);
                ChangeGroup();
                ShowSection(Section.Sources);
                status.Text = "Konular hazır. İlk haberlerini almak için bir yayında Haberleri getir’e bas.";
            }
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            status.Text = "Konu tercihleri kaydedilemedi. Daha sonra Kaynakları yönet ekranından seçebilirsin.";
        }
    }

    internal async Task<bool> CheckTopicsFixture(DesktopFixture fixture)
    {
        var count = fixture.FeedRequestCount;
        var fresh = fixture.OpenTopicArchive("fresh", true);
        if (!fresh.NeedsDesktopTopicSetup()) return false;
        var dialog = new TopicSetupDialog();
        var response = dialog.ShowDialog<InitialTopics?>(this);
        if (dialog.CanContinue) { dialog.Close(); return false; }
        dialog.Select(NewsCategory.Space);
        dialog.Select(NewsCategory.Health);
        if (!dialog.CanContinue) { dialog.Close(); return false; }
        dialog.Accept();
        var selection = await response;
        if (selection?.Groups is not [NewsCategory.Health, NewsCategory.Space]
            || !fresh.FinishDesktopTopicSetup(selection.Groups) || fresh.NeedsDesktopTopicSetup()) return false;
        if (!FeedSource.Catalog.All(s => fresh.ReadSource(s) is { Automatic: false, LastAttempt: null } state
            && state.Enabled == selection.Groups.Contains(NewsCategories.Root(s.Category).Category))) return false;
        var reopened = fixture.OpenTopicArchive("fresh", true);
        if (reopened.NeedsDesktopTopicSetup() || reopened.FinishDesktopTopicSetup([NewsCategory.Education])
            || !FeedSource.Catalog.All(s => fresh.ReadSource(s) == reopened.ReadSource(s))) return false;

        var skip = fixture.OpenTopicArchive("skip", true);
        var skipDialog = new TopicSetupDialog();
        var skipResponse = skipDialog.ShowDialog<InitialTopics?>(this);
        skipDialog.Skip();
        if (await skipResponse is not { Groups: null } || !skip.FinishDesktopTopicSetup(null)
            || skip.NeedsDesktopTopicSetup() || !skip.ReadSource(FeedSource.Microsoft).Enabled) return false;

        var existing = fixture.OpenTopicArchive("existing", false);
        var publisher = FeedSource.BleepingComputer;
        existing.SetCollectionPolicy(publisher, true, true);
        var before = existing.ReadSource(publisher);
        var upgraded = fixture.OpenTopicArchive("existing", true);
        if (upgraded.NeedsDesktopTopicSetup() || upgraded.FinishDesktopTopicSetup([NewsCategory.Space])
            || upgraded.ReadSource(publisher) != before) return false;

        var edited = fixture.OpenTopicArchive("edited", true);
        if (!edited.NeedsDesktopTopicSetup()) return false;
        edited.SetCollectionPolicy(publisher, true, false);
        return !edited.FinishDesktopTopicSetup([NewsCategory.Space]) && edited.ReadSource(publisher).Enabled
            && fixture.FeedRequestCount == count;
    }
}

internal sealed record InitialTopics(IReadOnlyList<NewsCategory>? Groups);

internal sealed class TopicSetupDialog : Window
{
    private readonly Dictionary<NewsCategory, CheckBox> choices = [];
    private readonly Button apply = new() { Content = "Seçimi kaydet", IsEnabled = false };
    private readonly Button skip = new() { Content = "Şimdilik geç" };

    public TopicSetupDialog()
    {
        Title = "CTI — Başlangıç konuları";
        Icon = DesktopApp.LoadIcon();
        Width = 510;
        Height = 464;
        CanResize = true;
        MinWidth = 360;
        MinHeight = 330;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var list = new StackPanel { Spacing = 4 };
        foreach (var group in NewsCategories.All.Where(info => info.Parent is null))
        {
            var option = new CheckBox { Content = group.Label };
            choices.Add(group.Category, option);
            option.IsCheckedChanged += (_, _) => apply.IsEnabled = choices.Values.Any(item => item.IsChecked == true);
            list.Children.Add(option);
        }
        var header = new StackPanel { Spacing = 8 };
        header.Children.Add(Text("Hangi konularla başlamak istersin?", 21));
        header.Children.Add(Text("İstediğin konuları seç. Yalnız seçtiklerinin kaynakları açık başlayacak. Haberler sen isteyene kadar çekilmez."));
        header.Children.Add(Text("Daha sonra Kaynakları yönet ekranından seçimlerini değiştirebilirsin."));
        var scroller = new ScrollViewer { Content = list, Margin = new Thickness(0, 12) };
        var actions = new StackPanel { Spacing = 8, Orientation = Orientation.Horizontal, Children = { skip, apply } };
        Grid.SetRow(scroller, 1);
        Grid.SetRow(actions, 2);
        Content = new Grid { Margin = new Thickness(24), RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { header, scroller, actions } };
        apply.Click += (_, _) =>
        {
            var selected = choices.Where(item => item.Value.IsChecked == true).Select(item => item.Key).ToArray();
            if (selected.Length != 0) Close(new InitialTopics(selected));
        };
        skip.Click += (_, _) => Close(new InitialTopics(null));
    }

    private static TextBlock Text(string label, double size = 14) =>
        new() { Text = label, FontSize = size, TextWrapping = Avalonia.Media.TextWrapping.Wrap };

    internal bool CanContinue => apply.IsEnabled;
    internal void Select(NewsCategory group) => choices[group].IsChecked = true;
    internal void Accept() => apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    internal void Skip() => skip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}

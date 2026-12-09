using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CtiCore;

namespace CtiDesktop;

internal sealed class ReaderWindow : Window
{
    private readonly ArticleStore store;
    private readonly ComboBox groups = new();
    private readonly ComboBox topics = new();
    private readonly ComboBox sources = new();
    private readonly TextBox search = new() { PlaceholderText = "Haber başlığında ara", MaxLength = NewsQuery.MaxTitleLength };
    private readonly StackPanel stories = new() { Spacing = 10 };
    private readonly ScrollViewer scroll;
    private readonly TextBlock status = new();
    private readonly StackPanel paging = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly Button newsButton = new() { Content = "Haberler" };
    private readonly Button sourceButton = new() { Content = "Kaynak durumları" };
    private readonly CategoryInfo[] roots = NewsCategories.All.Where(info => info.Parent is null).ToArray();
    private CategoryInfo[] currentTopics = [];
    private FeedSource[] currentSources = [];
    private int page = 1;
    private bool updating;
    private bool sourceView;

    public ReaderWindow(ArticleStore store)
    {
        this.store = store;
        Title = "CTI — Masaüstü Önizleme";
        Width = 1050;
        Height = 740;
        MinWidth = 620;
        MinHeight = 430;
        Background = Tone("#F4F1EA");
        Foreground = Tone("#252D29");

        var appearance = store.ReadAppearance();
        var sidebar = new StackPanel { Spacing = 10, Margin = new Thickness(16, 24) };
        sidebar.Children.Add(Label("CTI", 29, bold: true));
        if (appearance.Visible) sidebar.Children.Add(Label(appearance.Label));
        sidebar.Children.Add(newsButton);
        sidebar.Children.Add(sourceButton);
        sidebar.Children.Add(Label("Masaüstü önizleme", 12));
        newsButton.Click += (_, _) => ShowSources(false);
        sourceButton.Click += (_, _) => ShowSources(true);

        var options = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        options.Children.Add(Field("Ana bölüm", groups));
        options.Children.Add(Field("Alt konu", topics));
        options.Children.Add(Field("Yayıncı", sources));
        options.Children.Add(Field("Başlık", search));
        groups.ItemsSource = roots.Select(info => info.Label).ToArray();
        groups.SelectionChanged += (_, _) => { if (!updating) ChangeGroup(); };
        topics.SelectionChanged += (_, _) => { if (!updating) ChangeTopic(); };
        sources.SelectionChanged += (_, _) => { if (!updating) RestartPage(); };
        search.TextChanged += (_, _) => { if (!updating) RestartPage(); };

        scroll = new ScrollViewer { Content = stories };
        var header = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 0, 14) };
        header.Children.Add(Label("Haber arşivi", 24, bold: true));
        header.Children.Add(options);
        header.Children.Add(status);
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(22) };
        content.Children.Add(header);
        content.Children.Add(scroll);
        Grid.SetRow(scroll, 1);
        content.Children.Add(paging);
        Grid.SetRow(paging, 2);
        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("165,*") };
        layout.Children.Add(new Border { Background = Tone("#E8E3D8"), Child = sidebar });
        layout.Children.Add(content);
        Grid.SetColumn(content, 1);
        Content = layout;

        updating = true;
        groups.SelectedIndex = 0;
        ChangeGroup(preferred: NewsCategory.Security);
    }

    private CategoryInfo Group => roots[Math.Max(0, groups.SelectedIndex)];
    private NewsCategory Category => topics.SelectedIndex > 0 ? currentTopics[topics.SelectedIndex - 1].Category : Group.Category;

    private void ChangeGroup(NewsCategory? preferred = null)
    {
        updating = true;
        currentTopics = NewsCategories.All.Where(info => info.Parent == Group.Category).ToArray();
        topics.ItemsSource = new[] { "Tümü" }.Concat(currentTopics.Select(info => info.Label)).ToArray();
        topics.SelectedIndex = Array.FindIndex(currentTopics, info => info.Category == preferred) + 1;
        updating = false;
        ChangeTopic();
    }

    private void ChangeTopic()
    {
        updating = true;
        currentSources = FeedSource.Catalog.Where(source => NewsCategories.Includes(Category, source.Category)).ToArray();
        sources.ItemsSource = new[] { "Tüm kaynaklar" }.Concat(currentSources.Select(s => s.Name)).ToArray();
        sources.SelectedIndex = 0;
        updating = false;
        RestartPage();
    }

    private void ShowSources(bool value)
    {
        sourceView = value;
        sources.IsEnabled = !value;
        search.IsEnabled = !value;
        RestartPage();
    }

    private void RestartPage()
    {
        page = 1;
        Render();
    }

    private void Render()
    {
        stories.Children.Clear();
        paging.Children.Clear();
        scroll.Offset = default;
        try
        {
            if (sourceView)
            {
                status.Text = "Mevcut kaynak tercihleri · Bu önizlemede yalnızca görüntülenir.";
                foreach (var source in currentSources)
                {
                    var state = store.ReadSource(source);
                    stories.Children.Add(Card(Label(source.Name, bold: true),
                        Label(state.Enabled ? state.Automatic ? "Açık · Otomatik" : "Açık · Elle" : "Kapalı", 13)));
                }
                return;
            }

            var filter = sources.SelectedIndex > 0 ? currentSources[sources.SelectedIndex - 1] : null;
            string title = (search.Text ?? "").Trim();
            if (title.Length > NewsQuery.MaxTitleLength || title.Any(char.IsControl))
            {
                status.Text = "Aramayı tek satırda ve en fazla 120 karakter olarak yaz.";
                return;
            }
            var result = store.ReadNews(new(filter, title, page, Category));
            status.Text = result.Articles.Count == 0 ? "Bu görünümde kayıtlı haber yok."
                : $"Sayfa {page} / {result.TotalPages} · Bu sayfada {result.Articles.Count} haber";
            foreach (var article in result.Articles)
            {
                var date = article.Published?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
                var body = new List<Control> { Label(date is null ? article.Source : $"{article.Source} · {date}", 12), Label(article.Title, 18, bold: true) };
                if (!string.IsNullOrEmpty(article.Excerpt)) body.Add(Label(article.Excerpt));
                if (!string.IsNullOrEmpty(article.TurkishSummary))
                {
                    body.Add(Label("Türkçe AI özeti · RSS bilgisine dayanır", 13, bold: true));
                    body.Add(Label(article.TurkishSummary));
                }
                if (currentSources.FirstOrDefault(source => source.Name == article.Source)?.CanonicalLink(article.Url) is { } link)
                {
                    var open = new Button { Content = "Haberi yayıncıda aç" };
                    open.Click += async (_, _) =>
                    {
                        if (!await Launcher.LaunchUriAsync(new Uri(link))) status.Text = "Yayıncı bağlantısı açılamadı.";
                    };
                    body.Add(open);
                }
                stories.Children.Add(Card(body.ToArray()));
            }
            if (result.TotalPages <= 1 && page == 1) return;
            AddPage("Önceki", page - 1, page > 1);
            var last = Math.Min(result.TotalPages, NewsQuery.MaxPage);
            var firstVisible = Math.Max(1, Math.Min(page - 2, last - 4));
            for (var n = firstVisible; n <= Math.Min(firstVisible + 4, last); n++) AddPage(n.ToString(), n, n != page);
            AddPage("Sonraki", page + 1, page < last);
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            status.Text = "Arşiv şu anda okunamıyor. Biraz bekleyip başka bir sekmeye geçerek tekrar dene.";
        }
    }

    internal bool CheckFixture()
    {
        if (stories.Children.Count != 12 || !status.Text!.Contains("Sayfa 1 / 2")) return false;
        paging.Children.OfType<Button>().Single(b => Equals(b.Content, "Sonraki")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (stories.Children.Count != 1 || !status.Text!.Contains("Sayfa 2 / 2")) return false;
        ShowSources(true);
        return stories.Children.Count == 5 && store.ReadSource(FeedSource.Microsoft) is { Enabled: true, Automatic: true }
            && store.ReadAppearance() == new AppearanceSettings(true, "Test label");
    }

    private void AddPage(string label, int next, bool enabled)
    {
        var button = new Button { Content = label, IsEnabled = enabled, Margin = new Thickness(0, 12, 0, 0) };
        button.Click += (_, _) => { page = next; Render(); };
        paging.Children.Add(button);
    }

    private static StackPanel Field(string name, Control control)
    {
        control.MinWidth = 130;
        return new StackPanel { Spacing = 4, Children = { Label(name, 12), control } };
    }

    private static Border Card(params Control[] controls)
    {
        var content = new StackPanel { Spacing = 6 };
        foreach (var control in controls) content.Children.Add(control);
        return new Border { Background = Tone("#FFFCF7"), BorderBrush = Tone("#DAD5C8"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(14), Child = content };
    }

    private static TextBlock Label(string text, double size = 14, bool bold = false) =>
        new() { Text = text, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap };
    private static IBrush Tone(string hex) => new SolidColorBrush(Color.Parse(hex));
}

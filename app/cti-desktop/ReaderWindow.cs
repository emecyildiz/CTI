using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using CtiCore;

namespace CtiDesktop;

internal sealed class ReaderWindow : Window
{
    private sealed record Choice<T>(string Label, T Value)
    {
        public override string ToString() => Label;
    }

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
    private readonly Button themeButton = new();
    private readonly SolidColorBrush canvas = new();
    private readonly SolidColorBrush ink = new();
    private readonly SolidColorBrush sidebarBrush = new();
    private readonly SolidColorBrush cardBrush = new();
    private readonly SolidColorBrush rule = new();
    private readonly SolidColorBrush titleBrush = new();
    private readonly Choice<NewsCategory>[] roots = NewsCategories.All.Where(info => info.Parent is null)
        .Select(info => new Choice<NewsCategory>(info.Label, info.Category)).ToArray();
    private FeedSource[] currentSources = [];
    private int page = 1;
    private bool updating;
    private bool sourceView;
    private bool dark;

    public ReaderWindow(ArticleStore store)
    {
        this.store = store;
        Title = "CTI";
        Icon = DesktopApp.LoadIcon();
        Width = 1050;
        Height = 740;
        MinWidth = 620;
        MinHeight = 430;
        Background = canvas;
        Foreground = ink;

        var appearance = store.ReadAppearance();
        var sidebar = new StackPanel { Spacing = 10, Margin = new Thickness(16, 24) };
        sidebar.Children.Add(Label("CTI", 29, bold: true));
        if (appearance.Visible) sidebar.Children.Add(Label(appearance.Label));
        sidebar.Children.Add(newsButton);
        sidebar.Children.Add(sourceButton);
        sidebar.Children.Add(themeButton);
        sidebar.Children.Add(Label("Masaüstü önizleme", 12));
        newsButton.Click += (_, _) => ShowSources(false);
        sourceButton.Click += (_, _) => ShowSources(true);
        themeButton.Click += (_, _) => ToggleTheme();

        var options = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        options.Children.Add(Field("Ana bölüm", groups));
        options.Children.Add(Field("Alt konu", topics));
        options.Children.Add(Field("Yayıncı", sources));
        options.Children.Add(Field("Başlık", search));
        groups.ItemsSource = roots;
        groups.SelectionChanged += (_, e) => { if (!updating && e.Source == groups) ChangeGroup(); };
        topics.SelectionChanged += (_, e) => { if (!updating && e.Source == topics) ChangeTopic(); };
        sources.SelectionChanged += (_, e) => { if (!updating && e.Source == sources) RestartPage(); };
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
        layout.Children.Add(new Border { Background = sidebarBrush, Child = sidebar });
        layout.Children.Add(content);
        Grid.SetColumn(content, 1);
        Content = OperatingSystem.IsWindows() ? WithWindowsTitle(layout) : layout;

        ApplyTheme(store.ReadDesktopDarkMode());
        updating = true;
        groups.SelectedItem = roots[0];
        ChangeGroup(preferred: NewsCategory.Security);
    }

    private NewsCategory Group => (groups.SelectedItem as Choice<NewsCategory> ?? roots[0]).Value;
    private NewsCategory Category
    {
        get
        {
            var group = Group;
            var selected = (topics.SelectedItem as Choice<NewsCategory>)?.Value;
            return selected is { } topic && NewsCategories.Get(topic).Parent == group ? topic : group;
        }
    }

    private void ChangeGroup(NewsCategory? preferred = null)
    {
        updating = true;
        var group = Group;
        var choices = new[] { new Choice<NewsCategory>("Tümü", group) }.Concat(NewsCategories.All
            .Where(info => info.Parent == group).Select(info => new Choice<NewsCategory>(info.Label, info.Category))).ToArray();
        topics.SelectedItem = null;
        topics.ItemsSource = choices;
        topics.SelectedItem = choices.FirstOrDefault(choice => choice.Value == preferred) ?? choices[0];
        updating = false;
        ChangeTopic();
    }

    private void ChangeTopic()
    {
        updating = true;
        var category = Category;
        currentSources = FeedSource.Catalog.Where(source => category == Group
            ? NewsCategories.Includes(category, source.Category)
            : source.Category == category).ToArray();
        var all = new Choice<FeedSource?>("Bu konudaki tüm yayıncılar", null);
        sources.SelectedItem = null;
        sources.ItemsSource = new[] { all }.Concat(currentSources.Select(s => new Choice<FeedSource?>(s.Name, s))).ToArray();
        sources.SelectedItem = all;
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

            var picked = (sources.SelectedItem as Choice<FeedSource?>)?.Value;
            var filter = picked is not null && currentSources.Contains(picked) ? picked : null;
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
        if (stories.Children.Count != 12 || !status.Text!.Contains("Sayfa 1 / 2") || !ListsFor(NewsCategory.Security)) return false;
        paging.Children.OfType<Button>().Single(b => Equals(b.Content, "Sonraki")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (stories.Children.Count != 1 || !status.Text!.Contains("Sayfa 2 / 2")) return false;
        sources.SelectedItem = ((IEnumerable<Choice<FeedSource?>>)sources.ItemsSource!).First(choice => choice.Value == FeedSource.Microsoft);
        SelectTopic(NewsCategory.Technology);
        if (!ListsFor(NewsCategory.Technology) || page != 1 || stories.Children.Count != 0) return false;
        SelectTopic(NewsCategory.ScienceTechnology);
        if (!ListsFor(NewsCategory.ScienceTechnology) || stories.Children.Count != 12) return false;
        groups.SelectedItem = roots.Single(root => root.Value == NewsCategory.Space);
        if (!ListsFor(NewsCategory.Space)) return false;
        SelectTopic(NewsCategory.Astronomy);
        if (!ListsFor(NewsCategory.Astronomy)) return false;
        groups.SelectedItem = roots.Single(root => root.Value == NewsCategory.ScienceTechnology);
        SelectTopic(NewsCategory.Security);
        ShowSources(true);
        if (stories.Children.Count != 5 || !ListsFor(NewsCategory.Security) || store.ReadDesktopDarkMode()) return false;
        ToggleTheme();
        if (!store.ReadDesktopDarkMode() || ActualThemeVariant != ThemeVariant.Dark || Equals(canvas.Color, Color.Parse("#F4F1EA"))
            || stories.Children.Count != 5) return false;
        ToggleTheme();
        return !store.ReadDesktopDarkMode() && ActualThemeVariant == ThemeVariant.Light
            && store.ReadSource(FeedSource.Microsoft) is { Enabled: true, Automatic: true }
            && store.ReadAppearance() == new AppearanceSettings(true, "Test label");

        void SelectTopic(NewsCategory category) =>
            topics.SelectedItem = ((IEnumerable<Choice<NewsCategory>>)topics.ItemsSource!).Single(choice => choice.Value == category);

        bool ListsFor(NewsCategory category) =>
            Category == category && (sources.SelectedItem as Choice<FeedSource?>)?.Value is null
            && ((IEnumerable<Choice<FeedSource?>>)sources.ItemsSource!).Skip(1).Select(choice => choice.Value)
                .SequenceEqual(FeedSource.Catalog.Where(source => NewsCategories.Includes(category, source.Category)));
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

    private Border Card(params Control[] controls)
    {
        var content = new StackPanel { Spacing = 6 };
        foreach (var control in controls) content.Children.Add(control);
        return new Border { Background = cardBrush, BorderBrush = rule, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(14), Child = content };
    }

    private static TextBlock Label(string text, double size = 14, bool bold = false) =>
        new() { Text = text, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap };

    private Grid WithWindowsTitle(Control layout)
    {
        const int height = 40;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = height;
        WindowDecorations = WindowDecorations.Full;
        using var iconStream = DesktopApp.OpenIcon();
        var iconImage = new Avalonia.Media.Imaging.Bitmap(iconStream);
        Closed += (_, _) => iconImage.Dispose();
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            Margin = new Thickness(16, 0), VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(new Image { Source = iconImage, Width = 20, Height = 20 });
        brand.Children.Add(new TextBlock { Text = "CTI", VerticalAlignment = VerticalAlignment.Center,
            FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = ink });
        var title = new Border
        {
            Background = titleBrush, BorderBrush = rule, BorderThickness = new Thickness(0, 0, 0, 1),
            Child = brand
        };
        WindowDecorationProperties.SetElementRole(title, WindowDecorationsElementRole.TitleBar);
        var frame = new Grid { RowDefinitions = new RowDefinitions($"{height},*"), Children = { title, layout } };
        Grid.SetRow(layout, 1);
        return frame;
    }

    private void ToggleTheme()
    {
        var next = !dark;
        try { store.SaveDesktopDarkMode(next); }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            status.Text = "Tema kaydedilemedi. Biraz bekleyip tekrar dene.";
            return;
        }
        ApplyTheme(next);
    }

    private void ApplyTheme(bool useDark)
    {
        dark = useDark;
        Application.Current!.RequestedThemeVariant = useDark ? ThemeVariant.Dark : ThemeVariant.Light;
        canvas.Color = Color.Parse(useDark ? "#181C1B" : "#F4F1EA");
        ink.Color = Color.Parse(useDark ? "#F0EEE7" : "#252D29");
        sidebarBrush.Color = Color.Parse(useDark ? "#222926" : "#E8E3D8");
        cardBrush.Color = Color.Parse(useDark ? "#242A28" : "#FFFCF7");
        rule.Color = Color.Parse(useDark ? "#3B4842" : "#DAD5C8");
        titleBrush.Color = Color.Parse(useDark ? "#202824" : "#EBE7DD");
        themeButton.Content = useDark ? "Açık moda geç" : "Karanlık moda geç";
    }
}

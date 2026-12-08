using System.Globalization;
using Microsoft.Extensions.Primitives;

namespace CtiCore;

internal sealed record CategoryInfo(NewsCategory Category, string Slug, string Label, NewsCategory? Parent = null);

internal static class NewsCategories
{
    internal static readonly IReadOnlyList<CategoryInfo> All = Array.AsReadOnly(new CategoryInfo[]
    {
        new(NewsCategory.ScienceTechnology, "science-tech", "Bilim ve Teknoloji"),
        new(NewsCategory.Technology, "technology", "Genel Teknoloji", NewsCategory.ScienceTechnology),
        new(NewsCategory.Security, "security", "Siber Güvenlik", NewsCategory.ScienceTechnology),
        new(NewsCategory.ArtificialIntelligence, "ai", "Yapay Zekâ", NewsCategory.ScienceTechnology),
        new(NewsCategory.Software, "software", "Yazılım", NewsCategory.ScienceTechnology),
        new(NewsCategory.Science, "science", "Bilim", NewsCategory.ScienceTechnology),
        new(NewsCategory.Gaming, "gaming", "Oyun", NewsCategory.ScienceTechnology),
        new(NewsCategory.Hardware, "hardware", "Donanım", NewsCategory.ScienceTechnology),
        new(NewsCategory.Health, "health", "Sağlık"),
        new(NewsCategory.Physiotherapy, "physiotherapy", "Fizyoterapi", NewsCategory.Health),
        new(NewsCategory.Dental, "dental", "Diş Sağlığı", NewsCategory.Health)
    });

    internal static CategoryInfo Get(NewsCategory category) => All.First(info => info.Category == category);

    internal static CategoryInfo Root(NewsCategory category)
    {
        var info = Get(category);
        while (info.Parent is { } parent) info = Get(parent);
        return info;
    }

    internal static bool Includes(NewsCategory view, NewsCategory source)
    {
        for (NewsCategory? cursor = source; cursor is { } category; cursor = Get(category).Parent)
            if (category == view) return true;
        return false;
    }
}

internal sealed record NewsQuery(FeedSource? Source, string Title, int Page, NewsCategory Category = NewsCategory.Security)
{
    public const int PageSize = 12;
    public const int MaxPage = 10_000;
    public const int MaxTitleLength = 120;

    public static bool TryRead(StringValues filters, StringValues titles, StringValues pages, StringValues categories, out NewsQuery query)
    {
        query = null!;
        if (filters.Count > 1 || titles.Count > 1 || pages.Count > 1 || categories.Count > 1) return false;
        var source = filters.Count == 1 ? FeedSource.Find(filters[0]) : null;
        if (filters.Count == 1 && source is null) return false;
        var category = source?.Category ?? NewsCategory.Security;
        if (categories.Count == 1)
        {
            if (NewsCategories.All.FirstOrDefault(info => info.Slug == categories[0]) is not { } chosen) return false;
            category = chosen.Category;
            if (source is not null && !NewsCategories.Includes(category, source.Category)) return false;
        }

        string title = titles.ToString();
        if (title.Length > MaxTitleLength || title.Any(char.IsControl)) return false;
        int page = 1;
        if (pages.Count == 1 && (!int.TryParse(pages[0], NumberStyles.None, CultureInfo.InvariantCulture, out page)
            || page is < 1 or > MaxPage))
            return false;

        query = new(source, title.Trim(), page, category);
        return true;
    }

    public IEnumerable<KeyValuePair<string, string?>> Parameters()
    {
        if (Category != NewsCategory.Security) yield return new("category", NewsCategories.Get(Category).Slug);
        if (Source is not null) yield return new("filter", Source.Id);
        if (Title.Length != 0) yield return new("q", Title);
        if (Page > 1) yield return new("page", Page.ToString(CultureInfo.InvariantCulture));
    }
}

internal sealed record NewsPage(IReadOnlyList<Article> Articles, int TotalPages);

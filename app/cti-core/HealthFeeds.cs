namespace CtiCore;

internal sealed partial record FeedSource
{
    private static IEnumerable<FeedSource> HealthCatalog()
    {
        yield return new("jospt", "Journal of Orthopaedic & Sports Physical Therapy",
            new Uri("https://www.jospt.org/action/showFeed?type=etoc&feed=rss&jc=jospt"), "/doi/abs/", false,
            ArticleShape: PathPattern(@"\A/doi/abs/10\.2519/jospt\.[0-9]{4}\.[0-9]+/?\z"),
            DirectoryPermalinks: false, Category: NewsCategory.Physiotherapy, RssOne: true);
        yield return ScienceDirect("journal-of-physiotherapy", "Journal of Physiotherapy", "18369553",
            NewsCategory.Physiotherapy);
        yield return ScienceDirect("jada", "Journal of the American Dental Association", "00028177", NewsCategory.Dental);
        yield return new("journal-clinical-periodontology", "Journal of Clinical Periodontology",
            new Uri("https://onlinelibrary.wiley.com/feed/1600051x/most-recent"), "/doi/", false,
            ArticleShape: PathPattern(@"\A/doi/10\.1111/jcpe\.[0-9]+/?\z"),
            DirectoryPermalinks: false, Category: NewsCategory.Dental);

        static FeedSource ScienceDirect(string id, string name, string issn, NewsCategory category) =>
            new(id, name, new Uri("https://rss.sciencedirect.com/publication/science/" + issn), "/science/article/pii/", false,
                ArticleShape: PathPattern(@"\A/science/article/pii/S" + issn + @"[0-9X]{8}/?\z"),
                ArticleHost: "www.sciencedirect.com", DirectoryPermalinks: false, Category: category);
    }
}

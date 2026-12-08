namespace CtiCore;

internal sealed partial record FeedSource
{
    private static IEnumerable<FeedSource> GeneralCatalog()
    {
        const string slug = "[a-z0-9][a-z0-9-]*";
        yield return Guardian("guardian-space", "The Guardian · Space", "science/space", "science", NewsCategory.Astronomy);
        yield return new("nasa-artemis", "NASA · Artemis", new Uri("https://www.nasa.gov/missions/artemis/feed/"), "/", false,
            ArticleShape: PathPattern(@"\A/(?:missions/artemis|mission/artemis-[a-z0-9-]+|image-article|blogs|news-release|humans-in-space|technology/" + slug + "|centers-and-facilities/" + slug + ")/" + slug + @"/?\z"),
            Category: NewsCategory.SpaceMissions);
        yield return Guardian("guardian-climate", "The Guardian · Climate", "environment/climate-crisis", "environment", NewsCategory.Climate);
        yield return new("grist-environment", "Grist", new Uri("https://grist.org/feed/"), "/", false,
            ArticleShape: PathPattern(@"\A/" + slug + "/" + slug + @"/?\z"), Category: NewsCategory.Conservation);
        yield return Guardian("guardian-economics", "The Guardian · Economics", "business/economics", "business", NewsCategory.EconomicNews);
        yield return new("fed-monetary-policy", "Federal Reserve · Monetary Policy",
            new Uri("https://www.federalreserve.gov/feeds/press_monetary.xml"), "/newsevents/pressreleases/", false,
            ArticleShape: PathPattern(@"\A/newsevents/pressreleases/monetary[0-9]{8}[a-z]?\.htm/?\z"),
            DirectoryPermalinks: false, Category: NewsCategory.MonetaryPolicy);
        yield return Guardian("guardian-books", "The Guardian · Books", "books", "books", NewsCategory.Books);
        yield return new("library-of-congress", "Library of Congress Blog", new Uri("https://blogs.loc.gov/loc/feed/"), "/loc/", false,
            ArticleShape: PathPattern(@"\A/loc/[0-9]{4}/(?:0[1-9]|1[0-2])/" + slug + @"/?\z"), Category: NewsCategory.CulturalHeritage);
        yield return new("bbc-education", "BBC · Education", new Uri("https://feeds.bbci.co.uk/news/education/rss.xml"), "/news/", false,
            ArticleShape: PathPattern(@"\A/news/(?:articles|videos)/[a-z0-9]+/?\z"), ArticleHost: "www.bbc.co.uk",
            DirectoryPermalinks: false, Category: NewsCategory.Schools);
        yield return new("mit-news-education", "MIT News · Education", new Uri("https://news.mit.edu/rss/topic/education"), "/", false,
            ArticleShape: PathPattern(@"\A/[0-9]{4}/" + slug + @"/?\z"), DirectoryPermalinks: false,
            Category: NewsCategory.HigherEducation);

        static FeedSource Guardian(string id, string name, string feedSection, string articleSection, NewsCategory category) =>
            new(id, name, new Uri("https://www.theguardian.com/" + feedSection + "/rss"), "/" + articleSection + "/", false,
                OtherNewsPath: "/",
                ArticleShape: PathPattern(@"\A/" + articleSection + @"/(?:(?:live|video|gallery)/)?[0-9]{4}/(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)/[0-9]{2}/[a-z0-9][a-z0-9-]*/?\z"),
                DirectoryPermalinks: false, Category: category);
    }
}

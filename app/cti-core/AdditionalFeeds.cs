namespace CtiCore;

internal sealed partial record FeedSource
{
    // The feed address, allowed publisher host, and article shape are reviewed independently.
    // Mixed-topic feeds with an explicit article section skip other sections on the same host.
    private static IEnumerable<FeedSource> AdditionalCatalog()
    {
        const string slug = "[a-z0-9][a-z0-9-]*";
        const string nestedSlug = "[A-Za-z0-9][A-Za-z0-9._-]*";
        const string month = "[0-9]{4}/(?:0[1-9]|1[0-2])/";
        const string date = month + "(?:0[1-9]|[12][0-9]|3[01])/";

        yield return Source(NewsCategory.ArtificialIntelligence, "openai-news", "OpenAI News",
            "https://openai.com/news/rss.xml", "/", "(?:index/|business/customer-stories/)" + slug, trailingSlash: false);
        yield return Source(NewsCategory.ArtificialIntelligence, "google-deepmind", "Google DeepMind",
            "https://deepmind.google/blog/rss.xml", "/blog/", "blog/" + slug);
        yield return Source(NewsCategory.ArtificialIntelligence, "hugging-face", "Hugging Face",
            "https://huggingface.co/blog/feed.xml", "/blog/", "blog/(?:" + nestedSlug + "/)?" + nestedSlug, trailingSlash: false);
        yield return Source(NewsCategory.ArtificialIntelligence, "mit-news-ai", "MIT News · Yapay Zekâ",
            "https://news.mit.edu/rss/topic/artificial-intelligence2", "/", "[0-9]{4}/" + slug, trailingSlash: false);
        yield return Source(NewsCategory.ArtificialIntelligence, "marktechpost", "MarkTechPost",
            "https://www.marktechpost.com/feed/", "/", date + slug);

        yield return Source(NewsCategory.Software, "dotnet-blog", ".NET Blog",
            "https://devblogs.microsoft.com/dotnet/feed/", "/dotnet/", "dotnet/" + slug);
        yield return Source(NewsCategory.Software, "jetbrains-idea", "JetBrains · IntelliJ IDEA",
            "https://blog.jetbrains.com/idea/feed/", "/idea/", "idea/" + month + slug, mixed: true);
        yield return Source(NewsCategory.Software, "mozilla-hacks", "Mozilla Hacks",
            "https://hacks.mozilla.org/feed/", "/", month + slug);
        yield return Source(NewsCategory.Software, "stackoverflow-blog", "Stack Overflow Blog",
            "https://stackoverflow.blog/feed/", "/", date + slug);
        yield return Source(NewsCategory.Software, "wordpress-news", "WordPress News",
            "https://wordpress.org/news/feed/", "/news/", "news/" + month + slug);

        yield return Source(NewsCategory.Science, "sciencedaily", "ScienceDaily",
            "https://www.sciencedaily.com/rss/top/science.xml", "/releases/", @"releases/" + month + @"[0-9]{12}\.htm", trailingSlash: false);
        yield return Source(NewsCategory.Science, "phys-org", "Phys.org",
            "https://phys.org/rss-feed/", "/news/", @"news/[0-9]{4}-(?:0[1-9]|1[0-2])-" + slug + @"\.html", trailingSlash: false);
        yield return Source(NewsCategory.Science, "bbc-science", "BBC · Science & Environment",
            "https://feeds.bbci.co.uk/news/science_and_environment/rss.xml", "/news/", @"news/(?:articles|videos)/[a-z0-9]+",
            articleHost: "www.bbc.co.uk", trailingSlash: false);
        yield return Source(NewsCategory.Science, "science-news", "Science News",
            "https://www.sciencenews.org/feed", "/article/", "article/" + slug, trailingSlash: false);
        yield return Source(NewsCategory.Science, "new-atlas-science", "New Atlas · Science",
            "https://newatlas.com/science/index.rss", "/", slug + "/" + slug);

        yield return Source(NewsCategory.Gaming, "gematsu", "Gematsu",
            "https://www.gematsu.com/feed", "/", month + slug, trailingSlash: false);
        yield return Source(NewsCategory.Gaming, "gamesindustry-biz", "GamesIndustry.biz",
            "https://www.gamesindustry.biz/feed", "/", slug, trailingSlash: false);
        yield return Source(NewsCategory.Gaming, "siliconera", "Siliconera",
            "https://www.siliconera.com/feed/", "/", slug);
        yield return Source(NewsCategory.Gaming, "playstation-blog", "PlayStation Blog",
            "https://blog.playstation.com/feed/", "/", date + slug);
        yield return Source(NewsCategory.Gaming, "indie-games-plus", "Indie Games Plus",
            "https://indiegamesplus.com/feed/", "/", slug);

        yield return Source(NewsCategory.Hardware, "toms-hardware", "Tom’s Hardware · PC Components",
            "https://www.tomshardware.com/feeds/tag/pc-components", "/pc-components/", "pc-components/(?:" + slug + "/){0,2}" + slug, mixed: true);
        yield return Source(NewsCategory.Hardware, "techpowerup", "TechPowerUp",
            "https://www.techpowerup.com/rss/news", "/", "[0-9]+/" + slug, trailingSlash: false);
        yield return Source(NewsCategory.Hardware, "hackaday", "Hackaday",
            "https://hackaday.com/feed/", "/", date + slug);
        yield return Source(NewsCategory.Hardware, "serve-the-home", "ServeTheHome",
            "https://www.servethehome.com/feed/", "/", slug);
        yield return Source(NewsCategory.Hardware, "raspberry-pi", "Raspberry Pi News",
            "https://www.raspberrypi.com/news/feed/", "/news/", "news/" + slug);

        static FeedSource Source(NewsCategory category, string id, string name, string feed, string section, string article,
            string? articleHost = null, bool trailingSlash = true, bool mixed = false)
            => new(id, name, new Uri(feed), section, false, OtherNewsPath: mixed ? "/" : null,
                ArticleShape: PathPattern(@"\A/" + article + @"/?\z"), ArticleHost: articleHost,
                DirectoryPermalinks: trailingSlash, Category: category);
    }
}

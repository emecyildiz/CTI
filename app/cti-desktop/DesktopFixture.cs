using System.Net;
using System.Text.Json;
using CtiCore;

namespace CtiDesktop;

internal sealed class DesktopFixture : IDisposable
{
    internal const string FakeKey = "AQ.desktop_smoke_test";
    internal const string FakeSummary = "Bu, test için üretilmiş kısa bir özettir.";
    private const string FakeExcerpt = "Desktop fixture RSS excerpt.";
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("cti-desktop-smoke-");
    private readonly Dictionary<string, DirectoryInfo> topicArchives = new(StringComparer.Ordinal);
    private readonly FixtureHandler handler = new();
    private readonly FeedFixtureHandler feedHandler = new();
    public HttpClient Transport { get; }
    public HttpClient FeedTransport { get; }
    public int RequestCount => handler.RequestCount;
    public int FeedRequestCount => feedHandler.RequestCount;
    public FixtureClock Clock { get; } = new();
    public bool FailNextFeed { set => feedHandler.FailNext = value; }

    public DesktopFixture()
    {
        Transport = new HttpClient(handler);
        FeedTransport = new HttpClient(feedHandler);
    }

    public ArticleStore OpenArchive()
    {
        var store = new ArticleStore(directory.FullName);
        var source = FeedSource.Microsoft;
        store.SetCollectionPolicy(source, enabled: true, automatic: true);
        store.SaveAppearance(new AppearanceSettings(true, "Test label"));
        var now = Clock.GetUtcNow();
        var articles = Enumerable.Range(1, 13).Select(i => new Article(
            $"https://www.microsoft.com/en-us/security/blog/desktop-fixture-{i}/", source.Name, $"Fixture {i}", now, FakeExcerpt)).ToArray();
        if (store.RecordCollection(source, store.ReadSource(source).Revision, false, now, articles) != 13)
            throw new InvalidOperationException("Desktop fixture could not be seeded.");
        return new ArticleStore(directory.FullName);
    }

    internal ArticleStore OpenTopicArchive(string name, bool enableSetup)
    {
        if (name is not ("fresh" or "skip" or "existing" or "edited")) throw new ArgumentException(nameof(name));
        if (!topicArchives.TryGetValue(name, out var topicArchive))
        {
            topicArchive = directory.CreateSubdirectory(name);
            topicArchives.Add(name, topicArchive);
        }
        return new ArticleStore(topicArchive.FullName, enableDesktopTopicsForNewArchive: enableSetup);
    }

    public void Dispose()
    {
        Transport.Dispose();
        FeedTransport.Dispose();
        foreach (var topicArchive in topicArchives.Values) DeleteArchive(topicArchive);
        DeleteArchive(directory);
    }

    private static void DeleteArchive(DirectoryInfo archive)
    {
        foreach (var name in new[] { "articles.sqlite3", "articles.sqlite3-wal", "articles.sqlite3-shm", "articles.sqlite3-journal", "desktop-rss.lock" })
            File.Delete(Path.Combine(archive.FullName, name));
        archive.Delete();
    }

    internal sealed class FixtureClock : TimeProvider
    {
        private DateTimeOffset current = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => current;
        public void Advance(TimeSpan delta) => current += delta;
    }

    private sealed class FeedFixtureHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        public bool FailNext { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (request.Method != HttpMethod.Get || request.RequestUri != FeedSource.BleepingComputer.FeedUri)
                throw new InvalidOperationException("Unexpected desktop RSS request.");
            RequestCount++;
            if (FailNext)
            {
                FailNext = false;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    <rss version="2.0">
                      <channel>
                        <item>
                          <title>Desktop RSS fixture</title>
                          <link>https://www.bleepingcomputer.com/news/security/desktop-feed-fixture/</link>
                          <description>Disposable RSS excerpt.</description>
                        </item>
                        <item>
                          <title>Unrelated story</title>
                          <link>https://www.bleepingcomputer.com/news/technology/desktop-other-section/</link>
                        </item>
                      </channel>
                    </rss>
                    """)
            });
        }
    }

    private sealed class FixtureHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestCount++;
            if (request.Method != HttpMethod.Post || request.RequestUri?.Host != "generativelanguage.googleapis.com"
                || !request.Headers.TryGetValues("x-goog-api-key", out var keys) || keys.SingleOrDefault() != FakeKey)
                throw new InvalidOperationException("Unexpected desktop Gemini request.");
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            using var sent = JsonDocument.Parse(body.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!);
            if (sent.RootElement.EnumerateObject().Count() != 2 || sent.RootElement.GetProperty("excerpt").GetString() != FakeExcerpt
                || sent.RootElement.GetProperty("title").GetString()?.StartsWith("Fixture ", StringComparison.Ordinal) != true)
                throw new InvalidOperationException("Unexpected desktop Gemini payload.");
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    candidates = new[] { new { finishReason = "STOP", content = new { parts = new[] { new { text = FakeSummary } } } } }
                }))
            };
        }
    }
}

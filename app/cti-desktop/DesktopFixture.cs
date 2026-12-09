using CtiCore;

namespace CtiDesktop;

internal sealed class DesktopFixture : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("cti-desktop-smoke-");

    public ArticleStore OpenArchive()
    {
        var store = new ArticleStore(directory.FullName);
        var source = FeedSource.Microsoft;
        store.SetCollectionPolicy(source, enabled: true, automatic: true);
        store.SaveAppearance(new AppearanceSettings(true, "Test label"));
        var now = DateTimeOffset.UtcNow;
        var articles = Enumerable.Range(1, 13).Select(i => new Article(
            $"https://www.microsoft.com/en-us/security/blog/desktop-fixture-{i}/", source.Name, $"Fixture {i}", now)).ToArray();
        if (store.RecordCollection(source, store.ReadSource(source).Revision, false, now, articles) != 13)
            throw new InvalidOperationException("Desktop fixture could not be seeded.");
        return new ArticleStore(directory.FullName);
    }

    public void Dispose()
    {
        foreach (var name in new[] { "articles.sqlite3", "articles.sqlite3-wal", "articles.sqlite3-shm", "articles.sqlite3-journal" })
            File.Delete(Path.Combine(directory.FullName, name));
        directory.Delete();
    }
}

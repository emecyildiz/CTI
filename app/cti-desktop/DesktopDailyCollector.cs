using CtiCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CtiDesktop;

internal sealed class DesktopDailyCollector(ArticleStore store, CollectionCoordinator collection, TimeProvider clock)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    internal static CollectionCoordinator CreateCoordinator(ArticleStore store, HttpClient transport, TimeProvider clock) =>
        new(store, new FeedClient(transport), clock, NullLogger<CollectionCoordinator>.Instance, Interval);

    internal async Task<IReadOnlyList<FeedSource>> RunOnce(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var lease = store.TryLockDesktopCollection();
        if (lease is null) return [];
        IReadOnlyList<FeedSource> due;
        try { due = store.ReadDueAutomaticSources(clock.GetUtcNow(), Interval); }
        catch (Microsoft.Data.Sqlite.SqliteException) { return []; }
        var updated = new List<FeedSource>();
        // One publisher at a time. This path never creates an AI client or fetches full articles.
        foreach (var source in due)
        {
            var result = await collection.Refresh(source, automatic: true, token);
            if (result == "failed" || int.TryParse(result, out _)) updated.Add(source);
        }
        return updated;
    }

    internal static int RunBackground()
    {
        try
        {
            var root = CoreOptions.Parse([]).DataDirectory;
            // A scheduled task must never create a profile or skip first-use setup.
            if (!File.Exists(Path.Combine(root, "articles.sqlite3"))) return 0;
            var store = new ArticleStore(root);
            if (store.NeedsDesktopTopicSetup()) return 0;
            using var transport = new HttpClient(FeedClient.CreateTransport());
            using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var clock = TimeProvider.System;
            var collector = new DesktopDailyCollector(store, CreateCoordinator(store, transport, clock), clock);
            collector.RunOnce(budget.Token).GetAwaiter().GetResult();
            return 0;
        }
        catch (OperationCanceledException) { return 0; }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return 1;
        }
    }
}

using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CtiCore;

internal sealed record SourceState(bool Enabled, bool Automatic, long Revision, DateTimeOffset? LastAttempt,
    DateTimeOffset? LastSuccess, bool? LastAttemptSucceeded, int? LastAdded);

internal sealed partial class ArticleStore
{
    private readonly string connectionString;
    private readonly string desktopCollectionLock;

    public ArticleStore(string dataDirectory, bool enableDesktopTopicsForNewArchive = false)
    {
        Directory.CreateDirectory(dataDirectory);
        desktopCollectionLock = Path.Combine(dataDirectory, "desktop-rss.lock");
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dataDirectory, "articles.sqlite3"),
            DefaultTimeout = 3,
            ForeignKeys = true,
            Pooling = false
        }.ToString();
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT 1 FROM sqlite_schema WHERE type = 'table' AND name NOT LIKE 'sqlite_%' LIMIT 1;";
        bool offerDesktopTopics = enableDesktopTopicsForNewArchive && cmd.ExecuteScalar() is null;
        cmd.CommandText = $"""
            CREATE TABLE IF NOT EXISTS articles (
                url TEXT PRIMARY KEY NOT NULL,
                source TEXT NOT NULL,
                title TEXT NOT NULL,
                published_unix INTEGER,
                first_seen_unix INTEGER NOT NULL,
                excerpt TEXT CHECK (excerpt IS NULL OR length(excerpt) <= {FeedExcerpt.MaximumLength})
            );
            CREATE INDEX IF NOT EXISTS ix_articles_newest
                ON articles (coalesce(published_unix, first_seen_unix) DESC, url);
            CREATE INDEX IF NOT EXISTS ix_articles_source_newest
                ON articles (source, coalesce(published_unix, first_seen_unix) DESC, url);
            CREATE TABLE IF NOT EXISTS article_summaries (
                url TEXT PRIMARY KEY NOT NULL REFERENCES articles(url) ON DELETE CASCADE,
                summary TEXT NOT NULL CHECK (length(summary) BETWEEN 1 AND {GeminiSummaryClient.MaximumSummaryLength}),
                model TEXT NOT NULL,
                created_unix INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS source_state (
                source_id TEXT PRIMARY KEY NOT NULL,
                enabled INTEGER NOT NULL CHECK (enabled IN (0, 1)),
                automatic INTEGER NOT NULL CHECK (automatic IN (0, 1) AND automatic <= enabled),
                revision INTEGER NOT NULL DEFAULT 0,
                last_attempt INTEGER,
                last_success INTEGER,
                last_succeeded INTEGER CHECK (last_succeeded IN (0, 1)),
                last_added INTEGER
            );
            CREATE TABLE IF NOT EXISTS appearance_settings (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                show_label INTEGER NOT NULL CHECK (show_label IN (0, 1)),
                label TEXT NOT NULL CHECK (length(label) BETWEEN 1 AND {AppearanceSettings.MaxLabelLength})
            );
            CREATE TABLE IF NOT EXISTS desktop_theme (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                dark INTEGER NOT NULL CHECK (dark IN (0, 1))
            );
            CREATE TABLE IF NOT EXISTS desktop_topics_pending (id INTEGER PRIMARY KEY CHECK (id = 1));
            CREATE TABLE IF NOT EXISTS reset_marker (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                generation INTEGER NOT NULL
            );
            INSERT OR IGNORE INTO reset_marker VALUES (1, 0);
            """;
        cmd.ExecuteNonQuery();
        if (offerDesktopTopics)
        {
            cmd.CommandText = "INSERT INTO desktop_topics_pending VALUES (1);";
            cmd.ExecuteNonQuery();
        }
        cmd.CommandText = "SELECT 1 FROM pragma_table_info('articles') WHERE name = 'excerpt';";
        if (cmd.ExecuteScalar() is null)
        {
            cmd.CommandText = $"ALTER TABLE articles ADD COLUMN excerpt TEXT CHECK (excerpt IS NULL OR length(excerpt) <= {FeedExcerpt.MaximumLength});";
            cmd.ExecuteNonQuery();
        }
        cmd.CommandText = """
            INSERT INTO source_state (source_id, enabled, automatic) VALUES ($source, $enabled, 0)
            ON CONFLICT (source_id) DO NOTHING;
            """;
        var sourceId = cmd.Parameters.Add("$source", SqliteType.Text);
        var enabled = cmd.Parameters.Add("$enabled", SqliteType.Integer);
        foreach (var source in FeedSource.Catalog)
        {
            sourceId.Value = source.Id;
            enabled.Value = source.EnabledByDefault;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public SourceState ReadSource(FeedSource source)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT enabled, automatic, revision, last_attempt, last_success, last_succeeded, last_added
            FROM source_state WHERE source_id = $source;
            """;
        cmd.Parameters.AddWithValue("$source", source.Id);
        using var row = cmd.ExecuteReader();
        if (!row.Read()) throw new InvalidOperationException("The reviewed source has no settings row.");
        DateTimeOffset? Time(int column) => row.IsDBNull(column) ? null : DateTimeOffset.FromUnixTimeSeconds(row.GetInt64(column));
        return new(row.GetBoolean(0), row.GetBoolean(1), row.GetInt64(2), Time(3), Time(4),
            row.IsDBNull(5) ? null : row.GetBoolean(5), row.IsDBNull(6) ? null : row.GetInt32(6));
    }

    internal IReadOnlyList<FeedSource> ReadDueAutomaticSources(DateTimeOffset now, TimeSpan interval)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT source_id FROM source_state
            WHERE enabled = 1 AND automatic = 1 AND (last_attempt IS NULL OR last_attempt <= $cutoff)
            ORDER BY last_attempt, source_id;
            """;
        cmd.Parameters.AddWithValue("$cutoff", (now - interval).ToUnixTimeSeconds());
        using var rows = cmd.ExecuteReader();
        var result = new List<FeedSource>();
        while (rows.Read())
            if (FeedSource.Find(rows.GetString(0)) is { } source) result.Add(source);
        return result;
    }

    internal IDisposable? TryLockDesktopCollection()
    {
        try { return new FileStream(desktopCollectionLock, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public void SetCollectionPolicy(FeedSource source, bool enabled, bool automatic)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            UPDATE source_state SET enabled = $enabled, automatic = $automatic, revision = revision + 1
            WHERE source_id = $source AND (enabled <> $enabled OR automatic <> $automatic);
            """;
        cmd.Parameters.AddWithValue("$source", source.Id);
        cmd.Parameters.AddWithValue("$enabled", enabled);
        cmd.Parameters.AddWithValue("$automatic", enabled && automatic);
        cmd.ExecuteNonQuery();
    }

    // null articles means a failed fetch. null return means settings changed and the fetch was discarded.
    public int? RecordCollection(FeedSource source, long revision, bool automatic,
        DateTimeOffset finished, IReadOnlyList<Article>? articles)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var update = db.CreateCommand();
        update.Transaction = tx;
        update.CommandText = """
            UPDATE source_state SET
                last_attempt = $when,
                last_success = CASE WHEN $success THEN $when ELSE last_success END,
                last_succeeded = $success,
                last_added = NULL
            WHERE source_id = $source AND enabled = 1 AND revision = $revision
                AND ($automatic = 0 OR automatic = 1);
            """;
        update.Parameters.AddWithValue("$source", source.Id);
        update.Parameters.AddWithValue("$revision", revision);
        update.Parameters.AddWithValue("$automatic", automatic);
        update.Parameters.AddWithValue("$when", finished.ToUnixTimeSeconds());
        update.Parameters.AddWithValue("$success", articles is not null);
        if (update.ExecuteNonQuery() != 1) return null;

        int added = articles is null ? 0 : InsertArticles(db, tx, articles, finished);
        if (articles is not null)
        {
            update.Parameters.Clear();
            update.CommandText = "UPDATE source_state SET last_added = $added WHERE source_id = $source;";
            update.Parameters.AddWithValue("$source", source.Id);
            update.Parameters.AddWithValue("$added", added);
            update.ExecuteNonQuery();
        }
        tx.Commit();
        return added;
    }

    private static int InsertArticles(SqliteConnection db, SqliteTransaction tx, IReadOnlyList<Article> articles, DateTimeOffset finished)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO articles (url, source, title, published_unix, first_seen_unix, excerpt)
            VALUES ($url, $source, $title, $published, $seen, $excerpt)
            ON CONFLICT (url) DO NOTHING;
            """;
        var url = cmd.Parameters.Add("$url", SqliteType.Text);
        var source = cmd.Parameters.Add("$source", SqliteType.Text);
        var title = cmd.Parameters.Add("$title", SqliteType.Text);
        var published = cmd.Parameters.Add("$published", SqliteType.Integer);
        var excerpt = cmd.Parameters.Add("$excerpt", SqliteType.Text);
        cmd.Parameters.AddWithValue("$seen", finished.ToUnixTimeSeconds());
        using var fill = db.CreateCommand();
        fill.Transaction = tx;
        fill.CommandText = """
            UPDATE articles SET excerpt = $excerpt
            WHERE url = $url AND source = $source AND excerpt IS NULL;
            """;
        var fillUrl = fill.Parameters.Add("$url", SqliteType.Text);
        var fillSource = fill.Parameters.Add("$source", SqliteType.Text);
        var fillExcerpt = fill.Parameters.Add("$excerpt", SqliteType.Text);
        int added = 0;
        foreach (var article in articles)
        {
            url.Value = article.Url;
            source.Value = article.Source;
            title.Value = article.Title;
            published.Value = article.Published is { } date ? date.ToUnixTimeSeconds() : DBNull.Value;
            excerpt.Value = article.Excerpt is { Length: > 0 } text ? text : DBNull.Value;
            int inserted = cmd.ExecuteNonQuery();
            added += inserted;
            if (inserted == 0 && excerpt.Value is string missingText)
            {
                fillUrl.Value = article.Url;
                fillSource.Value = article.Source;
                fillExcerpt.Value = missingText;
                fill.ExecuteNonQuery();
            }
        }
        return added;
    }

    public NewsPage ReadNews(NewsQuery query)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        const string select = """
            SELECT a.url, a.source, a.title, a.published_unix, a.excerpt, s.summary FROM articles a
            LEFT JOIN article_summaries s ON s.url = a.url
            """;
        const string newest = " ORDER BY coalesce(a.published_unix, a.first_seen_unix) DESC, a.url LIMIT $take OFFSET $skip;";
        var where = new List<string>(2);
        // Earlier previews already use the catalog's exact display name as the stored source.
        if (query.Source is { } source)
        {
            where.Add("a.source = $source");
            cmd.Parameters.AddWithValue("$source", source.Name);
        }
        else
        {
            var names = FeedSource.Catalog.Where(source => NewsCategories.Includes(query.Category, source.Category)).Select((source, index) =>
            {
                string parameter = "$publisher" + index;
                cmd.Parameters.AddWithValue(parameter, source.Name);
                return parameter;
            }).ToArray();
            where.Add("a.source IN (" + string.Join(", ", names) + ")");
        }
        if (query.Title.Length != 0)
        {
            // Use a literal substring rather than SQL LIKE patterns (% and _ are normal characters).
            db.CreateFunction<string, string, long>("cti_title_contains", static (title, needle) =>
                CultureInfo.InvariantCulture.CompareInfo.IndexOf(title, needle, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace)
                    >= 0 ? 1L : 0L, isDeterministic: true);
            where.Add("cti_title_contains(a.title, $title) = 1");
            cmd.Parameters.AddWithValue("$title", query.Title);
        }
        string filter = where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where);
        cmd.CommandText = "SELECT count(*) FROM articles a" + filter;
        long count = (long)cmd.ExecuteScalar()!;
        int pages = count == 0 ? 0 : (int)Math.Min((count - 1) / NewsQuery.PageSize + 1, NewsQuery.MaxPage);
        if (query.Page > pages) return new([], pages);

        cmd.CommandText = select + filter + newest;
        cmd.Parameters.AddWithValue("$take", NewsQuery.PageSize);
        cmd.Parameters.AddWithValue("$skip", (query.Page - 1) * NewsQuery.PageSize);
        using var rows = cmd.ExecuteReader();
        var result = new List<Article>();
        while (rows.Read())
            result.Add(new Article(rows.GetString(0), rows.GetString(1), rows.GetString(2),
                rows.IsDBNull(3) ? null : DateTimeOffset.FromUnixTimeSeconds(rows.GetInt64(3)),
                rows.IsDBNull(4) ? null : rows.GetString(4),
                rows.IsDBNull(5) ? null : rows.GetString(5)));
        return new(result, pages);
    }

    public IReadOnlyList<Article> Latest(FeedSource? filter = null) =>
        ReadNews(new(filter, "", 1, filter?.Category ?? NewsCategory.Security)).Articles;

    public AppearanceSettings ReadAppearance()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT show_label, label FROM appearance_settings WHERE id = 1;";
        using var row = cmd.ExecuteReader();
        if (!row.Read()) return AppearanceSettings.Default;
        string raw = row.GetString(1);
        return new(row.GetBoolean(0), AppearanceSettings.TryNormalize(raw, out string label)
            ? label : AppearanceSettings.Default.Label);
    }

    public void ResetLocalData()
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            DELETE FROM article_summaries;
            DELETE FROM articles;
            DELETE FROM appearance_settings;
            DELETE FROM desktop_theme;
            DELETE FROM desktop_topics_pending;
            UPDATE reset_marker SET generation = generation + 1 WHERE id = 1;
            UPDATE source_state SET enabled = 0, automatic = 0, revision = revision + 1,
                last_attempt = NULL, last_success = NULL, last_succeeded = NULL, last_added = NULL;
            """;
        cmd.ExecuteNonQuery();
        cmd.CommandText = "UPDATE source_state SET enabled = 1 WHERE source_id = $id;";
        var id = cmd.Parameters.Add("$id", SqliteType.Text);
        foreach (var source in FeedSource.Catalog.Where(s => s.EnabledByDefault))
        {
            id.Value = source.Id;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public bool ReadDesktopDarkMode()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT dark FROM desktop_theme WHERE id = 1;";
        return cmd.ExecuteScalar() is 1L;
    }

    public void SaveDesktopDarkMode(bool dark)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO desktop_theme VALUES (1, $dark) ON CONFLICT (id) DO UPDATE SET dark = excluded.dark;";
        cmd.Parameters.AddWithValue("$dark", dark);
        cmd.ExecuteNonQuery();
    }

    public void SaveAppearance(AppearanceSettings settings)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO appearance_settings (id, show_label, label) VALUES (1, $visible, $label)
            ON CONFLICT (id) DO UPDATE SET show_label = excluded.show_label, label = excluded.label;
            """;
        cmd.Parameters.AddWithValue("$visible", settings.Visible);
        cmd.Parameters.AddWithValue("$label", settings.Label);
        cmd.ExecuteNonQuery();
    }

    public SummaryInput? ReadSummaryInput(string url)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT a.title, a.excerpt, s.url IS NOT NULL, (SELECT generation FROM reset_marker WHERE id = 1)
            FROM articles a LEFT JOIN article_summaries s ON s.url = a.url WHERE a.url = $url;
            """;
        cmd.Parameters.AddWithValue("$url", url);
        using var row = cmd.ExecuteReader();
        return row.Read() ? new(row.GetString(0), row.IsDBNull(1) ? null : row.GetString(1), row.GetBoolean(2), row.GetInt64(3)) : null;
    }

    public bool SaveSummary(string url, string summary, string model, DateTimeOffset created, long generation)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO article_summaries (url, summary, model, created_unix)
            SELECT $url, $summary, $model, $created FROM reset_marker
            WHERE id = 1 AND generation = $generation AND EXISTS (SELECT 1 FROM articles WHERE url = $url)
            ON CONFLICT (url) DO UPDATE SET url = excluded.url;
            """;
        cmd.Parameters.AddWithValue("$url", url);
        cmd.Parameters.AddWithValue("$summary", summary);
        cmd.Parameters.AddWithValue("$model", model);
        cmd.Parameters.AddWithValue("$created", created.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$generation", generation);
        return cmd.ExecuteNonQuery() != 0;
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(connectionString);
        try
        {
            db.Open();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }
}

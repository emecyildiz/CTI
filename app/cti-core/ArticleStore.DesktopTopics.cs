using Microsoft.Data.Sqlite;

namespace CtiCore;

internal sealed partial class ArticleStore
{
    // An existing or edited archive must never be changed by the initial topic chooser.
    private const string HasTopicSetupSql = """
        SELECT 1
        WHERE EXISTS (SELECT 1 FROM desktop_topics_pending WHERE id = 1)
          AND NOT EXISTS (SELECT 1 FROM articles)
          AND NOT EXISTS (SELECT 1 FROM source_state WHERE revision <> 0 OR last_attempt IS NOT NULL);
        """;

    internal bool NeedsDesktopTopicSetup()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = HasTopicSetupSql;
        return cmd.ExecuteScalar() is not null;
    }

    // null means the user chose to keep the original defaults.
    internal bool FinishDesktopTopicSetup(IReadOnlyCollection<NewsCategory>? topics)
    {
        if (topics is not null && (topics.Count == 0 || topics.Distinct().Count() != topics.Count
            || topics.Any(topic => !NewsCategories.All.Any(info => info.Category == topic && info.Parent is null))))
            throw new ArgumentException("Expected a selection of reviewed root categories.", nameof(topics));

        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = HasTopicSetupSql;
        if (cmd.ExecuteScalar() is null) return false;

        if (topics is not null)
        {
            cmd.CommandText = """
                UPDATE source_state
                SET enabled = $enabled, automatic = 0, revision = revision + 1
                WHERE source_id = $source AND enabled <> $enabled;
                """;
            var sourceId = cmd.Parameters.Add("$source", SqliteType.Text);
            var enabled = cmd.Parameters.Add("$enabled", SqliteType.Integer);
            foreach (var source in FeedSource.Catalog)
            {
                sourceId.Value = source.Id;
                enabled.Value = topics.Contains(NewsCategories.Root(source.Category).Category);
                cmd.ExecuteNonQuery();
            }
            cmd.Parameters.Clear();
        }

        cmd.CommandText = "DELETE FROM desktop_topics_pending WHERE id = 1;";
        cmd.ExecuteNonQuery();
        tx.Commit();
        return true;
    }
}

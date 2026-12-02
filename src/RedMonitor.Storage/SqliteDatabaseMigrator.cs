using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace RedMonitor.Storage;

/// <summary>
/// Applies versioned, transactional SQLite schema migrations.
/// </summary>
public static partial class SqliteDatabaseMigrator
{
    private sealed record Migration(int Version, string Name, string Sql);

    private static readonly Migration[] Migrations =
    [
        new(
            1,
            "001_InitialSchema",
            """
            CREATE TABLE IF NOT EXISTS applications (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                app_key TEXT NOT NULL UNIQUE,
                process_name TEXT NOT NULL,
                executable_path TEXT NULL,
                publisher TEXT NULL,
                first_seen_utc TEXT NOT NULL,
                last_seen_utc TEXT NOT NULL,
                total_in_bytes INTEGER NOT NULL DEFAULT 0,
                total_out_bytes INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS ix_applications_last_seen ON applications (last_seen_utc DESC);

            CREATE TABLE IF NOT EXISTS network_adapters (
                interface_luid INTEGER PRIMARY KEY,
                interface_index INTEGER NOT NULL,
                name TEXT NOT NULL,
                description TEXT NOT NULL,
                kind INTEGER NOT NULL,
                is_virtual INTEGER NOT NULL,
                last_seen_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS adapter_traffic_buckets (
                bucket_start_utc INTEGER NOT NULL,
                interface_luid INTEGER NOT NULL,
                in_bytes INTEGER NOT NULL,
                out_bytes INTEGER NOT NULL,
                PRIMARY KEY (bucket_start_utc, interface_luid)
            );
            CREATE INDEX IF NOT EXISTS ix_adapter_buckets_time ON adapter_traffic_buckets (bucket_start_utc);

            CREATE TABLE IF NOT EXISTS app_traffic_buckets (
                bucket_start_utc INTEGER NOT NULL,
                app_key TEXT NOT NULL,
                process_name TEXT NOT NULL,
                executable_path TEXT NULL,
                in_bytes INTEGER NOT NULL,
                out_bytes INTEGER NOT NULL,
                includes_estimated INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (bucket_start_utc, app_key)
            );
            CREATE INDEX IF NOT EXISTS ix_app_buckets_time ON app_traffic_buckets (bucket_start_utc);

            CREATE TABLE IF NOT EXISTS connections (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                app_key TEXT NOT NULL,
                protocol INTEGER NOT NULL,
                local_ip TEXT NOT NULL,
                local_port INTEGER NOT NULL,
                remote_ip TEXT NOT NULL,
                remote_port INTEGER NOT NULL,
                state INTEGER NOT NULL,
                first_seen_utc TEXT NOT NULL,
                last_seen_utc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_connections_last_seen ON connections (last_seen_utc DESC);

            CREATE TABLE IF NOT EXISTS alerts (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                created_utc TEXT NOT NULL,
                alert_type TEXT NOT NULL,
                title TEXT NOT NULL,
                message TEXT NOT NULL,
                is_acknowledged INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS ix_alerts_created ON alerts (created_utc DESC);

            CREATE TABLE IF NOT EXISTS firewall_rules (
                id TEXT PRIMARY KEY,
                app_key TEXT NOT NULL,
                executable_path TEXT NOT NULL,
                direction INTEGER NOT NULL,
                action INTEGER NOT NULL,
                enabled INTEGER NOT NULL,
                created_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );
            """)
    ];

    public static async Task MigrateAsync(SqliteConnection connection, ILogger? logger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await using (SqliteCommand pragmaCmd = connection.CreateCommand())
        {
            pragmaCmd.CommandText =
                """
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;
                PRAGMA foreign_keys = ON;
                PRAGMA busy_timeout = 5000;
                """;
            await pragmaCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (SqliteCommand ensureTableCmd = connection.CreateCommand())
        {
            ensureTableCmd.CommandText =
                """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version INTEGER PRIMARY KEY,
                    name TEXT NOT NULL,
                    applied_utc TEXT NOT NULL
                );
                """;
            await ensureTableCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        HashSet<int> applied = [];
        await using (SqliteCommand selectCmd = connection.CreateCommand())
        {
            selectCmd.CommandText = "SELECT version FROM schema_migrations;";
            await using SqliteDataReader reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                applied.Add(reader.GetInt32(0));
            }
        }

        foreach (Migration migration in Migrations)
        {
            if (applied.Contains(migration.Version))
            {
                continue;
            }

            await using SqliteTransaction tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await using (SqliteCommand applyCmd = connection.CreateCommand())
                {
                    applyCmd.Transaction = tx;
                    applyCmd.CommandText = migration.Sql;
                    await applyCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await using (SqliteCommand recordCmd = connection.CreateCommand())
                {
                    recordCmd.Transaction = tx;
                    recordCmd.CommandText =
                        "INSERT INTO schema_migrations (version, name, applied_utc) VALUES ($version, $name, $appliedUtc);";
                    recordCmd.Parameters.AddWithValue("$version", migration.Version);
                    recordCmd.Parameters.AddWithValue("$name", migration.Name);
                    recordCmd.Parameters.AddWithValue("$appliedUtc", DateTimeOffset.UtcNow.ToString("O"));
                    await recordCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                if (logger is not null)
                {
                    LogMigrationApplied(logger, migration.Version, migration.Name);
                }
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied SQLite migration {Version} ({Name}).")]
    private static partial void LogMigrationApplied(ILogger logger, int version, string name);
}

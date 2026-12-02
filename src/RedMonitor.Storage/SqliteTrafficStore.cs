using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using RedMonitor.Core.Abstractions;
using RedMonitor.Core.Models;

namespace RedMonitor.Storage;

/// <summary>
/// Configuration options for <see cref="SqliteTrafficStore"/>.
/// </summary>
public sealed class StorageOptions
{
    public string DatabasePath { get; set; } = GetDefaultDatabasePath();

    public static string GetDefaultDatabasePath()
    {
        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return Path.Combine(programData, "RedMonitor", "redmonitor.db");
    }
}

/// <summary>
/// SQLite-backed implementation of <see cref="ITrafficStore"/> using batched transactions and WAL mode.
/// </summary>
public sealed class SqliteTrafficStore : ITrafficStore, IDisposable
{
    private readonly string _connectionString;
    private readonly string _databasePath;
    private readonly ILogger<SqliteTrafficStore>? _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public SqliteTrafficStore(StorageOptions options, ILogger<SqliteTrafficStore>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.DatabasePath))
        {
            throw new ArgumentException("DatabasePath must not be empty.", nameof(options));
        }

        _databasePath = options.DatabasePath;
        _logger = logger;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
    }

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        string? directory = Path.GetDirectoryName(_databasePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using SqliteConnection connection = new(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await SqliteDatabaseMigrator.MigrateAsync(connection, _logger, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task SaveTrafficBatchAsync(
        IReadOnlyList<AdapterTrafficBucket> adapterBuckets,
        IReadOnlyList<AppTrafficBucket> appBuckets,
        IReadOnlyList<ApplicationIdentity> applications,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(adapterBuckets);
        ArgumentNullException.ThrowIfNull(appBuckets);
        ArgumentNullException.ThrowIfNull(applications);

        if (adapterBuckets.Count == 0 && appBuckets.Count == 0 && applications.Count == 0)
        {
            return;
        }

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using SqliteConnection connection = new(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using SqliteTransaction tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                string nowIso = DateTimeOffset.UtcNow.ToString("O");

                foreach (ApplicationIdentity app in applications)
                {
                    await UpsertApplicationIdentityAsync(connection, tx, app, nowIso, cancellationToken).ConfigureAwait(false);
                }

                foreach (AdapterTrafficBucket bucket in adapterBuckets)
                {
                    await UpsertAdapterBucketAsync(connection, tx, bucket, cancellationToken).ConfigureAwait(false);
                }

                foreach (AppTrafficBucket bucket in appBuckets)
                {
                    await UpsertAppBucketAsync(connection, tx, bucket, nowIso, cancellationToken).ConfigureAwait(false);
                }

                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<UsageTotals> GetUsageTotalsAsync(
        DateTimeOffset utcNow,
        int billingStartDay,
        CancellationToken cancellationToken)
    {
        DateTimeOffset todayStart = new(utcNow.UtcDateTime.Date, TimeSpan.Zero);
        DateTimeOffset monthStart = ComputeBillingCycleStartUtc(utcNow, billingStartDay);

        await using SqliteConnection connection = new(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        (ulong totalIn, ulong totalOut) = await SumAdapterBucketsSinceAsync(connection, 0, cancellationToken).ConfigureAwait(false);
        (ulong todayIn, ulong todayOut) = await SumAdapterBucketsSinceAsync(connection, todayStart.ToUnixTimeSeconds(), cancellationToken).ConfigureAwait(false);
        (ulong monthIn, ulong monthOut) = await SumAdapterBucketsSinceAsync(connection, monthStart.ToUnixTimeSeconds(), cancellationToken).ConfigureAwait(false);

        return new UsageTotals(totalIn, totalOut, todayIn, todayOut, monthIn, monthOut);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<StoredApplicationRecord>> GetApplicationsAsync(CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = new(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText =
            """
            SELECT id, process_name, executable_path, publisher, first_seen_utc, last_seen_utc, total_in_bytes, total_out_bytes
            FROM applications
            ORDER BY (total_in_bytes + total_out_bytes) DESC;
            """;

        List<StoredApplicationRecord> results = [];
        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new StoredApplicationRecord(
                Id: reader.GetInt64(0),
                ProcessName: reader.GetString(1),
                ExecutablePath: reader.IsDBNull(2) ? null : reader.GetString(2),
                Publisher: reader.IsDBNull(3) ? null : reader.GetString(3),
                FirstSeenUtc: DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture),
                LastSeenUtc: DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
                TotalInboundBytes: (ulong)Math.Max(0, reader.GetInt64(6)),
                TotalOutboundBytes: (ulong)Math.Max(0, reader.GetInt64(7))));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AdapterTrafficBucket>> GetAdapterBucketsAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        ulong? interfaceLuid,
        CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = new(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = interfaceLuid.HasValue
            ? """
              SELECT bucket_start_utc, interface_luid, in_bytes, out_bytes
              FROM adapter_traffic_buckets
              WHERE bucket_start_utc >= $from AND bucket_start_utc <= $to AND interface_luid = $luid
              ORDER BY bucket_start_utc ASC;
              """
            : """
              SELECT bucket_start_utc, interface_luid, in_bytes, out_bytes
              FROM adapter_traffic_buckets
              WHERE bucket_start_utc >= $from AND bucket_start_utc <= $to
              ORDER BY bucket_start_utc ASC;
              """;

        cmd.Parameters.AddWithValue("$from", fromUtc.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$to", toUtc.ToUnixTimeSeconds());
        if (interfaceLuid.HasValue)
        {
            cmd.Parameters.AddWithValue("$luid", unchecked((long)interfaceLuid.Value));
        }

        List<AdapterTrafficBucket> results = [];
        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new AdapterTrafficBucket(
                BucketStartUtc: DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(0)),
                InterfaceLuid: unchecked((ulong)reader.GetInt64(1)),
                InboundBytes: (ulong)Math.Max(0, reader.GetInt64(2)),
                OutboundBytes: (ulong)Math.Max(0, reader.GetInt64(3))));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AppTrafficBucket>> GetAppBucketsAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        string? searchFilter,
        CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = new(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        bool hasFilter = !string.IsNullOrWhiteSpace(searchFilter);
        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = hasFilter
            ? """
              SELECT bucket_start_utc, process_name, executable_path, in_bytes, out_bytes, includes_estimated
              FROM app_traffic_buckets
              WHERE bucket_start_utc >= $from AND bucket_start_utc <= $to
                AND (process_name LIKE $filter OR COALESCE(executable_path, '') LIKE $filter)
              ORDER BY bucket_start_utc DESC, (in_bytes + out_bytes) DESC;
              """
            : """
              SELECT bucket_start_utc, process_name, executable_path, in_bytes, out_bytes, includes_estimated
              FROM app_traffic_buckets
              WHERE bucket_start_utc >= $from AND bucket_start_utc <= $to
              ORDER BY bucket_start_utc DESC, (in_bytes + out_bytes) DESC;
              """;

        cmd.Parameters.AddWithValue("$from", fromUtc.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$to", toUtc.ToUnixTimeSeconds());
        if (hasFilter)
        {
            cmd.Parameters.AddWithValue("$filter", $"%{searchFilter!.Trim()}%");
        }

        List<AppTrafficBucket> results = [];
        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new AppTrafficBucket(
                BucketStartUtc: DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(0)),
                ProcessName: reader.GetString(1),
                ExecutablePath: reader.IsDBNull(2) ? null : reader.GetString(2),
                InboundBytes: (ulong)Math.Max(0, reader.GetInt64(3)),
                OutboundBytes: (ulong)Math.Max(0, reader.GetInt64(4)),
                IncludesEstimated: reader.GetInt32(5) != 0));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<DataUsageSettings> GetUsageSettingsAsync(CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = new(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = 'data_usage_settings';";
        object? raw = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);

        if (raw is string json && !string.IsNullOrWhiteSpace(json))
        {
            DataUsageSettings? parsed = JsonSerializer.Deserialize<DataUsageSettings>(json);
            if (parsed is not null)
            {
                return parsed;
            }
        }

        return new DataUsageSettings(
            DailyLimitBytes: 0,
            WeeklyLimitBytes: 0,
            MonthlyLimitBytes: 0,
            BillingCycleStartDay: 1,
            ThresholdPercentages: [50, 75, 90, 100],
            UnusualBandwidthBytesPerSec: 0,
            AlertsEnabled: true,
            SnoozedUntilUtc: null);
    }

    /// <inheritdoc />
    public async Task SaveUsageSettingsAsync(DataUsageSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string json = JsonSerializer.Serialize(settings);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using SqliteConnection connection = new(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText =
                """
                INSERT INTO settings (key, value, updated_utc)
                VALUES ('data_usage_settings', $val, $now)
                ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_utc = excluded.updated_utc;
                """;
            cmd.Parameters.AddWithValue("$val", json);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task AddAlertsAsync(IReadOnlyList<AlertRecord> alerts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        if (alerts.Count == 0)
        {
            return;
        }

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using SqliteConnection connection = new(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using SqliteTransaction tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                foreach (AlertRecord alert in alerts)
                {
                    await using SqliteCommand cmd = connection.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText =
                        """
                        INSERT INTO alerts (created_utc, alert_type, title, message, is_acknowledged)
                        VALUES ($ts, $type, $title, $msg, $ack);
                        """;
                    cmd.Parameters.AddWithValue("$ts", alert.CreatedUtc.ToString("O"));
                    cmd.Parameters.AddWithValue("$type", alert.Type.ToString());
                    cmd.Parameters.AddWithValue("$title", alert.Title);
                    cmd.Parameters.AddWithValue("$msg", alert.Message);
                    cmd.Parameters.AddWithValue("$ack", alert.IsAcknowledged ? 1 : 0);
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AlertRecord>> GetAlertsAsync(int maxCount, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = new(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText =
            """
            SELECT id, created_utc, alert_type, title, message, is_acknowledged
            FROM alerts
            ORDER BY id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(maxCount, 1, 1000));

        List<AlertRecord> results = [];
        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            AlertType type = Enum.TryParse<AlertType>(reader.GetString(2), out AlertType parsed)
                ? parsed
                : AlertType.NewApplication;

            results.Add(new AlertRecord(
                Id: reader.GetInt64(0),
                CreatedUtc: DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture),
                Type: type,
                Title: reader.GetString(3),
                Message: reader.GetString(4),
                IsAcknowledged: reader.GetInt32(5) != 0));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task AcknowledgeAllAlertsAsync(CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using SqliteConnection connection = new(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE alerts SET is_acknowledged = 1 WHERE is_acknowledged = 0;";
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<FirewallRuleRecord>> GetFirewallRulesAsync(CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = new(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText =
            """
            SELECT id, executable_path, direction, action, enabled, created_utc
            FROM firewall_rules
            ORDER BY created_utc DESC;
            """;

        List<FirewallRuleRecord> results = [];
        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new FirewallRuleRecord(
                Id: Guid.Parse(reader.GetString(0)),
                ExecutablePath: reader.GetString(1),
                Direction: (FirewallDirection)reader.GetInt32(2),
                Action: (FirewallAction)reader.GetInt32(3),
                Enabled: reader.GetInt32(4) != 0,
                CreatedUtc: DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture)));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task UpsertFirewallRuleAsync(FirewallRuleRecord rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using SqliteConnection connection = new(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText =
                """
                INSERT INTO firewall_rules (id, app_key, executable_path, direction, action, enabled, created_utc)
                VALUES ($id, $key, $path, $dir, $act, $en, $ts)
                ON CONFLICT(id) DO UPDATE SET
                    executable_path = excluded.executable_path,
                    direction = excluded.direction,
                    action = excluded.action,
                    enabled = excluded.enabled;
                """;
            cmd.Parameters.AddWithValue("$id", rule.Id.ToString("D"));
            cmd.Parameters.AddWithValue("$key", BuildAppKey(Path.GetFileNameWithoutExtension(rule.ExecutablePath), rule.ExecutablePath));
            cmd.Parameters.AddWithValue("$path", rule.ExecutablePath);
            cmd.Parameters.AddWithValue("$dir", (int)rule.Direction);
            cmd.Parameters.AddWithValue("$act", (int)rule.Action);
            cmd.Parameters.AddWithValue("$en", rule.Enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$ts", rule.CreatedUtc.ToString("O"));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task DeleteFirewallRuleAsync(Guid ruleId, CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using SqliteConnection connection = new(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM firewall_rules WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", ruleId.ToString("D"));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<int> PruneOldBucketsAsync(DateTimeOffset olderThanUtc, CancellationToken cancellationToken)
    {
        long cutoff = olderThanUtc.ToUnixTimeSeconds();

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using SqliteConnection connection = new(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            int totalDeleted = 0;
            await using (SqliteCommand cmd1 = connection.CreateCommand())
            {
                cmd1.CommandText = "DELETE FROM adapter_traffic_buckets WHERE bucket_start_utc < $cutoff;";
                cmd1.Parameters.AddWithValue("$cutoff", cutoff);
                totalDeleted += await cmd1.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (SqliteCommand cmd2 = connection.CreateCommand())
            {
                cmd2.CommandText = "DELETE FROM app_traffic_buckets WHERE bucket_start_utc < $cutoff;";
                cmd2.Parameters.AddWithValue("$cutoff", cutoff);
                totalDeleted += await cmd2.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            return totalDeleted;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task BackupDatabaseAsync(string destinationPath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        string? dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await using SqliteConnection source = new(_connectionString);
        await source.OpenAsync(cancellationToken).ConfigureAwait(false);

        string destConnStr = new SqliteConnectionStringBuilder { DataSource = destinationPath }.ToString();
        await using SqliteConnection destination = new(destConnStr);
        await destination.OpenAsync(cancellationToken).ConfigureAwait(false);

        source.BackupDatabase(destination);
    }

    public static string BuildAppKey(string processName, string? executablePath)
    {
        return string.IsNullOrWhiteSpace(executablePath)
            ? $"proc:{processName.ToLowerInvariant()}"
            : $"exe:{executablePath.ToLowerInvariant()}";
    }

    internal static DateTimeOffset ComputeBillingCycleStartUtc(DateTimeOffset utcNow, int billingStartDay)
    {
        int clampedDay = Math.Clamp(billingStartDay, 1, 28);
        DateTime date = utcNow.UtcDateTime.Date;
        if (date.Day >= clampedDay)
        {
            return new DateTimeOffset(new DateTime(date.Year, date.Month, clampedDay, 0, 0, 0, DateTimeKind.Utc));
        }

        DateTime prevMonth = date.AddMonths(-1);
        return new DateTimeOffset(new DateTime(prevMonth.Year, prevMonth.Month, clampedDay, 0, 0, 0, DateTimeKind.Utc));
    }

    private static async Task UpsertApplicationIdentityAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        ApplicationIdentity app,
        string nowIso,
        CancellationToken cancellationToken)
    {
        string appKey = BuildAppKey(app.ProcessName, app.ExecutablePath);

        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO applications (app_key, process_name, executable_path, publisher, first_seen_utc, last_seen_utc, total_in_bytes, total_out_bytes)
            VALUES ($key, $name, $path, $pub, $now, $now, 0, 0)
            ON CONFLICT(app_key) DO UPDATE SET
                process_name = excluded.process_name,
                executable_path = COALESCE(excluded.executable_path, applications.executable_path),
                publisher = COALESCE(excluded.publisher, applications.publisher),
                last_seen_utc = excluded.last_seen_utc;
            """;
        cmd.Parameters.AddWithValue("$key", appKey);
        cmd.Parameters.AddWithValue("$name", app.ProcessName);
        cmd.Parameters.AddWithValue("$path", (object?)app.ExecutablePath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pub", (object?)app.Publisher ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", nowIso);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpsertAdapterBucketAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        AdapterTrafficBucket bucket,
        CancellationToken cancellationToken)
    {
        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO adapter_traffic_buckets (bucket_start_utc, interface_luid, in_bytes, out_bytes)
            VALUES ($ts, $luid, $in, $out)
            ON CONFLICT(bucket_start_utc, interface_luid) DO UPDATE SET
                in_bytes = adapter_traffic_buckets.in_bytes + excluded.in_bytes,
                out_bytes = adapter_traffic_buckets.out_bytes + excluded.out_bytes;
            """;
        cmd.Parameters.AddWithValue("$ts", bucket.BucketStartUtc.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$luid", unchecked((long)bucket.InterfaceLuid));
        cmd.Parameters.AddWithValue("$in", (long)bucket.InboundBytes);
        cmd.Parameters.AddWithValue("$out", (long)bucket.OutboundBytes);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpsertAppBucketAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        AppTrafficBucket bucket,
        string nowIso,
        CancellationToken cancellationToken)
    {
        string appKey = BuildAppKey(bucket.ProcessName, bucket.ExecutablePath);

        await using (SqliteCommand bucketCmd = connection.CreateCommand())
        {
            bucketCmd.Transaction = tx;
            bucketCmd.CommandText =
                """
                INSERT INTO app_traffic_buckets (bucket_start_utc, app_key, process_name, executable_path, in_bytes, out_bytes, includes_estimated)
                VALUES ($ts, $key, $name, $path, $in, $out, $est)
                ON CONFLICT(bucket_start_utc, app_key) DO UPDATE SET
                    in_bytes = app_traffic_buckets.in_bytes + excluded.in_bytes,
                    out_bytes = app_traffic_buckets.out_bytes + excluded.out_bytes,
                    includes_estimated = MAX(app_traffic_buckets.includes_estimated, excluded.includes_estimated);
                """;
            bucketCmd.Parameters.AddWithValue("$ts", bucket.BucketStartUtc.ToUnixTimeSeconds());
            bucketCmd.Parameters.AddWithValue("$key", appKey);
            bucketCmd.Parameters.AddWithValue("$name", bucket.ProcessName);
            bucketCmd.Parameters.AddWithValue("$path", (object?)bucket.ExecutablePath ?? DBNull.Value);
            bucketCmd.Parameters.AddWithValue("$in", (long)bucket.InboundBytes);
            bucketCmd.Parameters.AddWithValue("$out", (long)bucket.OutboundBytes);
            bucketCmd.Parameters.AddWithValue("$est", bucket.IncludesEstimated ? 1 : 0);
            await bucketCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (SqliteCommand appTotalCmd = connection.CreateCommand())
        {
            appTotalCmd.Transaction = tx;
            appTotalCmd.CommandText =
                """
                INSERT INTO applications (app_key, process_name, executable_path, publisher, first_seen_utc, last_seen_utc, total_in_bytes, total_out_bytes)
                VALUES ($key, $name, $path, NULL, $now, $now, $in, $out)
                ON CONFLICT(app_key) DO UPDATE SET
                    last_seen_utc = excluded.last_seen_utc,
                    total_in_bytes = applications.total_in_bytes + excluded.total_in_bytes,
                    total_out_bytes = applications.total_out_bytes + excluded.total_out_bytes;
                """;
            appTotalCmd.Parameters.AddWithValue("$key", appKey);
            appTotalCmd.Parameters.AddWithValue("$name", bucket.ProcessName);
            appTotalCmd.Parameters.AddWithValue("$path", (object?)bucket.ExecutablePath ?? DBNull.Value);
            appTotalCmd.Parameters.AddWithValue("$now", nowIso);
            appTotalCmd.Parameters.AddWithValue("$in", (long)bucket.InboundBytes);
            appTotalCmd.Parameters.AddWithValue("$out", (long)bucket.OutboundBytes);
            await appTotalCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<(ulong InBytes, ulong OutBytes)> SumAdapterBucketsSinceAsync(
        SqliteConnection connection,
        long fromUnixSeconds,
        CancellationToken cancellationToken)
    {
        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText =
            """
            SELECT COALESCE(SUM(in_bytes), 0), COALESCE(SUM(out_bytes), 0)
            FROM adapter_traffic_buckets
            WHERE bucket_start_utc >= $from;
            """;
        cmd.Parameters.AddWithValue("$from", fromUnixSeconds);

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return (
                (ulong)Math.Max(0, reader.GetInt64(0)),
                (ulong)Math.Max(0, reader.GetInt64(1)));
        }

        return (0, 0);
    }

    public void Dispose()
    {
        _writeLock.Dispose();
    }
}

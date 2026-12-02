using System.Globalization;
using System.Text;
using System.Text.Json;
using RedMonitor.Core.Models;

namespace RedMonitor.Core.Services;

/// <summary>
/// Exports application usage and historical traffic buckets to CSV or JSON.
/// </summary>
public static class ReportExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string ExportApplicationsToCsv(IEnumerable<StoredApplicationRecord> applications)
    {
        ArgumentNullException.ThrowIfNull(applications);

        StringBuilder sb = new();
        sb.AppendLine("ProcessName,ExecutablePath,Publisher,FirstSeenUtc,LastSeenUtc,TotalInboundBytes,TotalOutboundBytes");

        foreach (StoredApplicationRecord app in applications)
        {
            sb.Append(EscapeCsv(app.ProcessName)).Append(',')
              .Append(EscapeCsv(app.ExecutablePath ?? string.Empty)).Append(',')
              .Append(EscapeCsv(app.Publisher ?? string.Empty)).Append(',')
              .Append(app.FirstSeenUtc.ToString("O", CultureInfo.InvariantCulture)).Append(',')
              .Append(app.LastSeenUtc.ToString("O", CultureInfo.InvariantCulture)).Append(',')
              .Append(app.TotalInboundBytes.ToString(CultureInfo.InvariantCulture)).Append(',')
              .AppendLine(app.TotalOutboundBytes.ToString(CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }

    public static string ExportAppBucketsToCsv(IEnumerable<AppTrafficBucket> buckets)
    {
        ArgumentNullException.ThrowIfNull(buckets);

        StringBuilder sb = new();
        sb.AppendLine("BucketStartUtc,ProcessName,ExecutablePath,InboundBytes,OutboundBytes,IncludesEstimated");

        foreach (AppTrafficBucket b in buckets)
        {
            sb.Append(b.BucketStartUtc.ToString("O", CultureInfo.InvariantCulture)).Append(',')
              .Append(EscapeCsv(b.ProcessName)).Append(',')
              .Append(EscapeCsv(b.ExecutablePath ?? string.Empty)).Append(',')
              .Append(b.InboundBytes.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(b.OutboundBytes.ToString(CultureInfo.InvariantCulture)).Append(',')
              .AppendLine(b.IncludesEstimated ? "true" : "false");
        }

        return sb.ToString();
    }

    public static string ExportToJson<T>(T data)
    {
        return JsonSerializer.Serialize(data, JsonOptions);
    }

    private static string EscapeCsv(string value)
    {
        if (value.Contains(',', StringComparison.Ordinal) ||
            value.Contains('"', StringComparison.Ordinal) ||
            value.Contains('\n', StringComparison.Ordinal) ||
            value.Contains('\r', StringComparison.Ordinal))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return value;
    }
}

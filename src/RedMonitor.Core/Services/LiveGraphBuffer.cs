namespace RedMonitor.Core.Services;

public sealed record GraphDataPoint(
    DateTimeOffset TimestampUtc,
    double DownloadBytesPerSecond,
    double UploadBytesPerSecond);

/// <summary>
/// Bounded in-memory buffer for live UI traffic graphs supporting pause, resume, and display clear
/// without affecting persisted SQLite history.
/// </summary>
public sealed class LiveGraphBuffer
{
    private readonly int _maxPoints;
    private readonly List<GraphDataPoint> _points = [];

    public LiveGraphBuffer(int maxPoints = 3600)
    {
        if (maxPoints <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPoints), "Max points must be positive.");
        }

        _maxPoints = maxPoints;
    }

    public bool IsPaused { get; private set; }

    public int Count => _points.Count;

    public void Pause() => IsPaused = true;

    public void Resume() => IsPaused = false;

    public void Clear() => _points.Clear();

    public void AddPoint(DateTimeOffset timestampUtc, double downloadBytesPerSecond, double uploadBytesPerSecond)
    {
        if (IsPaused)
        {
            return;
        }

        _points.Add(new GraphDataPoint(timestampUtc, Math.Max(0, downloadBytesPerSecond), Math.Max(0, uploadBytesPerSecond)));
        if (_points.Count > _maxPoints)
        {
            _points.RemoveAt(0);
        }
    }

    public IReadOnlyList<GraphDataPoint> GetWindow(TimeSpan window, DateTimeOffset nowUtc)
    {
        DateTimeOffset cutoff = nowUtc - window;
        return _points.Where(p => p.TimestampUtc >= cutoff).ToList();
    }
}

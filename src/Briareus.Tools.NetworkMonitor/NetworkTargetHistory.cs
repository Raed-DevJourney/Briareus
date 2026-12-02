namespace Briareus.Tools.NetworkMonitor;

/// <summary>Retains raw device observations and independent hourly and daily time-series aggregates.</summary>
internal sealed class NetworkTargetHistory
{
    /// <summary>Gets the maximum number of raw checks retained per device.</summary>
    internal const int RawSampleLimit = 512;

    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);
    private readonly List<NetworkProbeSample> samples = [];
    private readonly Dictionary<DateTimeOffset, NetworkHistoryBucket> hourly = [];
    private readonly Dictionary<DateTimeOffset, NetworkHistoryBucket> daily = [];

    /// <summary>Gets the latest retained device check.</summary>
    internal NetworkProbeSample? Latest => samples.Count == 0 ? null : samples[^1];

    /// <summary>Determines availability from the configured TCP check when one is observed.</summary>
    internal static bool IsAvailable(NetworkProbeSample sample) => sample.ServiceSucceeded ?? sample.PingSucceeded;

    /// <summary>Adds an observation and accounts for elapsed time only when continuity was observed.</summary>
    internal void Record(NetworkProbeSample sample, NetworkProbeSample? previous)
    {
        RestoreSample(sample);
        RecordSample(hourly, sample, Hour);
        RecordSample(daily, sample, Day);
        if (previous is not null)
        {
            RecordInterval(hourly, previous, sample.Timestamp, Hour);
            RecordInterval(daily, previous, sample.Timestamp, Day);
        }
    }

    /// <summary>Restores one raw observation without counting it again in its historical aggregates.</summary>
    internal void RestoreSample(NetworkProbeSample sample)
    {
        if (Latest is { } latest && sample.Timestamp <= latest.Timestamp)
        {
            return;
        }

        samples.Add(sample);
        if (samples.Count > RawSampleLimit)
        {
            samples.RemoveAt(0);
        }
    }

    /// <summary>Restores a saved time bucket after checking its range and aggregate values.</summary>
    internal void RestoreBucket(NetworkHistoryBucket bucket, bool daily)
    {
        var period = daily ? Day : Hour;
        if (bucket.Start != Floor(bucket.Start, period) || bucket.ObservedMilliseconds < 0 ||
            bucket.ObservedMilliseconds > period.TotalMilliseconds || bucket.DownMilliseconds < 0 ||
            bucket.DownMilliseconds > bucket.ObservedMilliseconds || bucket.SampleCount < 0 ||
            bucket.FailedPings < 0 || bucket.FailedPings > bucket.SampleCount || bucket.LatencyCount < 0 ||
            bucket.LatencyCount > bucket.SampleCount || bucket.LatencyTotalMilliseconds < 0)
        {
            return;
        }

        (daily ? this.daily : hourly)[bucket.Start] = bucket;
    }

    /// <summary>Returns a bounded copy of recent raw checks in chronological order.</summary>
    internal IReadOnlyList<NetworkProbeSample> GetRecentSamples(int maximum) =>
        maximum <= 0 ? [] : samples.TakeLast(Math.Min(maximum, RawSampleLimit)).ToArray();

    /// <summary>Returns a chronological copy of one retention tier.</summary>
    internal IReadOnlyList<NetworkHistoryBucket> GetBuckets(bool daily) =>
        (daily ? this.daily : hourly).Values.OrderBy(bucket => bucket.Start).ToArray();

    /// <summary>Computes recent packet loss and jitter plus 30-day observed availability.</summary>
    internal NetworkHistorySummary GetSummary(DateTimeOffset now, int maximumSamples)
    {
        var recent = GetRecentSamples(maximumSamples);
        var roundTrips = recent.Where(sample => sample.PingSucceeded && sample.LatencyMilliseconds.HasValue)
            .Select(sample => sample.LatencyMilliseconds!.Value).ToArray();
        var jitter = roundTrips.Length < 2 ? (double?)null : roundTrips.Zip(roundTrips.Skip(1),
            (previous, current) => Math.Abs((double)current - previous)).Average();
        var packetLoss = recent.Count == 0 ? (double?)null : 100.0 * recent.Count(sample => !sample.PingSucceeded) / recent.Count;
        var earliest = Floor(now.AddDays(-30), Hour);
        var currentHour = Floor(now, Hour);
        var window = hourly.Values.Where(bucket => bucket.Start >= earliest && bucket.Start <= currentHour);
        var observed = 0L;
        var down = 0L;
        foreach (var bucket in window)
        {
            observed += bucket.ObservedMilliseconds;
            down += bucket.DownMilliseconds;
        }

        return new NetworkHistorySummary(jitter, packetLoss, observed == 0 ? null : 100.0 * (observed - down) / observed,
            TimeSpan.FromMilliseconds(down));
    }

    /// <summary>Applies the raw, hourly, and daily retention limits.</summary>
    internal void Trim(DateTimeOffset now)
    {
        var rawCutoff = now.AddDays(-14);
        samples.RemoveAll(sample => sample.Timestamp < rawCutoff);
        TrimBuckets(hourly, Floor(now.AddDays(-30), Hour));
        TrimBuckets(daily, Floor(now.AddDays(-365), Day));
    }

    /// <summary>Counts a raw check in a UTC-aligned time bucket.</summary>
    private static void RecordSample(Dictionary<DateTimeOffset, NetworkHistoryBucket> buckets, NetworkProbeSample sample, TimeSpan period)
    {
        var start = Floor(sample.Timestamp, period);
        var current = buckets.GetValueOrDefault(start) ?? new NetworkHistoryBucket(sample.TargetId, start);
        var latency = sample.PingSucceeded ? sample.LatencyMilliseconds : null;
        buckets[start] = current with
        {
            SampleCount = current.SampleCount + 1,
            FailedPings = current.FailedPings + (sample.PingSucceeded ? 0 : 1),
            LatencyTotalMilliseconds = current.LatencyTotalMilliseconds + (latency ?? 0),
            LatencyCount = current.LatencyCount + (latency.HasValue ? 1 : 0)
        };
    }

    /// <summary>Distributes observed availability time across the UTC bucket boundaries it crosses.</summary>
    private static void RecordInterval(Dictionary<DateTimeOffset, NetworkHistoryBucket> buckets, NetworkProbeSample previous,
        DateTimeOffset end, TimeSpan period)
    {
        var start = previous.Timestamp;
        var isDown = !IsAvailable(previous);
        while (start < end)
        {
            var key = Floor(start, period);
            var nextBoundary = key + period;
            var next = end < nextBoundary ? end : nextBoundary;
            var elapsed = (next - start).Ticks / TimeSpan.TicksPerMillisecond;
            var current = buckets.GetValueOrDefault(key) ?? new NetworkHistoryBucket(previous.TargetId, key);
            buckets[key] = current with
            {
                ObservedMilliseconds = current.ObservedMilliseconds + elapsed,
                DownMilliseconds = current.DownMilliseconds + (isDown ? elapsed : 0)
            };
            start = next;
        }
    }

    /// <summary>Aligns a timestamp to a UTC hour or day.</summary>
    private static DateTimeOffset Floor(DateTimeOffset time, TimeSpan period) =>
        new(time.UtcTicks - time.UtcTicks % period.Ticks, TimeSpan.Zero);

    /// <summary>Removes aggregate rows older than the earliest retained bucket.</summary>
    private static void TrimBuckets(Dictionary<DateTimeOffset, NetworkHistoryBucket> buckets, DateTimeOffset earliest)
    {
        foreach (var key in buckets.Keys.Where(key => key < earliest).ToArray())
        {
            buckets.Remove(key);
        }
    }
}

/// <summary>Collects the derived measurements for one target.</summary>
/// <param name="JitterMilliseconds">The average absolute variation of successful recent ping results.</param>
/// <param name="PacketLossPercent">The fraction of recent checks without an ICMP reply, as a percentage.</param>
/// <param name="AvailabilityPercent">The proportion of observed 30-day time classified as available.</param>
/// <param name="Downtime">The 30-day total of observed downtime.</param>
internal sealed record NetworkHistorySummary(double? JitterMilliseconds, double? PacketLossPercent,
    double? AvailabilityPercent, TimeSpan Downtime);

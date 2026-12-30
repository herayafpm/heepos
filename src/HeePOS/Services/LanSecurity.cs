using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace HeePOS.Services;

/// <summary>
/// Pembatas percobaan gagal per kunci (alamat IP/perangkat) dengan jeda eksponensial.
/// Tidak menyimpan data pribadi; entri kedaluwarsa dibersihkan saat akses berikutnya.
/// </summary>
public sealed class LanRateLimiter
{
    private readonly TimeProvider _clock;
    private readonly int _maxFailures;
    private readonly TimeSpan _window;
    private readonly TimeSpan _baseDelay;
    private readonly TimeSpan _maxDelay;
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Entry
    {
        public int Failures;
        public DateTimeOffset WindowStart;
        public DateTimeOffset BlockedUntil;
    }

    public LanRateLimiter(TimeProvider? clock = null, int maxFailures = 5,
        TimeSpan? window = null, TimeSpan? baseDelay = null, TimeSpan? maxDelay = null)
    {
        _clock = clock ?? TimeProvider.System;
        _maxFailures = Math.Max(1, maxFailures);
        _window = window ?? TimeSpan.FromMinutes(5);
        _baseDelay = baseDelay ?? TimeSpan.FromSeconds(30);
        _maxDelay = maxDelay ?? TimeSpan.FromMinutes(15);
    }

    public bool IsBlocked(string key, out TimeSpan retryAfter)
    {
        var now = _clock.GetUtcNow();
        Prune(now);
        if (_entries.TryGetValue(key, out var entry) && entry.BlockedUntil > now)
        {
            retryAfter = entry.BlockedUntil - now;
            return true;
        }
        retryAfter = TimeSpan.Zero;
        return false;
    }

    public TimeSpan RecordFailure(string key)
    {
        var now = _clock.GetUtcNow();
        Prune(now);
        var entry = _entries.GetOrAdd(key, _ => new Entry { WindowStart = now });
        lock (entry)
        {
            if (now - entry.WindowStart > _window)
            {
                entry.Failures = 0;
                entry.WindowStart = now;
            }
            entry.Failures++;
            if (entry.Failures < _maxFailures)
            {
                entry.BlockedUntil = DateTimeOffset.MinValue;
                return TimeSpan.Zero;
            }
            var exponent = Math.Min(entry.Failures - _maxFailures, 10);
            var delay = TimeSpan.FromMilliseconds(Math.Min(_maxDelay.TotalMilliseconds,
                _baseDelay.TotalMilliseconds * Math.Pow(2, exponent)));
            entry.BlockedUntil = now + delay;
            return delay;
        }
    }

    public void Reset(string key) => _entries.TryRemove(key, out _);

    public static string RemoteKey(IPAddress? address)
        => address?.MapToIPv4().ToString() ?? "unknown";

    private void Prune(DateTimeOffset now)
    {
        if (_entries.Count < 1024) return;
        foreach (var pair in _entries)
        {
            var stale = false;
            lock (pair.Value)
            {
                stale = pair.Value.BlockedUntil <= now && now - pair.Value.WindowStart > _window.Add(_maxDelay);
            }
            if (stale) _entries.TryRemove(pair.Key, out _);
        }
    }
}

/// <summary>
/// Cache jawaban untuk RequestId yang sama dalam jendela waktu terbatas. Permintaan
/// duplikat tidak menjalankan ulang efek samping; jawaban sukses pertama dikembalikan.
/// </summary>
public sealed class LanReplayCache
{
    private readonly TimeProvider _clock;
    private readonly TimeSpan _ttl;
    private readonly int _maxEntries;
    private readonly long _maxBytes;
    private long _totalBytes;
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Entry
    {
        public required LanResponse Response { get; init; }
        public required DateTimeOffset StoredAt { get; init; }
        public required long SizeBytes { get; init; }
    }

    public LanReplayCache(TimeProvider? clock = null, TimeSpan? ttl = null, int maxEntries = 2048,
        long maxBytes = 8L * 1024 * 1024)
    {
        _clock = clock ?? TimeProvider.System;
        _ttl = ttl ?? TimeSpan.FromMinutes(10);
        _maxEntries = Math.Max(16, maxEntries);
        _maxBytes = Math.Max(1024, maxBytes);
    }

    public bool TryGet(string key, out LanResponse? response)
    {
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            Prune(now);
            if (_entries.TryGetValue(key, out var entry))
            {
                response = entry.Response;
                return true;
            }
        }
        response = null;
        return false;
    }

    public void Put(string key, LanResponse response)
    {
        var now = _clock.GetUtcNow();
        var size = EstimateBytes(response);
        if (size > _maxBytes / 2) return;
        lock (_gate)
        {
            Prune(now);
            Remove(key);
            while (_entries.Count >= _maxEntries || _totalBytes + size > _maxBytes)
            {
                var oldest = _entries.OrderBy(pair => pair.Value.StoredAt).First();
                Remove(oldest.Key);
                if (_entries.Count == 0) break;
            }
            _entries[key] = new Entry { Response = response, StoredAt = now, SizeBytes = size };
            _totalBytes += size;
        }
    }

    private void Remove(string key)
    {
        if (_entries.Remove(key, out var removed)) _totalBytes = Math.Max(0, _totalBytes - removed.SizeBytes);
    }

    private static long EstimateBytes(LanResponse response)
    {
        try { return JsonSerializer.SerializeToUtf8Bytes(response).Length; }
        catch { return long.MaxValue; }
    }

    private void Prune(DateTimeOffset now)
    {
        var expired = _entries.Where(pair => now - pair.Value.StoredAt > _ttl)
            .Select(pair => pair.Key).ToList();
        foreach (var key in expired) Remove(key);
    }
}

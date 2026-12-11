using System;
using System.Collections.Concurrent;
using System.Threading;

public class LockLease
{
    public string Doc = "";
    public string Handle = "";
    public string Owner = "";
    public string Token = "";
    public DateTime AcquiredUtc;
    public DateTime ExpiresUtc;
}

public class LockRegistry : IDisposable
{
    private readonly ConcurrentDictionary<string, LockLease> _locks = new();
    private readonly Timer _janitor;
    private readonly int _ttlSeconds;

    public event Action<LockLease>? LockExpired;
    public event Action<LockLease>? LockReleased;

    public LockRegistry(int ttlSeconds = 30, int sweepMs = 5000)
    {
        _ttlSeconds = ttlSeconds;
        _janitor = new Timer(Sweep, null, sweepMs, sweepMs);
    }

    private static string Key(string doc, string handle) => doc + "|" + handle;

    public bool TryAcquire(string doc, string handle, string owner, string token, out LockLease lease, int? ttlSeconds = null)
    {
        lease = null!;
        var now = DateTime.UtcNow;
        var ttl = ttlSeconds ?? _ttlSeconds;
        var candidate = new LockLease
        {
            Doc = doc, Handle = handle, Owner = owner, Token = token,
            AcquiredUtc = now, ExpiresUtc = now.AddSeconds(ttl)
        };
        var key = Key(doc, handle);
        if (_locks.TryGetValue(key, out var existing) && existing.ExpiresUtc > now && existing.Token != token)
            return false;
        _locks[key] = candidate;
        lease = candidate;
        return true;
    }

    public bool Renew(string doc, string handle, string token, int? ttlSeconds = null)
    {
        if (!_locks.TryGetValue(Key(doc, handle), out var lease)) return false;
        if (lease.Token != token) return false;
        lease.ExpiresUtc = DateTime.UtcNow.AddSeconds(ttlSeconds ?? _ttlSeconds);
        return true;
    }

    public void Release(string doc, string handle, string token)
    {
        if (_locks.TryRemove(Key(doc, handle), out var lease) && lease.Token == token)
            LockReleased?.Invoke(lease);
    }

    public bool IsLockedByOther(string doc, string handle, string token)
    {
        return _locks.TryGetValue(Key(doc, handle), out var l)
               && l.ExpiresUtc > DateTime.UtcNow && l.Token != token;
    }

    private void Sweep(object? state)
    {
        var now = DateTime.UtcNow;
        foreach (var kv in _locks)
            if (kv.Value.ExpiresUtc <= now && _locks.TryRemove(kv.Key, out var expired))
                LockExpired?.Invoke(expired);
    }

    public void Dispose() => _janitor.Dispose();
}

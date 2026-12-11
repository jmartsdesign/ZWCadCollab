using System;
using System.Collections.Concurrent;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace ZWCollab
{
    public class HandleLockHeartbeat : IDisposable
    {
        private readonly RelayClient _relay;
        private readonly string _token = Guid.NewGuid().ToString();
        private readonly Timer _timer;
        private readonly ConcurrentDictionary<string, string> _held = new ConcurrentDictionary<string, string>();
        private string _doc;
        private readonly int _heartbeatMs;
        private readonly int _ttlSeconds;

        public event Action<string> LockLost;
        public event Action<string, string> LockDenied;

        public HandleLockHeartbeat(RelayClient relay, string doc, int ttlSeconds = 30, int heartbeatMs = 5000)
        {
            _relay = relay;
            _doc = doc;
            _ttlSeconds = ttlSeconds;
            _heartbeatMs = heartbeatMs;
            _relay.PeerEvent += OnPeerEvent;
            _timer = new Timer(Heartbeat, null, heartbeatMs, heartbeatMs);
        }

        public void SetDoc(string doc) => _doc = doc;

        public bool TryLock(string handle)
        {
            if (_held.ContainsKey(handle)) return true;
            _relay.SendLock(_doc, handle, _ttlSeconds, _token);
            _held[handle] = _token;
            return true;
        }

        public void Unlock(string handle)
        {
            if (_held.TryRemove(handle, out _))
                _relay.SendUnlock(_doc, handle, _token);
        }

        public void UnlockAll()
        {
            foreach (var h in _held.Keys) Unlock(h);
        }

        private void Heartbeat(object state)
        {
            foreach (var handle in _held.Keys)
                _relay.SendLock(_doc, handle, _ttlSeconds, _token, renew: true);
        }

        private void OnPeerEvent(string raw)
        {
            var msg = JObject.Parse(raw);
            var type = msg["type"]?.ToString();
            var handle = msg["payload"]?["handle"]?.ToString();
            if (handle == null) return;
            if (type == "deny")
                LockDenied?.Invoke(handle, msg["payload"]?["by"]?.ToString());
            if ((type == "lock-expired" || type == "lock-lost") && _held.TryRemove(handle, out _))
                LockLost?.Invoke(handle);
        }

        public void Dispose()
        {
            UnlockAll();
            _timer.Dispose();
        }
    }
}

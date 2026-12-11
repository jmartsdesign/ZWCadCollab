using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using ZwSoft.ZwCAD.ApplicationServices;

namespace ZWCollab
{
    public class LockManager : IDisposable
    {
        private const int HeartbeatMs = 5000;
        private const int TtlSeconds = 15;

        private readonly Timer _timer;
        private LockEntry _held;
        private string _collabDir;
        private string _locksPath;
        private Document _doc;

        public LockManager()
        {
            _timer = new Timer(Heartbeat, null, Timeout.Infinite, Timeout.Infinite);
        }

        public bool AttachDocument(Document doc)
        {
            _doc = doc;
            _collabDir = FindUp(Path.GetDirectoryName(doc.Name), "_collab");
            if (_collabDir == null) return false;
            _locksPath = Path.Combine(_collabDir, "locks.json");
            return true;
        }

        private static string FindUp(string start, string marker)
        {
            var d = new DirectoryInfo(start);
            while (d != null)
            {
                if (Directory.Exists(Path.Combine(d.FullName, marker)))
                    return Path.Combine(d.FullName, marker);
                d = d.Parent;
            }
            return null;
        }

        public string DocId(string docPath)
        {
            var root = _collabDir.Substring(0, _collabDir.Length - "_collab".Length);
            var rel = docPath.Substring(root.Length).Replace('\\', '/').TrimStart('/');
            using (var sha = SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(rel)))
                                   .Replace("-", "").Substring(0, 12).ToLowerInvariant();
        }

        public void TryAcquire(Document doc, bool write)
        {
            if (_collabDir == null) { Msg(doc, "Document is not inside a _collab folder."); return; }
            var id = DocId(doc.Name);
            var model = ReadLocks();
            if (model.Locks.TryGetValue(id, out var existing) && existing.Mode == "write"
                && !IsExpired(existing) && existing.Token != _held?.Token)
            {
                Msg(doc, $"Lock active: {existing.User}@{existing.Machine} until {existing.Expires:u}.");
                return;
            }
            var entry = new LockEntry
            {
                Document = doc.Name.Replace('\\', '/'),
                Mode = write ? "write" : "read",
                Token = Guid.NewGuid().ToString(),
                User = Environment.UserName,
                Machine = Environment.MachineName,
                Pid = Process.GetCurrentProcess().Id,
                Acquired = Now(), Heartbeat = Now(), Expires = Now().AddSeconds(TtlSeconds)
            };
            model.Locks[id] = entry;
            if (!WriteLocks(model)) { Msg(doc, "Failed to write locks.json."); return; }
            var check = ReadLocks();
            if (!check.Locks.TryGetValue(id, out var c) || c.Token != entry.Token)
            {
                Msg(doc, "Conflict: another client took the lock. Try again.");
                return;
            }
            _held = entry;
            _timer.Change(HeartbeatMs, HeartbeatMs);
            Msg(doc, $"Lock {entry.Mode} acquired for {entry.Document}.");
        }

        private void Heartbeat(object state)
        {
            if (_held == null || _doc == null) return;
            var id = DocId(_doc.Name);
            var model = ReadLocks();
            if (!model.Locks.TryGetValue(id, out var e) || e.Token != _held.Token)
            {
                _held = null;
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
                Msg(_doc, "WARNING: file lock lost (another client took over).");
                return;
            }
            e.Heartbeat = Now();
            e.Expires = Now().AddSeconds(TtlSeconds);
            WriteLocks(model);
        }

        public void Release(Document doc)
        {
            if (_held == null) return;
            var id = DocId(doc.Name);
            var model = ReadLocks();
            if (model.Locks.TryGetValue(id, out var e) && e.Token == _held.Token)
                model.Locks.Remove(id);
            WriteLocks(model);
            _held = null;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            Msg(doc, "Lock released.");
        }

        public void ReleaseIfHeld(string fileName)
        {
            if (_held != null && _doc != null &&
                string.Equals(_doc.Name.Replace('\\', '/'), fileName.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase))
                Release(_doc);
        }

        public void ShowStatus(Document doc)
        {
            var model = ReadLocks();
            if (model.Locks.Count == 0) { Msg(doc, "No active locks."); return; }
            foreach (var kv in model.Locks)
                Msg(doc, $"{kv.Key}: {kv.Value.Mode} by {kv.Value.User}@{kv.Value.Machine} expires {kv.Value.Expires:u}");
        }

        private LocksModel ReadLocks()
        {
            try
            {
                if (_locksPath != null && File.Exists(_locksPath))
                    return JsonConvert.DeserializeObject<LocksModel>(File.ReadAllText(_locksPath)) ?? new LocksModel();
            }
            catch { }
            return new LocksModel();
        }

        private bool WriteLocks(LocksModel m)
        {
            try
            {
                var tmp = _locksPath + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(m, Formatting.Indented));
                File.Copy(tmp, _locksPath, true);
                File.Delete(tmp);
                return true;
            }
            catch { return false; }
        }

        private static bool IsExpired(LockEntry e) => DateTime.UtcNow > e.Expires;
        private static DateTime Now() => DateTime.UtcNow;
        private static void Msg(Document d, string m) => d?.Editor.WriteMessage("\n" + m + "\n");

        public void Dispose() => _timer.Dispose();
    }
}

using ZwSoft.ZwCAD.ApplicationServices;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.EditorInput;
using ZwSoft.ZwCAD.Runtime;

namespace ZWCollab
{
    public class CollabExtension : IExtensionApplication
    {
        private LockManager _lockManager;
        private RelayClient _relay;
        private HandleLockHeartbeat _handleLocks;
        private OpApplier _applier;

        public void Initialize()
        {
            _lockManager = new LockManager();
            _relay = new RelayClient();
            _handleLocks = new HandleLockHeartbeat(_relay, doc: "");
            _applier = new OpApplier(_relay);

            var dm = Application.DocumentManager;
            dm.DocumentActivated += (s, e) => OnDocActivated(e.Document);
            dm.DocumentDestroyed += (s, e) => _lockManager.ReleaseIfHeld(e.FileName);
            Application.Idle += (s, e) => _applier.PumpEvents();

            var ed = dm.MdiActiveDocument?.Editor;
            if (ed != null)
            {
                ed.SelectionAdded += (s, e) =>
                {
                    if (_applier.ApplyingRemote) return;
                    foreach (var id in e.AddedObjects)
                        _handleLocks.TryLock(HandleOf(dm.MdiActiveDocument, (ObjectId)id));
                };
                ed.SelectionRemoved += (s, e) =>
                {
                    if (_applier.ApplyingRemote) return;
                    foreach (var id in e.RemovedObjects)
                        _handleLocks.Unlock(HandleOf(dm.MdiActiveDocument, (ObjectId)id));
                };
            }
        }

        private static string HandleOf(Document doc, ObjectId id)
        {
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var handle = tr.GetObject(id, OpenMode.ForRead).Handle.ToString();
                tr.Commit();
                return handle;
            }
        }

        public void Terminate()
        {
            _lockManager?.Dispose();
            _handleLocks?.Dispose();
            _relay?.Dispose();
        }

        private void OnDocActivated(Document doc)
        {
            _lockManager.AttachDocument(doc);
            _applier.AttachDocument(doc);
        }

        [CommandMethod("ZWCOLLAB")]
        public void ZWCollab()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            var opts = new PromptKeywordOptions("\nZWCollab [Status/Lock/Unlock/Connect/Join]");
            foreach (var k in new[] { "Status", "Lock", "Unlock", "Connect", "Join" })
                opts.Keywords.Add(k);
            opts.AllowNone = true;
            var res = ed.GetKeywords(opts);
            if (res.Status != PromptStatus.OK) return;
            switch (res.StringResult)
            {
                case "Status": _lockManager.ShowStatus(doc); break;
                case "Lock": _lockManager.TryAcquire(doc, true); break;
                case "Unlock": _lockManager.Release(doc); break;
                case "Connect": _relay.ConnectFromConfig(doc); break;
                case "Join": _applier.JoinDocument(doc); break;
            }
        }
    }
}

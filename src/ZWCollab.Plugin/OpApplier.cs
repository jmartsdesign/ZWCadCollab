using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using ZwSoft.ZwCAD.ApplicationServices;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.Geometry;

namespace ZWCollab
{
    public class OpApplier
    {
        private readonly RelayClient _relay;
        private readonly ConcurrentQueue<JObject> _pending = new ConcurrentQueue<JObject>();
        private readonly Dictionary<string, ObjectId> _lidMap = new Dictionary<string, ObjectId>();
        private Document _doc;
        private string _docId;
        private string _collabDir;
        private long _seq;

        public bool ApplyingRemote { get; private set; }

        public OpApplier(RelayClient relay)
        {
            _relay = relay;
            _relay.OpReceived += msg => _pending.Enqueue(msg);
        }

        public void AttachDocument(Document doc)
        {
            _doc = doc;
            var dir = Path.GetDirectoryName(doc.Name);
            var d = new DirectoryInfo(dir);
            while (d != null && !Directory.Exists(Path.Combine(d.FullName, "_collab"))) d = d.Parent;
            _collabDir = d == null ? null : Path.Combine(d.FullName, "_collab");
            _docId = _collabDir == null ? null : OpSerializer.DocId(doc.Name, _collabDir);
            RebuildLidMap();
        }

        public void JoinDocument(Document doc)
        {
            AttachDocument(doc);
            if (_docId == null) { Msg("Not a _collab document."); return; }
            _relay.SendJoin(_docId);
            ReplayOps();
        }

        private void RebuildLidMap()
        {
            _lidMap.Clear();
            if (_doc == null) return;
            using (var tr = _doc.Database.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(_doc.Database.CurrentSpaceId, OpenMode.ForRead);
                foreach (ObjectId id in ms)
                {
                    var obj = tr.GetObject(id, OpenMode.ForRead);
                    if (obj.XData == null) continue;
                    var arr = OpSerializer.ToList(obj.XData);
                    for (int i = 1; i < arr.Count; i++)
                        if (arr[i].TypeCode == (int)DxfCode.Text && arr[i - 1].Value as string == OpSerializer.AppName)
                            _lidMap[arr[i].Value.ToString()] = id;
                }
                tr.Commit();
            }
        }

        public void EmitLocalOp(string op, Entity e)
        {
            if (_docId == null || !_relay.IsConnected) return;
            var lid = OpSerializer.EnsureLid(e);
            var msg = OpSerializer.SerializeOp(op, lid, e, ++_seq);
            var payload = msg["payload"] as JObject;
            payload["doc"] = _docId;
            payload["from"] = Environment.MachineName;
            payload["ts"] = DateTime.UtcNow;
            _relay.SendOp(_docId, _seq, op, lid, payload["handle"].ToString(),
                          payload["etype"].ToString(), payload["data"]);
            PersistOp(payload);
        }

        private void PersistOp(JObject payload)
        {
            if (_collabDir == null) return;
            var opsDir = Path.Combine(_collabDir, "ops");
            Directory.CreateDirectory(opsDir);
            var file = Path.Combine(opsDir, $"{payload["seq"]:D6}-{Environment.MachineName}.json");
            File.WriteAllText(file, payload.ToString());
        }

        private void ReplayOps()
        {
            if (_collabDir == null) return;
            var opsDir = Path.Combine(_collabDir, "ops");
            if (!Directory.Exists(opsDir)) return;
            var files = Directory.GetFiles(opsDir, "*.json")
                .Select(f => new { File = f, Msg = JObject.Parse(File.ReadAllText(f)) })
                .OrderBy(x => x.Msg["ts"]?.ToString()).ThenBy(x => x.Msg["from"]?.ToString())
                .ToList();
            foreach (var f in files) ApplyOp(f.Msg);
        }

        public void PumpEvents()
        {
            while (_pending.TryDequeue(out var msg)) ApplyOp(msg["payload"] as JObject ?? msg);
        }

        public void ApplyOp(JObject p)
        {
            if (_doc == null) return;
            ApplyingRemote = true;
            try
            {
                var lid = p["lid"]?.ToString();
                using (var tr = _doc.Database.TransactionManager.StartTransaction())
                {
                    var btr = (BlockTableRecord)tr.GetObject(_doc.Database.CurrentSpaceId, OpenMode.ForWrite);
                    switch (p["op"]?.ToString())
                    {
                        case "delete":
                            if (lid != null && _lidMap.TryGetValue(lid, out var oldId) && !oldId.IsErased)
                                tr.GetObject(oldId, OpenMode.ForWrite).Erase();
                            break;
                        case "add":
                        {
                            var e = CreateEntity(p);
                            if (e == null) break;
                            ApplyProps(e, p["props"] as JObject);
                            e.XData = new ResultBuffer(
                                new TypedValue((int)DxfCode.ExtendedDataRegAppName, OpSerializer.AppName),
                                new TypedValue((int)DxfCode.Text, lid));
                            btr.AppendEntity(e);
                            tr.AddNewlyCreatedDBObject(e, true);
                            if (lid != null) _lidMap[lid] = e.ObjectId;
                            break;
                        }
                        case "modify":
                            if (lid != null && _lidMap.TryGetValue(lid, out var id))
                            {
                                var e = (Entity)tr.GetObject(id, OpenMode.ForWrite);
                                ApplyProps(e, p["props"] as JObject);
                                ApplyGeometry(e, p["data"] as JObject);
                            }
                            break;
                    }
                    tr.Commit();
                }
                _doc.Editor.Regen();
            }
            finally { ApplyingRemote = false; }
        }

        private Entity CreateEntity(JObject p)
        {
            switch (p["etype"]?.ToString())
            {
                case "Line": return new Line(P(p["data"]["start"]), P(p["data"]["end"]));
                case "Circle": return new Circle(P(p["data"]["center"]), V(p["data"]["normal"]), (double)p["data"]["radius"]);
                case "Arc": return new Arc(P(p["data"]["center"]), V(p["data"]["normal"]), (double)p["data"]["radius"], (double)p["data"]["start"], (double)p["data"]["end"]);
                case "DBText":
                {
                    var t = new DBText { TextString = (string)p["data"]["text"], Position = P(p["data"]["pos"]),
                                        Height = (double)p["data"]["height"], Rotation = (double)p["data"]["rot"] };
                    return t;
                }
                case "MText":
                {
                    var m = new MText { Contents = (string)p["data"]["contents"], Location = P(p["data"]["pos"]),
                                       TextHeight = (double)p["data"]["height"] };
                    return m;
                }
                case "BlockReference":
                {
                    var db = _doc.Database;
                    var bt = (BlockTable)db.TransactionManager.StartTransaction().GetObject(db.BlockTableId, OpenMode.ForRead);
                    return null;
                }
                default: return null;
            }
        }

        private void ApplyProps(Entity e, JObject props)
        {
            if (props == null) return;
            e.Layer = (string)props["layer"] ?? e.Layer;
            if (props["color"] != null) e.Color = ZwSoft.ZwCAD.Colors.Color.FromColorIndex(ZwSoft.ZwCAD.Colors.ColorMethod.ByLayer, (short)props["color"]);
            if (props["linetype"] != null) e.Linetype = (string)props["linetype"];
            if (props["lineweight"] != null) e.LineWeight = (LineWeight)(int)props["lineweight"];
            if (props["ltScale"] != null) e.LinetypeScale = (double)props["ltScale"];
            if (props["visible"] != null) e.Visible = (bool)props["visible"];
        }

        private void ApplyGeometry(Entity e, JObject data)
        {
            if (data == null) return;
            switch (e)
            {
                case Line l when data["start"] != null:
                    l.StartPoint = P(data["start"]); l.EndPoint = P(data["end"]); break;
                case Circle c when data["center"] != null:
                    c.Center = P(data["center"]); c.Radius = (double)data["radius"]; break;
            }
        }

        private static Point3d P(JToken t) => new Point3d((double)t[0], (double)t[1], (double)t[2]);
        private static Vector3d V(JToken t) => new Vector3d((double)t[0], (double)t[1], (double)t[2]);
        private void Msg(string m) => _doc?.Editor.WriteMessage("\n" + m + "\n");
    }
}

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.Geometry;

namespace ZWCollab
{
    public static class OpSerializer
    {
        public const string AppName = "ZWCOLLAB";

        public static List<TypedValue> ToList(ResultBuffer rb)
        {
            var list = new List<TypedValue>();
            foreach (TypedValue tv in rb) list.Add(tv);
            return list;
        }

        public static string EnsureLid(DBObject obj)
        {
            if (obj.XData != null)
            {
                var arr = ToList(obj.XData);
                for (int i = 1; i < arr.Count; i++)
                    if (arr[i].TypeCode == (int)DxfCode.Text && arr[i - 1].Value as string == AppName)
                        return arr[i].Value.ToString();
            }
            var lid = Guid.NewGuid().ToString();
            obj.XData = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, AppName),
                new TypedValue((int)DxfCode.Text, lid));
            return lid;
        }

        public static JObject SerializeOp(string op, string lid, Entity e, long seq)
        {
            return new JObject
            {
                ["type"] = "op",
                ["payload"] = new JObject
                {
                    ["seq"] = seq,
                    ["op"] = op,
                    ["lid"] = lid,
                    ["handle"] = e.Handle.ToString(),
                    ["space"] = e.BlockName == "*Model_Space" ? "Model" : "Paper",
                    ["etype"] = e.GetType().Name,
                    ["props"] = new JObject
                    {
                        ["layer"] = e.Layer,
                        ["color"] = e.Color.ColorIndex,
                        ["linetype"] = e.Linetype,
                        ["lineweight"] = (int)e.LineWeight,
                        ["ltScale"] = e.LinetypeScale,
                        ["visible"] = e.Visible
                    },
                    ["data"] = SerializeGeometry(e)
                }
            };
        }

        private static JObject SerializeGeometry(Entity e)
        {
            switch (e)
            {
                case Line l:
                    return new JObject { ["start"] = P3(l.StartPoint), ["end"] = P3(l.EndPoint) };
                case Circle c:
                    return new JObject { ["center"] = P3(c.Center), ["radius"] = c.Radius, ["normal"] = V3(c.Normal) };
                case Arc a:
                    return new JObject { ["center"] = P3(a.Center), ["radius"] = a.Radius,
                                         ["start"] = a.StartAngle, ["end"] = a.EndAngle, ["normal"] = V3(a.Normal) };
                case Polyline pl:
                    var pts = new JArray();
                    for (int i = 0; i < pl.NumberOfVertices; i++)
                    {
                        var p = pl.GetPoint2dAt(i);
                        pts.Add(new JArray(p.X, p.Y, pl.GetBulgeAt(i)));
                    }
                    return new JObject { ["closed"] = pl.Closed, ["verts"] = pts };
                case DBText t:
                    return new JObject { ["text"] = t.TextString, ["pos"] = P3(t.Position),
                                         ["height"] = t.Height, ["rot"] = t.Rotation, ["style"] = SymbolName(t.Database, t.TextStyle) };
                case MText m:
                    return new JObject { ["contents"] = m.Contents, ["pos"] = P3(m.Location),
                                         ["height"] = m.TextHeight, ["style"] = SymbolName(m.Database, m.TextStyleId) };
                case BlockReference br:
                    return new JObject { ["block"] = br.Name, ["pos"] = P3(br.Position),
                                         ["scale"] = br.ScaleFactors.X, ["rot"] = br.Rotation };
                default:
                    return new JObject { ["unsupported"] = e.GetType().Name };
            }
        }

        private static JArray P3(Point3d p) => new JArray(p.X, p.Y, p.Z);
        private static JArray V3(Vector3d v) => new JArray(v.X, v.Y, v.Z);

        private static string SymbolName(Database db, ObjectId id)
        {
            if (id.IsNull) return "Standard";
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var obj = tr.GetObject(id, OpenMode.ForRead);
                var name = obj is SymbolTableRecord rec ? rec.Name : id.ToString();
                tr.Commit();
                return name;
            }
        }

        public static string DocId(string docPath, string collabDir)
        {
            var root = collabDir.Substring(0, collabDir.Length - "_collab".Length);
            var rel = docPath.Substring(root.Length).Replace('\\', '/').TrimStart('/');
            using (var sha = SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(rel)))
                                   .Replace("-", "").Substring(0, 12).ToLowerInvariant();
        }
    }
}

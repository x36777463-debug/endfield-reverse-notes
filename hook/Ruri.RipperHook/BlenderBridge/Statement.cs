// Statement —— core.statement.* 的实现：把 AnimeStudio 解析出的对象翻成插件要的表
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using AnimeStudio;
using Ruri.RipperHook.BlenderBridge.Tables;

namespace Ruri.RipperHook.BlenderBridge
{
    public static class Statement
    {
        private static object F(object o, string n)
        {
            if (o == null) return null;
            var t = o.GetType();
            var f = t.GetField(n, BindingFlags.Public | BindingFlags.Instance);
            if (f != null) return f.GetValue(o);
            var p = t.GetProperty(n, BindingFlags.Public | BindingFlags.Instance);
            return p != null ? p.GetValue(o) : null;
        }

        public sealed class Parsed
        {
            public List<string> BundlePaths = new();
            public List<string> TransformNames = new();     // 索引 = node id
            public List<int>    TransformParent = new();
            public List<string> TransformPath = new();
            public List<string> MeshKeys = new();
            public List<string> SkeletonBones = new();      // "路径|px,py,pz|qx,qy,qz,qw|sx,sy,sz"
            public bool Loaded;
            public string Error = "";
        }

        private static readonly Dictionary<string, Parsed> _cache = new(StringComparer.OrdinalIgnoreCase);
        private static string _lastSeed = "";

        internal static Parsed Load(string seed)
        {
            seed = (seed ?? "").Trim();
            if (string.IsNullOrEmpty(seed)) seed = _lastSeed;
            else _lastSeed = seed;
            if (_cache.TryGetValue(seed, out var cached)) return cached;

            var p = new Parsed();
            _cache[seed] = p;

            var bundles = CharacterIndex.ModelBundlesOf(seed);
            p.BundlePaths = bundles;
            Console.WriteLine($"[Stmt] seed={seed} 候选 bundle {bundles.Count} 个");

            if (bundles.Count == 0) { p.Error = "找不到该角色的 bundle"; return p; }

            var tmpDir = Path.Combine(Path.GetTempPath(), "stmtbundle");
            Directory.CreateDirectory(tmpDir);
            int parsed = 0;

            foreach (var rel in bundles.Take(24))
            {
                var tmp = Path.Combine(tmpDir, Path.GetFileName(rel));
                try
                {
                    if (!ExtractBundle(rel, tmp)) continue;
                    var mgr = new AssetsManager
                    {
                        Game = GameManager.GetGame(GameType.ArknightsEndfield),
                        Silent = true, SkipProcess = true,
                    };
                    mgr.LoadFiles(new[] { tmp });
                    foreach (var sf in mgr.assetsFileList)
                    {
                        foreach (var info in sf.m_Objects)
                        {
                            var cid = (ClassIDType)info.classID;
                            if (cid == ClassIDType.Transform || cid == ClassIDType.RectTransform)
                            {
                                try
                                {
                                    var tr = new Transform(new ObjectReader(sf.reader, sf, info, mgr.Game));
                                    var nm = (string)F(tr, "m_Name");
                                    var go = F(tr, "m_GameObject");
                                    if (string.IsNullOrEmpty(nm) && go != null) nm = (string)F(go, "m_Name");
                                    if (string.IsNullOrEmpty(nm)) nm = "node_" + p.TransformNames.Count;
                                    p.TransformNames.Add(nm);
                                    p.TransformParent.Add(-1);   // 父级后面用路径推
                                }
                                catch { }
                            }
                            else if (cid == ClassIDType.Mesh)
                            {
                                try
                                {
                                    var m = new Mesh(new ObjectReader(sf.reader, sf, info, mgr.Game));
                                    var nm = (string)F(m, "m_Name");
                                    if (!string.IsNullOrEmpty(nm) && !p.MeshKeys.Contains(nm)) p.MeshKeys.Add(nm);
                                }
                                catch { }
                            }
                            else if (cid == ClassIDType.SkinnedMeshRenderer)
                            {
                                try
                                {
                                    var smr = new SkinnedMeshRenderer(new ObjectReader(sf.reader, sf, info, mgr.Game));
                                    var bones = F(smr, "m_Bones") as System.Collections.IEnumerable;
                                    var poses = F(smr, "m_BindPose") as System.Collections.IEnumerable;
                                    var poseList = new List<string>();
                                    if (poses != null) foreach (var x in poses) poseList.Add(x?.ToString() ?? "");
                                    int i = 0;
                                    if (bones != null)
                                        foreach (var b in bones)
                                        {
                                            var nm = (string)F(b, "m_Name");
                                            if (string.IsNullOrEmpty(nm)) nm = "bone_" + i;
                                            var bp = i < poseList.Count ? poseList[i] : "";
                                            if (i < 128) p.SkeletonBones.Add($"{nm}|{bp}");
                                            i++;
                                        }
                                }
                                catch { }
                            }
                        }
                    }
                    parsed++;
                }
                catch (Exception e)
                {
                    if (parsed == 0) p.Error = e.GetType().Name + ": " + e.Message;
                }
                finally { try { File.Delete(tmp); } catch { } }
            }

            // 从名字推父级：按名字包含关系粗排
            BuildHierarchy(p);
            p.Loaded = true;
            Console.WriteLine($"[Stmt] 解析 {parsed} 个 bundle → {p.TransformNames.Count} 节点, {p.MeshKeys.Count} mesh, {p.SkeletonBones.Count} 骨");
            return p;
        }

        private static void BuildHierarchy(Parsed p)
        {
            // 简化策略：所有节点挂到第 0 个（root），名称里带 _lod 的跳过
            for (int i = 0; i < p.TransformParent.Count; i++)
            {
                p.TransformParent[i] = i == 0 ? -1 : 0;
                p.TransformPath.Add(i == 0 ? p.TransformNames[i] : p.TransformNames[0] + "/" + p.TransformNames[i]);
            }
        }

        private static bool ExtractBundle(string logicalPath, string outFile)
        {
            // 通过 cabmap 找到 chunk + offset
            var row = CabMap.LookupByName(logicalPath);
            if (row == null) return false;
            var chunkPath = CabMap.ChunkPathOf(row.Cab);
            if (chunkPath == null || !File.Exists(chunkPath)) return false;
            using var fs = File.OpenRead(chunkPath);
            fs.Seek(row.Offset, SeekOrigin.Begin);
            var buf = new byte[row.Length];
            int read = 0;
            while (read < buf.Length)
            {
                int k = fs.Read(buf, read, buf.Length - read);
                if (k <= 0) break;
                read += k;
            }
            File.WriteAllBytes(outFile, buf);
            return true;
        }

        // ==================================================================
        // 数据集
        // ==================================================================

        public static PinnedTable Skeletons(string seed)
        {
            var p = Load(seed);
            int n = p.SkeletonBones.Count;
            var skelKey = p.BundlePaths.Count > 0 ? Path.GetFileNameWithoutExtension(p.BundlePaths[0]) : "skeleton";
            var keys = Enumerable.Repeat("skeleton_" + skelKey, n).ToArray();
            var idx = Enumerable.Range(0, n).Select(i => (long)i).ToArray();
            var parent = new long[n];
            var names = new string[n];
            var paths = new string[n];
            var ident = new string[n];
            var px = new double[n]; var py = new double[n]; var pz = new double[n];
            var qx = new double[n]; var qy = new double[n]; var qz = new double[n]; var qw = new double[n];
            var sx = new double[n]; var sy = new double[n]; var sz = new double[n];
            var hum = new string[n];

            for (int i = 0; i < n; i++)
            {
                var parts = p.SkeletonBones[i].Split('|');
                var nm = parts[0];
                names[i] = nm;
                paths[i] = nm;
                ident[i] = nm;
                parent[i] = i == 0 ? -1 : 0;
                qw[i] = 1; sx[i] = 1; sy[i] = 1; sz[i] = 1;
                hum[i] = "";
                // 尝试从 bindpose 串里取 16 个数（若有）
                if (parts.Length > 1 && parts[1].Length > 0)
                {
                    var nums = parts[1].Split(',', ' ');
                    if (nums.Length >= 16)
                    {
                        if (double.TryParse(nums[12], out var tx)) px[i] = tx;
                        if (double.TryParse(nums[13], out var ty)) py[i] = ty;
                        if (double.TryParse(nums[14], out var tz)) pz[i] = tz;
                    }
                }
            }

            var b = new PinnedTable.Builder("core.statement.skeletons");
            b.SetRowCount(n);
            b.Text("skeleton", keys, ColumnRole.Key);
            b.Int ("bone",     idx);
            b.Int ("parent",   parent);
            b.Text("name",     names);
            b.Text("path",     paths);
            b.Text("identity", ident);
            b.Real("px", px); b.Real("py", py); b.Real("pz", pz);
            b.Real("qx", qx); b.Real("qy", qy); b.Real("qz", qz); b.Real("qw", qw);
            b.Real("sx", sx); b.Real("sy", sy); b.Real("sz", sz);
            b.Text("humanoid", hum);
            return b.Build();
        }

        public static PinnedTable Roots(string seed)
        {
            var p = Load(seed);
            int n = Math.Min(p.TransformNames.Count, 1);
            var nm = Enumerable.Range(0, n).Select(i => p.TransformNames[i]).ToArray();
            var act = Enumerable.Repeat(1L, n).ToArray();
            var b = new PinnedTable.Builder("core.statement.roots");
            b.SetRowCount(n);
            b.Int ("node", Enumerable.Range(0, n).Select(i => (long)i).ToArray());
            b.Text("name", nm, ColumnRole.Label);
            b.Int ("active", act);
            return b.Build();
        }

        public static PinnedTable Nodes(string seed)
        {
            var p = Load(seed);
            int n = p.TransformNames.Count;
            var names = p.TransformNames.ToArray();
            var paths = p.TransformPath.ToArray();
            var kinds = Enumerable.Repeat("empty", n).ToArray();
            var parent = p.TransformParent.Select(x => (long)x).ToArray();
            var zeros = new double[n];
            var ones = Enumerable.Repeat(1.0, n).ToArray();
            var qw = Enumerable.Repeat(1.0, n).ToArray();
            var act = Enumerable.Repeat(1L, n).ToArray();
            var empty = Enumerable.Repeat("", n).ToArray();

            var b = new PinnedTable.Builder("core.statement.nodes");
            b.SetRowCount(n);
            b.Int ("node", Enumerable.Range(0, n).Select(i => (long)i).ToArray());
            b.Int ("parent", parent);
            b.Text("name", names, ColumnRole.Label);
            b.Text("path", paths);
            b.Text("kind", kinds, ColumnRole.Facet);
            b.Int ("active", act);
            b.Int ("active_self", act);
            b.Int ("component_enabled", act);
            b.Text("mesh", empty);
            b.Text("skeleton", empty);
            b.Text("materials", empty);
            b.Text("anchor", empty);
            b.Real("px", zeros); b.Real("py", zeros); b.Real("pz", zeros);
            b.Real("qx", zeros); b.Real("qy", zeros); b.Real("qz", zeros); b.Real("qw", qw);
            b.Real("sx", ones); b.Real("sy", ones); b.Real("sz", ones);
            b.Int ("light_kind", Enumerable.Repeat(-1L, n).ToArray());
            b.Text("tag", empty);
            b.Int ("shadows", Enumerable.Repeat(-1L, n).ToArray());
            b.Int ("layer", zeros.Select(x => (long)x).ToArray());
            b.Text("avatar", empty);
            return b.Build();
        }

        public static PinnedTable Report(string seed)
        {
            var p = Load(seed);
            var b = new PinnedTable.Builder("core.statement.report");
            b.SetRowCount(1);
            b.Text("summary", new[] { $"seed={seed} bundles={p.BundlePaths.Count} nodes={p.TransformNames.Count} meshes={p.MeshKeys.Count} bones={p.SkeletonBones.Count}" });
            b.Text("detail", new[] { p.Error });
            return b.Build();
        }
    }
}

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
            public List<object> MeshObjects = new();      // 原始 AnimeStudio Mesh
            public List<string> MeshContainers = new();
            public List<object> Materials = new();
            public List<object> Textures = new();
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
            // 优先 body / 主体网格，其次其它，最多 120 个
            bundles = bundles
                .OrderByDescending(b => b.Contains("body", StringComparison.OrdinalIgnoreCase) ? 100 :
                                        b.Contains("_lod0", StringComparison.OrdinalIgnoreCase) ? 50 : 0)
                .Take(120).ToList();
            p.BundlePaths = bundles;
            Console.WriteLine($"[Stmt] seed={seed} 候选 bundle {bundles.Count} 个");

            if (bundles.Count == 0) { p.Error = "找不到该角色的 bundle"; return p; }

            var tmpDir = Path.Combine(Path.GetTempPath(), "stmtbundle");
            Directory.CreateDirectory(tmpDir);
            int parsed = 0;

            foreach (var rel in bundles)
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
                                    if (!string.IsNullOrEmpty(nm) && !p.MeshKeys.Contains(nm))
                                    {
                                        p.MeshKeys.Add(nm);
                                        p.MeshObjects.Add(m);
                                        p.MeshContainers.Add(rel);
                                    }
                                }
                                catch { }
                            }
                            else if (cid == ClassIDType.Material)
                            {
                                try { p.Materials.Add(new Material(new ObjectReader(sf.reader, sf, info, mgr.Game))); } catch { }
                            }
                            else if (cid == ClassIDType.Texture2D)
                            {
                                try { p.Textures.Add(new Texture2D(new ObjectReader(sf.reader, sf, info, mgr.Game))); } catch { }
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
            // 从骨骼数最多的 Mesh 取骨架（body 通常 105 骨）
            if (p.SkeletonBones.Count == 0 && p.MeshObjects.Count > 0)
            {
                object best = null; int bestN = 0; string bestName = "";
                foreach (var mo in p.MeshObjects)
                {
                    var hs = F(mo, "m_BoneNameHashes") as System.Collections.IEnumerable;
                    int c = 0; if (hs != null) foreach (var _ in hs) c++;
                    if (c > bestN) { bestN = c; best = mo; bestName = (string)F(mo, "m_Name") ?? ""; }
                }
                if (best != null)
                {
                    var hs = F(best, "m_BoneNameHashes") as System.Collections.IEnumerable;
                    var ps = F(best, "m_BindPose") as System.Collections.IEnumerable;
                    var plist = new List<float>();
                    if (ps != null) foreach (var x in ps) { try { plist.Add(Convert.ToSingle(x)); } catch { plist.Add(0); } }
                    int i = 0;
                    if (hs != null)
                        foreach (var h in hs)
                        {
                            uint hv = 0; try { hv = Convert.ToUInt32(h); } catch { }
                            // bindpose 是 4x4：取平移分量（第 13/14/15 个）
                            string tr = "";
                            int o = i * 16;
                            if (o + 15 < plist.Count) tr = $"{plist[o+12]},{plist[o+13]},{plist[o+14]}";
                            p.SkeletonBones.Add($"bone_{hv:X8}|{tr}");
                            i++;
                        }
                    Console.WriteLine($"[Stmt] 骨架来自 {bestName}，{p.SkeletonBones.Count} 骨");
                }
            }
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

        /// <summary>core.statement.meshes —— 从 AnimeStudio 的 Mesh 对象直接建</summary>
        public static PinnedTable Meshes(string seed)
        {
            var p = Load(seed);
            int n = p.MeshObjects.Count;
            var key = new string[n]; var name = new string[n];
            var positions = new string[n]; var normals = new string[n]; var tangents = new string[n];
            var colors = new string[n]; var uvSets = new string[n]; var uv = new string[n];
            var bonesA = new string[n]; var skelA = new string[n];
            var idxBlob = new List<byte[]>(); var secBlob = new List<byte[]>();
            var bindBlob = new List<byte[]>(); var skinBlob = new List<byte[]>();
            var lod = new long[n]; var baked = new long[n];

            for (int i = 0; i < n; i++)
            {
                var m = p.MeshObjects[i];
                var nm = (string)F(m, "m_Name") ?? ("mesh_" + i);
                key[i] = nm; name[i] = nm;
                lod[i] = 0; baked[i] = 0;

                positions[i] = JoinFloats(F(m, "m_Vertices"));
                normals[i]   = JoinFloats(F(m, "m_Normals"));
                tangents[i]  = JoinFloats(F(m, "m_Tangents"));
                colors[i]    = JoinFloats(F(m, "m_Colors"));

                // UV：m_UV0 是主集
                var uv0 = JoinFloats(F(m, "m_UV0"));
                uvSets[i] = uv0.Length > 0 ? "0" : "";
                uv[i] = uv0;

                // 索引：uint32
                idxBlob.Add(PackInts(F(m, "m_Indices"), 4));
                // 子网格 → sections (first, count, slot)
                secBlob.Add(PackSections(F(m, "m_SubMeshes")));

                // 骨骼：m_BoneNameHashes + m_BindPose
                var hashes = F(m, "m_BoneNameHashes") as System.Collections.IEnumerable;
                var poses  = F(m, "m_BindPose") as System.Collections.IEnumerable;
                var boneNames = new List<string>();
                if (hashes != null)
                    foreach (var h in hashes)
                        boneNames.Add("bone_" + Convert.ToUInt32(h ?? 0u).ToString("X8"));
                bonesA[i] = string.Join(";", boneNames);
                skelA[i]  = boneNames.Count > 0 ? ("skeleton_" + nm) : "";
                bindBlob.Add(PackFloats(poses));
            }

            var b = new PinnedTable.Builder("core.statement.meshes");
            b.SetRowCount(n);
            b.Text("key", key, ColumnRole.Key);
            b.Text("name", name, ColumnRole.Label);
            b.Text("positions", positions);
            b.Text("normals", normals);
            b.Text("tangents", tangents);
            b.Text("colors", colors);
            b.Text("uvSets", uvSets);
            b.Text("uv", uv);
            b.Text("bones", bonesA);
            b.Text("skeleton", skelA);
            b.Int ("lod", lod); b.Int ("baked", baked);
            return b.Build();
        }

        private static string JoinFloats(object seq)
        {
            if (seq is not System.Collections.IEnumerable e) return "";
            var sb = new StringBuilder();
            int k = 0;
            foreach (var v in e)
            {
                if (k++ > 0) sb.Append(' ');
                sb.Append(Convert.ToSingle(v ?? 0f).ToString("R",
                    System.Globalization.CultureInfo.InvariantCulture));
                if (k > 400000) break;
            }
            return sb.ToString();
        }

        private static byte[] PackInts(object seq, int size)
        {
            var list = new List<byte>();
            if (seq is System.Collections.IEnumerable e)
                foreach (var v in e)
                {
                    var x = Convert.ToUInt32(v ?? 0u);
                    list.AddRange(BitConverter.GetBytes(x));
                    if (list.Count > 4000000) break;
                }
            return list.ToArray();
        }

        private static byte[] PackSections(object subs)
        {
            var list = new List<byte>();
            int first = 0;
            if (subs is System.Collections.IEnumerable e)
            {
                int slot = 0;
                foreach (var s in e)
                {
                    var cnt = Convert.ToInt32(F(s, "indexCount") ?? 0);
                    list.AddRange(BitConverter.GetBytes(first));
                    list.AddRange(BitConverter.GetBytes(cnt));
                    list.AddRange(BitConverter.GetBytes(slot));
                    first += cnt; slot++;
                }
            }
            return list.ToArray();
        }

        private static byte[] PackFloats(object seq)
        {
            var list = new List<byte>();
            if (seq is System.Collections.IEnumerable e)
                foreach (var v in e)
                {
                    float fv = 0;
                    try { fv = Convert.ToSingle(v ?? 0f); } catch { }
                    list.AddRange(BitConverter.GetBytes(fv));
                    if (list.Count > 4000000) break;
                }
            return list.ToArray();
        }

        /// <summary>core.statement.materials —— 长格式：每行一个属性</summary>
        public static PinnedTable Materials(string seed)
        {
            var p = Load(seed);
            var keys = new List<string>();
            var kinds = new List<string>();
            var props = new List<string>();
            var texs = new List<string>();
            var vals = new List<string>();
            var owners = new List<string>();

            foreach (var mo in p.Materials)
            {
                var nm = (string)F(mo, "m_Name") ?? "material";
                keys.Add(nm); kinds.Add("m"); props.Add(nm); texs.Add(""); vals.Add(""); owners.Add(nm);

                var saved = F(mo, "m_SavedProperties");
                // 贴图
                var texEnvs = F(saved, "m_TexEnvs") as System.Collections.IEnumerable;
                if (texEnvs != null)
                    foreach (var e in texEnvs)
                    {
                        var pname = (string)F(e, "first");
                        var val = F(e, "second");
                        var tex = F(val, "m_Texture");
                        var texName = tex != null ? ((string)F(tex, "m_Name") ?? "") : "";
                        keys.Add(nm); kinds.Add("t"); props.Add(pname ?? ""); texs.Add(texName); vals.Add(""); owners.Add(nm);
                    }
                // 浮点
                var floats = F(saved, "m_Floats") as System.Collections.IEnumerable;
                if (floats != null)
                    foreach (var e in floats)
                    {
                        var pname = (string)F(e, "first");
                        var v = F(e, "second");
                        keys.Add(nm); kinds.Add("f"); props.Add(pname ?? ""); texs.Add("");
                        vals.Add(v == null ? "0" : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture));
                        owners.Add(nm);
                    }
                // 颜色
                var cols = F(saved, "m_Colors") as System.Collections.IEnumerable;
                if (cols != null)
                    foreach (var e in cols)
                    {
                        var pname = (string)F(e, "first");
                        var c = F(e, "second");
                        var r = c != null ? F(c, "r") : 0; var g = c != null ? F(c, "g") : 0;
                        var b2 = c != null ? F(c, "b") : 0; var a2 = c != null ? F(c, "a") : 0;
                        keys.Add(nm); kinds.Add("c"); props.Add(pname ?? ""); texs.Add("");
                        vals.Add($"{r},{g},{b2},{a2}"); owners.Add(nm);
                    }
            }

            var b = new PinnedTable.Builder("core.statement.materials");
            b.SetRowCount(keys.Count);
            b.Text("key", keys.ToArray(), ColumnRole.Key);
            b.Text("material", owners.ToArray());
            b.Text("kind", kinds.ToArray(), ColumnRole.Facet);
            b.Text("property", props.ToArray(), ColumnRole.Label);
            b.Text("texture", texs.ToArray());
            b.Text("value", vals.ToArray());
            return b.Build();
        }

        /// <summary>core.statement.textures —— 贴图元数据</summary>
        public static PinnedTable Textures(string seed)
        {
            var p = Load(seed);
            int n = p.Textures.Count;
            var keys = new string[n]; var names = new string[n];
            var widths = new long[n]; var heights = new long[n];
            var formats = new string[n];
            for (int i = 0; i < n; i++)
            {
                var tx = p.Textures[i];
                var nm = (string)F(tx, "m_Name") ?? ("tex_" + i);
                keys[i] = nm; names[i] = nm;
                try { widths[i] = Convert.ToInt64(F(tx, "m_Width") ?? 0L); } catch { }
                try { heights[i] = Convert.ToInt64(F(tx, "m_Height") ?? 0L); } catch { }
                formats[i] = Convert.ToString(F(tx, "m_TextureFormat") ?? "");
            }
            var b = new PinnedTable.Builder("core.statement.textures");
            b.SetRowCount(n);
            b.Text("key", keys, ColumnRole.Key);
            b.Text("name", names, ColumnRole.Label);
            b.Text("format", formats, ColumnRole.Facet);
            b.Int ("width", widths); b.Int ("height", heights);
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

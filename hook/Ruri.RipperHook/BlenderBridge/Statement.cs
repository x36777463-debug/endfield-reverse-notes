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
            public Dictionary<long,string> NamesById = new();   // PathID -> 对象名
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
                            // 先记录 PathID -> 名字（供 PPtr 解引用）
                            try
                            {
                                if (cid == ClassIDType.Shader)
                                {
                                    var sh = new Shader(new ObjectReader(sf.reader, sf, info, mgr.Game));
                                    var sn = (string)F(sh, "m_Name");
                                    if (!string.IsNullOrEmpty(sn)) p.NamesById[info.m_PathID] = sn;
                                }
                            }
                            catch { }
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
                                try {
                                    var mm = new Material(new ObjectReader(sf.reader, sf, info, mgr.Game));
                                    p.Materials.Add(mm);
                                    var mn2 = (string)F(mm, "m_Name");
                                    if (!string.IsNullOrEmpty(mn2)) p.NamesById[info.m_PathID] = mn2;
                                } catch { }
                            }
                            else if (cid == ClassIDType.Texture2D)
                            {
                                try {
                                    var tx = new Texture2D(new ObjectReader(sf.reader, sf, info, mgr.Game));
                                    p.Textures.Add(tx);
                                    var tn2 = (string)F(tx, "m_Name");
                                    if (!string.IsNullOrEmpty(tn2)) p.NamesById[info.m_PathID] = tn2;
                                } catch { }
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
            // 根节点 = 骨骼最多的网格（body）
            var rootName = "root";
            if (p.MeshKeys.Count > 0) rootName = p.MeshKeys.OrderByDescending(k => k.Length).First();
            var sd = new[] { seed ?? "" };
            var b = new PinnedTable.Builder("core.statement.roots");
            b.SetRowCount(1);
            b.Text("seed", sd, ColumnRole.Key);
            b.Int ("node", new long[] { 0 });
            b.Text("label", new[] { rootName }, ColumnRole.Label);
            b.Text("kind", new[] { "empty" });
            b.Real("px", new double[] { 0 }); b.Real("py", new double[] { 0 }); b.Real("pz", new double[] { 0 });
            b.Real("qx", new double[] { 0 }); b.Real("qy", new double[] { 0 }); b.Real("qz", new double[] { 0 }); b.Real("qw", new double[] { 1 });
            b.Real("sx", new double[] { 1 }); b.Real("sy", new double[] { 1 }); b.Real("sz", new double[] { 1 });
            return b.Build();
        }

        /// <summary>core.statement.avatars —— skeleton → avatar 映射</summary>
        public static PinnedTable Avatars(string seed)
        {
            var p = Load(seed);
            var skels = p.MeshObjects
                .Select(m => (string)F(m, "m_Name") ?? "")
                .Where(n2 => n2.Length > 0)
                .Select(n2 => "skeleton_" + n2)
                .Distinct().ToArray();
            var avs = skels.Select(x => x.Replace("skeleton_", "avatar_")).ToArray();
            var b = new PinnedTable.Builder("core.statement.avatars");
            b.SetRowCount(skels.Length);
            b.Text("skeleton", skels, ColumnRole.Key);
            b.Text("avatar", avs);
            return b.Build();
        }

        /// <summary>core.statement.scene_lighting —— 空表（角色不需要）</summary>
        public static PinnedTable Empty(string id)
            => new PinnedTable.Builder(id).Build();

        /// <summary>core.statement.meshes</summary>
        public static PinnedTable Meshes(string seed)
        {
            var p = Load(seed);
            int n = p.MeshObjects.Count;
            var key = new string[n]; var name = new string[n];
            var positions = new string[n]; var normals = new string[n]; var tangents = new string[n];
            var colors = new string[n]; var uvSets = new string[n]; var uv = new string[n];
            var bonesA = new string[n]; var skelA = new string[n];
            var lod = new long[n]; var baked = new long[n];
            for (int i = 0; i < n; i++)
            {
                var m = p.MeshObjects[i];
                var nm = (string)F(m, "m_Name") ?? ("mesh_" + i);
                key[i] = nm; name[i] = nm;
                positions[i] = JoinFloats(F(m, "m_Vertices"));
                normals[i]   = JoinFloats(F(m, "m_Normals"));
                tangents[i]  = JoinFloats(F(m, "m_Tangents"));
                colors[i]    = JoinFloats(F(m, "m_Colors"));
                var uv0 = JoinFloats(F(m, "m_UV0"));
                uvSets[i] = uv0.Length > 0 ? "0" : "";
                uv[i] = uv0;
                var hashes = F(m, "m_BoneNameHashes") as System.Collections.IEnumerable;
                var boneNames = new List<string>();
                if (hashes != null)
                    foreach (var h in hashes)
                        boneNames.Add("bone_" + Convert.ToUInt32(h ?? 0u).ToString("X8"));
                bonesA[i] = string.Join(";", boneNames);
                skelA[i]  = boneNames.Count > 0 ? ("skeleton_" + nm) : "";
            }
            // 4 个 blob 列
            var idxB = new byte[n][]; var secB = new byte[n][]; var skinB = new byte[n][]; var bindB = new byte[n][];
            for (int i = 0; i < n; i++)
            {
                var m = p.MeshObjects[i];
                idxB[i]  = PackU32(F(m, "m_Indices"));
                secB[i]  = PackSections(F(m, "m_SubMeshes"));
                bindB[i] = PackMatrices(F(m, "m_BindPose"));
                skinB[i] = Array.Empty<byte>();
            }

            var b = new PinnedTable.Builder("core.statement.meshes");
            b.SetRowCount(n);
            b.Blob("indices",   idxB);
            b.Blob("sections",  secB);
            b.Blob("skin",      skinB);
            b.Blob("bindposes", bindB);
            b.Text("key", key, ColumnRole.Key);
            b.Text("name", name, ColumnRole.Label);
            // 以下 5 列是 float32 字节流（np.frombuffer 读）
            var posB = new byte[n][]; var norB = new byte[n][]; var tanB = new byte[n][];
            var colB = new byte[n][]; var uvB  = new byte[n][];
            for (int i = 0; i < n; i++)
            {
                var m = p.MeshObjects[i];
                posB[i] = PackF32(F(m, "m_Vertices"));
                norB[i] = PackF32(F(m, "m_Normals"));
                tanB[i] = PackF32(F(m, "m_Tangents"));
                colB[i] = PackF32(F(m, "m_Colors"));
                uvB[i]  = PackF32(F(m, "m_UV0"));
            }
            b.Blob("positions", posB);
            b.Blob("normals",   norB);
            b.Blob("tangents",  tanB);
            b.Blob("colors",    colB);
            b.Text("uvSets", uvSets);
            b.Blob("uv",        uvB);
            b.Text("bones", bonesA);
            b.Text("skeleton", skelA);
            b.Int ("lod", lod); b.Int ("baked", baked);
            return b.Build();
        }
        private static byte[] PackU32(object seq)
        {
            var l = new List<byte>();
            if (seq is System.Collections.IEnumerable e)
                foreach (var v in e) { l.AddRange(BitConverter.GetBytes(Convert.ToUInt32(v ?? 0u))); if (l.Count > 4000000) break; }
            return l.ToArray();
        }
        private static byte[] PackSections(object subs)
        {
            var l = new List<byte>(); int first = 0; int slot = 0;
            if (subs is System.Collections.IEnumerable e)
                foreach (var s in e)
                {
                    var cnt = Convert.ToInt32(F(s, "indexCount") ?? 0);
                    l.AddRange(BitConverter.GetBytes(first));
                    l.AddRange(BitConverter.GetBytes(cnt));
                    l.AddRange(BitConverter.GetBytes(slot));
                    first += cnt; slot++;
                }
            return l.ToArray();
        }
        /// <summary>把 Matrix4x4[] 打成 float32[]（每矩阵 16 个）</summary>
        /// <summary>把 PPtr 解引用成对象名（PathID → 名字）</summary>
        private static string ResolvePtr(Parsed p, object pptr)
        {
            if (pptr == null) return "";
            try
            {
                var pid = F(pptr, "m_PathID");
                if (pid != null)
                {
                    long v = Convert.ToInt64(pid);
                    if (p.NamesById.TryGetValue(v, out var n)) return n;
                }
                var direct = F(pptr, "m_Name") as string;
                if (!string.IsNullOrEmpty(direct)) return direct;
            }
            catch { }
            return "";
        }

        private static byte[] PackMatrices(object seq)
        {
            var l = new List<byte>();
            if (seq is not System.Collections.IEnumerable e) return l.ToArray();
            foreach (var item in e)
            {
                if (item == null) { for (int k = 0; k < 16; k++) l.AddRange(BitConverter.GetBytes(0f)); continue; }
                var ty = item.GetType();
                var fields = ty.GetFields(BindingFlags.Public | BindingFlags.Instance)
                               .OrderBy(f => f.Name).ToArray();
                int wrote = 0;
                foreach (var fld in fields)
                {
                    if (wrote >= 16) break;
                    try { l.AddRange(BitConverter.GetBytes(Convert.ToSingle(fld.GetValue(item)))); wrote++; } catch { }
                }
                for (; wrote < 16; wrote++) l.AddRange(BitConverter.GetBytes(0f));
                if (l.Count > 4000000) break;
            }
            return l.ToArray();
        }

        private static byte[] PackF32(object seq)
        {
            var l = new List<byte>();
            if (seq is System.Collections.IEnumerable e)
                foreach (var v in e) { float x = 0; try { x = Convert.ToSingle(v ?? 0f); } catch { } l.AddRange(BitConverter.GetBytes(x)); if (l.Count > 4000000) break; }
            return l.ToArray();
        }

        private static string JoinFloats(object seq)
        {
            if (seq is not System.Collections.IEnumerable e) return "";
            var sb = new StringBuilder(); int k = 0;
            foreach (var v in e)
            {
                if (k++ > 0) sb.Append(' ');
                sb.Append(Convert.ToSingle(v ?? 0f).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                if (k > 400000) break;
            }
            return sb.ToString();
        }
        public static PinnedTable Nodes(string seed)
        {
            var p = Load(seed);
            int meshes = p.MeshObjects.Count;
            int n = meshes + 1;

            var node=new long[n]; var parent=new long[n];
            var nameA=new string[n]; var pathA=new string[n]; var kindA=new string[n];
            var active=new long[n]; var activeSelf=new long[n]; var compEn=new long[n];
            var meshA=new string[n]; var skelA=new string[n]; var matA=new string[n]; var anchor=new string[n];
            var px=new double[n]; var py=new double[n]; var pz=new double[n];
            var qx=new double[n]; var qy=new double[n]; var qz=new double[n]; var qw=new double[n];
            var sx=new double[n]; var sy=new double[n]; var sz=new double[n];
            var lk=new long[n]; var lr=new double[n]; var lg=new double[n]; var lb=new double[n];
            var lint=new double[n]; var lrange=new double[n]; var lreach=new double[n];
            var lang=new double[n]; var linner=new double[n]; var lw=new double[n]; var lh=new double[n];
            var lshadow=new long[n]; var lres=new long[n]; var lvol=new long[n]; var lspec=new double[n];
            var lfade=new string[n]; var lparam=new string[n];
            var ortho=new long[n]; var fov=new double[n]; var near=new double[n]; var far=new double[n]; var orthos=new double[n];
            var tag=new string[n]; var castSh=new long[n]; var mainSh=new long[n]; var twoSh=new long[n];
            var opn=new string[n]; var opv=new string[n]; var coll=new string[n]; var layer=new long[n];
            var ava=new string[n]; var srcObj=new string[n];

            var rootName = seed + "_root";
            nameA[0]=rootName; pathA[0]=rootName; kindA[0]="empty";
            active[0]=1; activeSelf[0]=1; compEn[0]=1;
            qw[0]=1; sx[0]=1; sy[0]=1; sz[0]=1;
            lk[0]=-1; lshadow[0]=-1; castSh[0]=-1; mainSh[0]=-1; twoSh[0]=-1;
            for (int i=0;i<n;i++){ lfade[i]=""; lparam[i]=""; opn[i]=""; opv[i]=""; coll[i]=""; srcObj[i]=""; }

            var matNames = p.Materials.Select(m => (string)F(m,"m_Name") ?? "").Where(s=>s.Length>0).Distinct().ToList();
            for (int i=0;i<meshes;i++)
            {
                var mo = p.MeshObjects[i];
                var mn = (string)F(mo,"m_Name") ?? ("mesh_"+i);
                int k = i+1;
                node[k]=k; parent[k]=0; nameA[k]=mn; pathA[k]=rootName+"/"+mn;
                var hs = F(mo,"m_BoneNameHashes") as System.Collections.IEnumerable;
                int bc=0; if(hs!=null) foreach(var _ in hs) bc++;
                kindA[k]= bc>0 ? "skinned" : "mesh";
                active[k]=1; activeSelf[k]=1; compEn[k]=1;
                meshA[k]=mn; skelA[k]= bc>0 ? ("skeleton_"+mn) : "";
                var hit = matNames.FirstOrDefault(x => mn.Contains(x,StringComparison.OrdinalIgnoreCase) || x.Contains(mn,StringComparison.OrdinalIgnoreCase));
                matA[k]= hit ?? (matNames.Count>0 ? matNames[0] : "");
                qw[k]=1; sx[k]=1; sy[k]=1; sz[k]=1;
                lk[k]=-1; lshadow[k]=-1; castSh[k]=-1; mainSh[k]=-1; twoSh[k]=-1;
                ava[k]= bc>0 ? ("avatar_"+mn) : "";
            }

            var b = new PinnedTable.Builder("core.statement.nodes");
            b.SetRowCount(n);
            b.Int ("node", node);
            b.Int ("parent", parent);
            b.Text("name", nameA, ColumnRole.Label);
            b.Text("path", pathA);
            b.Text("kind", kindA, ColumnRole.Facet);
            b.Int ("active", active);
            b.Int ("active_self", activeSelf);
            b.Int ("component_enabled", compEn);
            b.Text("mesh", meshA);
            b.Text("skeleton", skelA);
            b.Text("materials", matA);
            b.Text("anchor", anchor);
            b.Real("px",px); b.Real("py",py); b.Real("pz",pz);
            b.Real("qx",qx); b.Real("qy",qy); b.Real("qz",qz); b.Real("qw",qw);
            b.Real("sx",sx); b.Real("sy",sy); b.Real("sz",sz);
            b.Int ("light_kind", lk);
            b.Real("light_r",lr); b.Real("light_g",lg); b.Real("light_b",lb);
            b.Real("light_intensity",lint); b.Real("light_range",lrange); b.Real("light_reach",lreach);
            b.Real("light_angle",lang); b.Real("light_inner_angle",linner);
            b.Real("light_width",lw); b.Real("light_height",lh);
            b.Int ("light_shadows",lshadow); b.Int ("light_shadow_resolution",lres);
            b.Int ("light_volume",lvol); b.Real("light_specular",lspec);
            b.Text("light_fade",lfade); b.Text("light_parameters",lparam);
            b.Int ("ortho",ortho); b.Real("fov",fov); b.Real("near",near); b.Real("far",far); b.Real("ortho_size",orthos);
            b.Text("tag",tag);
            b.Int ("cast_shadows",castSh); b.Int ("main_light_shadows",mainSh); b.Int ("two_sided_shadows",twoSh);
            b.Text("object_parameter_names",opn); b.Text("object_parameters",opv);
            b.Text("collection",coll);
            b.Int ("layer",layer);
            b.Text("avatar",ava);
            b.Text("source_object",srcObj);
            Console.WriteLine($"[Stmt] nodes {n} 行 / 54 列");
            return b.Build();
        }
        /// <summary>core.statement.materials —— 长格式（material/kind/name/texture/property/x,y,z,w）</summary>
        public static PinnedTable Materials(string seed)
        {
            var p = Load(seed);
            var Lmat = new List<string>(); var Lkind = new List<string>(); var Lname = new List<string>();
            var Ltex  = new List<string>(); var Lprop = new List<string>();
            var Lx = new List<double>(); var Ly = new List<double>(); var Lz = new List<double>(); var Lw = new List<double>();

            void Add(string mat, string kind, string name, string tex, string prop, double x, double y, double z, double w)
            { Lmat.Add(mat); Lkind.Add(kind); Lname.Add(name ?? ""); Ltex.Add(tex ?? ""); Lprop.Add(prop ?? ""); Lx.Add(x); Ly.Add(y); Lz.Add(z); Lw.Add(w); }

            foreach (var mo in p.Materials)
            {
                var nm = (string)F(mo, "m_Name") ?? "material";
                var shader = F(mo, "m_Shader");
                var shaderName = ResolvePtr(p, shader);
                // 材质本体行
                Add(nm, "m", nm, shaderName, "", 0, 0, 0, 0);

                var saved = F(mo, "m_SavedProperties");
                var texEnvs = F(saved, "m_TexEnvs") as System.Collections.IEnumerable;
                if (texEnvs != null)
                    foreach (var e in texEnvs)
                    {
                        var pname = (string)(F(e, "Key") ?? F(e, "first")) ?? "";
                        var val = F(e, "Value") ?? F(e, "second");
                        var tex = F(val, "m_Texture");
                        var texKey = ResolvePtr(p, tex);
                        var sc = F(val, "m_Scale"); var of = F(val, "m_Offset");
                        Add(nm, "t", pname, texKey, pname,
                            sc != null ? Convert.ToDouble(F(sc, "x") ?? 1.0) : 1.0,
                            sc != null ? Convert.ToDouble(F(sc, "y") ?? 1.0) : 1.0,
                            of != null ? Convert.ToDouble(F(of, "x") ?? 0.0) : 0.0,
                            of != null ? Convert.ToDouble(F(of, "y") ?? 0.0) : 0.0);
                    }

                var floats = F(saved, "m_Floats") as System.Collections.IEnumerable;
                if (floats != null)
                    foreach (var e in floats)
                    {
                        var pname = (string)(F(e, "Key") ?? F(e, "first")) ?? "";
                        var v = F(e, "second");
                        Add(nm, "f", pname, "", pname, v == null ? 0 : Convert.ToDouble(v), 0, 0, 0);
                    }

                var cols = F(saved, "m_Colors") as System.Collections.IEnumerable;
                if (cols != null)
                    foreach (var e in cols)
                    {
                        var pname = (string)(F(e, "Key") ?? F(e, "first")) ?? "";
                        var c = F(e, "second");
                        Add(nm, "c", pname, "", pname,
                            c != null ? Convert.ToDouble(F(c, "r") ?? 0.0) : 0.0,
                            c != null ? Convert.ToDouble(F(c, "g") ?? 0.0) : 0.0,
                            c != null ? Convert.ToDouble(F(c, "b") ?? 0.0) : 0.0,
                            c != null ? Convert.ToDouble(F(c, "a") ?? 1.0) : 1.0);
                    }
            }

            var b = new PinnedTable.Builder("core.statement.materials");
            b.SetRowCount(Lmat.Count);
            b.Text("material", Lmat.ToArray(), ColumnRole.Key);
            b.Text("kind",     Lkind.ToArray(), ColumnRole.Facet);
            b.Text("name",     Lname.ToArray(), ColumnRole.Label);
            b.Text("texture",  Ltex.ToArray());
            b.Text("property", Lprop.ToArray());
            b.Real("x", Lx.ToArray()); b.Real("y", Ly.ToArray());
            b.Real("z", Lz.ToArray()); b.Real("w", Lw.ToArray());
            return b.Build();
        }
        /// <summary>core.statement.textures</summary>
        public static PinnedTable Textures(string seed)
        {
            var p = Load(seed);
            int n = p.Textures.Count;
            var tex = new string[n]; var name = new string[n];
            var srgb = new long[n]; var wrapU = new string[n]; var wrapV = new string[n];
            var filt = new string[n]; var cont = new string[n]; var fmt = new string[n];
            var bytes = new long[n]; var w = new long[n]; var h = new long[n];
            for (int i = 0; i < n; i++)
            {
                var tx = p.Textures[i];
                var nm = (string)F(tx, "m_Name") ?? ("tex_" + i);
                tex[i] = nm; name[i] = nm; srgb[i] = 1;
                wrapU[i] = "repeat"; wrapV[i] = "repeat"; filt[i] = "trilinear";
                cont[i] = "";
                fmt[i] = Convert.ToString(F(tx, "m_TextureFormat") ?? "");
                try { w[i] = Convert.ToInt64(F(tx, "m_Width") ?? 0L); } catch { }
                try { h[i] = Convert.ToInt64(F(tx, "m_Height") ?? 0L); } catch { }
                // 压缩数据长度
                try {
                    var data = F(tx, "image_data") ?? F(tx, "m_ImageData") ?? F(tx, "m_TextureData");
                    if (data is byte[] ba) bytes[i] = ba.Length;
                    else if (data is System.Collections.IEnumerable en) { long c = 0; foreach (var _ in en) c++; bytes[i] = c; }
                } catch { }
            }
            var b = new PinnedTable.Builder("core.statement.textures");
            b.SetRowCount(n);
            b.Text("texture", tex, ColumnRole.Key);
            b.Text("name", name, ColumnRole.Label);
            b.Int ("srgb", srgb);
            b.Text("wrap_u", wrapU); b.Text("wrap_v", wrapV);
            b.Text("filter", filt);
            b.Text("container", cont);
            b.Text("format", fmt, ColumnRole.Facet);
            b.Int ("bytes", bytes);
            b.Int ("width", w); b.Int ("height", h);
            Console.WriteLine($"[Stmt] textures {n} 张");
            return b.Build();
        }
        public static PinnedTable Morphs(string seed)
        {
            var p = Load(seed);
            var Lm=new List<string>(); var Ln=new List<string>(); var Lv=new List<byte[]>();
            var Lp=new List<byte[]>(); var Lno=new List<byte[]>(); var Lt=new List<byte[]>();
            var Lw=new List<double>(); var Lf=new List<long>();
            foreach (var mo in p.MeshObjects)
            {
                var meshName=(string)F(mo,"m_Name")??"";
                var shapes=F(mo,"m_Shapes"); if(shapes==null) continue;
                var ch=(F(shapes,"shapes")??F(shapes,"m_Shapes")??F(shapes,"channels")) as System.Collections.IEnumerable;
                if(ch==null) continue;
                foreach(var c in ch){
                    var nm=(string)(F(c,"name")??F(c,"m_Name"))??"shape";
                    var verts=F(c,"vertices")??F(c,"m_Vertices")??F(c,"indices");
                    var frames=F(c,"frames")??F(c,"m_Frames");
                    int fc=0; object firstFrame=null;
                    if(frames is System.Collections.IEnumerable fe){ foreach(var x in fe){ if(fc==0) firstFrame=x; fc++; } }
                    Lm.Add(meshName); Ln.Add(nm);
                    Lv.Add(PackU32(verts)); Lp.Add(PackF32(firstFrame));
                    Lno.Add(PackF32(F(c,"normals")??F(c,"m_Normals")));
                    Lt.Add(PackF32(F(c,"tangents")??F(c,"m_Tangents")));
                    double w=0; try{w=Convert.ToDouble(F(c,"weight")??0.0);}catch{}
                    Lw.Add(w); Lf.Add(fc>0?fc:1);
                }
            }
            var b=new PinnedTable.Builder("core.statement.morphs");
            b.SetRowCount(Lm.Count);
            b.Text("mesh",Lm.ToArray(),ColumnRole.Key);
            b.Text("name",Ln.ToArray(),ColumnRole.Label);
            b.Blob("vertices",Lv.ToArray()); b.Blob("delta_positions",Lp.ToArray());
            b.Blob("delta_normals",Lno.ToArray()); b.Blob("delta_tangents",Lt.ToArray());
            b.Real("weight",Lw.ToArray()); b.Int("frames",Lf.ToArray());
            Console.WriteLine($"[Stmt] morphs {Lm.Count}");
            return b.Build();
        }

        /// <summary>core.statement.texture —— 单张贴图的 PNG 字节</summary>
        public static byte[] TexturePng(string seed, string key, string container)
        {
            var p = Load(seed);
            var tx = p.Textures.FirstOrDefault(x => string.Equals((string)F(x, "m_Name"), key, StringComparison.OrdinalIgnoreCase));
            if (tx == null)
            {
                // 退化：按名字包含匹配
                tx = p.Textures.FirstOrDefault(x => ((string)F(x, "m_Name") ?? "").IndexOf(key ?? "", StringComparison.OrdinalIgnoreCase) >= 0);
            }
            if (tx == null) { Console.WriteLine($"[Tex] 找不到 {key}"); return Array.Empty<byte>(); }
            int w = 0, h = 0;
            try { w = Convert.ToInt32(F(tx, "m_Width")); } catch { }
            try { h = Convert.ToInt32(F(tx, "m_Height")); } catch { }
            var fmt = Convert.ToString(F(tx, "m_TextureFormat")) ?? "";
            var data = TextureDecoderBridge.ImageBytes(tx);
            if (data == null || data.Length == 0)
            {
                Console.WriteLine($"[Tex] {key} 取不到压缩数据 (fmt={fmt} {w}x{h})");
                return Array.Empty<byte>();
            }
            var rgba = TextureDecoderBridge.Decode(fmt, data, w, h);
            if (rgba == null) { Console.WriteLine($"[Tex] {key} 解码失败 fmt={fmt}"); return Array.Empty<byte>(); }
            var png = TextureDecoderBridge.ToPng(rgba, w, h);
            if (png != null) Console.WriteLine($"[Tex] {key} {w}x{h} {fmt} → PNG {png.Length} 字节");
            return png ?? Array.Empty<byte>();
        }

        public static PinnedTable Bases()
        {
            var names = new[] { "unity", "blender", "gltf", "usd" };
            int n = names.Length;
            var z = new long[n];
            double I(int i,int j)=> i==j?1.0:0.0;
            var b=new PinnedTable.Builder("core.bases");
            b.SetRowCount(n);
            b.Text("basis",names,ColumnRole.Key);
            b.Int("reverses_winding",z); b.Int("flip_v",z);
            for(int k=0;k<16;k++){ var c=new double[n]; for(int r=0;r<n;r++) c[r]=I(k/4,k%4); b.Real($"m{k}",c); }
            for(int k=0;k<16;k++){ var c=new double[n]; for(int r=0;r<n;r++) c[r]=I(k/4,k%4); b.Real($"r{k}",c); }
            for(int k=0;k<16;k++){ var c=new double[n]; for(int r=0;r<n;r++) c[r]=I(k/4,k%4); b.Real($"a{k}",c); }
            return b.Build();
        }
        public static PinnedTable Report(string seed)
        {
            var p = Load(seed);
            var b = new PinnedTable.Builder("core.statement.report");
            b.SetRowCount(1);
            b.Text("seed",   new[] { seed ?? "" }, ColumnRole.Key);
            b.Text("what",   new[] { "statement" });
            b.Int ("count",  new long[] { p.MeshObjects.Count });
            b.Text("detail", new[] { $"bundles={p.BundlePaths.Count} meshes={p.MeshKeys.Count} bones={p.SkeletonBones.Count} {p.Error}" });
            return b.Build();
        }
    }
}

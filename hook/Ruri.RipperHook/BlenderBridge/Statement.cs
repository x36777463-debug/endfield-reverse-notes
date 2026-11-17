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
            public List<(string name,int parent)> AvatarBones = new();
            public List<string> AvatarPaths = new();
            public Dictionary<uint,string> HashToName = new();   // Unity 骨名哈希 → 真名
            public Dictionary<long,string> TransformIdToName = new();   // Transform 的 PathID → GameObject 名
            public List<List<long>> SmrBoneIds = new();                 // 每个 SMR 的骨 PathID 顺序
            public Dictionary<int,int> CidHist = new();                 // classID 直方图
            public List<string> SkeletonBones = new();      // "路径|px,py,pz|qx,qy,qz,qw|sx,sy,sz"
            public bool Loaded;
            public string Error = "";
        }

        private static readonly Dictionary<string, Parsed> _cache = new(StringComparer.OrdinalIgnoreCase);
        private static Parsed _yamlParsed;
        public static YamlAsset YamlCache;
        private static string _lastSeed = "";

        internal static Parsed Load(string seed)
        {
            if (YamlAsset.LooksLike(seed))
            {
                if (YamlCache == null || YamlCache.Seed != seed)
                    YamlCache = YamlAsset.Load(seed);
                var py = new Parsed();
                py.BundlePaths = new List<string> { seed };
                py.Loaded = true;
                foreach (var yn in YamlCache.Nodes)
                {
                    py.TransformNames.Add(yn.name);
                    py.TransformParent.Add(-1);
                    py.TransformPath.Add(yn.name);
                }
                _yamlParsed = py;
                Console.WriteLine("[Yaml] seed=" + seed + " nodes=" + YamlCache.Nodes.Count);
                return py;
            }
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

            if (bundles.Count == 0) { p.Error = $"找不到 bundle seed={seed} looks={YamlAsset.LooksLike(seed)} root={CabMap.GameRoot}"; return p; }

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
                            { var ci0 = (int)cid; p.CidHist[ci0] = p.CidHist.TryGetValue(ci0, out var cc0) ? cc0 + 1 : 1; }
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
                            else if (cid == ClassIDType.GameObject)
                            {
                                try
                                {
                                    var go = new GameObject(new ObjectReader(sf.reader, sf, info, GameManager.GetGame(GameType.ArknightsEndfield)));
                                    var nmG = (string)F(go, "m_Name") ?? "";
                                    var tr = F(go, "m_Transform");
                                    var pid = tr != null ? F(tr, "m_PathID") : null;
                                    if (pid != null && nmG.Length > 0)
                                        p.TransformIdToName[Convert.ToInt64(pid)] = nmG;
                                }
                                catch (Exception ex) { if (p.TransformIdToName.Count == 0) Console.WriteLine("[Stmt] GameObject 解析失败: " + ex.GetType().Name + " " + ex.Message); }
                            }
                            else if (cid == ClassIDType.SkinnedMeshRenderer)
                            {
                                try
                                {
                                    var smr = new SkinnedMeshRenderer(new ObjectReader(sf.reader, sf, info, GameManager.GetGame(GameType.ArknightsEndfield)));
                                    var bones = F(smr, "m_Bones") as System.Collections.IEnumerable;
                                    var ids = new List<long>();
                                    if (bones != null)
                                        foreach (var b in bones)
                                        {
                                            var bp = F(b, "m_PathID");
                                            if (bp != null) ids.Add(Convert.ToInt64(bp));
                                        }
                                    if (ids.Count > 0) p.SmrBoneIds.Add(ids);
                                }
                                catch (Exception ex) { if (p.SmrBoneIds.Count == 0) Console.WriteLine("[Stmt] SMR 解析失败: " + ex.GetType().Name + " " + ex.Message); }
                            }
                            else if (cid == ClassIDType.Avatar)
                            {
                                try
                                {
                                    var av = new Avatar(new ObjectReader(sf.reader, sf, info, GameManager.GetGame(GameType.ArknightsEndfield)));
                                    var hd = F(av, "m_HumanDescription") ?? F(av, "humanDescription");
                                    var skels = (F(hd, "skeleton") ?? F(hd, "m_Skeleton")) as System.Collections.IEnumerable;
                                    if (skels != null)
                                    {
                                        var list = new List<string>();
                                        foreach (var sb in skels)
                                        {
                                            var nm = (string)(F(sb, "name") ?? F(sb, "m_Name"));
                                            if (!string.IsNullOrEmpty(nm)) list.Add(nm);
                                        }
                                        if (list.Count > p.AvatarBones.Count)
                                        {
                                            p.AvatarBones.Clear();
                                            for (int bi = 0; bi < list.Count; bi++) p.AvatarBones.Add((list[bi], bi == 0 ? -1 : 0));
                                            foreach (var nmH in list) p.HashToName[UnityHash(nmH)] = nmH;
                                            Console.WriteLine($"[Stmt] Avatar bones {list.Count}, hash map {p.HashToName.Count}");
                                        }
                                    }
                                }
                                catch (Exception ex) { Console.WriteLine("[Stmt] Avatar: " + ex.GetType().Name); }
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
                                    var smr = new SkinnedMeshRenderer(new ObjectReader(sf.reader, sf, info, GameManager.GetGame(GameType.ArknightsEndfield)));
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
            // 第二遍：精确解析装这个角色贴图的 bundle
            var prefabBundles = CharacterIndex.PrefabBundlesOf(seed);
            if (prefabBundles.Count > 0)
            {
                bundles = prefabBundles.Concat(bundles).Distinct().ToList();
                Console.WriteLine($"[Stmt] 追加角色 prefab bundle {prefabBundles.Count} 个");
            }
            var texBundles = CharacterIndex.TextureBundlesOf(seed)
                .Where(x => !bundles.Contains(x)).ToList();
            Console.WriteLine($"[Stmt] 贴图宿主 bundle {texBundles.Count} 个，开始解析");
            int parsed2 = 0;
            foreach (var rel in texBundles)
            {
                var tmp2 = Path.Combine(tmpDir, Path.GetFileName(rel));
                try
                {
                    if (!ExtractBundle(rel, tmp2)) continue;
                    var mgr2 = new AssetsManager { Game = GameManager.GetGame(GameType.ArknightsEndfield), Silent = true, SkipProcess = true };
                    mgr2.LoadFiles(new[] { tmp2 });
                    foreach (var sf in mgr2.assetsFileList)
                        foreach (var info in sf.m_Objects)
                        {
                            var cid = (ClassIDType)info.classID;
                            { var ci0 = (int)cid; p.CidHist[ci0] = p.CidHist.TryGetValue(ci0, out var cc0) ? cc0 + 1 : 1; }
                            if (cid == ClassIDType.Texture2D)
                            {
                                try {
                                    var tx = new Texture2D(new ObjectReader(sf.reader, sf, info, mgr2.Game));
                                    var tn = (string)F(tx, "m_Name");
                                    if (!string.IsNullOrEmpty(tn) && p.Textures.All(x => (string)F(x,"m_Name") != tn))
                                    { p.Textures.Add(tx); p.NamesById[info.m_PathID] = tn; }
                                } catch { }
                            }
                            else if (cid == ClassIDType.GameObject)
                            {
                                try
                                {
                                    var go = new GameObject(new ObjectReader(sf.reader, sf, info, GameManager.GetGame(GameType.ArknightsEndfield)));
                                    var nmG = (string)F(go, "m_Name") ?? "";
                                    var tr = F(go, "m_Transform");
                                    var pid = tr != null ? F(tr, "m_PathID") : null;
                                    if (pid != null && nmG.Length > 0)
                                        p.TransformIdToName[Convert.ToInt64(pid)] = nmG;
                                }
                                catch (Exception ex) { if (p.TransformIdToName.Count == 0) Console.WriteLine("[Stmt] GameObject 解析失败: " + ex.GetType().Name + " " + ex.Message); }
                            }
                            else if (cid == ClassIDType.SkinnedMeshRenderer)
                            {
                                try
                                {
                                    var smr = new SkinnedMeshRenderer(new ObjectReader(sf.reader, sf, info, GameManager.GetGame(GameType.ArknightsEndfield)));
                                    var bones = F(smr, "m_Bones") as System.Collections.IEnumerable;
                                    var ids = new List<long>();
                                    if (bones != null)
                                        foreach (var b in bones)
                                        {
                                            var bp = F(b, "m_PathID");
                                            if (bp != null) ids.Add(Convert.ToInt64(bp));
                                        }
                                    if (ids.Count > 0) p.SmrBoneIds.Add(ids);
                                }
                                catch (Exception ex) { if (p.SmrBoneIds.Count == 0) Console.WriteLine("[Stmt] SMR 解析失败: " + ex.GetType().Name + " " + ex.Message); }
                            }
                            else if (cid == ClassIDType.Avatar)
                            {
                                try
                                {
                                    var av = new Avatar(new ObjectReader(sf.reader, sf, info, GameManager.GetGame(GameType.ArknightsEndfield)));
                                    var hd = F(av, "m_HumanDescription") ?? F(av, "humanDescription") ?? F(av, "m_Human");
                                    var skels = (F(hd, "skeleton") ?? F(hd, "m_Skeleton")) as System.Collections.IEnumerable;
                                    if (skels != null)
                                    {
                                        var list = new List<string>();
                                        foreach (var sb in skels)
                                        {
                                            var nm = (string)(F(sb, "name") ?? F(sb, "m_Name"));
                                            if (!string.IsNullOrEmpty(nm)) list.Add(nm);
                                        }
                                        if (list.Count > p.AvatarBones.Count)
                                        {
                                            p.AvatarBones.Clear();
                                            for (int bi = 0; bi < list.Count; bi++) p.AvatarBones.Add((list[bi], bi == 0 ? -1 : 0));
                                            Console.WriteLine($"[Stmt] Avatar 骨骼名 {list.Count} 个（前 3: {string.Join(", ", list.Take(3))}）");
                                        }
                                    }
                                    // 层级：m_Avatar -> m_AvatarSkeleton -> m_Node[] (m_ParentId, m_Path)
                                    try
                                    {
                                        var inner = F(av, "m_Avatar") ?? F(av, "avatar");
                                        var sk = F(inner, "m_AvatarSkeleton") ?? F(inner, "m_Skeleton") ?? F(inner, "avatarSkeleton");
                                        var nodes = (F(sk, "m_Node") ?? F(sk, "m_Nodes") ?? F(sk, "node")) as System.Collections.IEnumerable;
                                        if (nodes != null)
                                        {
                                            var names = new List<string>(); var pars = new List<int>(); var paths = new List<string>();
                                            foreach (var nd in nodes)
                                            {
                                                var pid = F(nd, "m_ParentId") ?? F(nd, "parentId") ?? (object)-1;
                                                var path = (string)(F(nd, "m_Path") ?? F(nd, "path") ?? F(nd, "m_Name"));
                                                names.Add(path ?? ""); pars.Add(Convert.ToInt32(pid)); paths.Add(path ?? "");
                                            }
                                            if (names.Count > 0)
                                            {
                                                p.AvatarBones.Clear(); p.AvatarPaths.Clear();
                                                for (int bi = 0; bi < names.Count; bi++) { p.AvatarBones.Add((names[bi], pars[bi])); p.AvatarPaths.Add(paths[bi]); }
                                                Console.WriteLine($"[Stmt] Avatar 层级 {names.Count} 节点（含 parentId）");
                                            }
                                        }
                                    }
                                    catch { }
                                    }
                                catch (Exception ex) { Console.WriteLine("[Stmt] Avatar 解析: " + ex.GetType().Name); }
                            }
                            else if (cid == ClassIDType.Material)
                            {
                                try {
                                    var mm = new Material(new ObjectReader(sf.reader, sf, info, mgr2.Game));
                                    var mn = (string)F(mm, "m_Name");
                                    if (!string.IsNullOrEmpty(mn) && p.Materials.All(x => (string)F(x,"m_Name") != mn))
                                    { p.Materials.Add(mm); p.NamesById[info.m_PathID] = mn; }
                                } catch { }
                            }
                        }
                    parsed2++;
                }
                catch { }
                finally { try { File.Delete(tmp2); } catch { } }
            }
            Console.WriteLine("[Stmt] cid 分布: " + string.Join(", ", p.CidHist.OrderByDescending(kv => kv.Value).Take(12).Select(kv => kv.Key + "=" + kv.Value)));
            Console.WriteLine($"[Stmt] 解析 {parsed} 个 bundle → {p.TransformNames.Count} 节点, {p.MeshKeys.Count} mesh, {p.SkeletonBones.Count} 骨");
            Console.WriteLine($"[Stmt] 贴图补扫 {parsed2} 个 bundle → 累计 {p.Textures.Count} 贴图, {p.Materials.Count} 材质");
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

        /// <summary>单独解析一个 bundle，返回其 Texture2D 列表</summary>
        private static List<object> ParseOneBundle(string logicalPath)
        {
            var result = new List<object>();
            var tmp = Path.Combine(Path.GetTempPath(), "texcache", Path.GetFileName(logicalPath));
            Directory.CreateDirectory(Path.GetDirectoryName(tmp));
            try
            {
                if (!ExtractBundle(logicalPath, tmp)) return null;
                var mgr = new AssetsManager { Game = GameManager.GetGame(GameType.ArknightsEndfield), Silent = true, SkipProcess = true };
                mgr.LoadFiles(new[] { tmp });
                foreach (var sf in mgr.assetsFileList)
                    foreach (var info in sf.m_Objects)
                        if ((ClassIDType)info.classID == ClassIDType.Texture2D)
                            try { result.Add(new Texture2D(new ObjectReader(sf.reader, sf, info, mgr.Game))); } catch { }
            }
            catch (Exception e) { Console.WriteLine("[Tex] 按需解析失败: " + e.Message); return null; }
            finally { try { File.Delete(tmp); } catch { } }
            return result;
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
            if (UseYaml()) return YamlSkeletons();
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
            // 优先用 Avatar 的真骨骼名（Bip001_*），插件按名字绑定
            var fbxList = FbxBones();
            if (fbxList.Count > 0)
            {
                p.SkeletonBones.Clear();
                foreach (var fbName in fbxList) p.SkeletonBones.Add(fbName + "|");
                Console.WriteLine($"[Stmt] 骨架改用 FBX 骨序，{p.SkeletonBones.Count} 骨");
            }
            if (p.AvatarBones.Count > 0 && p.SkeletonBones.Count == 0)
            {
                p.SkeletonBones.Clear();
                foreach (var ab in p.AvatarBones) p.SkeletonBones.Add(ab.name + "|");
                Console.WriteLine($"[Stmt] 骨架改用 Avatar 真名，{p.SkeletonBones.Count} 骨");
            }
            int n = p.SkeletonBones.Count;
            var skelKey = seed;
            var keys = Enumerable.Repeat("skeleton_" + (seed ?? "char"), n).ToArray();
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
            var skels = new[] { "skeleton_" + (seed ?? "char") };
            var avs = new[] { "avatar_" + (seed ?? "char") };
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
            if (UseYaml()) return YamlMeshes();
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
                // 优先：用 SMR 的 m_Bones 顺序（PathID → GameObject 名）解出真名
                List<string> fromSmr = null;
                foreach (var ids in p.SmrBoneIds)
                {
                    if (ids.Count == 0) continue;
                    bool ok = ids.All(id => p.TransformIdToName.ContainsKey(id));
                    if (!ok) continue;
                    fromSmr = ids.Select(id => p.TransformIdToName[id]).ToList();
                    break;
                }
                var hashes = F(m, "m_BoneNameHashes") as System.Collections.IEnumerable;
                var boneNames = new List<string>();
                if (hashes != null)
                {
                    foreach (var h in hashes)
                    {
                        var hv2 = Convert.ToUInt32(h ?? 0u);
                        boneNames.Add(p.HashToName.TryGetValue(hv2, out var rn) ? rn : ("bone_" + hv2.ToString("X8")));
                    }
                }
                if (boneNames.Count > 0)
                {
                    var fb = FbxBones();
                    if (fb.Count >= boneNames.Count)
                    {
                        boneNames = fb.Take(boneNames.Count).ToList();
                        if (i == 0) Console.WriteLine($"[Stmt] 骨名改用 FBX 顺序，{boneNames.Count} 根，前 3: {string.Join(", ", boneNames.Take(3))}");
                    }
                }
                if (fromSmr != null && fromSmr.Count > 0)
                {
                    boneNames = fromSmr;
                    if (i == 0) Console.WriteLine($"[Stmt] 骨骼名来自 SMR，{fromSmr.Count} 根，前 3: {string.Join(", ", fromSmr.Take(3))}");
                }
                bonesA[i] = string.Join(";", boneNames);
                skelA[i]  = boneNames.Count > 0 ? ("skeleton_" + (seed ?? "char")) : "";
            }
            // 4 个 blob 列
            var idxB = new byte[n][]; var secB = new byte[n][]; var skinB = new byte[n][]; var bindB = new byte[n][];
            for (int i = 0; i < n; i++)
            {
                var m = p.MeshObjects[i];
                idxB[i]  = PackU32(F(m, "m_Indices"));
                secB[i]  = PackSections(F(m, "m_SubMeshes"));
                bindB[i] = PackMatrices(F(m, "m_BindPose"));
                skinB[i] = PackSkin(F(m, "m_Skin"), vertCount(m));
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
                // 顶点色：源没有就填白色（否则 uber 乘出黑色）
                var colSeq = F(m, "m_Colors");
                int vcount = 0;
                if (F(m, "m_Vertices") is System.Collections.IEnumerable ve) foreach (var _ in ve) vcount++;
                int ccount = 0;
                if (colSeq is System.Collections.IEnumerable ce) foreach (var _ in ce) ccount++;
                if (ccount >= vcount * 3 && vcount > 0 && ccount >= vcount * 4)
                    colB[i] = PackF32(colSeq);
                else
                {
                    var white = new byte[vcount * 4 * 4];
                    for (int vi = 0; vi < vcount * 4; vi++)
                        Buffer.BlockCopy(BitConverter.GetBytes(1f), 0, white, vi * 4, 4);
                    colB[i] = white;
                }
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
        /// <summary>贴图槽 → 角色（来自插件 TextureRoles.json）</summary>
        private static readonly Dictionary<string,string> TexRole = new(StringComparer.OrdinalIgnoreCase)
        {
            {"_BaseMap","base_color"},{"_BaseColorMap","base_color"},{"_BaseColorTex","base_color"},
            {"_Albedo","base_color"},{"_AlbedoMap","base_color"},{"_DiffuseMap","base_color"},
            {"_Diffuse","base_color"},{"_DiffuseTex","base_color"},{"_ColorTex","base_color"},
            {"_NormalMap","normal"},{"_NormalTex","normal"},{"_Normal","normal"},
            {"_NormalMap1","normal"},{"_BumpMap","normal"},{"_BumpMap1","normal"},{"_SplitNormalMap","normal"},
            {"_EmissiveMap","emission"},{"_EmissionTex","emission"},{"_GlowMap","emission"},{"_EmissionMap","emission"},
            {"_OutlineMask","outline_mask"},{"_SpecRampMap","spec_ramp"},{"_MatcapTex","matcap"},
        };
        private static readonly Dictionary<string,string> ColorRole = new(StringComparer.OrdinalIgnoreCase)
        {
            {"_BaseColor","base_color"},{"_MainColor","base_color"},{"_TintColor","base_color"},
            {"_EmissiveColor","emission"},{"_EmissionColor","emission"},
        };
        private static readonly Dictionary<string,string> FloatRole = new(StringComparer.OrdinalIgnoreCase)
        {
            {"_Smoothness","smoothness"},{"_EnableAlphaTest","alpha_clip"},{"_AlphaClipThreshold","alpha_cutoff"},
        };
        private static readonly Dictionary<string,int> MroChannels = new(StringComparer.OrdinalIgnoreCase)
        { {"metallic",0},{"roughness",1},{"occlusion",2} };

        /// <summary>贴图槽名 → 资源后缀</summary>
        private static readonly Dictionary<string, string> SlotSuffix = new(StringComparer.OrdinalIgnoreCase)
        {
            { "_BaseMap", "D" }, { "_MainTex", "D" }, { "_Albedo", "D" }, { "_Diffuse", "D" },
            { "_BumpMap", "N" }, { "_NormalMap", "N" },
            { "_MetallicGlossMap", "P" }, { "_MaskMap", "P" }, { "_SpecGlossMap", "P" },
            { "_OutlineMask", "ST" }, { "_SpecRampMap", "RS" }, { "_RampMap", "RS" },
            { "_EmissionMap", "E" }, { "_EmissiveMap", "E" },
            { "_LightMap", "LM" }, { "_OcclusionMap", "AO" },
            { "_DetailMask", "DM" }, { "_ShadeMap", "S" },
            // ↓ 来自 F:\模型\祀\_游戏shader数据\槽位映射.txt（真实数据）
            { "_DiffRampMap", "RD" }, { "_SDFLightmap", "SDF" }, { "_SDFMask", "cm_M" },
            { "_ShadowLutTex", "lut_D" }, { "_LineMap", "hairline_03_M" },
            { "_StrokeMap", "hairst_01_ST" }, { "_HighlightMap", "hl_M" },
            { "_EmotionMap", "emotion_atlas_01_D" }, { "_MatcapTex", "matcap_08_D" },
            { "_ClearCoatMask", "03_M" }, { "_ErosionNormalSmoothnessMap", "N" },
        };

        /// <summary>按 M_xxx_yy + 槽位 合成 T_xxx_yy_后缀，并校验存在</summary>
        private static string SynthesizeTexture(string materialName, string slot)
        {
            if (string.IsNullOrEmpty(materialName) || string.IsNullOrEmpty(slot)) return "";
            if (!SlotSuffix.TryGetValue(slot, out var suf)) return "";
            var mat = materialName;
            if (mat.StartsWith("M_", StringComparison.OrdinalIgnoreCase)) mat = mat.Substring(2);
            var candidate = "T_" + mat + "_" + suf;
            // 校验：名字索引里有没有
            return CharacterIndex.HasAsset(candidate) ? candidate : "";
        }

        /// <summary>按材质名推断角色 shader（名字来自 RenderDoc 抓帧的原始工程路径）</summary>
        private static string GuessShader(string materialName)
        {
            var n = (materialName ?? "").ToLowerInvariant();
            if (n.Contains("hair")) return "HGRP/CharacterNPR_Hair";
            if (n.Contains("eye") || n.Contains("iris") || n.Contains("pupil")) return "HGRP/CharacterNPR_Eye";
            if (n.Contains("face") || n.Contains("skin") || n.Contains("body") || n.Contains("head") || n.Contains("brow"))
                return "HGRP/CharacterNPR_Skin";
            if (n.Contains("liquid") || n.Contains("tear") || n.Contains("sweat")) return "HGRP/CharacterNPR_LiquidAg";
            return "HGRP/CharacterNPR";
        }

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
                    var fromGlobal = ShaderIndex.Lookup(v);
                    if (!string.IsNullOrEmpty(fromGlobal)) return fromGlobal;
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

        private static List<string> _fbxBones;
        private static readonly object _fbxLock = new object();

        /// <summary>从 FBX 导出的骨名顺序（D:\ef\fbx_bones.json）</summary>
        private static List<string> FbxBones()
        {
            if (_fbxBones != null) return _fbxBones;
            lock (_fbxLock)
            {
                if (_fbxBones != null) return _fbxBones;
                var list = new List<string>();
                try
                {
                    var path = @"D:\ef\fbx_bones.json";
                    if (File.Exists(path))
                    {
                        var txt = File.ReadAllText(path);
                        foreach (System.Text.RegularExpressions.Match mm in
                                 System.Text.RegularExpressions.Regex.Matches(txt, "\"([^\"]+)\""))
                        {
                            var v = mm.Groups[1].Value;
                            if (v.Contains("\\") || v.EndsWith(".json") || v == "Root") continue;
                            list.Add(v);
                        }
                    }
                }
                catch (Exception ex) { Console.WriteLine("[Stmt] FBX 骨名读取失败: " + ex.Message); }
                _fbxBones = list;
                Console.WriteLine($"[Stmt] FBX 骨名 {list.Count} 根，前 3: {string.Join(", ", list.Take(3))}");
                return _fbxBones;
            }
        }

        /// <summary>Unity Animator.StringToHash</summary>
        private static uint UnityHash(string s)
        {
            uint h = 0;
            foreach (var c in s ?? "") h = (uint)c + (h << 5) - h;
            return h;
        }

        /// <summary>m_Skin → 每顶点 32 字节（4 float 权重 + 4 int32 骨索引）</summary>
        private static byte[] PackSkin(object seq, int verts)
        {
            if (seq is not System.Collections.IEnumerable e || verts <= 0) return Array.Empty<byte>();
            var buf = new byte[verts * 32];
            int v = 0;
            foreach (var bw in e)
            {
                if (v >= verts) break;
                int off = v * 32;
                for (int k = 0; k < 4; k++)
                {
                    float w = 0; int bi = 0;
                    try { w = Convert.ToSingle(F(bw, "weight" + k) ?? F(bw, "m_Weight" + k) ?? 0f); } catch { }
                    try { bi = Convert.ToInt32(F(bw, "boneIndex" + k) ?? F(bw, "m_BoneIndex" + k) ?? 0); } catch { }
                    Buffer.BlockCopy(BitConverter.GetBytes(w), 0, buf, off + k * 4, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(bi), 0, buf, off + 16 + k * 4, 4);
                }
                v++;
            }
            return v == verts ? buf : Array.Empty<byte>();
        }

        private static int vertCount(object mesh)
        {
            if (F(mesh, "m_Vertices") is System.Collections.IEnumerable ve) { int c = 0; foreach (var _ in ve) c++; return c / 3; }
            return 0;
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
        /// <summary>CP0~CP16 角色参数（抓帧真值，来自 endfield-character-render 仓库）</summary>
        private static readonly float[][] CharParams = new float[][]
        {
            new[]{1f,1.1f,0.5f,1f},            // CP0
            new[]{0f,1f,0f,1f},                // CP1
            new[]{0.849f,0.896f,1.151f,1f},    // CP2
            new[]{1.260f,0.740f,0.740f,1f},    // CP3
            new[]{1f,0.9f,0.9f,1f},            // CP4
            new[]{1f,1f,1f,1f},                // CP5
            new[]{0f,1f,4.371139e-08f,0f},     // CP6
            new[]{0.15f,1.5f,0.5f,0f},         // CP7
            new[]{0f,0f,0f,1f},                // CP8
            new[]{0f,-1f,0f,0.4f},             // CP9
            new[]{0f,0f,2.25f,-100f},          // CP10
            new[]{-0.353f,0.423f,0.835f,-0.1f},// CP11
            new[]{1f,1f,1f,0f},                // CP12
            new[]{0f,0f,0f,1f},                // CP13
            new[]{0f,0f,0f,1f},                // CP14
            new[]{0f,0.001f,-1f,0f},           // CP15
            new[]{0f,1f,0f,0f},                // CP16
        };

        // ================= YAML 资产模式的四张表 =================
        private static bool UseYaml() => YamlCache != null && YamlCache.Nodes.Count > 0;

        public static PinnedTable YamlNodes()
        {
            var a = YamlCache;
            int n = a.Nodes.Count;
            var idx = new long[n]; var par = new long[n];
            var nm = new string[n]; var path = new string[n]; var kind = new string[n];
            var act = new long[n]; var meshA = new string[n]; var skelA = new string[n]; var matA = new string[n];
            var px = new double[n]; var py = new double[n]; var pz = new double[n];
            var qx = new double[n]; var qy = new double[n]; var qz = new double[n]; var qw = new double[n];
            var sx = new double[n]; var sy = new double[n]; var sz = new double[n];
            var lk = new long[n]; var empty = new string[n];
            var zerosD = new double[n];
            var tIndex = a.Nodes.Select(x => x.id).ToList();
            for (int i = 0; i < n; i++)
            {
                var nd = a.Nodes[i];
                idx[i] = i; par[i] = nd.parent == 0 ? -1 : tIndex.IndexOf(nd.parent);
                nm[i] = nd.name; path[i] = nd.name;
                var meshKey = a.NodeMesh.TryGetValue(nd.id, out var mkv) ? mkv : "";
                kind[i] = meshKey.Length > 0 ? "skinned" : "empty"; act[i] = 1;
                meshA[i] = meshKey; skelA[i] = meshKey.Length > 0 ? "skeleton_yaml" : "";
                matA[i] = a.NodeMaterials.TryGetValue(nd.id, out var mtv) ? mtv : "";
                px[i] = nd.pos[0]; py[i] = nd.pos[1]; pz[i] = nd.pos[2];
                qx[i] = nd.rot[0]; qy[i] = nd.rot[1]; qz[i] = nd.rot[2]; qw[i] = nd.rot[3];
                sx[i] = nd.scale[0]; sy[i] = nd.scale[1]; sz[i] = nd.scale[2];
                lk[i] = -1;
            }
            var b = new PinnedTable.Builder("core.statement.nodes");
            b.SetRowCount(n);
            b.Int("node", idx); b.Int("parent", par);
            b.Text("name", nm, ColumnRole.Label); b.Text("path", path); b.Text("kind", kind, ColumnRole.Facet);
            b.Int("active", act); b.Int("active_self", act); b.Int("component_enabled", act);
            b.Text("mesh", meshA); b.Text("skeleton", skelA); b.Text("materials", matA);
            b.Text("anchor", empty);
            b.Real("px", px); b.Real("py", py); b.Real("pz", pz);
            b.Real("qx", qx); b.Real("qy", qy); b.Real("qz", qz); b.Real("qw", qw);
            b.Real("sx", sx); b.Real("sy", sy); b.Real("sz", sz);
            b.Int("light_kind", lk);
            b.Real("light_r", zerosD); b.Real("light_g", zerosD); b.Real("light_b", zerosD);
            b.Real("light_intensity", zerosD); b.Real("light_range", zerosD); b.Real("light_reach", zerosD);
            b.Real("light_angle", zerosD); b.Real("light_inner_angle", zerosD);
            b.Real("light_width", zerosD); b.Real("light_height", zerosD);
            b.Int("light_shadows", lk); b.Int("light_shadow_resolution", lk);
            b.Int("light_volume", lk); b.Real("light_specular", zerosD);
            b.Text("light_fade", empty); b.Text("light_parameters", empty);
            b.Int("ortho", lk); b.Real("fov", zerosD); b.Real("near", zerosD);
            b.Real("far", zerosD); b.Real("ortho_size", zerosD);
            b.Text("tag", empty);
            b.Int("cast_shadows", lk); b.Int("main_light_shadows", lk); b.Int("two_sided_shadows", lk);
            // CP0~CP16：与非 YAML 分支同一份抓帧真值，模板的 NPR 分支靠它
            var opNames = "CP0;CP1;CP2;CP3;CP4;CP5;CP6;CP7;CP8;CP9;CP10;CP11;CP12;CP13;CP14;CP15;CP16";
            var cpBytes = new byte[CharParams.Length * 4 * 4];
            int cpk = 0;
            foreach (var prm in CharParams)
                for (int c = 0; c < 4; c++)
                { Buffer.BlockCopy(BitConverter.GetBytes(prm[c]), 0, cpBytes, cpk * 4, 4); cpk++; }
            var opn = new string[n]; var opBlob = new byte[n][];
            for (int i = 0; i < n; i++) { opn[i] = opNames; opBlob[i] = cpBytes; }
            b.Text("object_parameter_names", opn);
            b.Blob("object_parameters", opBlob);
            Console.WriteLine($"[Yaml] 注入 CP0~CP16（{CharParams.Length} 组 / {cpBytes.Length} 字节）");
            b.Text("collection", empty);
            b.Int("shadows", lk);
            b.Int("layer", new long[n]);
            b.Text("avatar", empty);
            b.Text("source_object", empty);
            Console.WriteLine($"[Yaml] nodes {n}");
            return b.Build();
        }

        public static PinnedTable YamlMeshes()
        {
            var a = YamlCache;
            int n = a.Meshes.Count;
            var key = new string[n]; var nameA = new string[n];
            var posB = new byte[n][]; var norB = new byte[n][]; var uvB = new byte[n][];
            var idxB = new byte[n][]; var skinB = new byte[n][]; var bindB = new byte[n][]; var secB = new byte[n][];
            var bonesA = new string[n]; var skelA = new string[n];
            var uvSets = new string[n]; var empty = new byte[n][];
            for (int i = 0; i < n; i++)
            {
                var m = a.Meshes[i];
                key[i] = m.Name; nameA[i] = m.Name;
                posB[i] = m.Positions.SelectMany(BitConverter.GetBytes).ToArray();
                norB[i] = m.Normals.SelectMany(BitConverter.GetBytes).ToArray();
                uvB[i] = m.Uvs.SelectMany(BitConverter.GetBytes).ToArray();
                idxB[i] = m.Indices.SelectMany(BitConverter.GetBytes).ToArray();
                skinB[i] = m.Skin; bindB[i] = m.BindPoses; secB[i] = m.Sections;
                bonesA[i] = string.Join(";", m.Bones);
                skelA[i] = "skeleton_yaml";
                uvSets[i] = m.Uvs.Length > 0 ? "0" : "";
                empty[i] = Array.Empty<byte>();
            }
            var b = new PinnedTable.Builder("core.statement.meshes");
            b.SetRowCount(n);
            b.Blob("indices", idxB); b.Blob("sections", secB); b.Blob("skin", skinB); b.Blob("bindposes", bindB);
            b.Text("key", key, ColumnRole.Key); b.Text("name", nameA, ColumnRole.Label);
            b.Blob("positions", posB); b.Blob("normals", norB); b.Blob("tangents", empty); b.Blob("colors", empty);
            b.Text("uvSets", uvSets); b.Blob("uv", uvB);
            b.Text("bones", bonesA); b.Text("skeleton", skelA);
            b.Int("lod", new long[n]); b.Int("baked", new long[n]);
            Console.WriteLine($"[Yaml] meshes {n}");
            return b.Build();
        }

        /// <summary>4x4 行主序求逆（余子式法）</summary>
        private static double[] Mat4Inverse(double[] m)
        {
            var a = new double[4, 4];
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++) a[r, c] = m[r * 4 + c];

            double Det3(int r0, int r1, int r2, int c0, int c1, int c2)
            {
                return a[r0, c0] * (a[r1, c1] * a[r2, c2] - a[r1, c2] * a[r2, c1])
                     - a[r0, c1] * (a[r1, c0] * a[r2, c2] - a[r1, c2] * a[r2, c0])
                     + a[r0, c2] * (a[r1, c0] * a[r2, c1] - a[r1, c1] * a[r2, c0]);
            }

            double det = a[0, 0] * Det3(1, 2, 3, 1, 2, 3)
                       - a[0, 1] * Det3(1, 2, 3, 0, 2, 3)
                       + a[0, 2] * Det3(1, 2, 3, 0, 1, 3)
                       - a[0, 3] * Det3(1, 2, 3, 0, 1, 2);
            if (Math.Abs(det) < 1e-12) return null;

            var outm = new double[16];
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                {
                    // 余子式：去掉第 r 行第 c 列
                    var rows = new int[3]; var cols = new int[3];
                    int ri = 0, ci = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        if (k != r) rows[ri++] = k;
                        if (k != c) cols[ci++] = k;
                    }
                    double cof = Det3(rows[0], rows[1], rows[2], cols[0], cols[1], cols[2]);
                    if (((r + c) & 1) == 1) cof = -cof;
                    outm[c * 4 + r] = cof / det;          // 转置到列
                }
            return outm;
        }

        private static double[] Mat4Mul(double[] a, double[] b)
        {
            var o = new double[16];
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                {
                    double sum = 0;
                    for (int k = 0; k < 4; k++) sum += a[r * 4 + k] * b[k * 4 + c];
                    o[r * 4 + c] = sum;
                }
            return o;
        }

        private static void QuatFromMat(double[] m, out double qx, out double qy, out double qz, out double qw)
        {
            double m00 = m[0], m01 = m[1], m02 = m[2];
            double m10 = m[4], m11 = m[5], m12 = m[6];
            double m20 = m[8], m21 = m[9], m22 = m[10];
            double tr = m00 + m11 + m22;
            if (tr > 0)
            {
                double s = Math.Sqrt(tr + 1.0) * 2;
                qw = 0.25 * s; qx = (m21 - m12) / s; qy = (m02 - m20) / s; qz = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                double s = Math.Sqrt(1.0 + m00 - m11 - m22) * 2;
                qw = (m21 - m12) / s; qx = 0.25 * s; qy = (m01 + m10) / s; qz = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                double s = Math.Sqrt(1.0 + m11 - m00 - m22) * 2;
                qw = (m02 - m20) / s; qx = (m01 + m10) / s; qy = 0.25 * s; qz = (m12 + m21) / s;
            }
            else
            {
                double s = Math.Sqrt(1.0 + m22 - m00 - m11) * 2;
                qw = (m10 - m01) / s; qx = (m02 + m20) / s; qy = (m12 + m21) / s; qz = 0.25 * s;
            }
        }

        /// <summary>骨架：骨集与顺序来自各 mesh 的 m_Bones，rest 由 bindpose 反算（世界→local），
        /// 父关系来自 prefab 的 Transform 层级。只输出真正有 bindpose 的骨。</summary>
        public static PinnedTable YamlSkeletons()
        {
            var a = YamlCache;

            var world = new Dictionary<string, double[]>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (var m in a.Meshes)
            {
                if (m.BindPoses == null || m.BindPoses.Length == 0) continue;
                int cnt = m.BindPoses.Length / 64;
                for (int i = 0; i < cnt && i < m.Bones.Count; i++)
                {
                    var name = m.Bones[i];
                    if (string.IsNullOrEmpty(name) || world.ContainsKey(name)) continue;
                    var bp = new double[16];
                    for (int k = 0; k < 16; k++) bp[k] = BitConverter.ToSingle(m.BindPoses, (i * 16 + k) * 4);
                    var mT = new double[16];
                    for (int r = 0; r < 4; r++)
                        for (int c = 0; c < 4; c++) mT[r * 4 + c] = bp[c * 4 + r];
                    var inv = Mat4Inverse(mT);
                    if (inv == null) continue;
                    world[name] = inv;
                    order.Add(name);
                }
            }

            if (order.Count == 0) return Empty("core.statement.skeletons");

            var nodeIndex = new Dictionary<long, int>();
            var nodeOfName = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < a.Nodes.Count; i++)
            {
                nodeIndex[a.Nodes[i].id] = i;
                if (!nodeOfName.ContainsKey(a.Nodes[i].name)) nodeOfName[a.Nodes[i].name] = i;
            }

            var parentOf = new Dictionary<string, int>(StringComparer.Ordinal);
            var nameToIdx = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < order.Count; i++) nameToIdx[order[i]] = i;
            foreach (var nm0 in order)
            {
                int pi = -1;
                if (nodeOfName.TryGetValue(nm0, out var ni))
                {
                    long pid = a.Nodes[ni].parent;
                    int guard = 0;
                    while (pid != 0 && guard++ < 128)
                    {
                        if (!nodeIndex.TryGetValue(pid, out var pidx)) break;
                        var pname = a.Nodes[pidx].name;
                        if (nameToIdx.TryGetValue(pname, out var pi0)) { pi = pi0; break; }
                        pid = a.Nodes[pidx].parent;
                    }
                }
                parentOf[nm0] = pi;
            }

            // 拓扑排序：父必须在子前（多趟扫，直到稳定）
            var sorted = new List<string>();
            var done = new HashSet<string>(StringComparer.Ordinal);
            for (int pass = 0; pass < 16 && sorted.Count < order.Count; pass++)
            {
                foreach (var nm0 in order)
                {
                    if (done.Contains(nm0)) continue;
                    int p = parentOf[nm0];
                    if (p < 0 || done.Contains(order[p])) { sorted.Add(nm0); done.Add(nm0); }
                }
            }
            foreach (var nm0 in order) if (!done.Contains(nm0)) { sorted.Add(nm0); done.Add(nm0); }

            int n = sorted.Count;
            var keys = new string[n]; var idx = new long[n]; var par = new long[n];
            var nm = new string[n]; var ident = new string[n];
            var px = new double[n]; var py = new double[n]; var pz = new double[n];
            var qx = new double[n]; var qy = new double[n]; var qz = new double[n]; var qw = new double[n];
            var sx = new double[n]; var sy = new double[n]; var sz = new double[n];
            var newId = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < n; i++) newId[sorted[i]] = i;

            for (int i = 0; i < n; i++)
            {
                var name = sorted[i];
                var w = world[name];
                var local = w;
                int p = parentOf[name];
                if (p >= 0)
                {
                    var pname = order[p];
                    if (world.TryGetValue(pname, out var pw))
                    {
                        var pinv = Mat4Inverse(pw);
                        if (pinv != null) local = Mat4Mul(pinv, w);
                    }
                }

                keys[i] = "skeleton_yaml"; idx[i] = i;
                par[i] = p >= 0 && newId.ContainsKey(order[p]) ? newId[order[p]] : -1;
                nm[i] = name; ident[i] = name;

                px[i] = local[3]; py[i] = local[7]; pz[i] = local[11];
                double c0 = Math.Sqrt(local[0] * local[0] + local[4] * local[4] + local[8] * local[8]);
                double c1 = Math.Sqrt(local[1] * local[1] + local[5] * local[5] + local[9] * local[9]);
                double c2 = Math.Sqrt(local[2] * local[2] + local[6] * local[6] + local[10] * local[10]);
                if (c0 < 1e-9) c0 = 1; if (c1 < 1e-9) c1 = 1; if (c2 < 1e-9) c2 = 1;
                sx[i] = c0; sy[i] = c1; sz[i] = c2;

                var rot = new double[16];
                rot[0] = local[0] / c0; rot[1] = local[1] / c1; rot[2] = local[2] / c2; rot[3] = 0;
                rot[4] = local[4] / c0; rot[5] = local[5] / c1; rot[6] = local[6] / c2; rot[7] = 0;
                rot[8] = local[8] / c0; rot[9] = local[9] / c1; rot[10] = local[10] / c2; rot[11] = 0;
                rot[12] = 0; rot[13] = 0; rot[14] = 0; rot[15] = 1;
                QuatFromMat(rot, out var qqx, out var qqy, out var qqz, out var qqw);
                qx[i] = qqx; qy[i] = qqy; qz[i] = qqz; qw[i] = qqw;
            }

            var b = new PinnedTable.Builder("core.statement.skeletons");
            b.SetRowCount(n);
            b.Text("skeleton", keys, ColumnRole.Key); b.Int("bone", idx); b.Int("parent", par);
            b.Text("name", nm, ColumnRole.Label); b.Text("path", nm); b.Text("identity", ident);
            b.Real("px", px); b.Real("py", py); b.Real("pz", pz);
            b.Real("qx", qx); b.Real("qy", qy); b.Real("qz", qz); b.Real("qw", qw);
            b.Real("sx", sx); b.Real("sy", sy); b.Real("sz", sz);
            b.Text("humanoid", Enumerable.Repeat("", n).ToArray());
            Console.WriteLine($"[Yaml] skeletons {n}（bindpose 反算 rest）");
            return b.Build();
        }

        public static PinnedTable YamlMaterials()
        {
            var a = YamlCache;
            var L = new List<(string mat, string kind, string name, string tex, string prop, float x, float y, float z, float w)>();
            foreach (var m in a.Materials)
            {
                L.Add((m.Name, "m", m.Name, GuessShader(m.Name), "", 0, 0, 0, 0));
                foreach (var t in m.Textures) L.Add((m.Name, "t", t.slot, t.tex, t.slot, 1, 1, 0, 0));
                foreach (var f in m.Floats) L.Add((m.Name, "f", f.name, "", f.name, f.v, 0, 0, 0));
                foreach (var c in m.Colors) L.Add((m.Name, "c", c.name, "", c.name, c.r, c.g, c.b, c.a));
            }
            int n = L.Count;
            var b = new PinnedTable.Builder("core.statement.materials");
            b.SetRowCount(n);
            b.Text("material", L.Select(x => x.mat).ToArray(), ColumnRole.Key);
            b.Text("kind", L.Select(x => x.kind).ToArray(), ColumnRole.Facet);
            b.Text("name", L.Select(x => x.name).ToArray(), ColumnRole.Label);
            b.Text("texture", L.Select(x => x.tex).ToArray());
            b.Text("property", L.Select(x => x.prop).ToArray());
            b.Real("x", L.Select(x => (double)x.x).ToArray()); b.Real("y", L.Select(x => (double)x.y).ToArray());
            b.Real("z", L.Select(x => (double)x.z).ToArray()); b.Real("w", L.Select(x => (double)x.w).ToArray());
            Console.WriteLine($"[Yaml] materials {n}");
            return b.Build();
        }
        /// <summary>core.statement.textures —— YAML 分支：texture 目录里的 PNG（已解码，format 空）</summary>
        public static PinnedTable YamlTextures()
        {
            var a = YamlCache;
            var guids = a.TextureFiles.Keys.ToList();
            int n = guids.Count;
            var tex = guids.ToArray();
            var name = guids.Select(g => a.TextureNames.TryGetValue(g, out var nm) ? nm : g).ToArray();
            var srgb = guids.Select(g => a.TextureSrgb.TryGetValue(g, out var v) ? v : 1L).ToArray();
            var wrap = guids.Select(g => a.TextureWrap.TryGetValue(g, out var v) ? v : "repeat").ToArray();
            var filt = guids.Select(g => a.TextureFilter.TryGetValue(g, out var v) ? v : "trilinear").ToArray();
            var cont = Enumerable.Repeat("png", n).ToArray();
            var fmt = Enumerable.Repeat("", n).ToArray();
            var bytes = guids.Select(g => a.TextureFiles.TryGetValue(g, out var p) && File.Exists(p) ? new FileInfo(p).Length : 0L).ToArray();
            var w = new long[n]; var h = new long[n];
            var b = new PinnedTable.Builder("core.statement.textures");
            b.SetRowCount(n);
            b.Text("texture", tex, ColumnRole.Key);
            b.Text("name", name, ColumnRole.Label);
            b.Int("srgb", srgb);
            b.Text("wrap_u", wrap); b.Text("wrap_v", wrap);
            b.Text("filter", filt);
            b.Text("container", cont);
            b.Text("format", fmt, ColumnRole.Facet);
            b.Int("bytes", bytes);
            b.Int("width", w); b.Int("height", h);
            Console.WriteLine($"[Yaml] textures {n} 张（texture 目录 PNG）");
            return b.Build();
        }

        public static PinnedTable Nodes(string seed)
        {
            if (UseYaml()) return YamlNodes();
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
            var opn=new string[n]; var opv=new string[n];
            var opNames = "CP0;CP1;CP2;CP3;CP4;CP5;CP6;CP7;CP8;CP9;CP10;CP11;CP12;CP13;CP14;CP15;CP16";
            var opBlob = new byte[n][]; var coll=new string[n]; var layer=new long[n];
            var ava=new string[n]; var srcObj=new string[n];

            var rootName = seed + "_root";
            nameA[0]=rootName; pathA[0]=rootName; kindA[0]="empty";
            active[0]=1; activeSelf[0]=1; compEn[0]=1;
            qw[0]=1; sx[0]=1; sy[0]=1; sz[0]=1;
            lk[0]=-1; lshadow[0]=-1; castSh[0]=-1; mainSh[0]=-1; twoSh[0]=-1;
            // 每个节点都带上 CP 参数（per-object shader 覆盖）
            var cpBytes = new byte[CharParams.Length * 4 * 4];
            int cpk = 0;
            foreach (var prm in CharParams)
                for (int c = 0; c < 4; c++)
                { Buffer.BlockCopy(BitConverter.GetBytes(prm[c]), 0, cpBytes, cpk * 4, 4); cpk++; }
            for (int i=0;i<n;i++){ lfade[i]=""; lparam[i]=""; opn[i]=opNames; opBlob[i]=cpBytes; coll[i]=""; srcObj[i]=""; }
            Console.WriteLine($"[Stmt] nodes 注入 CP0~CP16（{CharParams.Length} 个参数 / {cpBytes.Length} 字节）");

            var matNames = p.Materials.Select(m => (string)F(m,"m_Name") ?? "").Where(s=>s.Length>0).Distinct().ToList();
            for (int i=0;i<meshes;i++)
            {
                var mo = p.MeshObjects[i];
                var mn = (string)F(mo,"m_Name") ?? ("mesh_"+i);
                int k = i+1;
                node[k]=k; parent[k]=0; nameA[k]=mn; pathA[k]=rootName+"/"+mn;
                var hs = F(mo,"m_BoneNameHashes") as System.Collections.IEnumerable;
                int bc=0; if(hs!=null) foreach(var _ in hs) bc++;
                kindA[k]= "skinned";   // 角色网格都是蒙皮网格（触发插件建 Armature）
                active[k]=1; activeSelf[k]=1; compEn[k]=1;
                meshA[k]=mn; skelA[k]= "skeleton_"+(seed??"char"); ava[k]= "avatar_"+(seed??"char");
                // S_actor_jsspsi_body_01_lod0 → M_actor_jsspsi_body_01
                var core = mn;
                if (core.StartsWith("S_", StringComparison.OrdinalIgnoreCase)) core = core.Substring(2);
                core = System.Text.RegularExpressions.Regex.Replace(core, @"_lod\d+$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var want = "M_" + core;
                var hit = matNames.FirstOrDefault(x => x.Equals(want, StringComparison.OrdinalIgnoreCase));
                if (hit == null)
                    hit = matNames.FirstOrDefault(x => x.Equals("M_" + core + "_01", StringComparison.OrdinalIgnoreCase));
                if (hit == null)
                    hit = matNames.FirstOrDefault(x => x.StartsWith("M_" + core, StringComparison.OrdinalIgnoreCase));
                matA[k] = hit ?? "";
                qw[k]=1; sx[k]=1; sy[k]=1; sz[k]=1;
                lk[k]=-1; lshadow[k]=-1; castSh[k]=-1; mainSh[k]=-1; twoSh[k]=-1;
                ava[k]= "avatar_"+(seed??"char");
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
            b.Text("object_parameter_names",opn);
            b.Blob("object_parameters",opBlob);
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
            if (UseYaml()) return YamlMaterials();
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
                if (string.IsNullOrEmpty(shaderName)) shaderName = GuessShader(nm);
                // 材质本体行
                Add(nm, "m", nm, shaderName, "", 0, 0, 0, 0);

                // shader 全局光照 uniform（GLSL 681/493 行）—— 缺了 normalize(0) 会出 NaN 变黑
                Add(nm, "c", "light_main", "", "light_main", -0.353f, 0.423f, 0.835f, -0.1f);      // = CP11
                Add(nm, "c", "_RuriCharacterLightFollow", "", "_RuriCharacterLightFollow", 1f, 1f, 0f, 0f);
                Add(nm, "c", "_RuriCharacterLight", "", "_RuriCharacterLight", -0.353f, 0.423f, 0.835f, 0f);
                Add(nm, "f", "_MainLightIntensity", "", "_MainLightIntensity", 1f, 0, 0, 0);

                var saved = F(mo, "m_SavedProperties");
                var texEnvs = F(saved, "m_TexEnvs") as System.Collections.IEnumerable;
                if (texEnvs != null)
                    foreach (var e in texEnvs)
                    {
                        var pname = (string)(F(e, "Key") ?? F(e, "first")) ?? "";
                        var val = F(e, "Value") ?? F(e, "second");
                        var tex = F(val, "m_Texture");
                        var texKey = ResolvePtr(p, tex);
                        if (string.IsNullOrEmpty(texKey)) texKey = SynthesizeTexture(nm, pname);
                        var sc = F(val, "m_Scale"); var of = F(val, "m_Offset");
                        Add(nm, "t", pname, texKey, pname,
                            sc != null ? Convert.ToDouble(F(sc, "x") ?? 1.0) : 1.0,
                            sc != null ? Convert.ToDouble(F(sc, "y") ?? 1.0) : 1.0,
                            of != null ? Convert.ToDouble(F(of, "x") ?? 0.0) : 0.0,
                            of != null ? Convert.ToDouble(F(of, "y") ?? 0.0) : 0.0);
                        if (!string.IsNullOrEmpty(texKey))
                        {
                            if (TexRole.TryGetValue(pname, out var role))
                                Add(nm, "r", role, texKey, pname, -1, 0, 0, 0);
                            else if (pname.Equals("_MROMap", StringComparison.OrdinalIgnoreCase) ||
                                     pname.Equals("_MaskMap", StringComparison.OrdinalIgnoreCase))
                            {
                                Add(nm, "r", "metallic",  texKey, pname, 0, 0, 0, 0);
                                Add(nm, "r", "roughness", texKey, pname, 1, 0, 0, 0);
                                Add(nm, "r", "occlusion", texKey, pname, 2, 0, 0, 0);
                            }
                        }
                    }

                var floats = F(saved, "m_Floats") as System.Collections.IEnumerable;
                if (floats != null)
                    foreach (var e in floats)
                    {
                        var pname = (string)(F(e, "Key") ?? F(e, "first")) ?? "";
                        var v = F(e, "second");
                        double fv = v == null ? 0 : Convert.ToDouble(v);
                        Add(nm, "f", pname, "", pname, fv, 0, 0, 0);
                        if (FloatRole.TryGetValue(pname, out var frole))
                            Add(nm, "r", frole, "", pname, fv, 0, 0, 0);
                    }

                var cols = F(saved, "m_Colors") as System.Collections.IEnumerable;
                if (cols != null)
                    foreach (var e in cols)
                    {
                        var pname = (string)(F(e, "Key") ?? F(e, "first")) ?? "";
                        var c = F(e, "second");
                        double cr = c != null ? Convert.ToDouble(F(c, "r") ?? 0.0) : 0.0;
                        double cg = c != null ? Convert.ToDouble(F(c, "g") ?? 0.0) : 0.0;
                        double cb = c != null ? Convert.ToDouble(F(c, "b") ?? 0.0) : 0.0;
                        double ca = c != null ? Convert.ToDouble(F(c, "a") ?? 1.0) : 1.0;
                        Add(nm, "c", pname, "", pname, cr, cg, cb, ca);
                        // 黑色/透明颜色不要发 role（会覆盖贴图导致全黑）
                        bool isBlack = Math.Abs(cr) < 1e-4 && Math.Abs(cg) < 1e-4 && Math.Abs(cb) < 1e-4;
                        if (ColorRole.TryGetValue(pname, out var crole) && !isBlack)
                            Add(nm, "r", crole, "", pname, cr, cg, cb, ca);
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
            if (UseYaml()) return YamlTextures();
            var p = Load(seed);
            // 材质引用到的贴图名（含合成的）全部并进来
            var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mo in p.Materials)
            {
                var mn = (string)F(mo, "m_Name") ?? "";
                var saved2 = F(mo, "m_SavedProperties");
                var te = F(saved2, "m_TexEnvs") as System.Collections.IEnumerable;
                if (te == null) continue;
                foreach (var e2 in te)
                {
                    var pn2 = (string)(F(e2, "Key") ?? F(e2, "first")) ?? "";
                    var v2 = F(e2, "Value") ?? F(e2, "second");
                    var tk = ResolvePtr(p, F(v2, "m_Texture"));
                    if (string.IsNullOrEmpty(tk)) tk = SynthesizeTexture(mn, pn2);
                    if (!string.IsNullOrEmpty(tk)) referenced.Add(tk);
                }
            }
            var have = new HashSet<string>(p.Textures.Select(x => (string)F(x, "m_Name") ?? ""), StringComparer.OrdinalIgnoreCase);
            // 名字索引里该角色的全部贴图资产也并进来（保证材质引用能在表里找到）
            foreach (var an in CharacterIndex.AssetNamesOf(seed))
                if (an.StartsWith("T_", StringComparison.OrdinalIgnoreCase)) referenced.Add(an);
            var extra = referenced.Where(x => !have.Contains(x)).ToList();
            int n = p.Textures.Count + extra.Count;
            var tex = new string[n]; var name = new string[n];
            var srgb = new long[n]; var wrapU = new string[n]; var wrapV = new string[n];
            var filt = new string[n]; var cont = new string[n]; var fmt = new string[n];
            var bytes = new long[n]; var w = new long[n]; var h = new long[n];
            for (int i = 0; i < extra.Count; i++)
            {
                int k = p.Textures.Count + i;
                tex[k] = extra[i]; name[k] = extra[i];
                srgb[k] = 1; wrapU[k] = "repeat"; wrapV[k] = "repeat"; filt[k] = "trilinear";
                cont[k] = ""; fmt[k] = ""; bytes[k] = 1;   // 占位：非 0 才会被请求
                w[k] = 0; h[k] = 0;
            }
            for (int i = 0; i < p.Textures.Count; i++)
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
                try { bytes[i] = Convert.ToInt64(F(tx, "m_CompleteImageSize") ?? 0L); } catch { }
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
            Console.WriteLine($"[Stmt] textures {n} 张（解析 {p.Textures.Count} + 材质引用 {extra.Count}）");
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
            if (UseYaml())
            {
                var ya = YamlCache;
                if (ya != null)
                {
                    if (key != null && ya.TextureFiles.TryGetValue(key, out var path0) && File.Exists(path0))
                        return File.ReadAllBytes(path0);
                    foreach (var kv in ya.TextureFiles)
                    {
                        var nm = ya.TextureNames.TryGetValue(kv.Key, out var v) ? v : "";
                        if (string.Equals(nm, key, StringComparison.OrdinalIgnoreCase) && File.Exists(kv.Value))
                            return File.ReadAllBytes(kv.Value);
                    }
                }
                return DefaultTexture(key);
            }
            var p = Load(seed);
            var tx = p.Textures.FirstOrDefault(x => string.Equals((string)F(x, "m_Name"), key, StringComparison.OrdinalIgnoreCase));
            if (tx == null)
            {
                // 按需：用名字索引找到宿主 bundle，单独解析一次
                var host = CharacterIndex.BundleOfAsset(key);
                if (host != null)
                {
                    Console.WriteLine($"[Tex] {key} 不在已解析集合，按需加载 {System.IO.Path.GetFileName(host)}");
                    var extra = ParseOneBundle(host);
                    if (extra != null) tx = extra.FirstOrDefault(x => string.Equals((string)F(x, "m_Name"), key, StringComparison.OrdinalIgnoreCase));
                }
            }
            if (tx == null)
            {
                // 退化：按名字包含匹配
                tx = p.Textures.FirstOrDefault(x => ((string)F(x, "m_Name") ?? "").IndexOf(key ?? "", StringComparison.OrdinalIgnoreCase) >= 0);
            }
            if (tx == null)
            {
                Console.WriteLine($"[Tex] {key} 不存在 → 返回默认图");
                return DefaultTexture(key);
            }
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

        /// <summary>缺失贴图的兜底图：法线类给 (128,128,255)，其余给白，ramp 给黑白渐变</summary>
        public static byte[] DefaultTexture(string key)
        {
            var n = (key ?? "").ToLowerInvariant();
            int w = 8, h = 8;
            var rgba = new byte[w * h * 4];
            bool isNormal = n.EndsWith("_n") || n.EndsWith("_hn") || n.Contains("normal") || n.Contains("bump");
            bool isRamp = n.Contains("ramp") || n.Contains("lut");

            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    if (isNormal) { rgba[i] = 128; rgba[i+1] = 128; rgba[i+2] = 255; rgba[i+3] = 255; }
                    else if (isRamp) { byte v = (byte)(x * 255 / (w - 1)); rgba[i]=v; rgba[i+1]=v; rgba[i+2]=v; rgba[i+3]=255; }
                    else { rgba[i] = 255; rgba[i+1] = 255; rgba[i+2] = 255; rgba[i+3] = 255; }
                }
            return TextureDecoderBridge.ToPng(rgba, w, h) ?? Array.Empty<byte>();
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

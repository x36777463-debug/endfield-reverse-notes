// YamlStatement —— 从 Unity YAML 资产目录读 prefab / mesh / material，产出与 statement 表同构的数据
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Ruri.RipperHook.BlenderBridge.Tables;

namespace Ruri.RipperHook.BlenderBridge
{
    /// <summary>极简 Unity YAML 文档解析：按 "--- !u!NNN &ID" 切块</summary>
    internal sealed class YamlDoc
    {
        public sealed class Obj
        {
            public int Class;
            public long Id;
            public string Body = "";
        }

        public readonly List<Obj> Objects = new();

        public static YamlDoc Parse(string text)
        {
            var doc = new YamlDoc();
            var lines = text.Replace("\r\n", "\n").Split('\n');
            Obj cur = null;
            var sb = new StringBuilder();
            foreach (var line in lines)
            {
                if (line.StartsWith("--- !u!", StringComparison.Ordinal))
                {
                    if (cur != null) { cur.Body = sb.ToString(); doc.Objects.Add(cur); sb.Clear(); }
                    cur = new Obj();
                    // --- !u!137 &12345
                    var t = line.Substring(7).Trim();
                    int amp = t.IndexOf('&');
                    if (amp > 0)
                    {
                        int.TryParse(t.Substring(0, amp).Trim(), out cur.Class);
                        long.TryParse(t.Substring(amp + 1).Trim().Split(' ')[0], out cur.Id);
                    }
                }
                else if (cur != null) sb.AppendLine(line);
            }
            if (cur != null) { cur.Body = sb.ToString(); doc.Objects.Add(cur); }
            return doc;
        }

        public IEnumerable<Obj> Of(int cls) => Objects.Where(o => o.Class == cls);
    }

    internal static class YamlField
    {
        /// <summary>取标量字段（第一个匹配）</summary>
        public static string Scalar(string body, string key, string fallback = "")
        {
            int i = body.IndexOf(key + ":", StringComparison.Ordinal);
            if (i < 0) return fallback;
            int start = i + key.Length + 1;
            int end = body.IndexOf('\n', start);
            if (end < 0) end = body.Length;
            return body.Substring(start, end - start).Trim();
        }

        public static float Float(string body, string key, float fallback = 0f)
        {
            var s = Scalar(body, key);
            return float.TryParse(s, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
        }

        public static long Long(string body, string key, long fallback = 0)
        {
            var s = Scalar(body, key);
            return long.TryParse(s, out var v) ? v : fallback;
        }

        /// <summary>{fileID: 123} 形式的引用</summary>
        public static long Ref(string body, string key)
        {
            int i = body.IndexOf(key + ":", StringComparison.Ordinal);
            if (i < 0) return 0;
            int end = body.IndexOf('\n', i);
            var seg = body.Substring(i, (end < 0 ? body.Length : end) - i);
            int f = seg.IndexOf("fileID:", StringComparison.Ordinal);
            if (f < 0) return 0;
            var num = seg.Substring(f + 7).Trim().TrimStart('{').Trim();
            int comma = num.IndexOfAny(new[] { ',', '}' });
            if (comma > 0) num = num.Substring(0, comma).Trim();
            return long.TryParse(num, out var v) ? v : 0;
        }

        /// <summary>m_Bones: 这样的引用列表</summary>
        public static List<long> RefList(string body, string key)
        {
            var list = new List<long>();
            int i = body.IndexOf(key + ":", StringComparison.Ordinal);
            if (i < 0) return list;
            int start = i + key.Length + 1;
            int end = body.Length;
            // 到下一个同缩进的 key 为止
            var rest = body.Substring(start);
            var lines = rest.Split('\n');
            foreach (var raw in lines.Skip(1))
            {
                if (raw.TrimStart().StartsWith("- fileID:", StringComparison.Ordinal) ||
                    raw.TrimStart().StartsWith("- {fileID:", StringComparison.Ordinal))
                {
                    int f = raw.IndexOf("fileID:", StringComparison.Ordinal);
                    var num = raw.Substring(f + 7).Trim().TrimStart('{').Trim();
                    int comma = num.IndexOfAny(new[] { ',', '}' });
                    if (comma > 0) num = num.Substring(0, comma).Trim();
                    if (long.TryParse(num, out var v)) list.Add(v);
                }
                else if (raw.Trim().Length > 0 && !raw.StartsWith(" ", StringComparison.Ordinal)) break;
                else if (raw.Trim().Length > 0 && !raw.TrimStart().StartsWith("-", StringComparison.Ordinal)) break;
            }
            return list;
        }

        /// <summary>{x: 1, y: 2, z: 3, w: 4}</summary>
        public static float[] Vec(string body, string key, int n)
        {
            var r = new float[n];
            int i = body.IndexOf(key + ":", StringComparison.Ordinal);
            if (i < 0) return r;
            int end = body.IndexOf('\n', i);
            var seg = body.Substring(i, (end < 0 ? body.Length : end) - i);
            foreach (var (name, idx) in new[] { ("x", 0), ("y", 1), ("z", 2), ("w", 3) })
            {
                if (idx >= n) break;
                int p = seg.IndexOf(name + ":", StringComparison.Ordinal);
                if (p < 0) continue;
                var num = seg.Substring(p + 2).Trim();
                int c = num.IndexOfAny(new[] { ',', '}' });
                if (c > 0) num = num.Substring(0, c).Trim();
                if (float.TryParse(num, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var v)) r[idx] = v;
            }
            return r;
        }
    }

    /// <summary>把一个 Unity YAML 资产目录读成 statement 同构数据</summary>
    public sealed class YamlAsset
    {
        public string Root = "";
        public string Seed = "";
        public List<string> PrefabFiles = new();
        public Dictionary<long, string> GoName = new();          // GameObject fileID -> name
        public Dictionary<long, long> TransformGo = new();       // Transform fileID -> GameObject fileID
        public Dictionary<long, List<long>> TransformChildren = new();
        public Dictionary<long, long> TransformFather = new();
        public Dictionary<long, float[]> TransformPos = new(), TransformRot = new(), TransformScale = new();
        public List<(long id, string name, long parent, float[] pos, float[] rot, float[] scale)> Nodes = new();
        public List<YamlMesh> Meshes = new();
        public List<YamlMaterial> Materials = new();
        public List<(string type, float intensity, float r, float g, float b, float range, float spot)> Lights = new();

        // prefab 的 SkinnedMeshRenderer 把 mesh / 材质 / 骨序连起来（class 137）
        public sealed class Smr
        {
            public long GoId;
            public string MeshGuid = "";
            public List<string> MaterialGuids = new();
            public List<long> BoneIds = new();
            public string MeshName = "";
            public List<string> MaterialNames = new();
            public List<string> BoneNames = new();
        }

        public readonly List<Smr> Smrs = new();
        public readonly Dictionary<string, YamlMesh> MeshByGuid = new();
        public readonly Dictionary<string, YamlMaterial> MaterialByGuid = new();
        public readonly Dictionary<string, string> TextureFiles = new();   // guid -> 绝对路径
        public readonly Dictionary<string, string> TextureNames = new();   // guid -> 文件名
        public readonly Dictionary<string, long> TextureSrgb = new();
        public readonly Dictionary<string, string> TextureWrap = new();     // guid -> "repeat" / "clamp"
        public readonly Dictionary<string, string> TextureFilter = new();
        public readonly Dictionary<long, string> NodeMesh = new();          // Transform fileID -> mesh 名
        public readonly Dictionary<long, string> NodeMaterials = new();     // Transform fileID -> "a;b"

        public long TransformOfGo(long goId)
        {
            foreach (var kv in TransformGo) if (kv.Value == goId) return kv.Key;
            return 0;
        }

        /// <summary>资产同目录下 .meta 里的 guid</summary>
        public static string GuidOf(string assetPath)
        {
            try
            {
                var meta = assetPath + ".meta";
                if (!File.Exists(meta)) return "";
                foreach (var line in File.ReadLines(meta))
                {
                    if (line.StartsWith("guid:", StringComparison.Ordinal)) return line.Substring(5).Trim();
                }
            }
            catch { }
            return "";
        }

        /// <summary>从 "{fileID: 2800000, guid: xxxx, type: 3}" 里取 guid</summary>
        public static string GuidIn(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int g = text.IndexOf("guid:", StringComparison.Ordinal);
            if (g < 0) return "";
            var rest = text.Substring(g + 5).Trim();
            int end = rest.IndexOfAny(new[] { ',', '}', ' ', '\n', '\r' });
            return (end < 0 ? rest : rest.Substring(0, end)).Trim();
        }


        public sealed class YamlMesh
        {
            public string Name = "";
            public int VertexCount;
            public float[] Positions = Array.Empty<float>();
            public float[] Normals = Array.Empty<float>();
            public float[] Uvs = Array.Empty<float>();
            public uint[] Indices = Array.Empty<uint>();
            public byte[] Skin = Array.Empty<byte>();
            public byte[] BindPoses = Array.Empty<byte>();
            public byte[] Sections = Array.Empty<byte>();
            public List<string> Bones = new();
        }

        public sealed class YamlMaterial
        {
            public string Name = "";
            public string Shader = "";
            public List<(string slot, string tex)> Textures = new();
            public List<(string name, float v)> Floats = new();
            public List<(string name, float r, float g, float b, float a)> Colors = new();
        }

        /// <summary>种子可能是相对路径（prefab/xxx.prefab），按 cabmap 所在目录解析</summary>
        public static string Resolve(string seedOrRoot)
        {
            var p = (seedOrRoot ?? "").Trim();
            if (p.Length == 0) return p;
            if (File.Exists(p) || Directory.Exists(p)) return p;
            // cabmap 行里的 Cab 就是绝对路径
            var row = CabMap.LookupByName(p);
            if (row != null && row.Cab != null && File.Exists(row.Cab)) return row.Cab;
            var baseDir = CabMap.GameRoot;
            if (string.IsNullOrEmpty(baseDir)) baseDir = CabMap.Current?.Path != null ? Path.GetDirectoryName(CabMap.Current.Path) : null;
            if (string.IsNullOrEmpty(baseDir)) return p;
            var full = Path.Combine(baseDir, p.TrimStart('\\', '/'));
            return (File.Exists(full) || Directory.Exists(full)) ? full : p;
        }

        public static bool LooksLike(string seedOrRoot)
        {
            if (string.IsNullOrEmpty(seedOrRoot)) return false;
            // 种子形态直接判定，不依赖文件系统
            if (seedOrRoot.IndexOf(".prefab", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (seedOrRoot.IndexOf(".asset", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            var p = Resolve(seedOrRoot);
            if (File.Exists(p) && p.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) return true;
            if (p.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) && File.Exists(p)) return true;
            if (p.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) && File.Exists(p)) return true;
            if (Directory.Exists(p) &&
                (Directory.GetFiles(p, "*.prefab", SearchOption.AllDirectories).Length > 0 ||
                 Directory.GetFiles(p, "*.asset", SearchOption.AllDirectories).Length > 0)) return true;
            return false;
        }

        public static YamlAsset Load(string rootOrSeed)
        {
            var a = new YamlAsset { Seed = rootOrSeed.Trim() };
            var p = Resolve(rootOrSeed);

            string dir;
            if (File.Exists(p) && p.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                dir = Path.GetDirectoryName(p);
                a.PrefabFiles.Add(p);
            }
            else
            {
                dir = p;
                a.PrefabFiles.AddRange(Directory.GetFiles(dir, "*.prefab", SearchOption.AllDirectories));
            }
            a.Root = Directory.GetParent(dir)?.FullName ?? dir;

            // 1) 先扫所有 prefab：GameObject / Transform / Light
            foreach (var pf in a.PrefabFiles)
            {
                YamlDoc doc;
                try { doc = YamlDoc.Parse(File.ReadAllText(pf)); } catch { continue; }
                foreach (var o in doc.Of(1))                       // GameObject
                {
                    var name = YamlField.Scalar(o.Body, "m_Name").Trim();
                    if (name.Length > 0) a.GoName[o.Id] = name;
                }
                foreach (var o in doc.Of(4))                       // Transform
                {
                    a.TransformGo[o.Id] = YamlField.Ref(o.Body, "m_GameObject");
                    a.TransformFather[o.Id] = YamlField.Ref(o.Body, "m_Father");
                    a.TransformPos[o.Id] = YamlField.Vec(o.Body, "m_LocalPosition", 3);
                    a.TransformRot[o.Id] = YamlField.Vec(o.Body, "m_LocalRotation", 4);
                    a.TransformScale[o.Id] = YamlField.Vec(o.Body, "m_LocalScale", 3);
                }
                foreach (var o in doc.Of(108))                     // Light
                {
                    int type = (int)YamlField.Float(o.Body, "m_Type", 0);
                    var col = YamlField.Vec(o.Body, "m_Color", 4);
                    a.Lights.Add((type == 1 ? "sun" : type == 0 ? "spot" : "point",
                        YamlField.Float(o.Body, "m_Intensity", 1f),
                        col[0], col[1], col[2],
                        YamlField.Float(o.Body, "m_Range", 10f),
                        YamlField.Float(o.Body, "m_SpotAngle", 30f)));
                }
            }

            // 2) 组装节点表
            foreach (var kv in a.TransformGo.OrderBy(k => k.Key))
            {
                long tid = kv.Key;
                var nm = a.GoName.TryGetValue(kv.Value, out var n) ? n : ("node_" + tid);
                long father = a.TransformFather.TryGetValue(tid, out var f) ? f : 0;
                a.Nodes.Add((tid, nm, father,
                    a.TransformPos.TryGetValue(tid, out var pp) ? pp : new float[3],
                    a.TransformRot.TryGetValue(tid, out var rr) ? rr : new[] { 0f, 0f, 0f, 1f },
                    a.TransformScale.TryGetValue(tid, out var ss) ? ss : new[] { 1f, 1f, 1f }));
            }

            // 2.5) 预扫 prefab 引用的 mesh guid：397 个 mesh 全解析太慢，只做真正用到的
            var wantedMesh = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pf0 in a.PrefabFiles)
            {
                string txt0;
                try { txt0 = File.ReadAllText(pf0); } catch { continue; }
                int at = 0;
                while ((at = txt0.IndexOf("m_Mesh:", at, StringComparison.Ordinal)) >= 0)
                {
                    var g0 = GuidIn(txt0.Substring(at, Math.Min(140, txt0.Length - at)));
                    if (g0.Length > 0) wantedMesh.Add(g0);
                    at += 7;
                }
            }
            Console.WriteLine($"[Yaml] prefab 引用 mesh guid {wantedMesh.Count} 个");

            // 3) mesh/*.asset
            var meshDir = Path.Combine(a.Root, "mesh");
            var meshFiles = Directory.Exists(meshDir)
                ? Directory.GetFiles(meshDir, "*.asset")
                : Directory.GetFiles(a.Root, "*.asset", SearchOption.AllDirectories);
            foreach (var mf in meshFiles)
            {
                try
                {
                    var mguid = GuidOf(mf);
                    if (wantedMesh.Count > 0 && !wantedMesh.Contains(mguid)) continue;
                    var doc = YamlDoc.Parse(File.ReadAllText(mf));
                    var o = doc.Of(43).FirstOrDefault();
                    if (o == null) continue;
                    var mesh = ParseMesh(o.Body);
                    a.Meshes.Add(mesh);
                    if (mguid.Length > 0 && !a.MeshByGuid.ContainsKey(mguid)) a.MeshByGuid[mguid] = mesh;
                }
                catch { }
            }

            // 4) material/*.mat
            var matDir = Path.Combine(a.Root, "material");
            var matFiles = Directory.Exists(matDir)
                ? Directory.GetFiles(matDir, "*.mat")
                : Array.Empty<string>();
            foreach (var mf in matFiles)
            {
                try
                {
                    var doc = YamlDoc.Parse(File.ReadAllText(mf));
                    var o = doc.Of(21).FirstOrDefault();
                    if (o == null) continue;
                    var mat = ParseMaterial(o.Body);
                    a.Materials.Add(mat);
                    var mguid = GuidOf(mf);
                    if (mguid.Length > 0 && !a.MaterialByGuid.ContainsKey(mguid)) a.MaterialByGuid[mguid] = mat;
                }
                catch { }
            }

            // 5) texture/*.png + .meta（guid → 文件 / sRGB / wrap / filter）
            var texDir = Path.Combine(a.Root, "texture");
            if (Directory.Exists(texDir))
            {
                foreach (var tf in Directory.GetFiles(texDir, "*.png"))
                {
                    var g = GuidOf(tf);
                    if (g.Length == 0) continue;
                    a.TextureFiles[g] = tf;
                    a.TextureNames[g] = Path.GetFileNameWithoutExtension(tf);
                    var meta = tf + ".meta";
                    a.TextureSrgb[g] = 1;
                    a.TextureWrap[g] = "repeat";
                    a.TextureFilter[g] = "trilinear";
                    try
                    {
                        foreach (var line in File.ReadLines(meta))
                        {
                            var t = line.Trim();
                            if (t.StartsWith("sRGBTexture:", StringComparison.Ordinal))
                                a.TextureSrgb[g] = t.EndsWith("1", StringComparison.Ordinal) ? 1 : 0;
                            else if (t.StartsWith("wrapU:", StringComparison.Ordinal))
                                a.TextureWrap[g] = t.EndsWith("0", StringComparison.Ordinal) ? "repeat" : "clamp";
                            else if (t.StartsWith("filterMode:", StringComparison.Ordinal))
                            {
                                if (t.EndsWith("0", StringComparison.Ordinal)) a.TextureFilter[g] = "point";
                                else if (t.EndsWith("2", StringComparison.Ordinal)) a.TextureFilter[g] = "trilinear";
                                else a.TextureFilter[g] = "bilinear";
                            }
                        }
                    }
                    catch { }
                }
            }

            // 6) SkinnedMeshRenderer（class 137）：m_Mesh / m_Materials / m_Bones
            foreach (var pf in a.PrefabFiles)
            {
                YamlDoc doc;
                try { doc = YamlDoc.Parse(File.ReadAllText(pf)); } catch { continue; }
                foreach (var o in doc.Of(137))
                {
                    var smr = new Smr { GoId = YamlField.Ref(o.Body, "m_GameObject") };
                    var body = o.Body;

                    int mm = body.IndexOf("m_Mesh:", StringComparison.Ordinal);
                    if (mm > 0)
                    {
                        int lineEnd = body.IndexOf('\n', mm);
                        smr.MeshGuid = GuidIn(body.Substring(mm, (lineEnd < 0 ? body.Length : lineEnd) - mm));
                    }

                    int m0 = body.IndexOf("m_Materials:", StringComparison.Ordinal);
                    if (m0 > 0)
                    {
                        int mEnd = body.IndexOf("m_StaticBatchInfo:", m0, StringComparison.Ordinal);
                        var seg = body.Substring(m0, (mEnd < 0 ? body.Length : mEnd) - m0);
                        foreach (var line in seg.Split('\n').Skip(1))
                        {
                            var g = GuidIn(line);
                            if (g.Length > 0) smr.MaterialGuids.Add(g);
                        }
                    }

                    int b0 = body.IndexOf("m_Bones:", StringComparison.Ordinal);
                    if (b0 > 0)
                    {
                        int bEnd = body.IndexOf("m_RootBone:", b0, StringComparison.Ordinal);
                        var seg = body.Substring(b0, (bEnd < 0 ? body.Length : bEnd) - b0);
                        foreach (var line in seg.Split('\n').Skip(1))
                        {
                            var t = line.Trim();
                            if (!t.StartsWith("- {fileID:", StringComparison.Ordinal)) continue;
                            int f = t.IndexOf("fileID:", StringComparison.Ordinal);
                            var num = t.Substring(f + 7).Trim().TrimStart('{').Trim();
                            int comma = num.IndexOfAny(new[] { ',', '}' });
                            if (comma > 0) num = num.Substring(0, comma).Trim();
                            if (long.TryParse(num, out var id) && id != 0) smr.BoneIds.Add(id);
                        }
                    }
                    a.Smrs.Add(smr);
                }
            }

            // 7) 回填：节点 → mesh/材质，mesh → 骨名
            foreach (var smr in a.Smrs)
            {
                if (a.MeshByGuid.TryGetValue(smr.MeshGuid, out var mesh0))
                {
                    smr.MeshName = mesh0.Name;
                    if (mesh0.Bones.Count == 0 && smr.BoneIds.Count > 0)
                    {
                        foreach (var bid in smr.BoneIds)
                        {
                            var goId = a.TransformGo.TryGetValue(bid, out var g) ? g : 0;
                            var bn = goId != 0 && a.GoName.TryGetValue(goId, out var n0) ? n0 : ("bone_" + bid);
                            smr.BoneNames.Add(bn);
                        }
                        mesh0.Bones = smr.BoneNames;
                    }
                    else smr.BoneNames = mesh0.Bones;
                }
                foreach (var mg in smr.MaterialGuids)
                {
                    smr.MaterialNames.Add(a.MaterialByGuid.TryGetValue(mg, out var mo) ? mo.Name : ("mat_" + mg.Substring(0, Math.Min(8, mg.Length))));
                }
                var tid = a.TransformOfGo(smr.GoId);
                if (tid != 0)
                {
                    a.NodeMesh[tid] = smr.MeshName;
                    a.NodeMaterials[tid] = string.Join(";", smr.MaterialNames);
                }
            }

            Console.WriteLine($"[Yaml] prefabs={a.PrefabFiles.Count} nodes={a.Nodes.Count} meshes={a.Meshes.Count} mats={a.Materials.Count} lights={a.Lights.Count} smr={a.Smrs.Count} tex={a.TextureFiles.Count}");
            return a;
        }

        private static YamlMesh ParseMesh(string body)
        {
            var m = new YamlMesh { Name = YamlField.Scalar(body, "m_Name").Trim() };
            m.VertexCount = (int)YamlField.Long(body, "m_VertexCount");

            // 顶点数据：m_DataSize + _typelessdata —— Unity YAML 里是连续 HEX，不是 base64
            int ds = body.IndexOf("m_DataSize:", StringComparison.Ordinal);
            if (ds > 0)
            {
                int tb = body.IndexOf("_typelessdata:", ds, StringComparison.Ordinal);
                if (tb > 0)
                {
                    int start = tb + "_typelessdata:".Length;
                    int end = body.IndexOf('\n', start);
                    if (end < 0) end = body.Length;
                    DecodeVertexData(m, body, HexBytes(body.Substring(start, end - start)));
                }
            }

            // 索引：m_IndexBuffer 同为连续 HEX（旧实现按空格切 token，一个 token 都切不出来 → 索引全废）
            int ib = body.IndexOf("m_IndexBuffer:", StringComparison.Ordinal);
            int indexSize = 2;
            if (ib > 0)
            {
                int start = ib + "m_IndexBuffer:".Length;
                int end = body.IndexOf('\n', start);
                var arr = HexBytes(body.Substring(start, (end < 0 ? body.Length : end) - start));
                bool idx32 = YamlField.Long(body, "m_IndexFormat") != 0;
                indexSize = idx32 ? 4 : 2;
                var idx = new uint[arr.Length / indexSize];
                for (int i = 0; i < idx.Length; i++)
                    idx[i] = idx32 ? BitConverter.ToUInt32(arr, i * 4) : BitConverter.ToUInt16(arr, i * 2);
                m.Indices = idx;
            }

            m.Sections = ParseSections(body, indexSize);
            m.Skin = ParseSkin(body, m.VertexCount);
            m.BindPoses = ParseBindPoses(body);
            return m;
        }

        /// <summary>_typelessdata / m_IndexBuffer 是连续 HEX 串：跳过空白，两字符一字节</summary>
        private static byte[] HexBytes(string text)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<byte>();
            var bytes = new List<byte>(text.Length / 2 + 1);
            int hi = -1;
            foreach (char c in text)
            {
                int v = c >= '0' && c <= '9' ? c - '0'
                      : c >= 'a' && c <= 'f' ? c - 'a' + 10
                      : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
                if (v < 0) continue;
                if (hi < 0) hi = v;
                else { bytes.Add((byte)((hi << 4) | v)); hi = -1; }
            }
            return bytes.ToArray();
        }

        /// <summary>m_SubMeshes → 每槽 (first index, index count, material slot) 三连 int32</summary>
        private static byte[] ParseSections(string body, int indexSize)
        {
            int sb = body.IndexOf("  m_SubMeshes:", StringComparison.Ordinal);
            if (sb < 0) return Array.Empty<byte>();
            int end = body.IndexOf("  m_Shapes:", sb, StringComparison.Ordinal);
            var seg = body.Substring(sb, (end < 0 ? body.Length : end) - sb);
            var outb = new List<byte>();
            int firstByte = -1, count = -1, slot = 0;
            foreach (var raw in seg.Split('\n').Skip(1))
            {
                var t = raw.Trim();
                if (t.StartsWith("- serializedVersion:", StringComparison.Ordinal))
                {
                    if (firstByte >= 0 && count > 0)
                    {
                        outb.AddRange(BitConverter.GetBytes(firstByte / indexSize));
                        outb.AddRange(BitConverter.GetBytes(count));
                        outb.AddRange(BitConverter.GetBytes(slot++));
                    }
                    firstByte = -1; count = -1;
                }
                else if (t.StartsWith("firstByte:", StringComparison.Ordinal)) int.TryParse(t.Substring(10).Trim(), out firstByte);
                else if (t.StartsWith("indexCount:", StringComparison.Ordinal)) int.TryParse(t.Substring(11).Trim(), out count);
            }
            if (firstByte >= 0 && count > 0)
            {
                outb.AddRange(BitConverter.GetBytes(firstByte / indexSize));
                outb.AddRange(BitConverter.GetBytes(count));
                outb.AddRange(BitConverter.GetBytes(slot));
            }
            return outb.ToArray();
        }

        /// <summary>m_Skin → 每顶点 32 字节：4×float32 权重 + 4×int32 骨槽（引擎契约定死的布局）</summary>
        private static byte[] ParseSkin(string body, int vertexCount)
        {
            int sk = body.IndexOf("  m_Skin:", StringComparison.Ordinal);
            if (sk < 0 || vertexCount <= 0) return Array.Empty<byte>();
            var outb = new List<byte>(vertexCount * 32);
            var w = new float[4];
            var bi = new int[4];
            int wi = 0, ii = 0;
            bool inBone = false;
            foreach (var raw in body.Substring(sk).Split('\n').Skip(1))
            {
                var t = raw.Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("- weight:", StringComparison.Ordinal)) { wi = 0; ii = 0; inBone = false; continue; }
                if (t.StartsWith("boneIndex:", StringComparison.Ordinal)) { inBone = true; continue; }
                if (t.StartsWith("serializedVersion:", StringComparison.Ordinal)) continue;
                if (t.Length < 2 || t[1] != ':') continue;
                if (t[0] != 'x' && t[0] != 'y' && t[0] != 'z' && t[0] != 'w') continue;
                var num = t.Substring(2).Trim();
                if (!inBone)
                {
                    if (wi < 4 && float.TryParse(num, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out var fv)) w[wi++] = fv;
                }
                else if (ii < 4 && int.TryParse(num, out var iv)) bi[ii++] = iv;
                if (wi == 4 && ii == 4)
                {
                    for (int q = 0; q < 4; q++) outb.AddRange(BitConverter.GetBytes(w[q]));
                    for (int q = 0; q < 4; q++) outb.AddRange(BitConverter.GetBytes(bi[q]));
                    wi = 0; ii = 0; inBone = false;
                }
            }
            return outb.ToArray();
        }

        /// <summary>m_BindPose → 每骨一个 4×4（16 个 float，e00..e33）</summary>
        private static byte[] ParseBindPoses(string body)
        {
            int bp = body.IndexOf("  m_BindPose:", StringComparison.Ordinal);
            if (bp < 0) return Array.Empty<byte>();
            int end = body.IndexOf("  m_VertexData:", bp, StringComparison.Ordinal);
            var seg = body.Substring(bp, (end < 0 ? body.Length : end) - bp);
            var outb = new List<byte>();
            var vals = new float[16];
            int fill = 0;
            foreach (var raw in seg.Split('\n').Skip(1))
            {
                var t = raw.Trim();
                if (t.StartsWith("- ", StringComparison.Ordinal)) t = t.Substring(2).Trim();
                int colon = t.IndexOf(':');
                if (colon != 3) continue;
                if (t[0] != 'e') continue;
                if (t[1] < '0' || t[1] > '3' || t[2] < '0' || t[2] > '3') continue;
                if (!float.TryParse(t.Substring(colon + 1).Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var fv)) continue;
                vals[fill++] = fv;
                if (fill == 16)
                {
                    for (int q = 0; q < 16; q++) outb.AddRange(BitConverter.GetBytes(vals[q]));
                    fill = 0;
                }
            }
            return outb.ToArray();
        }

        /// <summary>通道在 stride 里占多少字节（Unity VertexFormat → 大小）</summary>
        private static int ChannelBytes(int format, int dim)
        {
            switch (format)
            {
                case 1: return 2 * dim;                       // Float16
                case 2: case 3: return dim;                  // UNorm8 / SNorm8
                case 4: case 5: return 2 * dim;               // UNorm16 / SNorm16
                case 6: case 7: return dim;                  // UNorm8x4 / SNorm8x4
                case 8: case 9: case 10: case 11: return 2 * dim;
                default: return 4 * dim;                     // Float32 / UInt32 …
            }
        }

        /// <summary>按 m_Channels 切 position / normal / uv0（Unity 通道语义固定：0/1/4）</summary>
        private static void DecodeVertexData(YamlMesh m, string body, byte[] raw)
        {
            int ch = body.IndexOf("m_Channels:", StringComparison.Ordinal);
            if (ch < 0) return;
            int che = body.IndexOf("m_DataSize:", ch, StringComparison.Ordinal);
            var seg = body.Substring(ch, (che < 0 ? body.Length : che) - ch);
            var entries = new List<(int stream, int offset, int format, int dim)>();
            int cs = 0, co = 0, cf = 0, cd = 0;
            bool started = false;
            foreach (var rawline in seg.Split('\n').Skip(1))
            {
                var t = rawline.Trim();
                if (t.StartsWith("- stream:", StringComparison.Ordinal))
                {
                    if (started) entries.Add((cs, co, cf, cd));
                    started = true;
                    int.TryParse(t.Substring(9).Trim(), out cs);
                    co = 0; cf = 0; cd = 0;
                }
                else if (t.StartsWith("offset:", StringComparison.Ordinal)) int.TryParse(t.Substring(7).Trim(), out co);
                else if (t.StartsWith("format:", StringComparison.Ordinal)) int.TryParse(t.Substring(7).Trim(), out cf);
                else if (t.StartsWith("dimension:", StringComparison.Ordinal)) int.TryParse(t.Substring(10).Trim(), out cd);
            }
            if (started) entries.Add((cs, co, cf, cd));
            if (entries.Count == 0 || m.VertexCount <= 0) return;

            int stride = 0;
            foreach (var e in entries)
            {
                if (e.stream == 0 && e.dim > 0)
                    stride = Math.Max(stride, e.offset + ChannelBytes(e.format, e.dim));
            }
            if (stride <= 0) return;
            if (raw.Length < stride * m.VertexCount) return;

            int posOff = entries.Count > 0 && entries[0].dim >= 3 && entries[0].format == 0 ? entries[0].offset : -1;
            int norOff = entries.Count > 1 && entries[1].dim >= 3 && entries[1].format == 0 ? entries[1].offset : -1;
            int uvOff = entries.Count > 4 && entries[4].dim >= 2 && entries[4].format == 0 ? entries[4].offset : -1;

            var pos = new float[m.VertexCount * 3];
            var nor = new float[m.VertexCount * 3];
            var uv = new float[m.VertexCount * 2];
            for (int i = 0; i < m.VertexCount; i++)
            {
                int b = i * stride;
                if (posOff >= 0) ReadVec(raw, b + posOff, pos, i * 3, 3);
                if (norOff >= 0) ReadVec(raw, b + norOff, nor, i * 3, 3);
                if (uvOff >= 0) ReadVec(raw, b + uvOff, uv, i * 2, 2);
            }
            m.Positions = pos; m.Normals = nor; m.Uvs = uv;
        }

        private static void ReadVec(byte[] raw, int off, float[] dst, int at, int n)
        {
            for (int k = 0; k < n; k++)
            {
                int p = off + k * 4;
                dst[at + k] = (p + 4 <= raw.Length) ? BitConverter.ToSingle(raw, p) : 0f;
            }
        }

        private static YamlMaterial ParseMaterial(string body)
        {
            var m = new YamlMaterial { Name = YamlField.Scalar(body, "m_Name").Trim() };
            // m_Shader: {fileID: 4800000, guid: xxx, type: 3}  —— 名字读不到，用 guid 占位
            m.Shader = YamlField.Scalar(body, "m_Shader");

            int te = body.IndexOf("m_TexEnvs:", StringComparison.Ordinal);
            if (te > 0)
            {
                var seg = body.Substring(te);
                string slot = null;
                foreach (var raw in seg.Split('\n').Skip(1))
                {
                    var t = raw.Trim();
                    if (t.StartsWith("- ", StringComparison.Ordinal) && t.EndsWith(":", StringComparison.Ordinal) && !t.Contains("fileID"))
                    { slot = t.Substring(2).TrimEnd(':'); continue; }
                    if (slot != null && t.StartsWith("m_Texture:", StringComparison.Ordinal))
                    {
                        var tg = GuidIn(t);
                        if (tg.Length > 0) m.Textures.Add((slot, tg));
                        slot = null;
                    }
                    if (t.StartsWith("m_Floats:", StringComparison.Ordinal)) break;
                }
            }

            int fl = body.IndexOf("m_Floats:", StringComparison.Ordinal);
            if (fl > 0)
            {
                string name = null;
                foreach (var raw in body.Substring(fl).Split('\n').Skip(1))
                {
                    var t = raw.Trim();
                    if (t.StartsWith("- ", StringComparison.Ordinal) && t.EndsWith(":", StringComparison.Ordinal))
                    { name = t.Substring(2).TrimEnd(':'); continue; }
                    if (name != null && t.StartsWith("m_Value", StringComparison.Ordinal))
                    {
                        var num = t.Substring(t.IndexOf(':') + 1).Trim();
                        if (float.TryParse(num, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var v)) m.Floats.Add((name, v));
                        name = null;
                    }
                    if (t.StartsWith("m_Colors:", StringComparison.Ordinal)) break;
                }
            }
            return m;
        }
    }
}

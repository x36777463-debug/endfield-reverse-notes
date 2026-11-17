// CabMap —— bundle 名 → 文件位置 的索引
// 捷径：直接读我们已生成的 vfs_index.tsv（418,339 条，列：group blc name chunk off len enc bt）
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Ruri.RipperHook.BlenderBridge
{
    public sealed class CabMapHandle : IDisposable
    {
        public string Path;
        public List<CabRow> Rows = new();
        public List<string> CabNames = new();             // chunk 名 / .ab 名
        private readonly List<IDisposable> _pins = new();

        public void AddPin(IDisposable d) => _pins.Add(d);

        public void ReleasePins()
        {
            foreach (var p in _pins) { try { p.Dispose(); } catch { } }
            _pins.Clear();
        }

        public void Dispose() => ReleasePins();
    }

    public sealed class CabRow
    {
        public string Name;      // Data/Bundles/Windows/main/xxx.ab
        public string Cab;       // chunk 哈希名（或 .ab 名）
        public long Offset;
        public long Length;
        public byte Enc;
        public byte BlockType;
    }

    public static class CabMap
    {
        /// <summary>
        /// 从 vfs_index.tsv 构建 cabmap。
        /// game_root 支持两种：
        ///   ① 直接指向 vfs_index.tsv
        ///   ② 指向 StreamingAssets（此时约定索引在 &lt;root&gt;\vfs_index.tsv 或环境变量）
        /// </summary>
    /// <summary>裸 Unity 资产目录（*.prefab / *.asset / *.mat）</summary>
    public static bool IsAssetFolder(string root)
    {
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return false;
        try
        {
            if (Directory.GetFiles(root, "*.prefab", SearchOption.AllDirectories).Length > 0) return true;
            if (Directory.GetFiles(root, "*.asset", SearchOption.AllDirectories).Length > 0) return true;
            if (Directory.GetFiles(root, "*.mat", SearchOption.AllDirectories).Length > 0) return true;
        }
        catch { }
        return false;
    }

    /// <summary>扫裸资产目录：path -> (offset 0, size)，Cab 存绝对路径</summary>
    public static void BuildFromFolder(string root, string out_path)
    {
        var handle = new CabMapHandle { Path = out_path };
        var cabIndex = new Dictionary<string, int>();
        var exts = new[] { "*.prefab", "*.asset", "*.mat", "*.png", "*.shader", "*.anim", "*.controller", "*.unity", "*.fbx" };
        int count = 0;
        foreach (var ext in exts)
        {
            string[] files;
            try { files = Directory.GetFiles(root, ext, SearchOption.AllDirectories); }
            catch { continue; }
            foreach (var abs in files)
            {
                var rel = abs.Substring(root.Length).TrimStart((char)92, (char)47).Replace((char)92, (char)47);
                var fi = new FileInfo(abs);
                if (!cabIndex.TryGetValue(abs, out var ix))
                {
                    cabIndex[abs] = ix = handle.CabNames.Count;
                    handle.CabNames.Add(abs);
                }
                handle.Rows.Add(new CabRow { Name = rel, Cab = abs, Offset = 0, Length = fi.Length });
                count++;
            }
        }
        Save(handle, out_path);
        Console.WriteLine("[CabMap] 裸资产目录索引 " + count + " 个文件 -> " + out_path);
    }

        public static void Build(string game_root, string out_path)
        {
        if (IsAssetFolder(game_root))
        {
            Console.WriteLine("[CabMap] asset folder mode");
            BuildFromFolder(game_root.Trim(), out_path);
            return;
        }
            var tsv = ResolveIndex(game_root);
            Console.WriteLine($"[CabMap] 读索引 {tsv}");

            var handle = new CabMapHandle { Path = out_path };
            var cabIndex = new Dictionary<string, int>();

            using (var sr = new StreamReader(tsv, Encoding.UTF8))
            {
                string header = sr.ReadLine();          // 跳过表头
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    var p = line.Split('\t');
                    if (p.Length < 8) continue;

                    var row = new CabRow
                    {
                        Name  = p[2],
                        Cab   = p[3],
                        Offset = long.Parse(p[4]),
                        Length = long.Parse(p[5]),
                        Enc    = byte.Parse(p[6]),
                        BlockType = byte.Parse(p[7]),
                    };
                    handle.Rows.Add(row);

                    if (!cabIndex.ContainsKey(row.Cab))
                    {
                        cabIndex[row.Cab] = handle.CabNames.Count;
                        handle.CabNames.Add(row.Cab);
                    }
                }
            }

            Console.WriteLine($"[CabMap] {handle.Rows.Count} 行, {handle.CabNames.Count} cab");
            Save(handle, out_path);
        }

        private static string ResolveIndex(string root)
        {
            if (!string.IsNullOrEmpty(root) && File.Exists(root)) return root;

            var env = Environment.GetEnvironmentVariable("RURI_VFS_INDEX");
            var candidates = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrEmpty(env)) candidates.Add(env);
            if (!string.IsNullOrEmpty(root))
            {
                candidates.Add(Path.Combine(root, "vfs_index.tsv"));
                var sa = Path.Combine(root, "Endfield_Data", "StreamingAssets");
                candidates.Add(Path.Combine(sa, "vfs_index.tsv"));
                candidates.Add(Path.Combine(sa, "VFS", "vfs_index.tsv"));
                candidates.Add(Path.Combine(root, "StreamingAssets", "vfs_index.tsv"));
            }
            candidates.Add(@"F:\ek_dump\vfs_index\vfs_index.tsv");

            foreach (var c in candidates)
                if (File.Exists(c)) { Console.WriteLine($"[CabMap] 使用索引: {c}"); return c; }

            throw new FileNotFoundException(
                "找不到 vfs_index.tsv。把它放到 <游戏目录>\\Endfield_Data\\StreamingAssets\\ 下，或设环境变量 RURI_VFS_INDEX 指向它。");
        }

        // ------------------------------------------------------------------
        // 自定义 cabmap 二进制格式（插件只当不透明文件，格式自由）
        // ------------------------------------------------------------------
        private const uint Magic = 0x314D4352;   // "RCM1"

        public static void Save(CabMapHandle h, string path)
        {
            using var w = new BinaryWriter(File.Create(path), Encoding.UTF8);
            w.Write(Magic);
            w.Write(1u);                          // version
            w.Write((uint)h.Rows.Count);
            w.Write((uint)h.CabNames.Count);

            // 字符串表
            var sb = new MemoryStream();
            var offsets = new List<(int off, int len)>();
            foreach (var r in h.Rows)
            {
                var b = Encoding.UTF8.GetBytes(r.Name ?? "");
                offsets.Add(((int)sb.Position, b.Length));
                sb.Write(b, 0, b.Length);
            }
            w.Write((uint)sb.Length);
            w.Write(sb.ToArray());

            for (int i = 0; i < h.Rows.Count; i++)
            {
                var r = h.Rows[i];
                w.Write(offsets[i].off);
                w.Write(offsets[i].len);
                w.Write(r.Offset);
                w.Write(r.Length);
                w.Write(r.Enc);
                w.Write(r.BlockType);
                w.Write((ushort)0);               // pad
                w.Write(h.CabNames.IndexOf(r.Cab));   // cab 索引
            }
            foreach (var c in h.CabNames)
            {
                var b = Encoding.UTF8.GetBytes(c ?? "");
                w.Write((ushort)b.Length);
                w.Write(b);
            }
        }

        /// <summary>最近一次 Load 的表，供 statement 层查行</summary>
        public static CabMapHandle Current;
        /// <summary>游戏根目录（Initialize 时设置），用于定位 .chk</summary>
        public static string GameRoot = "";

        private static Dictionary<string, string> _chunkCache;

        /// <summary>按逻辑路径查行</summary>
        public static CabRow LookupByName(string name)
        {
            var h = Current;
            if (h == null || string.IsNullOrEmpty(name)) return null;
            foreach (var r in h.Rows)
                if (string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)) return r;
            return null;
        }

        /// <summary>chunk 名 → .chk 真实路径</summary>
        public static string ChunkPathOf(string cab)
        {
            if (string.IsNullOrEmpty(cab)) return null;
            // 裸资产目录模式：Cab 直接就是文件绝对路径
            if (cab.IndexOf(':') == 1 && File.Exists(cab)) return cab;
            if (_chunkCache == null)
            {
                _chunkCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var roots = new List<string>();
                var env = Environment.GetEnvironmentVariable("RURI_VFS");
                if (!string.IsNullOrEmpty(env)) roots.Add(env);
                if (!string.IsNullOrEmpty(GameRoot))
                {
                    roots.Add(Path.Combine(GameRoot, "Endfield_Data", "StreamingAssets", "VFS"));
                    roots.Add(Path.Combine(GameRoot, "StreamingAssets", "VFS"));
                }
                foreach (var r in roots)
                {
                    if (!Directory.Exists(r)) continue;
                    foreach (var f in Directory.GetFiles(r, "*.chk", SearchOption.AllDirectories))
                        _chunkCache[Path.GetFileNameWithoutExtension(f)] = f;
                    if (_chunkCache.Count > 0) break;
                }
                Console.WriteLine($"[CabMap] chunk 路径缓存 {_chunkCache.Count} 个");
            }
            return _chunkCache.TryGetValue(cab, out var p) ? p : null;
        }

        public static CabMapHandle Load(string path)
        {
            var h = new CabMapHandle { Path = path };
            using var r = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
            if (r.ReadUInt32() != Magic) throw new InvalidDataException("cabmap magic 不符");
            r.ReadUInt32();                                   // version
            int rowCount = (int)r.ReadUInt32();
            int cabCount = (int)r.ReadUInt32();
            int strBytes = (int)r.ReadUInt32();
            var strTable = r.ReadBytes(strBytes);

            var rows = new List<CabRow>(rowCount);
            var cabIdx = new int[rowCount];
            for (int i = 0; i < rowCount; i++)
            {
                int off = r.ReadInt32(), len = r.ReadInt32();
                var name = Encoding.UTF8.GetString(strTable, off, len);
                rows.Add(new CabRow
                {
                    Name = name,
                    Offset = r.ReadInt64(),
                    Length = r.ReadInt64(),
                    Enc = r.ReadByte(),
                    BlockType = r.ReadByte(),
                });
                r.ReadUInt16();                               // pad
                cabIdx[i] = r.ReadInt32();
            }
            h.Rows = rows;

            for (int i = 0; i < cabCount; i++)
            {
                int len = r.ReadUInt16();
                h.CabNames.Add(Encoding.UTF8.GetString(r.ReadBytes(len)));
            }

            for (int i = 0; i < h.Rows.Count; i++)
            {
                int ci = cabIdx[i];
                h.Rows[i].Cab = (ci >= 0 && ci < h.CabNames.Count) ? h.CabNames[ci] : "";
            }

            Current = h;
            Console.WriteLine($"[CabMap] loaded {h.Rows.Count} 行, {h.CabNames.Count} cab");
            return h;
        }
    }
}

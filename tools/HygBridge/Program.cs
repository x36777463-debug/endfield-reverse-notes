// HygBridge -- Arknights: Endfield asset bridge
//   VFS(.blc/.chk) -> raw entry -> standard UnityFS bundle -> (AssetRipper | own YAML writer)
//
// Commands:
//   dump    <StreamingAssets> <outDir> [--filter rgx] [--limit N] [--max-bytes N]
//   bundle  <StreamingAssets> <outDir> [--filter rgx] [--limit N] [--max-bytes N]
//   convert <inDir|inFile>    <outDir>
//   probe   <inDir|inFile>
//   prefab  <inDir|inFile> [--roots N] [--name rgx] [--json out.json] [--summary]
//   dumpobj <inDir|inFile> --type Class --name rgx [--chars N]
//   raw     <inDir|inFile> <ClassName> [N]
//   lights  <inDir|inFile>
//   yaml    <bundleDir> <outAssetsRoot> [--char NAME] [--lod 0] [--png dir] [--no-mesh|--no-mat|--no-prefab]

using System.Buffers.Binary;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AnimeStudio;
using AnimeStudio.Endfield;
using HygBridge;
using AS = AnimeStudio;
using FileInfo = System.IO.FileInfo;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0) { Usage(); return 1; }
            switch (args[0].ToLowerInvariant())
            {
                case "dump": return Dump(args);
                case "bundle": return BundleCmd(args);
                case "convert": return ConvertCmd(args);
                case "probe": return Probe(args);
                case "prefab": return PrefabCmd(args);
                case "dumpobj": return DumpObj(args);
                case "raw": return RawCmd(args);
                case "lights": return LightsCmd(args);
                case "yaml": return YamlCmd(args);
                case "texrefs": return TexRefsCmd(args);
                default: Usage(); return 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FATAL: " + ex);
            return 2;
        }
    }

    private static void Usage()
    {
        Console.WriteLine("""
        hygbridge -- Endfield asset bridge

          dump    <StreamingAssets> <outDir> [--filter rgx] [--limit N] [--max-bytes N]
          bundle  <StreamingAssets> <outDir> [--filter rgx] [--limit N]
          convert <inDir|inFile>    <outDir>
          probe   <inDir|inFile>
          prefab  <inDir|inFile> [--roots N] [--name rgx] [--json out.json] [--summary]
          dumpobj <inDir|inFile> --type Class --name rgx [--chars N]
          raw     <inDir|inFile> <ClassName> [N]
          lights  <inDir|inFile>
          yaml    <bundleDir> <outAssetsRoot> [--char NAME] [--lod 0] [--png dir]
        """);
    }

    // ------------------------------------------------------------------ args
    private static (string path, string outDir, string filter, int limit, long maxBytes) ParseCommon(string[] args, int skip)
    {
        string path = null, outDir = null, filter = null;
        int limit = int.MaxValue;
        long maxBytes = long.MaxValue;
        var positional = new List<string>();
        for (int i = skip; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--filter": filter = args[++i]; break;
                case "--limit": limit = int.Parse(args[++i]); break;
                case "--max-bytes": maxBytes = long.Parse(args[++i]); break;
                default: positional.Add(args[i]); break;
            }
        }
        if (positional.Count > 0) path = positional[0];
        if (positional.Count > 1) outDir = positional[1];
        return (path, outDir, filter, limit, maxBytes);
    }

    private static string[] LoadTargets(string input, string pattern = "*.bundle")
        => Directory.Exists(input)
            ? Directory.GetFiles(input, pattern).OrderBy(x => x).ToArray()
            : new[] { input };

    private static AS.AssetsManager NewManager(string[] files)
    {
        var mgr = new AS.AssetsManager { Game = AS.GameManager.GetGame(AS.GameType.ArknightsEndfield) };
        mgr.LoadFiles(files);
        return mgr;
    }

    // ------------------------------------------------------------ dump (VFS)
    private static int Dump(string[] args)
    {
        var (sa, outDir, filter, limit, maxBytes) = ParseCommon(args, 1);
        if (sa == null || outDir == null) { Usage(); return 1; }
        Directory.CreateDirectory(outDir);

        var loader = new VfsLoader(sa, Keys.ChaCha20Key);
        if (!loader.TryLoadBlockInfo(BlockType.Bundle, out var info))
        {
            Console.Error.WriteLine("Bundle block not found in this VFS layer");
            return 3;
        }

        var regex = filter == null ? null : new Regex(filter, RegexOptions.IgnoreCase);
        int dumped = 0; long bytes = 0;
        foreach (var chunk in info.Chunks)
        {
            foreach (var file in chunk.Files)
            {
                if (file.BlockType != BlockType.Bundle) continue;
                var name = Path.GetFileName(file.FileName);
                if (regex != null && !regex.IsMatch(file.FileName)) continue;

                var target = Path.Combine(outDir, name);
                using (var fs = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                    loader.ExtractFile(BlockType.Bundle, chunk, file, fs);

                dumped++; bytes += file.Length;
                if (dumped % 25 == 0 || dumped == limit)
                    Console.WriteLine($"  dumped {dumped}  ({bytes / 1048576.0:F1} MB)  {name}");
                if (dumped >= limit || bytes >= maxBytes)
                {
                    Console.WriteLine($"stop: {dumped} files / {bytes / 1048576.0:F1} MB");
                    return 0;
                }
            }
        }
        Console.WriteLine($"done: {dumped} bundles / {bytes / 1048576.0:F1} MB -> {outDir}");
        return 0;
    }

    private static int BundleCmd(string[] args)
    {
        var (sa, outDir, filter, limit, maxBytes) = ParseCommon(args, 1);
        if (sa == null || outDir == null) { Usage(); return 1; }
        var raw = Path.Combine(outDir, "_hyg");
        Directory.CreateDirectory(raw);
        var rc = Dump(new[] { "dump", sa, raw, "--filter", filter ?? ".*", "--limit", limit.ToString(), "--max-bytes", maxBytes.ToString() });
        if (rc != 0) return rc;
        return ConvertCmd(new[] { "convert", raw, Path.Combine(outDir, "bundles") });
    }

    // ------------------------------------------------- convert (VFS -> UnityFS)
    private static int ConvertCmd(string[] args)
    {
        if (args.Length < 3) { Usage(); return 1; }
        var input = args[1];
        var outDir = args[2];
        Directory.CreateDirectory(outDir);

        var files = Directory.Exists(input) ? Directory.GetFiles(input).OrderBy(x => x).ToArray() : new[] { input };
        int ok = 0, already = 0, failed = 0;
        foreach (var f in files)
        {
            var outPath = Path.Combine(outDir, Path.GetFileNameWithoutExtension(f) + ".bundle");
            try
            {
                using var reader = new FileReader(f);
                switch (reader.FileType)
                {
                    case FileType.HygFile:
                        WriteUnityFs(outPath, new HygFile(reader, f).fileList);
                        ok++;
                        break;
                    case FileType.VFSFile:
                        // Each .blc entry is itself a VFS container; inside are CAB-* serialized files.
                        WriteUnityFs(outPath, new VFSFile(reader, f, GameType.ArknightsEndfield).fileList);
                        ok++;
                        break;
                    case FileType.BundleFile:
                        File.Copy(f, outPath, true);
                        already++;
                        break;
                    default:
                        Console.Error.WriteLine($"skip {Path.GetFileName(f)}: FileType={reader.FileType}");
                        failed++;
                        break;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"FAIL {Path.GetFileName(f)}: {ex.Message}");
                failed++;
            }
        }
        Console.WriteLine($"convert done: converted={ok} already-unityfs={already} failed={failed} -> {outDir}");
        return failed == 0 ? 0 : 4;
    }

    /// <summary>Re-pack decoded container files into a plain UnityFS v7 bundle (uncompressed blocks).</summary>
    private static void WriteUnityFs(string outPath, List<StreamFile> files)
    {
        if (files == null || files.Count == 0) throw new InvalidDataException("no stream files in container");

        var entries = new List<(string path, byte[] data)>(files.Count);
        foreach (var sf in files)
        {
            sf.stream.Position = 0;
            using var ms = new MemoryStream();
            sf.stream.CopyTo(ms);
            entries.Add((string.IsNullOrEmpty(sf.path) ? sf.fileName : sf.path, ms.ToArray()));
        }

        using var blockStream = new MemoryStream();
        var nodes = new List<(long offset, long size, uint flags, string path)>();
        foreach (var (path, data) in entries)
        {
            var pad = (int)((16 - (blockStream.Position & 15)) & 15);
            for (int i = 0; i < pad; i++) blockStream.WriteByte(0);
            var offset = blockStream.Position;
            blockStream.Write(data, 0, data.Length);

            uint flags = 0;
            var lower = path.ToLowerInvariant();
            if (!lower.EndsWith(".ress") && !lower.EndsWith(".resource") && !lower.EndsWith(".assets")) flags = 4;
            nodes.Add((offset, data.Length, flags, path));
        }
        var blockData = blockStream.ToArray();

        using var bi = new MemoryStream();
        bi.Write(MD5.HashData(blockData), 0, 16);
        WriteI32BE(bi, 1);
        WriteU32BE(bi, (uint)blockData.Length);
        WriteU32BE(bi, (uint)blockData.Length);
        bi.WriteByte(0); bi.WriteByte(0);
        WriteI32BE(bi, nodes.Count);
        foreach (var n in nodes)
        {
            WriteI64BE(bi, n.offset);
            WriteI64BE(bi, n.size);
            WriteU32BE(bi, n.flags);
            var pb = Encoding.UTF8.GetBytes(n.path);
            bi.Write(pb, 0, pb.Length);
            bi.WriteByte(0);
        }
        var blocksInfo = bi.ToArray();

        const string unityVer = "2021.3.34f5";
        using var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        var sig = Encoding.ASCII.GetBytes("UnityFS");
        fs.Write(sig, 0, sig.Length); fs.WriteByte(0);
        WriteU32BE(fs, 7);
        WriteCString(fs, unityVer);
        WriteCString(fs, unityVer);
        var sizePos = fs.Position;
        WriteI64BE(fs, 0);
        WriteU32BE(fs, (uint)blocksInfo.Length);
        WriteU32BE(fs, (uint)blocksInfo.Length);
        WriteU32BE(fs, 0x40);

        Align16(fs);
        fs.Write(blocksInfo, 0, blocksInfo.Length);
        fs.Write(blockData, 0, blockData.Length);

        var size = fs.Position;
        fs.Position = sizePos;
        WriteI64BE(fs, size);
        fs.Position = size;
    }

    // ---------------------------------------------------------------- probe
    private static int Probe(string[] args)
    {
        if (args.Length < 2) { Usage(); return 1; }
        var files = LoadTargets(args[1]).Take(8).ToArray();
        var mgr = NewManager(files);

        var ttField = typeof(SerializedFile).GetField("m_EnableTypeTree", BindingFlags.NonPublic | BindingFlags.Instance);
        Console.WriteLine($"bundles loaded: {files.Length}, serialized files: {mgr.assetsFileList.Count}");
        foreach (var sf in mgr.assetsFileList)
        {
            var tt = ttField?.GetValue(sf);
            var classes = sf.Objects == null
                ? "-"
                : string.Join(",", sf.Objects.GroupBy(o => o.type).OrderByDescending(g => g.Count()).Take(8).Select(g => $"{g.Key}x{g.Count()}"));
            var typeTrees = sf.m_Types != null && sf.m_Types.Count > 0 && sf.m_Types[0].m_Type != null
                ? $"nodes={sf.m_Types[0].m_Type.m_Nodes?.Count ?? 0}"
                : "nodes=n/a";
            Console.WriteLine($"  {sf.fileName}: unity={sf.unityVersion} ver=[{string.Join('.', sf.version)}] enableTypeTree={tt} ({typeTrees}) objects={sf.Objects?.Count} types={classes}");
        }
        return 0;
    }

    // --------------------------------------------------------------- prefab
    private static int PrefabCmd(string[] args)
    {
        if (args.Length < 2) { Usage(); return 1; }
        var input = args[1];
        int roots = 2; string nameFilter = null, jsonOut = null; bool summaryOnly = false;
        for (int i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--roots": roots = int.Parse(args[++i]); break;
                case "--name": nameFilter = args[++i]; break;
                case "--json": jsonOut = args[++i]; break;
                case "--summary": summaryOnly = true; break;
            }
        }
        var regex = nameFilter == null ? null : new Regex(nameFilter, RegexOptions.IgnoreCase);
        var mgr = NewManager(LoadTargets(input));

        var json = new List<object>();
        int printed = 0;
        foreach (var sf in mgr.assetsFileList)
        {
            var objs = sf.Objects ?? new List<AS.Object>();
            var gos = objs.OfType<GameObject>().ToList();
            if (gos.Count == 0) continue;
            var smrs = objs.OfType<SkinnedMeshRenderer>().ToList();
            Console.WriteLine($"\n### {sf.fileName}   GameObject={gos.Count}  SkinnedMeshRenderer={smrs.Count}  Mesh={objs.OfType<Mesh>().Count()}  Material={objs.OfType<Material>().Count()}");
            if (summaryOnly) continue;

            foreach (var go in gos)
            {
                var tr = go.m_Transform;
                if (tr == null) continue;
                if (tr.m_Father != null && !tr.m_Father.IsNull) continue;
                if (regex != null && !regex.IsMatch(go.m_Name ?? "")) continue;
                if (printed >= roots) break;
                printed++;
                Console.WriteLine($"  root: {go.m_Name}");
                var nodes = new List<object>();
                Walk(go, "", 1, nodes);
                json.Add(new { bundle = sf.fileName, prefab = go.m_Name, unity = sf.unityVersion, nodes });
            }
        }

        if (jsonOut != null)
        {
            File.WriteAllText(jsonOut, System.Text.Json.JsonSerializer.Serialize(json, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"\njson -> {jsonOut}  ({json.Count} prefab roots)");
        }
        return 0;
    }

    private static string BoneName(Transform t)
    {
        if (t == null) return "";
        return t.m_GameObject != null && t.m_GameObject.TryGet(out GameObject g) && g != null ? g.m_Name : "";
    }

    private static void Walk(GameObject go, string parentPath, int depth, List<object> sink)
    {
        var path = string.IsNullOrEmpty(parentPath) ? go.m_Name : parentPath + "/" + go.m_Name;
        var comps = new List<object>();
        foreach (var p in go.m_Components ?? new List<PPtr<Component>>())
        {
            if (!p.TryGet<Component>(out var c) || c == null) continue;
            comps.Add(new { type = c.type.ToString(), pathId = c.m_PathID });
        }

        object smr = null;
        if (go.m_SkinnedMeshRenderer != null)
        {
            var s = go.m_SkinnedMeshRenderer;
            smr = new
            {
                mesh = s.m_Mesh?.Name,
                boneCount = s.m_Bones?.Count ?? 0,
                bones = s.m_Bones?.Select(bp => BoneName(bp.TryGet(out Transform bt2) ? bt2 : null)).ToArray() ?? Array.Empty<string>(),
                rootBone = BoneName(s.m_RootBone != null && !s.m_RootBone.IsNull && s.m_RootBone.TryGet(out Transform rb) ? rb : null),
                materials = s.m_Materials?.Select(m => m.Name).ToArray() ?? Array.Empty<string>(),
                enabled = s.m_Enabled,
            };
        }
        object animator = null;
        if (go.m_Animator != null)
            animator = new { controller = go.m_Animator.m_Controller?.Name, avatar = go.m_Animator.m_Avatar?.Name };

        sink.Add(new
        {
            path,
            depth,
            name = go.m_Name,
            active = go.m_IsActive,
            layer = go.m_Layer,
            components = comps,
            skinnedMeshRenderer = smr,
            animator,
        });

        var pad = new string(' ', depth * 2);
        var extra = smr != null ? $"  [SMR bones={(smr as dynamic).boneCount}]" : "";
        Console.WriteLine($"{pad}- {go.m_Name}  ({comps.Count} comps){extra}");

        foreach (var cp in go.m_Transform?.m_Children ?? new List<PPtr<Transform>>())
        {
            if (!cp.TryGet<Transform>(out var ct) || ct == null) continue;
            if (!ct.m_GameObject.TryGet<GameObject>(out var cgo) || cgo == null) continue;
            Walk(cgo, path, depth + 1, sink);
        }
    }

    // -------------------------------------------------------------- dumpobj
    private static int DumpObj(string[] args)
    {
        if (args.Length < 2) { Usage(); return 1; }
        var input = args[1];
        string typeName = null, nameFilter = null; int chars = 6000;
        for (int i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--type": typeName = args[++i]; break;
                case "--name": nameFilter = args[++i]; break;
                case "--chars": chars = int.Parse(args[++i]); break;
            }
        }
        var regex = nameFilter == null ? null : new Regex(nameFilter, RegexOptions.IgnoreCase);
        var mgr = NewManager(LoadTargets(input));

        int hits = 0;
        foreach (var sf in mgr.assetsFileList)
            foreach (var o in sf.Objects ?? new List<AS.Object>())
            {
                if (typeName != null && !string.Equals(o.type.ToString(), typeName, StringComparison.OrdinalIgnoreCase)) continue;
                if (regex != null && !regex.IsMatch(o.Name ?? "")) continue;
                var text = o.Dump();
                Console.WriteLine($"\n===== {sf.fileName} :: {o.type} :: {o.Name} :: pathID={o.m_PathID} =====");
                Console.WriteLine(text.Length > chars ? text[..chars] + $"\n... ({text.Length} chars total)" : text);
                if (++hits >= 3) return 0;
            }
        Console.WriteLine("no match");
        return 0;
    }

    // ----------------------------------------------------------------- raw
    private static int RawCmd(string[] args)
    {
        if (args.Length < 4) { Usage(); return 1; }
        var input = args[1];
        var typeName = args[2];
        int limit = int.TryParse(args[3], out var l) ? l : 3;
        var mgr = NewManager(LoadTargets(input));
        int hits = 0;
        foreach (var sf in mgr.assetsFileList)
            foreach (var o in sf.Objects ?? new List<AS.Object>())
            {
                if (!string.Equals(o.type.ToString(), typeName, StringComparison.OrdinalIgnoreCase)) continue;
                var raw = o.GetRawData();
                Console.WriteLine($"\n===== {sf.fileName} :: {o.type} :: {(string.IsNullOrEmpty(o.Name) ? "(unnamed)" : o.Name)} :: pathID={o.m_PathID} :: {raw.Length} bytes =====");
                var show = Math.Min(raw.Length, 320);
                for (int i = 0; i < show; i += 16)
                {
                    var chunk = raw.AsSpan(i, Math.Min(16, show - i)).ToArray();
                    var hex = string.Join(' ', chunk.Select(b => b.ToString("x2")));
                    var asc = new string(chunk.Select(b => b >= 32 && b < 127 ? (char)b : '.').ToArray());
                    Console.WriteLine($"  {i:x4}  {hex,-48}  {asc}");
                }
                var floats = new List<string>();
                for (int i = 0; i + 4 <= Math.Min(raw.Length, 256); i += 4)
                {
                    var fv = BitConverter.ToSingle(raw, i);
                    if (float.IsFinite(fv) && Math.Abs(fv) > 1e-6 && Math.Abs(fv) < 1e6) floats.Add($"+0x{i:x3}={fv:0.###}");
                }
                Console.WriteLine("  floats: " + string.Join("  ", floats));
                if (++hits >= limit) return 0;
            }
        Console.WriteLine("no match");
        return 0;
    }

    // --------------------------------------------------------------- lights
    private static int LightsCmd(string[] args)
    {
        if (args.Length < 2) { Usage(); return 1; }
        var mgr = NewManager(LoadTargets(args[1]));
        foreach (var sf in mgr.assetsFileList)
        {
            var gos = (sf.Objects ?? new List<AS.Object>()).OfType<GameObject>().ToList();
            bool header = false;
            foreach (var go in gos)
                foreach (var p in go.m_Components ?? new List<PPtr<Component>>())
                {
                    if (!p.TryGet<AS.Object>(out var c) || c == null) continue;
                    if (c.type != ClassIDType.Light) continue;
                    if (!header) { Console.WriteLine($"\n### {sf.fileName}"); header = true; }
                    var raw = c.GetRawData();
                    string Fx(int off) => off + 4 <= raw.Length ? BitConverter.ToSingle(raw, off).ToString("0.###") : "?";
                    string Ix(int off) => off + 4 <= raw.Length ? BitConverter.ToInt32(raw, off).ToString() : "?";
                    Console.WriteLine($"  {go.m_Name,-30} size={raw.Length} type={Ix(0x10)} col=({Fx(0x18)},{Fx(0x1c)},{Fx(0x20)},{Fx(0x24)}) int={Fx(0x28)} spot={Fx(0x34)} inner={Fx(0x74)}");
                }
        }
        return 0;
    }

    // ------------------------------------------------------------- texrefs
    // 打印每个材质的所有贴图槽 -> 真实贴图资产名（用来核对 ramp / LUT / fx 图集到底连到哪）
    private static int TexRefsCmd(string[] args)
    {
        if (args.Length < 2) { Usage(); return 1; }
        var input = args[1];
        string nameFilter = null;
        for (int i = 2; i < args.Length; i++)
            if (args[i] == "--name") nameFilter = args[++i];
        var regex = nameFilter == null ? null : new Regex(nameFilter, RegexOptions.IgnoreCase);
        var mgr = NewManager(LoadTargets(input));

        foreach (var sf in mgr.assetsFileList)
            foreach (var o in sf.Objects ?? new List<AS.Object>())
            {
                if (o is not Material mat) continue;
                if (regex != null && !regex.IsMatch(mat.m_Name ?? "")) continue;

                AS.Shader sh = null;
                mat.m_Shader?.TryGet(out sh);
                var on = new List<string>();
                foreach (var kv in new[] { ("_UseDiffRampMap", "_UseDiffRampMap"), ("_UseShadowLutTex", "_UseShadowLutTex"), ("_UseSpecRampMap", "_UseSpecRampMap"), ("_UseSDFLightmap", "_UseSDFLightmap"), ("_UseEmotionMap", "_UseEmotionMap") })
                {
                    var hit = mat.m_SavedProperties?.m_Floats?.FirstOrDefault(x => x.Key == kv.Item2);
                    if (hit.HasValue && hit.Value.Value != 0) on.Add(kv.Item1);
                }
                Console.WriteLine($"\n=== {mat.m_Name}   shader={sh?.Name}   on=[{string.Join(",", on)}]");
                foreach (var kv in mat.m_SavedProperties?.m_TexEnvs ?? new List<KeyValuePair<string, AS.UnityTexEnv>>())
                {
                    var tname = kv.Value.m_Texture != null && kv.Value.m_Texture.TryGet(out AS.Texture tex) && tex != null ? tex.Name : null;
                    Console.WriteLine($"    {kv.Key,-28} -> {tname ?? "(unbound)"}");
                }
            }
        return 0;
    }

    // ----------------------------------------------------------------- yaml
    private static int YamlCmd(string[] args)
    {
        if (args.Length < 3) { Usage(); return 1; }
        var inDir = args[1];
        var outRoot = args[2];
        string charName = "chr_0036_jsspsi";
        string lodFilter = "_lod0";
        string pngDir = null;
        bool doMesh = true, doMat = true, doPrefab = true;

        for (int i = 3; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--char": charName = args[++i]; break;
                case "--lod":
                    {
                        var v = args[++i];
                        lodFilter = string.Equals(v, "all", StringComparison.OrdinalIgnoreCase) ? null : "_lod" + v;
                        break;
                    }
                case "--png": pngDir = args[++i]; break;
                case "--no-mesh": doMesh = false; break;
                case "--no-mat": doMat = false; break;
                case "--no-prefab": doPrefab = false; break;
            }
        }

        var baseDir = Path.Combine(outRoot, charName);
        foreach (var sub in new[] { "mesh", "material", "texture", "prefab", "avatar", "shader" })
            Directory.CreateDirectory(Path.Combine(baseDir, sub));

        var files = Directory.GetFiles(inDir, "*.bundle").OrderBy(x => x).ToArray();
        var mgr = NewManager(files);

        // collect
        var meshes = new Dictionary<string, Mesh>(StringComparer.OrdinalIgnoreCase);
        var mats = new Dictionary<string, (Material mat, SerializedFile sf)>(StringComparer.OrdinalIgnoreCase);
        var avatars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var texNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sf in mgr.assetsFileList)
            foreach (var o in sf.Objects ?? new List<AS.Object>())
            {
                switch (o)
                {
                    case Mesh m when m.m_Name != null:
                        if (lodFilter == null || m.m_Name.Contains(lodFilter, StringComparison.OrdinalIgnoreCase)) meshes[m.m_Name] = m;
                        break;
                    case Material mat when mat.m_Name != null: mats[mat.m_Name] = (mat, sf); break;
                    case Avatar av when av.m_Name != null: avatars[av.m_Name] = av.m_Name; break;
                    case Texture2D t2 when t2.m_Name != null: texNames.Add(t2.m_Name); break;
                }
            }

        var meshGuids = meshes.Keys.ToDictionary(n => n, n => YamlExport.GuidFor("mesh", n), StringComparer.OrdinalIgnoreCase);
        var matGuids = mats.Keys.ToDictionary(n => n, n => YamlExport.GuidFor("material", n), StringComparer.OrdinalIgnoreCase);
        var avatarGuids = avatars.Keys.ToDictionary(n => n, n => YamlExport.GuidFor("avatar", n), StringComparer.OrdinalIgnoreCase);

        var texGuids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (pngDir != null && Directory.Exists(pngDir))
            foreach (var p in Directory.GetFiles(pngDir, "*.png"))
            {
                var n = Path.GetFileNameWithoutExtension(p);
                texGuids[n] = YamlExport.GuidFor("texture", n);
            }
        foreach (var n in texNames)
            if (!texGuids.ContainsKey(n)) texGuids[n] = YamlExport.GuidFor("texture", n);

        var shaderGuids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, entry) in mats)
        {
            AS.Shader sh = null;
            entry.mat.m_Shader?.TryGet(out sh);
            var sn = sh?.Name ?? "";
            if (!string.IsNullOrEmpty(sn) && !shaderGuids.ContainsKey(sn)) shaderGuids[sn] = YamlExport.GuidFor("shader", sn);
        }

        // Endfield keeps the character shader outside the material bundle; make sure the
        // fallback shader name always has a GUID + stub so .mat references are valid.
        if (!shaderGuids.ContainsKey("HGRP/CharacterNPR"))
            shaderGuids["HGRP/CharacterNPR"] = YamlExport.GuidFor("shader", "HGRP/CharacterNPR");

        // meshes
        int meshOk = 0, meshFail = 0; long meshBytes = 0, vertTotal = 0;
        if (doMesh)
            foreach (var (name, mesh) in meshes)
            {
                try
                {
                    var (yaml, bones, vcount) = YamlExport.BuildMesh(mesh);
                    var p = Path.Combine(baseDir, "mesh", name + ".asset");
                    File.WriteAllText(p, yaml);
                    File.WriteAllText(p + ".meta", YamlExport.MeshMeta(name));
                    meshOk++; vertTotal += vcount;
                    var len = new FileInfo(p).Length; meshBytes += len;
                    Console.WriteLine($"  mesh   {name,-38} v={vcount,-6} bindpose={bones,-4} {len / 1024} KB");
                }
                catch (Exception ex) { meshFail++; Console.Error.WriteLine($"  mesh FAIL {name}: {ex.Message}"); }
            }

        // materials
        int matOk = 0;
        if (doMat)
        {
            foreach (var (name, entry) in mats)
            {
                try
                {
                    var yaml = PrefabExport.BuildMaterial(entry.mat, entry.sf, texGuids, shaderGuids, out var shaderName);
                    var p = Path.Combine(baseDir, "material", name + ".mat");
                    File.WriteAllText(p, yaml);
                    File.WriteAllText(p + ".meta", YamlExport.MaterialMeta(name));
                    matOk++;
                    Console.WriteLine($"  mat    {name,-38} shader={shaderName} tex={entry.mat.m_SavedProperties?.m_TexEnvs?.Count ?? 0} floats={entry.mat.m_SavedProperties?.m_Floats?.Count ?? 0} colors={entry.mat.m_SavedProperties?.m_Colors?.Count ?? 0}");
                }
                catch (Exception ex) { Console.Error.WriteLine($"  mat FAIL {name}: {ex.Message}"); }
            }

            foreach (var (sn, guid) in shaderGuids)
            {
                var fileName = sn.Replace('/', '_').Replace(' ', '_');
                var p = Path.Combine(baseDir, "shader", fileName + ".shader");
                var body = new StringBuilder();
                body.Append("// stub for ").Append(sn).Append(" -- real shader lives in D:\\ef\\endfield_shaders\\extract\n");
                body.Append("Shader \"").Append(sn).Append("\"\n{\n    SubShader\n    {\n        Tags { \"RenderType\"=\"Opaque\" }\n        Pass\n        {\n            Name \"FORWARD\"\n        }\n    }\n}\n");
                File.WriteAllText(p, body.ToString());
                File.WriteAllText(p + ".meta", YamlExport.MeshMeta(fileName).Replace(YamlExport.GuidFor("mesh", fileName), guid));
            }
        }

        // texture metas
        int texMetaOk = 0;
        if (pngDir != null && Directory.Exists(pngDir))
            foreach (var p in Directory.GetFiles(pngDir, "*.png"))
            {
                File.WriteAllText(p + ".meta", YamlExport.TextureMeta(Path.GetFileNameWithoutExtension(p)));
                texMetaOk++;
            }

        // prefabs
        int pfOk = 0;
        if (doPrefab)
            foreach (var sf in mgr.assetsFileList)
            {
                var roots = (sf.Objects ?? new List<AS.Object>()).OfType<GameObject>()
                    .Where(g => g.m_Transform != null && (g.m_Transform.m_Father == null || g.m_Transform.m_Father.IsNull))
                    .ToList();
                foreach (var root in roots)
                {
                    var nm = root.m_Name;
                    if (nm == null) continue;
                    if (!nm.StartsWith("gacha_char_", StringComparison.OrdinalIgnoreCase) &&
                        !nm.StartsWith("p_lighting_", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        var (yaml, report) = PrefabExport.BuildPrefab(sf, root, meshGuids, matGuids, avatarGuids);
                        var p = Path.Combine(baseDir, "prefab", nm + ".prefab");
                        File.WriteAllText(p, yaml);
                        File.WriteAllText(p + ".meta", YamlExport.PrefabMeta(nm));
                        pfOk++;
                        Console.WriteLine($"  prefab {nm,-38} {new FileInfo(p).Length / 1024} KB  {report}");
                    }
                    catch (Exception ex) { Console.Error.WriteLine($"  prefab FAIL {nm}: {ex.Message}"); }
                }
            }

        Console.WriteLine($"\n=== {charName} ===");
        Console.WriteLine($"mesh      {meshOk} ok / {meshFail} fail   {meshBytes / 1024} KB   vertices {vertTotal}");
        Console.WriteLine($"material  {matOk}");
        Console.WriteLine($"prefab    {pfOk}");
        Console.WriteLine($"texture   {texMetaOk} meta ({texNames.Count} in bundles)");
        Console.WriteLine($"out       {baseDir}");
        return 0;
    }

    // ------------------------------------------------------------ utilities
    private static void WriteU32BE(Stream s, uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); s.Write(b); }
    private static void WriteI32BE(Stream s, int v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, v); s.Write(b); }
    private static void WriteI64BE(Stream s, long v) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteInt64BigEndian(b, v); s.Write(b); }
    private static void WriteCString(Stream s, string v) { var b = Encoding.UTF8.GetBytes(v); s.Write(b, 0, b.Length); s.WriteByte(0); }
    private static void Align16(Stream s) { var pad = (int)((16 - (s.Position & 15)) & 15); for (int i = 0; i < pad; i++) s.WriteByte(0); }
}

// ShaderIndex —— 全局 PathID → Shader 名索引
// 解决 m_Shader.m_FileID = 1（跨 bundle 引用）解不出来的问题
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AnimeStudio;

namespace Ruri.RipperHook.BlenderBridge
{
    public static class ShaderIndex
    {
        private static Dictionary<long, string> _map;
        private const string CachePath = @"D:\ef\shader_index.tsv";

        public static void EnsureLoaded()
        {
            if (_map != null) return;
            _map = new Dictionary<long, string>();
            if (File.Exists(CachePath))
            {
                try
                {
                    using var fs = new FileStream(CachePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var sr = new StreamReader(fs, Encoding.UTF8);
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        var p = line.Split('\t');
                        if (p.Length >= 2 && long.TryParse(p[0], out var id)) _map[id] = p[1];
                    }
                }
                catch (Exception e) { Console.WriteLine("[Shader] 读缓存失败: " + e.Message); }
            }
            Console.WriteLine($"[Shader] 索引 {_map.Count} 条");
        }

        public static string Lookup(long pathId)
        {
            EnsureLoaded();
            return _map.TryGetValue(pathId, out var n) ? n : null;
        }

        /// <summary>扫描全部含 Shader 的 bundle，建索引</summary>
        public static int Build()
        {
            var bundles = new List<string>();
            for (int i = 0; i < 12; i++)
            {
                var f = $@"D:\ef\bt_names_{i}.tsv";
                if (!File.Exists(f)) continue;
                try
                {
                    using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var sr = new StreamReader(fs, Encoding.UTF8);
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        var p = line.Split('\t');
                        if (p.Length < 2) continue;
                        // 第 2 列是类型表：AssetBundle,Material,Shader
                        var types = p[1].Split(',');
                        bool hasShader = false;
                        foreach (var ty in types)
                            if (ty.Equals("Shader", StringComparison.OrdinalIgnoreCase)) { hasShader = true; break; }
                        if (!hasShader) continue;
                        bundles.Add(p[0]);
                    }
                }
                catch { }
            }
            Console.WriteLine($"[Shader] 待扫描 {bundles.Count} 个 bundle");

            var map = new Dictionary<long, string>();
            var tmpDir = Path.Combine(Path.GetTempPath(), "shaderidx");
            Directory.CreateDirectory(tmpDir);
            int done = 0, failed = 0;

            foreach (var rel in bundles)
            {
                var row = CabMap.LookupByName(rel);
                if (row == null) { failed++; continue; }
                var chunk = CabMap.ChunkPathOf(row.Cab);
                if (chunk == null) { failed++; continue; }
                var tmp = Path.Combine(tmpDir, Path.GetFileName(rel));
                try
                {
                    using (var src = File.OpenRead(chunk))
                    {
                        src.Seek(row.Offset, SeekOrigin.Begin);
                        var buf = new byte[row.Length];
                        int r = 0;
                        while (r < buf.Length) { int k = src.Read(buf, r, buf.Length - r); if (k <= 0) break; r += k; }
                        File.WriteAllBytes(tmp, buf);
                    }
                    var mgr = new AssetsManager { Game = GameManager.GetGame(GameType.ArknightsEndfield), Silent = true, SkipProcess = true };
                    mgr.LoadFiles(new[] { tmp });
                    foreach (var sf in mgr.assetsFileList)
                        foreach (var info in sf.m_Objects)
                        {
                            if ((ClassIDType)info.classID != ClassIDType.Shader) continue;
                            try
                            {
                                var sh = new Shader(new ObjectReader(sf.reader, sf, info, mgr.Game));
                                var nm = (string)sh.GetType().GetField("m_Name",
                                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)?.GetValue(sh);
                                if (!string.IsNullOrEmpty(nm) && !map.ContainsKey(info.m_PathID))
                                    map[info.m_PathID] = nm;
                            }
                            catch { }
                        }
                    done++;
                    if (done % 50 == 0) Console.WriteLine($"[Shader] {done}/{bundles.Count}  已收集 {map.Count}");
                }
                catch { failed++; }
                finally { try { File.Delete(tmp); } catch { } }
            }

            using (var w = new StreamWriter(CachePath, false, new UTF8Encoding(false)))
                foreach (var kv in map) w.WriteLine($"{kv.Key}\t{kv.Value}");
            Console.WriteLine($"[Shader] 扫描完成 {done} 个 bundle (失败 {failed})，索引 {map.Count} 条 → {CachePath}");
            _map = map;
            return map.Count;
        }
    }
}

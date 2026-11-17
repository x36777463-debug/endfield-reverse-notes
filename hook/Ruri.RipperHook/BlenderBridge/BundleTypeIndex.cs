// BundleTypeIndex —— 读 BundleIndex 工具产出的 tsv，给 core.rows 提供真实的 type_names
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Ruri.RipperHook.BlenderBridge
{
    public static class BundleTypeIndex
    {
        private static readonly Dictionary<string, string> _types =
            new(StringComparer.OrdinalIgnoreCase);
        private static bool _loaded;

        /// <summary>索引文件候选位置（可放多个，全部合并）</summary>
        private static IEnumerable<string> Candidates()
        {
            var env = Environment.GetEnvironmentVariable("RURI_BUNDLE_TYPES");
            if (!string.IsNullOrEmpty(env)) yield return env;
            yield return @"D:\ef\bundle_types_all.tsv";
            for (int i = 0; i < 12; i++) yield return $@"D:\ef\bundle_types_{i}.tsv";
        }

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            int files = 0;
            foreach (var path in Candidates())
            {
                if (!File.Exists(path)) continue;
                files++;
                try
                {
                    using var _fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var sr = new StreamReader(_fs, Encoding.UTF8);
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        if (line.Length == 0) continue;
                        var p = line.Split('\t');
                        if (p.Length < 2) continue;
                        var key = Path.GetFileName(p[0]).Trim();
                        if (key.Length == 0) continue;
                        var types = p[1];
                        if (types.Length == 0) continue;
                        if (_types.TryGetValue(key, out var old))
                        {
                            if (!old.Contains(types)) _types[key] = old + "," + types;
                        }
                        else _types[key] = types;
                    }
                }
                catch (Exception ex) { Console.WriteLine($"[Index] 读 {Path.GetFileName(path)} 失败: {ex.GetType().Name}"); }
            }
            Console.WriteLine($"[BundleType] 读入 {files} 个索引文件, {_types.Count} 个 bundle 的类型");
        }

        /// <summary>按 bundle 路径或文件名查类型清单；找不到返回 ""</summary>
        public static string Lookup(string bundlePath)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(bundlePath)) return "";
            var key = Path.GetFileName(bundlePath);
            return _types.TryGetValue(key, out var v) ? v : "";
        }

        public static int Count { get { EnsureLoaded(); return _types.Count; } }
    }
}

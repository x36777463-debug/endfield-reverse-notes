// CharacterIndex —— 角色名 → 它所有的 bundle
// 数据来自 bt_names_*.tsv（bundle 内的对象名），匹配：
//   S_actor_<key>_*   模型/贴图
//   A_actor_<key>_*   动画
//   M_actor_<key>_*   材质
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ruri.RipperHook.BlenderBridge
{
    public static class CharacterIndex
    {
        private static Dictionary<string, HashSet<string>> _byActor;
        private static Dictionary<string, HashSet<string>> _assetNames;

        private static IEnumerable<string> Candidates()
        {
            var env = Environment.GetEnvironmentVariable("RURI_BUNDLE_NAMES");
            if (!string.IsNullOrEmpty(env)) yield return env;
            for (int i = 0; i < 12; i++) yield return $@"D:\ef\bt_names_{i}.tsv";
        }

        public static void EnsureLoaded()
        {
            if (_byActor != null) return;
            _byActor = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            _assetNames = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            int files = 0;
            foreach (var path in Candidates())
            {
                if (!File.Exists(path)) continue;
                files++;
                try
                {
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var sr = new StreamReader(fs, Encoding.UTF8);
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        if (line.Length == 0) continue;
                        var p = line.Split('\t');
                        if (p.Length < 3 || p[2].Length == 0) continue;
                        var container = p[0];
                        foreach (var item in p[2].Split('|'))
                        {
                            int c = item.IndexOf(':');
                            if (c <= 0) continue;
                            var asset = item.Substring(c + 1);
                            var actor = ActorOf(asset);
                            if (actor == null) continue;

                            if (!_byActor.TryGetValue(actor, out var set))
                                _byActor[actor] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            set.Add(container);

                            if (!_assetNames.TryGetValue(actor, out var names))
                                _assetNames[actor] = names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            names.Add(asset);
                        }
                    }
                }
                catch (Exception ex) { Console.WriteLine($"[CharIndex] {Path.GetFileName(path)}: {ex.GetType().Name}"); }
            }
            Console.WriteLine($"[CharIndex] {files} 个索引, {_byActor.Count} 个角色, 平均 {(_byActor.Count>0?_byActor.Values.Average(s=>s.Count):0):F0} bundle/角色");
        }

        /// <summary>S_actor_jsspsi_body_01_lod0 → jsspsi</summary>
        private static string ActorOf(string asset)
        {
            // 形如 X_actor_<key>_... / X_monster_<key>_...
            var parts = asset.Split('_');
            if (parts.Length < 3) return null;
            var cat = parts[1];
            if (cat != "actor" && cat != "monster" && cat != "item" && cat != "npc" && cat != "vehicle") return null;
            var key = parts[2];
            if (key.Length < 2 || char.IsDigit(key[0])) return null;
            return key;
        }

        /// <summary>该角色的全部 bundle 路径</summary>
        public static List<string> BundlesOf(string actor)
        {
            EnsureLoaded();
            return _byActor.TryGetValue(actor ?? "", out var s) ? s.ToList() : new List<string>();
        }

        /// <summary>该角色的资产名（S_/A_/M_ 开头）</summary>
        public static List<string> AssetNamesOf(string actor)
        {
            EnsureLoaded();
            return _assetNames.TryGetValue(actor ?? "", out var s) ? s.ToList() : new List<string>();
        }

        /// <summary>只取模型类（S_ 前缀 = Static/Skinned mesh）</summary>
        public static List<string> ModelBundlesOf(string actor)
        {
            EnsureLoaded();
            var result = new List<string>();
            if (!_byActor.TryGetValue(actor ?? "", out var bundles)) return result;
            foreach (var b in bundles)
            {
                // 通过资产名判断：含 S_actor_<key>_ 的 bundle 多半是模型
                if (_assetNames.TryGetValue(actor, out var names) &&
                    names.Any(n => n.StartsWith("S_actor_" + actor + "_", StringComparison.OrdinalIgnoreCase)))
                    result.Add(b);
            }
            // 兜底：全部返回
            return result.Count > 0 ? result : bundles.ToList();
        }
    }
}

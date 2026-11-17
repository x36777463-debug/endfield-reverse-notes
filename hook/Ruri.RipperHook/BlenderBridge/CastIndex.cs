// CastIndex —— 从 bundle 索引里的对象名反推角色表
// AnimationClip 名形如：A_actor_jsspsi_uiteam_idle_01 / A_monster_jsspsi_skill15_a
// → 提取 <category>_<name>，聚合成 cast 表
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ruri.RipperHook.BlenderBridge
{
    public static class CastIndex
    {
        public sealed class Entry
        {
            public string Kind = "";        // Character / Monster / Item / Npc
            public string Key = "";         // jsspsi
            public string Label = "";       // 显示名（暂无本地化，用 key）
            public int    ClipCount;
            public int    MeshCount;
            public string Anchor = "";      // 动画所在 container 路径
            public int    AnchorHits;
        }

        private static List<Entry> _cast;
        private static readonly Dictionary<string, List<string>> _containersByActor = new(StringComparer.OrdinalIgnoreCase);

        private static IEnumerable<string> Candidates()
        {
            var env = Environment.GetEnvironmentVariable("RURI_BUNDLE_NAMES");
            if (!string.IsNullOrEmpty(env)) yield return env;
            for (int i = 0; i < 12; i++) yield return $@"D:\ef\bt_names_{i}.tsv";
        }

        public static void EnsureLoaded()
        {
            if (_cast != null) return;
            _cast = new List<Entry>();
            var map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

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
                        if (p.Length < 3) continue;
                        var container = p[0];
                        var names = p[2];
                        if (names.Length == 0) continue;

                        foreach (var item in names.Split('|'))
                        {
                            int colon = item.IndexOf(':');
                            if (colon <= 0) continue;
                            var type = item.Substring(0, colon);
                            var name = item.Substring(colon + 1);

                            var parsed = ParseActorName(name, type);
                            if (parsed == null) continue;

                            if (!map.TryGetValue(parsed.Value.key, out var e))
                            {
                                e = new Entry { Kind = parsed.Value.kind, Key = parsed.Value.key, Label = parsed.Value.key };
                                map[parsed.Value.key] = e;
                                _cast.Add(e);
                            }
                            if (type == "AnimationClip") e.ClipCount++;
                            else if (type == "Mesh") e.MeshCount++;

                            if (e.Anchor.Length == 0 && type == "AnimationClip") e.Anchor = container;
                            if (type == "AnimationClip") e.AnchorHits++;

                            if (!_containersByActor.TryGetValue(e.Key, out var list))
                                _containersByActor[e.Key] = list = new List<string>();
                            if (!list.Contains(container)) list.Add(container);
                        }
                    }
                }
                catch (Exception ex) { Console.WriteLine($"[Index] 读 {Path.GetFileName(path)} 失败: {ex.GetType().Name}"); }
            }

            _cast.Sort((a, b) => b.ClipCount.CompareTo(a.ClipCount));
            Console.WriteLine($"[Cast] 读入 {files} 个名字索引, {_cast.Count} 个角色");
        }

        /// <summary>A_actor_jsspsi_xxx → (Character, jsspsi)</summary>
        private static (string kind, string key)? ParseActorName(string name, string type)
        {
            if (string.IsNullOrEmpty(name)) return null;
            // 只认 A_ 开头的资产命名
            if (!name.StartsWith("A_", StringComparison.Ordinal)) return null;

            var parts = name.Split('_');
            if (parts.Length < 3) return null;

            var cat = parts[1];
            var key = parts[2];
            if (key.Length < 3) return null;

            // 只收已知分类，其余（道具/特效/场景）不进角色表
            string kind = cat switch
            {
                "actor"    => "Character",
                "monster"  => "Monster",
                "item"     => "Item",
                "npc"      => "Npc",
                "vehicle"  => "Vehicle",
                _          => null,
            };
            if (kind == null) return null;
            // 角色名里不该有数字开头（那些是路径片段）
            if (char.IsDigit(key[0])) return null;
            return (kind, key);
        }

        public static int Count { get { EnsureLoaded(); return _cast.Count; } }

        public static List<Entry> All() { EnsureLoaded(); return _cast; }

        public static Entry Find(string key)
        {
            EnsureLoaded();
            return _cast.FirstOrDefault(e => e.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        }
    }
}

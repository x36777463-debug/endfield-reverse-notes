// StoryIndex —— 从 AnimationClip 名字解析剧情结构
//   A_actor_jsspsi_01_cs_e12m1_1_sc001  → channel=cutscene, unit=e12m1_1, shot=sc001, actor=jsspsi
//   A_actor_jsspsi_dialog_single_tsundere → channel=dialog,   unit=(dialog), actor=jsspsi
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ruri.RipperHook.BlenderBridge
{
    public static class StoryIndex
    {
        public sealed class ClipRow
        {
            public string Channel = "";
            public string Unit = "";
            public string Shot = "";
            public string Actor = "";
            public string Clip = "";
            public string Container = "";
        }

        private static List<ClipRow> _clips;
        private static readonly Dictionary<string, List<string>> _unitsByActor = new(StringComparer.OrdinalIgnoreCase);

        private static IEnumerable<string> Candidates()
        {
            var env = Environment.GetEnvironmentVariable("RURI_BUNDLE_NAMES");
            if (!string.IsNullOrEmpty(env)) yield return env;
            for (int i = 0; i < 12; i++) yield return $@"D:\ef\bt_names_{i}.tsv";
        }

        public static void EnsureLoaded()
        {
            if (_clips != null) return;
            _clips = new List<ClipRow>();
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
                        if (p.Length < 3) continue;
                        var container = p[0];
                        foreach (var item in p[2].Split('|'))
                        {
                            int c = item.IndexOf(':');
                            if (c <= 0) continue;
                            if (!item.StartsWith("AnimationClip:", StringComparison.Ordinal)) continue;
                            var name = item.Substring(c + 1);
                            var row = Parse(name, container);
                            if (row != null) _clips.Add(row);
                        }
                    }
                }
                catch (Exception ex) { Console.WriteLine($"[Story] 读 {Path.GetFileName(path)} 失败: {ex.GetType().Name}"); }
            }
            foreach (var r in _clips)
            {
                if (r.Unit.Length == 0) continue;
                if (!_unitsByActor.TryGetValue(r.Actor, out var list))
                    _unitsByActor[r.Actor] = list = new List<string>();
                if (!list.Contains(r.Unit)) list.Add(r.Unit);
            }
            Console.WriteLine($"[Story] 读入 {files} 个索引, {_clips.Count} 条动画, {_unitsByActor.Count} 个有剧情的角色");
        }

        /// <summary>解析一个 AnimationClip 名字</summary>
        private static ClipRow Parse(string name, string container)
        {
            if (!name.StartsWith("A_", StringComparison.Ordinal)) return null;
            var parts = name.Split('_');
            if (parts.Length < 3) return null;

            var cat = parts[1];
            var actor = parts[2];
            var row = new ClipRow { Actor = actor, Clip = name, Container = container };

            // 找 cs_ / dialog / 剧情标记
            for (int i = 3; i < parts.Length; i++)
            {
                if (parts[i].Equals("cs", StringComparison.OrdinalIgnoreCase))
                {
                    row.Channel = "cutscene";
                    // cs_<unit>_<n>_<shot>
                    if (i + 1 < parts.Length) row.Unit = parts[i + 1] + (i + 2 < parts.Length ? "_" + parts[i + 2] : "");
                    if (i + 3 < parts.Length) row.Shot = parts[i + 3];
                    return row;
                }
                if (parts[i].Equals("dialog", StringComparison.OrdinalIgnoreCase))
                {
                    row.Channel = "dialog";
                    row.Unit = "dialog";
                    return row;
                }
            }
            // 没有剧情标记的按普通动画归类
            row.Channel = "animation";
            row.Unit = cat;
            return row;
        }

        public static int ClipCount { get { EnsureLoaded(); return _clips.Count; } }
        public static List<ClipRow> All() { EnsureLoaded(); return _clips; }

        public static List<string> UnitsOf(string actor)
        {
            EnsureLoaded();
            return _unitsByActor.TryGetValue(actor ?? "", out var l) ? l : new List<string>();
        }
    }
}

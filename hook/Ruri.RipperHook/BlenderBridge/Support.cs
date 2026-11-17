// 支撑类型：HostTable / SearchEngine / NamedArgs / View / Datasets
using System;
using System.Collections.Generic;
using System.Linq;
using Ruri.RipperHook.BlenderBridge.Tables;

namespace Ruri.RipperHook.BlenderBridge
{
    /// <summary>本侧组装的可搜表</summary>
    public sealed class HostTable
    {
        public string Handle;
        public string[] Columns;
        public int[] Roles;
        public string[][] Rows;      // [row][col]

        public static HostTable FromFlat(string handle, string[] columns, int[] roles, string[] flat)
        {
            int cols = columns?.Length ?? 0;
            var t = new HostTable
            {
                Handle = handle,
                Columns = columns,
                Roles = roles,
                Rows = cols == 0 ? Array.Empty<string[]>() : new string[flat.Length / cols][],
            };
            for (int r = 0; r < t.Rows.Length; r++)
            {
                var row = new string[cols];
                for (int c = 0; c < cols; c++) row[c] = flat[r * cols + c];
                t.Rows[r] = row;
            }
            return t;
        }
    }

    /// <summary>极简搜索：子串匹配 + Include/Exclude 规则。可换成向量化实现。</summary>
    public static class SearchEngine
    {
        public static int[] Search(string handle, string query, string[] rules,
                                   Dictionary<string, HostTable> hostTables)
        {
            var q = (query ?? "").Trim().ToLowerInvariant();

            // 1) 我们自己发布的 pinned 表
            if (PinnedTable.Registry.TryGetValue(handle ?? "", out var pt) && pt.SearchRows != null)
            {
                if (q.Length == 0)
                {
                    var all = new int[pt.SearchRows.Length];
                    for (int i = 0; i < all.Length; i++) all[i] = i;
                    return all;
                }
                var hits = new List<int>();
                for (int i = 0; i < pt.SearchRows.Length; i++)
                {
                    var v = pt.SearchRows[i] ?? "";
                    if (v.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) hits.Add(i);
                }
                return hits.ToArray();
            }

            // 2) 本侧组装的 HostTable
            if (hostTables.TryGetValue(handle ?? "", out var t))
            {
                if (q.Length == 0) return Enumerable.Range(0, t.Rows.Length).ToArray();
                var hits = new List<int>();
                for (int r = 0; r < t.Rows.Length; r++)
                    if (t.Rows[r].Any(v => (v ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                        hits.Add(r);
                return hits.ToArray();
            }

            return Array.Empty<int>();
        }
    }

    public sealed class NamedArgs
    {
        private readonly Dictionary<string, string> _map = new(StringComparer.OrdinalIgnoreCase);

        public static NamedArgs Parse(string[] flat)
        {
            var a = new NamedArgs();
            if (flat == null) return a;
            for (int i = 0; i + 1 < flat.Length; i += 2)
                a._map[flat[i]] = flat[i + 1];
            return a;
        }

        public string GetString(string key) => _map.TryGetValue(key, out var v) ? v : "";
        public int GetInt(string key, int def = 0) => int.TryParse(GetString(key), out var v) ? v : def;
    }



    /// <summary>已实现的数据集</summary>
    public static class Datasets
    {
        public static PinnedTable Installs(System.Collections.Generic.IEnumerable<string> installKeys)
        {
            var keys = installKeys.ToArray();
            var roots = keys.Select(k => "").ToArray();
            var decoders = keys.Select(k => "").ToArray();
            var b = new PinnedTable.Builder("core.installs");
            b.SetRowCount(keys.Length);
            b.Text("key", keys, ColumnRole.Key);
            b.Text("root", roots);
            b.Text("decoder", decoders);
            return b.Build();
        }

        public static PinnedTable Rows(CabMapHandle map)
        {
            if (map == null) throw new InvalidOperationException("没有加载 cabmap");
            int n = map.Rows.Count;
            var names   = new string[n];
            var paths   = new string[n];
            var folders = new string[n];
            var cabs    = new string[n];
            var sources = new string[n];
            var kinds   = new string[n];
            var conts   = new string[n];
            var tnames  = new string[n];
            var sizes   = new long[n];
            var shaded  = new long[n];
            var deps    = new long[n];
            for (int i = 0; i < n; i++)
            {
                var r = map.Rows[i];
                var name = r.Name ?? "";
                names[i] = name;
                paths[i] = name;                       // 容器路径（插件按 path 选 cab）
                int slash = name.LastIndexOf('/');
                folders[i] = slash > 0 ? name.Substring(0, slash) : "";
                cabs[i] = r.Cab ?? "";
                sources[i] = r.Cab ?? "";              // 来源归档名
                sizes[i] = r.Length;
                shaded[i] = 0;                         // 0 = 未标色
                int dot = name.LastIndexOf('.');
                kinds[i] = dot >= 0 && dot < name.Length - 1 ? name.Substring(dot + 1) : "";
                conts[i] = name;                        // 容器 = bundle 路径（插件按前缀匹配锚点）
                var realTypes = BundleTypeIndex.Lookup(name);
                var effective = realTypes.Length > 0 ? realTypes : kinds[i];
                tnames[i] = effective;
                kinds[i]  = effective;          // type 列也显示真实类型
                deps[i] = 0;
            }
            var b = new PinnedTable.Builder("core.rows", map);
            b.SetRowCount(n);
            b.Text("name",    names,   ColumnRole.Label);
            b.Text("path",    paths,   ColumnRole.Key);
            b.Text("folder",  folders, ColumnRole.Group);
            b.Text("cab",     cabs,    ColumnRole.Detail);
            b.Text("source",  sources);
            b.Text("type",    kinds);
            b.Text("container",  conts);
            b.Text("type_names", tnames);
            b.Int ("deps",    deps);
            b.Int ("size",    sizes,   ColumnRole.Detail);
            b.Int ("shaded",  shaded);
            return b.Build();
        }

        /// <summary>endfield.roster.cast —— 从动画名反推的角色表</summary>
        public static PinnedTable Cast()
        {
            var all = CastIndex.All();
            int n = all.Count;
            var keys    = new string[n];
            var labels  = new string[n];
            var details = new string[n];
            var groups  = new string[n];
            var kinds   = new string[n];
            var anchors = new string[n];
            var hits    = new long[n];
            var shipped = new long[n];
            var clips   = new long[n];
            for (int i = 0; i < n; i++)
            {
                var e = all[i];
                keys[i] = e.Key;
                labels[i] = string.IsNullOrEmpty(e.Label) ? e.Key : e.Label;
                details[i] = $"{e.ClipCount} clip / {e.MeshCount} mesh";
                groups[i] = e.Kind;
                kinds[i] = e.Kind;
                anchors[i] = e.Anchor;
                hits[i] = e.AnchorHits;
                clips[i] = e.ClipCount;
                shipped[i] = e.ClipCount > 0 ? 1 : 0;
            }
            var b = new PinnedTable.Builder("endfield.roster.cast");
            b.SetRowCount(n);
            b.Text("key",    keys,    ColumnRole.Key | ColumnRole.Payload);
            b.Text("label",  labels,  ColumnRole.Label);
            b.Text("name",   labels);
            b.Text("detail", details, ColumnRole.Detail);
            b.Text("group",  groups,  ColumnRole.Group);
            b.Text("kind",   kinds,   ColumnRole.Facet);
            b.Text("anchor", anchors);
            b.Int ("hits",   hits);
            b.Int ("clips",  clips,   ColumnRole.Detail);
            b.Int ("shipped",shipped, ColumnRole.Shipped);
            return b.Build();
        }

        /// <summary>endfield.story.units —— 剧情单元（从动画名解析）</summary>
        public static PinnedTable StoryUnits(string channel, string language)
        {
            StoryIndex.EnsureLoaded();
            var all = StoryIndex.All();
            var map = new Dictionary<string, (string chan, HashSet<string> actors, HashSet<string> shots, int n)>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in all)
            {
                if (c.Unit.Length == 0) continue;
                if (!string.IsNullOrEmpty(channel) && !channel.Equals("*", StringComparison.Ordinal) &&
                    !c.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase)) continue;
                var key = c.Channel + "|" + c.Unit;
                if (!map.TryGetValue(key, out var e))
                    map[key] = e = (c.Channel, new HashSet<string>(), new HashSet<string>(), 0);
                e.actors.Add(c.Actor);
                if (c.Shot.Length > 0) e.shots.Add(c.Shot);
                map[key] = (e.chan, e.actors, e.shots, e.n + 1);
            }
            var keys = map.Keys.ToArray();
            var units = new string[keys.Length];
            var chans = new string[keys.Length];
            var dets  = new string[keys.Length];
            var actN  = new long[keys.Length];
            var shotN = new long[keys.Length];
            var clipN = new long[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                var e = map[keys[i]];
                units[i] = keys[i].Substring(keys[i].IndexOf('|') + 1);
                chans[i] = e.chan;
                dets[i]  = $"{e.n} clips · {e.actors.Count} actors · {e.shots.Count} shots";
                actN[i]  = e.actors.Count;
                shotN[i] = e.shots.Count;
                clipN[i] = e.n;
            }
            var b = new PinnedTable.Builder("endfield.story.units");
            b.SetRowCount(keys.Length);
            b.Text("unit",    units, ColumnRole.Label);
            b.Text("name",    units);
            b.Text("channel", chans, ColumnRole.Facet);
            b.Text("detail",  dets,  ColumnRole.Detail);
            b.Int ("actors",  actN);
            b.Int ("shots",   shotN);
            b.Int ("clips",   clipN, ColumnRole.Detail);
            return b.Build();
        }

        /// <summary>endfield.story.clips —— 某单元/某角色的动画行</summary>
        public static PinnedTable StoryClips(string channel, string unit, string actor, string language)
        {
            StoryIndex.EnsureLoaded();
            var sel = StoryIndex.All().Where(c =>
                (string.IsNullOrEmpty(channel) || channel == "*" || c.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrEmpty(unit)    || c.Unit.Equals(unit, StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrEmpty(actor)   || c.Actor.Equals(actor, StringComparison.OrdinalIgnoreCase))).ToList();

            var unitA = new string[sel.Count]; var shotA = new string[sel.Count];
            var kindA = new string[sel.Count]; var actA  = new string[sel.Count];
            var clipA = new string[sel.Count]; var contA = new string[sel.Count];
            var detA  = new string[sel.Count];
            for (int i = 0; i < sel.Count; i++)
            {
                var c = sel[i];
                unitA[i] = c.Unit; shotA[i] = c.Shot; kindA[i] = c.Channel;
                actA[i] = c.Actor; clipA[i] = c.Clip; contA[i] = c.Container;
                detA[i] = c.Shot.Length > 0 ? c.Shot : c.Channel;
            }
            var b = new PinnedTable.Builder("endfield.story.clips");
            b.SetRowCount(sel.Count);
            b.Text("clip",      clipA, ColumnRole.Label);
            b.Text("name",      clipA);
            b.Text("unit",      unitA);
            b.Text("shot",      shotA);
            b.Text("kind",      kindA, ColumnRole.Facet);
            b.Text("actor",     actA);
            b.Text("detail",    detA,  ColumnRole.Detail);
            b.Text("container", contA);
            return b.Build();
        }

        /// <summary>endfield.roster.language —— 先返回单一语言</summary>
        public static PinnedTable Language(string locale)
        {
            var b = new PinnedTable.Builder("endfield.roster.language");
            b.SetRowCount(1);
            b.Text("language", new[] { "zh_HANS" }, ColumnRole.Key);
            return b.Build();
        }

        public static PinnedTable DatasetList()
        {
            var ids = new[]
            {
                "core.installs", "core.rows", "core.datasets",
                "core.folders.children", "core.folders.files", "core.folders.exists", "core.folders.of",
                "core.rows.order", "core.select", "core.deps", "core.shaders", "core.shaders.all",
                "endfield.asset.model", "endfield.asset.named", "endfield.asset.part",
                "endfield.character.animations", "endfield.character.model_assets",
                "endfield.roster.language",
            };
            var b = new PinnedTable.Builder("core.datasets");
            b.SetRowCount(ids.Length);
            b.Text("id", ids, ColumnRole.Key);
            return b.Build();
        }

        /// <summary>按列排序给定的行号子集，返回 int32 小端</summary>
        public static byte[] Order(CabMapHandle map, int[] ids, string column, int direction)
        {
            if (map == null || ids == null) return Array.Empty<byte>();
            var list = ids.ToList();
            Comparison<int> cmp;
            if ((column ?? "").Equals("size", StringComparison.OrdinalIgnoreCase))
                cmp = (a, b) => map.Rows[a].Length.CompareTo(map.Rows[b].Length);
            else if ((column ?? "").Equals("cab", StringComparison.OrdinalIgnoreCase))
                cmp = (a, b) => string.Compare(map.Rows[a].Cab, map.Rows[b].Cab, StringComparison.OrdinalIgnoreCase);
            else if ((column ?? "").Equals("folder", StringComparison.OrdinalIgnoreCase))
                cmp = (a, b) => string.Compare(map.Rows[a].Name, map.Rows[b].Name, StringComparison.OrdinalIgnoreCase);
            else
                cmp = (a, b) => string.Compare(map.Rows[a].Name, map.Rows[b].Name, StringComparison.OrdinalIgnoreCase);

            list.Sort(cmp);
            if (direction == 2) list.Reverse();          // 2 = 降序
            var outBytes = new byte[list.Count * 4];
            Buffer.BlockCopy(list.ToArray(), 0, outBytes, 0, outBytes.Length);
            return outBytes;
        }

        /// <summary>某个虚拟文件夹下的直接子文件夹 + 每个的文件数</summary>
        public static PinnedTable FolderChildren(CabMapHandle map, string folder)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            folder = folder ?? "";
            if (map != null)
            {
                for (int i = 0; i < map.Rows.Count; i++)
                {
                    var n = map.Rows[i].Name ?? "";
                    int slash = n.LastIndexOf('/');
                    if (slash <= 0) continue;
                    var f = n.Substring(0, slash);
                    // 只算 folder 的直接子级
                    if (folder.Length > 0)
                    {
                        if (!f.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue;
                        var rest = f.Substring(folder.Length).TrimStart('/');
                        if (rest.Length == 0) continue;
                        int s2 = rest.IndexOf('/');
                        var child = s2 >= 0 ? rest.Substring(0, s2) : rest;
                        counts[child] = counts.TryGetValue(child, out var c0) ? c0 + 1 : 1;
                    }
                    else
                    {
                        int s2 = f.IndexOf('/');
                        var child = s2 >= 0 ? f.Substring(0, s2) : f;
                        counts[child] = counts.TryGetValue(child, out var c0) ? c0 + 1 : 1;
                    }
                }
            }
            var names = counts.Keys.ToArray();
            var nums = names.Select(k => (long)counts[k]).ToArray();
            var b = new PinnedTable.Builder("core.folders.children", map);
            b.SetRowCount(names.Length);
            b.Text("name", names, ColumnRole.Label);
            b.Int("count", nums, ColumnRole.Detail);
            return b.Build();
        }

        public static PinnedTable FolderExists(CabMapHandle map, string folder)
        {
            bool exists = false;
            folder = folder ?? "";
            if (map != null && folder.Length > 0)
            {
                foreach (var r in map.Rows)
                {
                    if ((r.Name ?? "").StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
                }
            }
            else exists = map != null;
            var b = new PinnedTable.Builder("core.folders.exists", map);
            b.SetRowCount(1);
            b.Int("exists", new long[] { exists ? 1 : 0 });
            return b.Build();
        }

        /// <summary>某一行的 (folder, leaf) —— 进目录时取显示名</summary>
        public static PinnedTable FolderOf(CabMapHandle map, int row, string query, string folder)
        {
            string dir = "", leaf = "";
            if (map != null && row >= 0 && row < map.Rows.Count)
            {
                var n = map.Rows[row].Name ?? "";
                int slash = n.LastIndexOf('/');
                dir = slash > 0 ? n.Substring(0, slash) : "";
                leaf = slash >= 0 ? n.Substring(slash + 1) : n;
            }
            var b = new PinnedTable.Builder("core.folders.of", map);
            b.SetRowCount(1);
            b.Text("folder", new[] { dir });
            b.Text("leaf", new[] { leaf });
            return b.Build();
        }

        /// <summary>按路径查宿主 cab（列 cab）</summary>
        public static PinnedTable Select(CabMapHandle map, string query)
        {
            var cabs = new List<string>();
            var rows = new List<long>();
            if (map != null && !string.IsNullOrEmpty(query))
            {
                for (int i = 0; i < map.Rows.Count; i++)
                {
                    var n = map.Rows[i].Name ?? "";
                    if (n.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                        n.EndsWith("/" + query, StringComparison.OrdinalIgnoreCase) ||
                        n.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var cab = map.Rows[i].Cab ?? "";
                        if (!cabs.Contains(cab)) cabs.Add(cab);
                        rows.Add(i);
                        if (cabs.Count > 64) break;
                    }
                }
            }
            var b = new PinnedTable.Builder("core.select", map);
            b.SetRowCount(cabs.Count);
            b.Text("cab", cabs.ToArray(), ColumnRole.Key);
            b.Int("row", rows.ToArray());
            return b.Build();
        }

        public static byte[] FolderFiles(CabMapHandle map, string folder)
        {
            if (map == null) return Array.Empty<byte>();
            var ids = new List<int>();
            for (int i = 0; i < map.Rows.Count; i++)
            {
                var n = map.Rows[i].Name ?? "";
                int slash = n.LastIndexOf('/');
                var f = slash > 0 ? n.Substring(0, slash) : "";
                if (string.Equals(f, folder ?? "", StringComparison.OrdinalIgnoreCase))
                    ids.Add(i);
            }
            return ids.SelectMany(BitConverter.GetBytes).ToArray();
        }
    }
}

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

    public sealed class View
    {
        public string Handle;
        public int[] Rows = Array.Empty<int>();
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
            var names = new string[n];
            var folders = new string[n];
            var sizes = new long[n];
            for (int i = 0; i < n; i++)
            {
                var r = map.Rows[i];
                names[i] = r.Name ?? "";
                int slash = names[i].LastIndexOf('/');
                folders[i] = slash > 0 ? names[i].Substring(0, slash) : "";
                sizes[i] = r.Length;
            }
            var b = new PinnedTable.Builder("core.rows", map);
            b.SetRowCount(n);
            b.Text("name", names, ColumnRole.Label);
            b.Text("folder", folders, ColumnRole.Group);
            b.Int("size", sizes, ColumnRole.Detail);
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

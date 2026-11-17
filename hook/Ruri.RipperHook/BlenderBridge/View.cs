// View —— 插件 view.py 要的"已排好序的行集合"
// native.PackedRows / native.PackedFacets / Dispose()
using System;
using System.Collections.Generic;
using System.Linq;
using Ruri.RipperHook.BlenderBridge.Tables;

namespace Ruri.RipperHook.BlenderBridge
{
    public sealed class View : IDisposable
    {
        public PinnedTable PackedRows;
        public PinnedTable PackedFacets;
        public string Summary = "";
        public int    Matched;
        public int    FirstLine = -1;
        private string[] _keys = Array.Empty<string>();

        /// <summary>某个 key 现在被画在哪一行，-1 表示不在视图里</summary>
        public int IndexOfKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return -1;
            for (int i = 0; i < _keys.Length; i++)
                if (string.Equals(_keys[i], key, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        internal void SetKeys(string[] keys) => _keys = keys ?? Array.Empty<string>();

        public void Dispose()
        {
            try { PackedRows?.Dispose(); } catch { }
            try { PackedFacets?.Dispose(); } catch { }
            PackedRows = null;
            PackedFacets = null;
        }
    }

    /// <summary>把一张已建好的表按查询/分面/窗口切出新表</summary>
    public static class ViewBuilder
    {
        public static View Build(string handle, string facet, string query, string[] rules,
                                 string note, bool shippedOnly, string sortColumn, int sortDirection,
                                 int window, bool ordered, string labelColumn, string groupColumn,
                                 Dictionary<string, HostTable> hostTables)
        {
            // ---- 找到源表 ----
            PinnedTable src = null;
            if (PinnedTable.Registry.TryGetValue(handle ?? "", out var t)) src = t;

            var view = new View();

            if (src == null || src.Snapshot == null)
            {
                // 没有快照（大表）→ 原样返回，不做过滤
                view.PackedRows = src ?? new PinnedTable.Builder("empty.view").Build();
                view.PackedFacets = new PinnedTable.Builder("facets").Build();
                return view;
            }

            var snap = src.Snapshot;              // [row][col]
            int cols = src.Names.Length;
            int labelIdx = IndexOfRole(src, ColumnRole.Label, src.Names.Length - 1);
            int keyIdx   = IndexOfRole(src, ColumnRole.Key, 0);
            int facetIdx = IndexOfRole(src, ColumnRole.Facet, -1);

            var q = (query ?? "").Trim();
            var keep = new List<int>(snap.Length);
            for (int r = 0; r < snap.Length; r++)
            {
                if (q.Length > 0)
                {
                    bool hit = false;
                    for (int c = 0; c < cols && !hit; c++)
                        if ((snap[r][c] ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) hit = true;
                    if (!hit) continue;
                }
                if (facetIdx >= 0 && !IsEvery(facet))
                {
                    if (!string.Equals(snap[r][facetIdx], facet, StringComparison.OrdinalIgnoreCase)) continue;
                }
                keep.Add(r);
            }

            // ---- 排序 ----
            int sortIdx = -1;
            if (!string.IsNullOrEmpty(sortColumn)) sortIdx = Array.IndexOf(src.Names, sortColumn);
            if (sortIdx >= 0)
            {
                keep.Sort((a, b) => string.Compare(snap[a][sortIdx], snap[b][sortIdx], StringComparison.OrdinalIgnoreCase));
                if (sortDirection == 2) keep.Reverse();
            }

            // ---- 窗口 ----
            int limit = window > 0 && window < keep.Count ? window : keep.Count;
            int n = limit;

            // ---- 重建表 ----
            var b = new PinnedTable.Builder(src.Name + ".view");
            b.SetRowCount(n);
            for (int c = 0; c < cols; c++)
            {
                var vals = new string[n];
                for (int i = 0; i < n; i++) vals[i] = snap[keep[i]][c] ?? "";
                // 全部按文本重发（角色数是几千，代价可接受）
                b.Text(src.Names[c], vals, (ColumnRole)src.Roles[c], src.Titles[c]);
            }
            {
                var blank = new string[n];
                for (int i = 0; i < n; i++) blank[i] = "";
                b.Text("is_group", blank);
            }
            view.PackedRows = b.Build();
            view.Matched = keep.Count;
            view.Summary = n == keep.Count
                ? $"{n} rows"
                : $"{n} of {keep.Count} rows shown";
            view.FirstLine = n > 0 ? 0 : -1;
            var keys = new string[n];
            if (keyIdx >= 0 && keyIdx < cols)
                for (int i = 0; i < n; i++) keys[i] = snap[keep[i]][keyIdx] ?? "";
            view.SetKeys(keys);

            // ---- 分面计数 ----
            if (facetIdx >= 0)
            {
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in keep)
                {
                    var v = snap[r][facetIdx] ?? "";
                    counts[v] = counts.TryGetValue(v, out var c0) ? c0 + 1 : 1;
                }
                var names = counts.Keys.ToArray();
                var nums = names.Select(k => (double)counts[k]).ToArray();
                var fb = new PinnedTable.Builder("facets");
                fb.SetRowCount(names.Length);
                fb.Text("id",     names);
                fb.Text("label",  names);
                fb.Text("detail", names.Select(x => counts[x] + " rows").ToArray());
                fb.Real("count", nums);
                view.PackedFacets = fb.Build();
            }
            else view.PackedFacets = new PinnedTable.Builder("facets").Build();

            Console.WriteLine($"[View] {src.Name}: {keep.Count} 命中 → 输出 {n} 行");
            return view;
        }

        internal static bool IsEvery(string facet)
            => string.IsNullOrEmpty(facet) || facet == "*" || facet == "__all__";

        private static int IndexOfRole(PinnedTable t, ColumnRole role, int fallback)
        {
            for (int i = 0; i < t.Roles.Length; i++)
                if ((t.Roles[i] & (int)role) == (int)role) return i;
            return fallback;
        }
    }
}

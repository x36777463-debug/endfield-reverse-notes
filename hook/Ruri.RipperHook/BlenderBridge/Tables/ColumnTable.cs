// PinnedTable —— 跨语言零拷贝表的 C# 侧
// 字段名必须和 column_table.py 的 pinned.Handle / .Name / .RowCount / .Names /
// .Titles / .Roles / .Kinds / .Addresses / .Lengths / .Dispose() 完全一致
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Ruri.RipperHook.BlenderBridge.Tables
{
    [Flags]
    public enum ColumnRole
    {
        None    = 0,
        Label   = 1 << 0,
        Key     = 1 << 1,
        Detail  = 1 << 2,
        Group   = 1 << 3,
        Facet   = 1 << 4,
        Named   = 1 << 5,
        Shipped = 1 << 6,
        Payload = 1 << 7,
    }

    public static class ColumnKind
    {
        public const string Text = "text";   // utf8 分片
        public const string Blob = "blob";   // 分片字节
        public const string Int  = "int";    // int64 标量
        public const string Real = "real";   // float64 标量
    }

    /// <summary>一列的原始数据（保持引用，Dispose 时解除 pin）</summary>
    internal sealed class ColumnBuffer
    {
        public object Data;          // Array，用于 GCHandle
        public object Offsets;
        public GCHandle DataHandle;
        public GCHandle OffsetHandle;
        public IntPtr DataPtr;
        public IntPtr OffsetPtr;
        public int DataBytes;
        public int OffsetBytes;
        public string Kind;
    }

    public sealed class PinnedTable : IDisposable
    {
        /// <summary>所有活动表：handle 字符串 -> 表</summary>
        public static readonly System.Collections.Generic.Dictionary<string, PinnedTable> Registry = new();

        /// <summary>搜索用的行文本（可选，Builder.Text 时填充）</summary>
        public string[] SearchRows;
        /// <summary>整表文本快照（小表才建），供 View 过滤/排序用</summary>
        public string[][] Snapshot;
        public int[]    SearchKeys;     // 行号映射
        private static int _seq;
        public string   Handle    { get; }
        public string   Name      { get; }
        public int      RowCount  { get; }
        public string[] Names     { get; }
        public string[] Titles    { get; }
        public int[]    Roles     { get; }
        public string[] Kinds     { get; }
        public long[]   Addresses { get; }   // 2 per column（必须 long，pythonnet 的 IntPtr 不是 Python int）
        public int[]    Lengths   { get; }   // 2 per column

        private readonly List<ColumnBuffer> _buffers = new();
        private bool _disposed;

        private PinnedTable(object handle, string name, int rowCount,
                            string[] names, string[] titles, int[] roles, string[] kinds)
        {
            Handle   = (++_seq).ToString();
            Registry[Handle] = this;
            Name     = name ?? "";
            RowCount = rowCount;
            Names    = names;
            Titles   = titles ?? names;
            Roles    = roles ?? new int[names.Length];
            Kinds    = kinds;
            Addresses = new long[names.Length * 2];
            Lengths   = new int[names.Length * 2];
        }

        // ==================================================================
        // 构造器
        // ==================================================================

        public sealed class Builder
        {
            private readonly string _name;
            private readonly object _handle;
            private readonly List<string> _names = new();
            private readonly List<string> _titles = new();
            private readonly List<int> _roles = new();
            private readonly List<string> _kinds = new();
            private readonly List<Func<int, ColumnBuffer>> _makers = new();
            private int _rows = -1;
            private string[] _searchRows;   // 第一列文本，供 SearchDataTable 用
            private readonly List<(string col, string[] vals)> _columns = new();

            public Builder(string name, object handle = null)
            {
                _name = name;
                _handle = handle;
            }

            public void SetRowCount(int n)
            {
                if (_rows >= 0 && _rows != n)
                    throw new InvalidOperationException("row count already fixed");
                _rows = n;
            }

            /// <summary>int64 标量列</summary>
            public Builder Int(string name, long[] values, ColumnRole role = ColumnRole.None, string title = null)
            {
                _columns.Add((name, values.Select(v => v.ToString()).ToArray()));
                Track(name, ColumnKind.Int, role, title, _ => new ColumnBuffer { Kind = ColumnKind.Int, Data = values });
                return this;
            }

            /// <summary>float64 标量列</summary>
            public Builder Real(string name, double[] values, ColumnRole role = ColumnRole.None, string title = null)
            {
                _columns.Add((name, values.Select(v => v.ToString()).ToArray()));
                Track(name, ColumnKind.Real, role, title, _ => new ColumnBuffer { Kind = ColumnKind.Real, Data = values });
                return this;
            }

            /// <summary>utf8 文本列（自动建偏移表）</summary>
            public Builder Text(string name, string[] values, ColumnRole role = ColumnRole.None, string title = null)
            {
                if (_searchRows == null) _searchRows = values;
                _columns.Add((name, values));
                Track(name, ColumnKind.Text, role, title, _ =>
                {
                    var offsets = new int[values.Length + 1];
                    int total = 0;
                    for (int i = 0; i < values.Length; i++)
                    {
                        offsets[i] = total;
                        total += System.Text.Encoding.UTF8.GetByteCount(values[i] ?? "");
                    }
                    offsets[values.Length] = total;

                    var bytes = new byte[total];
                    int pos = 0;
                    for (int i = 0; i < values.Length; i++)
                    {
                        var s = values[i] ?? "";
                        pos += System.Text.Encoding.UTF8.GetBytes(s, 0, s.Length, bytes, pos);
                    }
                    return new ColumnBuffer { Kind = ColumnKind.Text, Data = bytes, Offsets = offsets };
                });
                return this;
            }

            /// <summary>字节分片列</summary>
            public Builder Blob(string name, byte[][] values, ColumnRole role = ColumnRole.None, string title = null)
            {
                Track(name, ColumnKind.Blob, role, title, _ =>
                {
                    var offsets = new int[values.Length + 1];
                    int total = 0;
                    for (int i = 0; i < values.Length; i++)
                    {
                        offsets[i] = total;
                        total += values[i]?.Length ?? 0;
                    }
                    offsets[values.Length] = total;

                    var bytes = new byte[total];
                    int pos = 0;
                    for (int i = 0; i < values.Length; i++)
                    {
                        var b = values[i];
                        if (b == null) continue;
                        Buffer.BlockCopy(b, 0, bytes, pos, b.Length);
                        pos += b.Length;
                    }
                    return new ColumnBuffer { Kind = ColumnKind.Blob, Data = bytes, Offsets = offsets };
                });
                return this;
            }

            private void Track(string name, string kind, ColumnRole role, string title,
                               Func<int, ColumnBuffer> maker)
            {
                _names.Add(name);
                _titles.Add(title ?? name);
                _roles.Add((int)role);
                _kinds.Add(kind);
                _makers.Add(maker);
            }

            public PinnedTable Build()
            {
                int rows = _rows >= 0 ? _rows : 0;
                var table = new PinnedTable(_handle, _name, rows,
                                            _names.ToArray(), _titles.ToArray(),
                                            _roles.ToArray(), _kinds.ToArray());

                for (int c = 0; c < _makers.Count; c++)
                {
                    var buf = _makers[c](rows);
                    table._buffers.Add(buf);

                    // 数据 pin
                    if (buf.Data is Array dataArr && dataArr.Length > 0)
                    {
                        buf.DataHandle = GCHandle.Alloc(dataArr, GCHandleType.Pinned);
                        buf.DataPtr = buf.DataHandle.AddrOfPinnedObject();
                    }
                    buf.DataBytes = buf.Data is Array a2 ? Buffer.ByteLength(a2) : 0;

                    // 偏移表 pin
                    if (buf.Offsets is Array offArr && offArr.Length > 0)
                    {
                        buf.OffsetHandle = GCHandle.Alloc(offArr, GCHandleType.Pinned);
                        buf.OffsetPtr = buf.OffsetHandle.AddrOfPinnedObject();
                    }
                    buf.OffsetBytes = buf.Offsets is Array a3 ? Buffer.ByteLength(a3) : 0;

                    table.Addresses[c * 2]     = buf.DataPtr.ToInt64();
                    table.Addresses[c * 2 + 1] = buf.OffsetPtr.ToInt64();
                    table.Lengths[c * 2]       = buf.DataBytes;
                    table.Lengths[c * 2 + 1]   = buf.OffsetBytes;
                }
                table.SearchRows = _searchRows;
                // 小表建快照（<= 60000 行），View 用它过滤
                if (rows <= 60000 && _columns.Count > 0)
                {
                    var snap = new string[rows][];
                    for (int r = 0; r < rows; r++)
                    {
                        snap[r] = new string[_columns.Count];
                        for (int c = 0; c < _columns.Count; c++)
                            snap[r][c] = r < _columns[c].vals.Length ? (_columns[c].vals[r] ?? "") : "";
                    }
                    table.Snapshot = snap;
                }
                return table;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Registry.Remove(Handle);
            foreach (var b in _buffers)
            {
                if (b.DataHandle.IsAllocated) b.DataHandle.Free();
                if (b.OffsetHandle.IsAllocated) b.OffsetHandle.Free();
            }
            _buffers.Clear();
        }
    }
}

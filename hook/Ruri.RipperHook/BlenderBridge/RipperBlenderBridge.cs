// ============================================================================
//  Ruri.RipperHook.BlenderBridge.RipperBlenderBridge
//  —— 兼容 RuriRipperImporter 的 Hook 骨架（可编译、可直接替换闭源 DLL）
//
//  程序集名必须 = Ruri.RipperHook
//  类型全名必须 = Ruri.RipperHook.BlenderBridge.RipperBlenderBridge（静态类）
//  同目录必须有 Ruri.RipperHook.runtimeconfig.json
//
//  实现顺序见 HOOK_CONTRACT.md 第五节
// ============================================================================
using System;
using System.Collections.Generic;
using System.Threading;
using Ruri.RipperHook.BlenderBridge.Tables;

namespace Ruri.RipperHook.BlenderBridge
{
    public static class RipperBlenderBridge
    {
        // ------------------------------------------------------------------
        // 会话状态（单线程单会话 —— 插件的约束）
        // ------------------------------------------------------------------
        private static string _locale = "en";
        private static string _decoderId = "";
        private static string _gameRoot = "";

        private sealed class InstallSlot
        {
            public string Root;
            public string Decoder;
            public string[] Options;      // 扁平 k,v
            public CabMapHandle Map;
        }

        private static readonly Dictionary<string, InstallSlot> _installs = new();
        private static readonly Dictionary<string, HostTable> _hostTables = new();
        private static string _activeKey;

        // ==================================================================
        // 1. 运行时 / 解码器
        // ==================================================================

        public static void SetLocale(string locale)
        {
            _locale = string.IsNullOrEmpty(locale) ? "en" : locale;
            Console.WriteLine($"[Hook] SetLocale({_locale})");
        }

        /// <summary>加载 Modules/*.module。没有模块就什么都不做。</summary>
        public static void LoadDeclaredModules()
        {
            Console.WriteLine("[Hook] LoadDeclaredModules()");
            // TODO: 若要支持多游戏解码器，扫描同目录 Modules/*.module
        }

        /// <summary>扁平数组，每 3 个一组：[product, version, engine_version, ...]</summary>
        public static string[] ListDecoders()
        {
            // 终末地：product="Arknights Endfield"，engine="Unity"
            return new[]
            {
                "Arknights Endfield", "3.0.0", "2021.3.34f5",
            };
        }

        // ==================================================================
        // 2. 安装探测（无需 decoder）
        // ==================================================================

        /// <summary>扁平数组，每 7 个一组：
        /// [data_folder, company, product, game_version, engine_version, engine, is_project]</summary>
        public static string[] ReadInstall(string game_root)
        {
            Console.WriteLine($"[Hook] ReadInstall({game_root})");
            var dataFolder = System.IO.Path.Combine(game_root ?? "", "Endfield_Data");
            return new[]
            {
                dataFolder,                 // data_folder
                "Hypergryph",               // company
                "Arknights Endfield",       // product
                "3.0.0",                    // game_version
                "2021.3.34f5",              // engine_version
                "Unity",                    // engine
                "True",                     // is_project
            };
        }

        // ==================================================================
        // 3. 会话初始化
        // ==================================================================

        /// <summary>对当前激活的 hook 集合做 diff，只开关差量（幂等）</summary>
        public static void Initialize(string decoder_id, string game_root)
        {
            _decoderId = decoder_id ?? "";
            _gameRoot = game_root ?? "";
            Console.WriteLine($"[Hook] Initialize(decoder={_decoderId}, root={_gameRoot})");
        }

        // ==================================================================
        // 4. cabmap
        // ==================================================================

        /// <summary>扫描 game_root 并写 cabmap，返回 0 表示成功。</summary>
        public static int BuildCabMap(string game_root, string out_path)
        {
            Console.WriteLine($"[Hook] BuildCabMap({game_root} -> {out_path})");
            try
            {
                CabMap.Build(game_root, out_path);
                return 0;
            }
            catch (Exception e)
            {
                Console.WriteLine($"[Hook] BuildCabMap failed: {e}");
                return 1;
            }
        }

        public static CabMapHandle LoadCabMap(string cab_map_path)
        {
            Console.WriteLine($"[Hook] LoadCabMap({cab_map_path})");
            return CabMap.Load(cab_map_path);
        }

        // ==================================================================
        // 5. 多安装管理
        // ==================================================================

        public static void OpenInstall(string key, string root, string decoder, string[] options)
        {
            _installs[key] = new InstallSlot
            {
                Root = root ?? "",
                Decoder = decoder ?? "",
                Options = options ?? Array.Empty<string>(),
            };
            Console.WriteLine($"[Hook] OpenInstall({key}, {root}, {decoder})");
        }

        public static void UseInstall(string key)
        {
            if (!_installs.ContainsKey(key))
                Console.WriteLine($"[Hook] UseInstall({key}) —— 未注册");
            _activeKey = key;
            Console.WriteLine($"[Hook] UseInstall({key})");
        }

        public static void CloseInstall(string key)
        {
            if (_installs.Remove(key))
                Console.WriteLine($"[Hook] CloseInstall({key})");
        }

        public static void RenameInstall(string old_key, string new_key)
        {
            if (_installs.TryGetValue(old_key, out var slot))
            {
                _installs.Remove(old_key);
                _installs[new_key] = slot;
                if (_activeKey == old_key) _activeKey = new_key;
                Console.WriteLine($"[Hook] RenameInstall({old_key} -> {new_key})");
            }
        }

        public static CabMapHandle GetInstallMap(string key)
            => _installs.TryGetValue(key, out var s) ? s.Map : null;

        /// <summary>扁平 [k,v,k,v,...]</summary>
        public static string[] GetInstallOptions(string key)
            => _installs.TryGetValue(key, out var s) ? (s.Options ?? Array.Empty<string>()) : Array.Empty<string>();

        public static CabMapHandle LoadInstallCabMap(string key, string cab_map_path)
        {
            var handle = CabMap.Load(cab_map_path);
            if (_installs.TryGetValue(key, out var s)) s.Map = handle;
            return handle;
        }

        // ==================================================================
        // 6. 表格 / 数据集
        // ==================================================================

        /// <summary>返回 int32 小端行号数组</summary>
        public static byte[] SearchDataTable(string handle, string query, string[] rules)
        {
            var ids = SearchEngine.Search(handle, query, rules, _hostTables);
            var bytes = new byte[ids.Length * 4];
            Buffer.BlockCopy(ids, 0, bytes, 0, bytes.Length);
            return bytes;
        }

        /// <summary>把本侧组装的行发布成可搜表；返回 handle 字符串</summary>
        public static string OpenHostTable(string handle, string[] columns, int[] roles, string[] flat_rows)
        {
            _hostTables[handle] = HostTable.FromFlat(handle, columns, roles, flat_rows);
            Console.WriteLine($"[Hook] OpenHostTable({handle}) {columns?.Length} 列");
            return handle;
        }

        public static PinnedTable GameDataTable(CabMapHandle map, string dataset_id,
                                                string[] named_args, CancellationToken token)
        {
            var args = NamedArgs.Parse(named_args);
            Console.WriteLine($"[Hook] GameDataTable({dataset_id})");

            // ---- 已实现的 core 数据集 ----
            switch (dataset_id)
            {
                case "core.installs": return Datasets.Installs(_installs.Keys);
                case "core.rows":     return Datasets.Rows(map);
                case "core.datasets": return Datasets.DatasetList();
                // TODO: core.folders.children / files / exists / of
                // TODO: core.select / core.deps / core.shaders / core.shaders.all
                // TODO: endfield.*
                default:
                    throw new NotSupportedException($"dataset not implemented: {dataset_id}");
            }
        }

        public static byte[] GameDataBlob(CabMapHandle map, string dataset_id,
                                          string[] named_args, byte[] payload, CancellationToken token)
        {
            var args = NamedArgs.Parse(named_args);
            switch (dataset_id)
            {
                case "core.folders.files":
                    return Datasets.FolderFiles(map, args.GetString("folder"));
                // TODO: 其它 blob 数据集
                default:
                    throw new NotSupportedException($"blob dataset not implemented: {dataset_id}");
            }
        }

        public static View OpenView(string handle, string facet, string query, string[] rules,
                                    string note, bool shipped_only, string sort_column,
                                    int sort_direction, int window, bool ordered,
                                    string label_column, string group_column)
        {
            // TODO: 按插件 view 代码补全；先返回一个能跑的空视图
            return new View { Handle = handle, Rows = Array.Empty<int>() };
        }

        public static void ReleaseStatement(CabMapHandle map, string[] named_args)
        {
            map?.ReleasePins();
        }
    }
}

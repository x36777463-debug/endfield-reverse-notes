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

        /// <summary>扁平数组，每 3 个一组：[product, version, engine_version, ...]
        /// product 必须和 ReadInstall 返回的 product 字符串完全一致，否则插件报
        /// "No decoder (plain Unity build)"。</summary>
        public static string[] ListDecoders()
        {
            var p = InstallProbe.Last;
            var product = p?.Product ?? "Endfield";
            var version = p?.GameVersion ?? "1.6.3";
            var engine  = p?.EngineVersion ?? "2021.3.34f5";
            Console.WriteLine($"[Hook] ListDecoders -> {product} {version} ({engine})");
            return new[] { product, version, engine };
        }

        // ==================================================================
        // 2. 安装探测（无需 decoder）
        // ==================================================================

        /// <summary>扁平数组，每 7 个一组：
        /// [data_folder, company, product, game_version, engine_version, engine, is_project]</summary>
        public static string[] ReadInstall(string game_root)
        {
            InstallProbe.Info info;
            try { info = InstallProbe.Probe(game_root); }
            catch (Exception e)
            {
                Console.WriteLine($"[Hook] ReadInstall EXCEPTION: {e.GetType().Name}: {e.Message}");
                info = new InstallProbe.Info
                {
                    DataFolder = System.IO.Path.Combine(game_root ?? "", "Endfield_Data"),
                    Company = "Hypergryph", Product = "Endfield",
                    GameVersion = "1.6.3", EngineVersion = "2021.3.34f5", Engine = "Unity",
                };
            }
            Console.WriteLine($"[Hook] ReadInstall({game_root}) -> {info.Product} {info.GameVersion} ({info.EngineVersion})");
            return new[]
            {
                info.DataFolder,
                info.Company,
                info.Product,
                info.GameVersion,
                info.EngineVersion,
                info.Engine,
                info.IsProject ? "1" : "0",
            };
        }

        // ==================================================================
        // 2.5 解码器解析 + 读取选项（插件 ResolveDecoder / SetSourceOptions）
        // ==================================================================

        /// <summary>这个安装该用哪个解码器；返回 "" 表示纯 Unity 构建、不需要解码器。
        /// 规则：先按 product 精确匹配，再按引擎族兜底（对应 HookCatalog.Resolve）。</summary>
        public static string ResolveDecoder(string product, string game_version,
                                            string engine_version, string engine)
        {
            try
            {
            Console.WriteLine($"[Hook] ResolveDecoder(product={product}, ver={game_version}, engine={engine_version}, family={engine})");

            // 终末地：product 就叫 "Endfield"
            if (!string.IsNullOrEmpty(product) &&
                (product.Equals("Endfield", StringComparison.OrdinalIgnoreCase) ||
                 product.IndexOf("Endfield", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                var id = InstallProbe.DecoderId(product, string.IsNullOrEmpty(game_version) ? "1.6.3" : game_version);
                Console.WriteLine($"[Hook]   -> {id}");
                return id;
            }

            // 其它 Unity 构建：不需要解码器
            return "";
            }
            catch (Exception e)
            {
                Console.WriteLine($"[Hook] ResolveDecoder EXCEPTION: {e.Message}");
                return "";
            }
        }

        /// <summary>读取选项（扁平 k,v）。目前只需要记住，供文件源打开时使用。</summary>
        public static void SetSourceOptions(string[] flat)
        {
            _sourceOptions = flat ?? Array.Empty<string>();
            Console.WriteLine($"[Hook] SetSourceOptions({_sourceOptions.Length / 2} 项)");
        }

        private static string[] _sourceOptions = Array.Empty<string>();

        // ==================================================================
        // 3. 会话初始化
        // ==================================================================

        /// <summary>对当前激活的 hook 集合做 diff，只开关差量（幂等）</summary>
        public static void Initialize(string decoder_id, string game_root)
        {
            _decoderId = decoder_id ?? "";
            _gameRoot = game_root ?? "";
            CabMap.GameRoot = game_root ?? "";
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
                var fi = new System.IO.FileInfo(out_path);
                Console.WriteLine($"[Hook] BuildCabMap OK  {out_path}  {fi.Length / 1048576.0:F2} MB");
                return 0;
            }
            catch (Exception e)
            {
                Console.WriteLine($"[Hook] BuildCabMap EXCEPTION: {e.GetType().Name}: {e.Message}");
                Console.WriteLine(e.StackTrace);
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
            Console.WriteLine($"[Hook] GameDataTable({dataset_id})  args=[{string.Join(",", named_args ?? Array.Empty<string>())}]");

            // ---- 已实现的 core 数据集 ----
            switch (dataset_id)
            {
                case "core.installs": return Datasets.Installs(_installs.Keys);
                case "core.rows":     return Datasets.Rows(map);
                case "core.datasets": return Datasets.DatasetList();
                case "core.folders.children": return Datasets.FolderChildren(map, args.GetString("folder"));
                case "core.folders.exists":   return Datasets.FolderExists(map, args.GetString("folder"));
                case "core.folders.of":       return Datasets.FolderOf(map, args.GetInt("row"), args.GetString("query"), args.GetString("folder"));
                case "core.select":           return Datasets.Select(map, args.GetString("query"));
                case "endfield.roster.cast":     return Datasets.Cast();
                case "endfield.roster.language": return Datasets.Language(args.GetString("locale"));
                case "endfield.story.units":     return Datasets.StoryUnits(args.GetString("channel"), args.GetString("language"));
                case "endfield.story.clips":     return Datasets.StoryClips(args.GetString("channel"), args.GetString("unit"), args.GetString("actor"), args.GetString("language"));
                case "core.statement.skeletons": return Statement.Skeletons(args.GetString("seed"));
                case "core.statement.roots":     return Statement.Roots(args.GetString("seed"));
                case "core.statement.nodes":     return Statement.Nodes(args.GetString("seed"));
                case "core.statement.report":    return Statement.Report(args.GetString("seed"));
                case "core.bases":               return Statement.Bases();
                case "core.debug.build_shader_index": Console.WriteLine($"[Shader] built {ShaderIndex.Build()}"); return Statement.Empty("core.debug.build_shader_index");
                case "core.statement.meshes":    return Statement.Meshes(args.GetString("seed"));
                case "core.statement.materials": return Statement.Materials(args.GetString("seed"));
                case "core.statement.avatars":   return Statement.Avatars(args.GetString("seed"));
                case "core.statement.scene_lighting": return Statement.Empty("core.statement.scene_lighting");
                case "core.statement.morphs":    return Statement.Morphs(args.GetString("seed"));
                case "core.clip.source_skeleton":return Statement.Empty("core.clip.source_skeleton");
                case "core.statement.colliders": return Statement.Empty("core.statement.colliders");
                case "core.statement.clips":     return Statement.Empty("core.statement.clips");
                case "core.statement.animators": return Statement.Empty("core.statement.animators");
                case "core.statement.controllers": return Statement.Empty("core.statement.controllers");
                case "core.statement.textures":  return Statement.Textures(args.GetString("seed"));
                // TODO: core.folders.children / files / exists / of
                // TODO: core.select / core.deps / core.shaders / core.shaders.all
                // TODO: endfield.*
                default:
                    Console.WriteLine($"[Hook] !! 未实现: {dataset_id}  args=[{string.Join(",", named_args ?? Array.Empty<string>())}]");
                    return new PinnedTable.Builder("empty." + dataset_id).Build();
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
                case "core.rows.order":
                {
                    var ids = new int[payload.Length / 4];
                    Buffer.BlockCopy(payload, 0, ids, 0, payload.Length - payload.Length % 4);
                    return Datasets.Order(map, ids, args.GetString("column"), args.GetInt("direction"));
                }
                // TODO: 其它 blob 数据集
                case "core.statement.texture":
                    return Statement.TexturePng(args.GetString("seed"), args.GetString("texture"), args.GetString("container"));
                case "core.statement.audioclip":
                    return Array.Empty<byte>();
                default:
                    Console.WriteLine($"[Hook] !! 未实现 blob: {dataset_id}");
                    return Array.Empty<byte>();
            }
        }

        public static View OpenView(string handle, string facet, string query, string[] rules,
                                    string note, bool shipped_only, string sort_column,
                                    int sort_direction, int window, bool ordered,
                                    string label_column, string group_column)
        {
            return ViewBuilder.Build(handle, facet, query, rules, note, shipped_only,
                                     sort_column, sort_direction, window, ordered,
                                     label_column, group_column, _hostTables);
        }

        public static void ReleaseStatement(CabMapHandle map, string[] named_args)
        {
            map?.ReleasePins();
        }
    }
}

// InstallProbe —— 从游戏目录读真实信息（product / engine version / game version）
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Ruri.RipperHook.BlenderBridge
{
    public static class InstallProbe
    {
        public sealed class Info
        {
            public string DataFolder = "";
            public string Company = "";
            public string Product = "";
            public string GameVersion = "";
            public string EngineVersion = "";
            public string Engine = "Unity";
            public bool IsProject = true;
        }

        private static readonly Regex UnityVer = new(@"\d{4}\.\d+\.\d+[abfp]\d+", RegexOptions.Compiled);
        private static Info _last;
        public static Info Last => _last;

        public static Info Probe(string gameRoot)
        {
            var info = new Info();
            gameRoot = gameRoot ?? "";

            // ---- 找 *_Data 目录 ----
            string dataDir = null;
            if (Directory.Exists(gameRoot))
            {
                foreach (var d in Directory.GetDirectories(gameRoot, "*_Data"))
                {
                    dataDir = d;
                    break;
                }
                if (dataDir == null)
                {
                    // 传入的可能已经是 _Data 本身
                    if (File.Exists(Path.Combine(gameRoot, "app.info"))) dataDir = gameRoot;
                }
            }
            info.DataFolder = dataDir ?? Path.Combine(gameRoot, "Endfield_Data");

            // ---- app.info：第 1 行 company，第 2 行 product ----
            var appInfo = Path.Combine(info.DataFolder, "app.info");
            if (File.Exists(appInfo))
            {
                var lines = File.ReadAllLines(appInfo);
                if (lines.Length > 0) info.Company = lines[0].Trim();
                if (lines.Length > 1) info.Product = lines[1].Trim();
            }
            if (string.IsNullOrEmpty(info.Product)) info.Product = "Endfield";
            if (string.IsNullOrEmpty(info.Company)) info.Company = "Hypergryph";

            // ---- globalgamemanagers：引擎版本字符串 ----
            var ggm = Path.Combine(info.DataFolder, "globalgamemanagers");
            if (File.Exists(ggm))
            {
                try
                {
                    using var fs = File.OpenRead(ggm);
                    var buf = new byte[4096];
                    int n = fs.Read(buf, 0, buf.Length);
                    var text = Encoding.ASCII.GetString(buf, 0, n);
                    var m = UnityVer.Match(text);
                    if (m.Success) info.EngineVersion = m.Value;
                }
                catch { }
            }
            if (string.IsNullOrEmpty(info.EngineVersion)) info.EngineVersion = "2021.3.34f5";

            // ---- 游戏版本：找几个候选文件 ----
            foreach (var rel in new[]
            {
                "version.txt", "game_version.txt",
                "StreamingAssets/version.json",
                "StreamingAssets/index_initial.json",
            })
            {
                var p = Path.Combine(info.DataFolder, rel);
                if (!File.Exists(p)) continue;
                try
                {
                    var text = File.ReadAllText(p);
                    var m = Regex.Match(text, @"\d+\.\d+\.\d+");
                    if (m.Success) { info.GameVersion = m.Value; break; }
                }
                catch { }
            }
            if (string.IsNullOrEmpty(info.GameVersion)) info.GameVersion = "1.6.3";

            _last = info;
            return info;
        }

        /// <summary>decoder id 规则：product + "_" + version</summary>
        public static string DecoderId(string product, string version) => $"{product}_{version}";
    }
}

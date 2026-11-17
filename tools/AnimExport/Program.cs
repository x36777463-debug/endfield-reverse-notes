using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using AnimeStudio;

internal static class Program
{
    private static object F(object o, string n)
    {
        if (o == null) return null;
        var t = o.GetType();
        var f = t.GetField(n, BindingFlags.Public | BindingFlags.Instance);
        if (f != null) return f.GetValue(o);
        var p = t.GetProperty(n, BindingFlags.Public | BindingFlags.Instance);
        return p != null ? p.GetValue(o) : null;
    }

    private static string Map(string field)
    {
        if (field.Contains("TransformBuffer") || field.Contains("TransformSubTrackMask")) return field.Contains("Mask") ? "subtracks" : "transform";
        if (field.Contains("RootMotion")) return "rootmotion";
        if (field.Contains("Float")) return "float";
        return field.ToLowerInvariant();
    }

    private static string Safe(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s;
    }

    private static void Main(string[] args)
    {
        if (args.Length < 1) { Console.WriteLine("usage: AnimExport <path(.ab 或目录/ VFS根)> [outdir]"); return; }
        var outDir = args.Length > 1 ? args[1] : @"G:\ef_anim\acl_raw";
        Directory.CreateDirectory(outDir);

        string[] files;
        if (Directory.Exists(args[0]))
        {
            files = Directory.GetFiles(args[0], "*.ab", SearchOption.AllDirectories);
            Console.WriteLine($"[*] 目录扫描: {files.Length} 个 .ab");
        }
        else files = new[] { args[0] };

        var m = new AssetsManager { Game = GameManager.GetGame(GameType.ArknightsEndfield), Silent = true, SkipProcess = true };
        Console.WriteLine($"[*] LoadFiles: {files.Length} 个文件");
        m.LoadFiles(files);
        Console.WriteLine($"[*] assetsFileList = {m.assetsFileList.Count}");

        int clips = 0, written = 0;
        foreach (var sf in m.assetsFileList)
        {
            foreach (var info in sf.m_Objects)
            {
                // ---- Mesh / Avatar 元数据 ----
                if (info.classID == (int)ClassIDType.Mesh || info.classID == (int)ClassIDType.Avatar)
                {
                    try
                    {
                        object obj = info.classID == (int)ClassIDType.Mesh
                            ? (object)new Mesh(new ObjectReader(sf.reader, sf, info, m.Game))
                            : (object)new Avatar(new ObjectReader(sf.reader, sf, info, m.Game));
                        string mn = (string)F(obj, "m_Name");
                        if (string.IsNullOrEmpty(mn)) mn = "meta_" + info.m_PathID;
                        var md = Path.Combine(outDir, "_meta");
                        Directory.CreateDirectory(md);
                        var lines = new List<string>();
                        foreach (var ff in obj.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                        {
                            object v;
                            try { v = ff.GetValue(obj); } catch { continue; }
                            if (v is byte[] ba) lines.Add($"{ff.Name}: byte[{ba.Length}]");
                            else if (v is IEnumerable en2 && !(v is string))
                            {
                                var sb2 = new System.Text.StringBuilder();
                                int k2 = 0;
                                foreach (var e2 in en2) { if (k2++ > 256) { sb2.Append("..."); break; } sb2.Append(e2).Append(','); }
                                lines.Add($"{ff.Name}: [{sb2}]");
                            }
                            else lines.Add($"{ff.Name}: {v}");
                        }
                        File.WriteAllLines(Path.Combine(md, Safe(mn) + ".txt"), lines);
                        Console.WriteLine($"  [meta] {(info.classID == (int)ClassIDType.Mesh ? "Mesh" : "Avatar")} {mn}");
                    }
                    catch { }
                    continue;
                }

                if (info.classID != (int)ClassIDType.AnimationClip) continue;
                clips++;
                AnimationClip clip;
                try { clip = new AnimationClip(new ObjectReader(sf.reader, sf, info, m.Game)); }
                catch (Exception e) { Console.WriteLine($"  [!] clip parse fail: {e.Message}"); continue; }

                string name = (string)F(clip, "m_Name");
                if (string.IsNullOrEmpty(name)) name = "clip_" + clips;

                var buf = F(clip, "m_AclCompressedBuffer");
                if (buf == null)
                {
                    Console.WriteLine($"  [-] {name}: m_AclCompressedBuffer = null");
                    continue;
                }

                var dir = Path.Combine(outDir, Safe(name));
                Directory.CreateDirectory(dir);
                var scalars = new List<string>();
                int bytes = 0;

                foreach (var f in buf.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    object v;
                    try { v = f.GetValue(buf); } catch { continue; }
                    if (v is byte[] ba)
                    {
                        if (ba.Length == 0) continue;
                        var fn = Path.Combine(dir, Safe(name) + "." + Map(f.Name) + ".bin");
                        File.WriteAllBytes(fn, ba);
                        bytes += ba.Length;
                    }
                    else if (v is IEnumerable en && !(v is string))
                    {
                        var sb = new System.Text.StringBuilder();
                        int k = 0;
                        foreach (var e in en) { if (k++ > 4096) break; sb.Append(e).Append(','); }
                        scalars.Add($"{f.Name} = [{sb}]");
                    }
                    else scalars.Add($"{f.Name} = {v}");
                }
                if (scalars.Count > 0)
                    File.WriteAllLines(Path.Combine(dir, Safe(name) + ".meta.txt"), scalars);

                written++;
                if (written <= 10 || written % 50 == 0)
                    Console.WriteLine($"  [+] {name}  bytes={bytes:N0}");
            }
        }
        Console.WriteLine($"\n[OK] AnimationClip={clips}  已导出={written}  -> {outDir}");
    }
}

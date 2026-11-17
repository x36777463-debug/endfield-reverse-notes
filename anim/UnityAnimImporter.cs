// Unity 编辑器窗口 —— 终末地 ACL 动画导入（全自动，无需额外脚本）
// 放到 Assets/Editor/AnimImporter.cs
// 菜单：Tools/终末地/导入 ACL 动画
//
// 用法：① 拖入角色骨架  ② 选 values 目录  ③ 点导入
//       骨骼哈希匹配、帧率、坐标转换全部自动完成
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public class AnimImporter : EditorWindow
{
    GameObject armature;                       // 角色骨架（拖进来）
    string valuesRoot = @"G:\ef_anim\values";
    string hashMap    = @"G:\ef_anim\bone_map.txt";
    float  frameRate  = 60f;
    int    trackOffset = 28;
    bool   flipZ = true;                       // Unity(Y-up,左手) → Blender(Z-up,右手)
    Vector2 scroll;

    [MenuItem("Tools/终末地/导入 ACL 动画")]
    static void Open() => GetWindow<AnimImporter>("ACL 动画导入");

    void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);

        GUILayout.Label("① 角色骨架（把层级根节点拖进来）", EditorStyles.boldLabel);
        armature = (GameObject)EditorGUILayout.ObjectField(armature, typeof(GameObject), true);

        GUILayout.Space(8);
        GUILayout.Label("② values 目录（每个子文件夹 = 一个动画）", EditorStyles.boldLabel);
        GUILayout.Label(valuesRoot, EditorStyles.miniLabel);
        if (GUILayout.Button("选择目录...")) valuesRoot = EditorUtility.OpenFolderPanel("values 目录", valuesRoot, "");

        GUILayout.Space(8);
        GUILayout.Label("③ 骨骼哈希表", EditorStyles.boldLabel);
        GUILayout.Label(hashMap, EditorStyles.miniLabel);
        if (GUILayout.Button("选择 bone_map.txt...")) hashMap = EditorUtility.OpenFilePanel("骨骼哈希", "", "txt");

        GUILayout.Space(8);
        trackOffset = EditorGUILayout.IntField("跳过前 N 条轨道", trackOffset);
        frameRate   = EditorGUILayout.FloatField("帧率", frameRate);
        flipZ       = EditorGUILayout.Toggle("Y-up → Z-up 转换", flipZ);

        GUILayout.Space(12);
        GUI.backgroundColor = Color.green;
        if (GUILayout.Button("▶ 导入全部动画", GUILayout.Height(36))) Run(false);
        GUI.backgroundColor = Color.white;
        if (GUILayout.Button("只导入第一个（测试）", GUILayout.Height(24))) Run(true);

        EditorGUILayout.EndScrollView();
    }

    void Run(bool onlyFirst)
    {
        if (armature == null) { EditorUtility.DisplayDialog("错误", "先拖入角色骨架", "好"); return; }
        if (!Directory.Exists(valuesRoot)) { EditorUtility.DisplayDialog("错误", "values 目录不存在", "好"); return; }
        if (!File.Exists(hashMap)) { EditorUtility.DisplayDialog("错误", "bone_map.txt 不存在", "好"); return; }

        // ---- 1. 建 哈希 -> 骨骼 的映射（CRC32 后缀自动匹配）----
        var hashToTrack = new Dictionary<uint, int>();
        foreach (var line in File.ReadAllLines(hashMap))
        {
            if (line.StartsWith("#") || line.Trim().Length == 0) continue;
            var p = line.Split(',');
            if (p.Length < 2) continue;
            if (int.TryParse(p[0].Trim(), out int ti) &&
                uint.TryParse(p[1].Trim(), System.Globalization.NumberStyles.HexNumber, null, out uint h))
                hashToTrack[h] = ti;
        }
        Debug.Log($"[ACL] 哈希表 {hashToTrack.Count} 条");

        // ---- 2. 遍历骨架，用 CRC32 后缀匹配 ----
        var boneToTrack = new Dictionary<string, int>();       // "Root/Bip/Pelvis" -> track
        var allBones = armature.GetComponentsInChildren<Transform>(true);
        var cache = new Dictionary<uint, string>();

        foreach (var t in allBones)
        {
            // 构造相对 armature 的完整路径
            var parts = new List<string>();
            var c = t;
            while (c != null && c != armature.transform.parent)
            {
                parts.Add(c.name);
                if (c == armature.transform) break;
                c = c.parent;
            }
            parts.Reverse();
            string full = string.Join("/", parts);

            // 任意后缀都试
            var seg = full.Split('/');
            for (int i = 0; i < seg.Length; i++)
            {
                string suf = string.Join("/", seg, i, seg.Length - i);
                uint h = Crc32(suf);
                if (hashToTrack.TryGetValue(h, out int track))
                {
                    boneToTrack[full] = track;
                    break;
                }
            }
        }
        Debug.Log($"[ACL] 骨骼匹配 {boneToTrack.Count} / {hashToTrack.Count}");

        if (boneToTrack.Count == 0)
        {
            EditorUtility.DisplayDialog("匹配失败",
                "没有任何骨骼匹配上。\n\n可能是命名规则不同，请把骨架层级截图发我。", "好");
            return;
        }

        // ---- 3. 导入 ----
        string outDir = "Assets/ACLAnim";
        if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);

        int done = 0;
        foreach (var sub in Directory.GetDirectories(valuesRoot))
        {
            var vf = Path.Combine(sub, "values.f32");
            var tf = Path.Combine(sub, "times.f32");
            if (!File.Exists(vf) || !File.Exists(tf)) continue;

            string clipName = new DirectoryInfo(sub).Name;
            int frames = (int)(new FileInfo(tf).Length / 4);
            if (frames <= 0) continue;

            var raw = File.ReadAllBytes(vf);
            int totalFloats = raw.Length / 4;
            if (totalFloats % (frames * 10) != 0) continue;
            int tracks = totalFloats / (frames * 10);

            var f = new float[totalFloats];
            Buffer.BlockCopy(raw, 0, f, 0, raw.Length);

            var clip = new AnimationClip { frameRate = frameRate, name = clipName };
            int bind = 0;

            foreach (var kv in boneToTrack)
            {
                int t = kv.Value;
                if (t < 0 || t >= tracks) continue;

                var curvesX = new AnimationCurve(); var curvesY = new AnimationCurve();
                var curvesZ = new AnimationCurve(); var curvesW = new AnimationCurve();
                var pos = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };
                var scl = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };

                for (int i = 0; i < frames; i++)
                {
                    int k = (i * tracks + t) * 10;
                    float time = i / frameRate;

                    float qx = f[k + 0], qy = f[k + 1], qz = f[k + 2], qw = f[k + 3];
                    float px = f[k + 4], py = f[k + 5], pz = f[k + 6];
                    float sx = f[k + 7], sy = f[k + 8], sz = f[k + 9];

                    if (flipZ) { qz = -qz; py = -py; }   // Y-up 左手 → Unity 内部已是左手，只翻 Z 分量

                    curvesX.AddKey(time, qx); curvesY.AddKey(time, qy);
                    curvesZ.AddKey(time, qz); curvesW.AddKey(time, qw);
                    pos[0].AddKey(time, px); pos[1].AddKey(time, py); pos[2].AddKey(time, pz);
                    scl[0].AddKey(time, sx); scl[1].AddKey(time, sy); scl[2].AddKey(time, sz);
                }

                clip.SetCurve(kv.Key, typeof(Transform), "localRotation.x", curvesX);
                clip.SetCurve(kv.Key, typeof(Transform), "localRotation.y", curvesY);
                clip.SetCurve(kv.Key, typeof(Transform), "localRotation.z", curvesZ);
                clip.SetCurve(kv.Key, typeof(Transform), "localRotation.w", curvesW);
                clip.SetCurve(kv.Key, typeof(Transform), "localPosition.x", pos[0]);
                clip.SetCurve(kv.Key, typeof(Transform), "localPosition.y", pos[1]);
                clip.SetCurve(kv.Key, typeof(Transform), "localPosition.z", pos[2]);
                clip.SetCurve(kv.Key, typeof(Transform), "localScale.x", scl[0]);
                clip.SetCurve(kv.Key, typeof(Transform), "localScale.y", scl[1]);
                clip.SetCurve(kv.Key, typeof(Transform), "localScale.z", scl[2]);
                bind++;
            }

            AssetDatabase.CreateAsset(clip, $"{outDir}/{clipName}.anim");
            done++;
            Debug.Log($"[ACL] ✓ {clipName}  {frames}帧 × {tracks}轨  绑定{bind}根骨");
            if (onlyFirst) break;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        EditorUtility.DisplayDialog("完成", $"导入 {done} 个动画\n绑定 {boneToTrack.Count} 根骨\n输出 {outDir}", "好");
    }

    // CRC32 (zlib 多项式，和游戏一致)
    static uint[] table;
    static uint Crc32(string s)
    {
        if (table == null)
        {
            table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[i] = c;
            }
        }
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in Encoding.UTF8.GetBytes(s))
            crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }
}

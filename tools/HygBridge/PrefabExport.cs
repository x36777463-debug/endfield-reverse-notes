// PrefabExport.cs — 生成 Unity YAML 的 prefab（!u!1/4/137/23/33/95/108）与 material（!u!21）
//
// 关键约束（来自插件 Kernel/unity/ 的字段要求）：
//   !u!137  m_Mesh 指向 .asset 里的 Mesh（guid），m_Bones 顺序 == Mesh.m_Skin 的骨索引
//   !u!43   m_Skin 必须一起吐，否则插件建不出顶点组（vgroups=0）
//   !u!108  m_Type 0=Spot 1=Directional 2=Point 3=Area（插件用它分 is_sun / is_spot）

using System.Globalization;
using System.Text;
using AS = AnimeStudio;

namespace HygBridge;

internal static class PrefabExport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string F(float v)
    {
        if (float.IsNaN(v) || float.IsInfinity(v)) v = 0;
        if (v == 0) return "0";
        var s = v.ToString("0.#######", Inv);
        return s == "-0" ? "0" : s;
    }

    private sealed class Ctx
    {
        public long Next = 100000;
        public readonly Dictionary<(AS.SerializedFile, long), long> Ids = new();
        public readonly List<(AS.GameObject go, AS.Transform tr, long id, long trId)> Main = new();
        public readonly List<(AS.GameObject go, AS.Transform tr, long id, long trId)> Extra = new();
        public readonly HashSet<long> MainSet = new();
        public int MissingMesh, MissingMat, MissingBone, MatCount, SmrCount, LightCount;
    }

    private static long IdFor(Ctx ctx, AS.SerializedFile sf, AS.Object o)
    {
        var key = (sf, o.m_PathID);
        if (!ctx.Ids.TryGetValue(key, out var id))
        {
            id = ctx.Next++;
            ctx.Ids[key] = id;
        }
        return id;
    }

    private static bool Resolve<T>(AS.SerializedFile sf, AS.PPtr<T> p, out T obj) where T : AS.Object
    {
        obj = null;
        return p != null && !p.IsNull && p.TryGet(out obj) && obj != null;
    }

    /// <summary>m_Bones / m_RootBone 用：Transform 的 Name 是空的，要经 m_GameObject 取名字。</summary>
    private static string TransformName(AS.Transform t)
    {
        if (t == null) return "";
        if (t.m_GameObject != null && t.m_GameObject.TryGet(out AS.GameObject go) && go != null) return go.m_Name;
        return "";
    }

    // ─────────────────────────── prefab ───────────────────────────
    public static (string yaml, string report) BuildPrefab(
        AS.SerializedFile sf,
        AS.GameObject root,
        Dictionary<string, string> meshGuids,
        Dictionary<string, string> matGuids,
        Dictionary<string, string> avatarGuids)
    {
        var ctx = new Ctx();

        // 1) 主层级
        Walk(ctx, sf, root, ctx.Main, ctx.MainSet);
        foreach (var m in ctx.Main) { IdFor(ctx, sf, m.go); IdFor(ctx, sf, m.tr); }

        // 2) 骨骼：主层级里没有的，连同祖先一起补进来（放 __Skeleton 下）
        var boneExtra = new List<(AS.GameObject, AS.Transform)>();
        foreach (var m in ctx.Main)
        {
            var smr = m.go.m_SkinnedMeshRenderer;
            if (smr?.m_Bones == null) continue;
            foreach (var bp in smr.m_Bones)
            {
                if (!Resolve<AS.Transform>(sf, bp, out var bt) || bt == null) { ctx.MissingBone++; continue; }
                var chain = new List<(AS.GameObject, AS.Transform)>();
                var cur = bt;
                while (cur != null && !ctx.MainSet.Contains(IdFor(ctx, sf, cur)))
                {
                    if (cur.m_GameObject.TryGet(out AS.GameObject cgo) && cgo != null)
                        chain.Add((cgo, cur));
                    if (cur.m_Father == null || cur.m_Father.IsNull || !cur.m_Father.TryGet(out var father) || father == null) break;
                    cur = father;
                }
                for (int i = chain.Count - 1; i >= 0; i--) boneExtra.Add(chain[i]);
                IdFor(ctx, sf, bt);
            }
        }
        var seenBone = new HashSet<(AS.SerializedFile, long)>();
        foreach (var (go, tr) in boneExtra)
        {
            if (!seenBone.Add((sf, tr.m_PathID))) continue;
            ctx.Extra.Add((go, tr, IdFor(ctx, sf, go), IdFor(ctx, sf, tr)));
        }

        // 3) 输出
        var sb = new StringBuilder(1 << 22);
        sb.Append("%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n");

        foreach (var (go, tr, id, trId) in ctx.Main) EmitNode(sb, ctx, sf, go, tr, id, trId, root, null, meshGuids, matGuids, avatarGuids);

        if (ctx.Extra.Count > 0)
        {
            // 骨架容器
            long skRootGo = ctx.Next++, skRootTr = ctx.Next++;
            sb.Append($"--- !u!1 &{skRootGo}\nGameObject:\n  serializedVersion: 6\n  m_ObjectHideFlags: 0\n");
            sb.Append("  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n");
            sb.Append($"  m_Component:\n  - component: {{fileID: {skRootTr}}}\n  m_Layer: 0\n  m_Name: __Skeleton\n");
            sb.Append("  m_TagString: Untagged\n  m_Icon: {fileID: 0}\n  m_NavMeshLayer: 0\n  m_StaticEditorFlags: 0\n  m_IsActive: 1\n");
            sb.Append($"--- !u!4 &{skRootTr}\nTransform:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {{fileID: 0}}\n  m_PrefabInstance: {{fileID: 0}}\n  m_PrefabAsset: {{fileID: 0}}\n");
            sb.Append($"  m_GameObject: {{fileID: {skRootGo}}}\n  m_LocalRotation: {{x: 0, y: 0, z: 0, w: 1}}\n  m_LocalPosition: {{x: 0, y: 0, z: 0}}\n  m_LocalScale: {{x: 1, y: 1, z: 1}}\n  m_ConstrainProportionsScale: 0\n");
            sb.Append("  m_Children: []\n  m_Father: {fileID: 0}\n  m_RootOrder: 0\n  m_LocalEulerAnglesHint: {x: 0, y: 0, z: 0}\n");
            foreach (var (go, tr, id, trId) in ctx.Extra)
                EmitNode(sb, ctx, sf, go, tr, id, trId, root, skRootTr, meshGuids, matGuids, avatarGuids);
        }

        var report = $"mesh={ctx.SmrCount} smr, matRef={ctx.MatCount}, light={ctx.LightCount}, missingMesh={ctx.MissingMesh}, missingMat={ctx.MissingMat}, missingBone={ctx.MissingBone}, extraBones={ctx.Extra.Count}";
        return (sb.ToString(), report);
    }

    private static void Walk(Ctx ctx, AS.SerializedFile sf, AS.GameObject go, List<(AS.GameObject, AS.Transform, long, long)> sink, HashSet<long> visited)
    {
        var tr = go.m_Transform;
        if (tr == null) return;
        var id = IdFor(ctx, sf, go);
        var trId = IdFor(ctx, sf, tr);
        sink.Add((go, tr, id, trId));
        visited.Add(id);
        visited.Add(trId);
        foreach (var cp in tr.m_Children ?? new List<AS.PPtr<AS.Transform>>())
        {
            if (!Resolve<AS.Transform>(sf, cp, out var ct) || ct == null) continue;
            if (!ct.m_GameObject.TryGet(out AS.GameObject cgo) || cgo == null) continue;
            Walk(ctx, sf, cgo, sink, visited);
        }
    }

    private static void EmitNode(StringBuilder sb, Ctx ctx, AS.SerializedFile sf, AS.GameObject go, AS.Transform tr,
        long goId, long trId, AS.GameObject root, long? forceFather, Dictionary<string, string> meshGuids,
        Dictionary<string, string> matGuids, Dictionary<string, string> avatarGuids)
    {
        // 组件 fileID
        var comps = new List<(string kind, long id, AS.Object obj)>();
        foreach (var cp in go.m_Components ?? new List<AS.PPtr<AS.Component>>())
        {
            if (!cp.TryGet(out AS.Object c) || c == null) continue;
            switch (c.type)
            {
                case AS.ClassIDType.Transform:
                case AS.ClassIDType.RectTransform:
                    break; // Transform 单独输出
                case AS.ClassIDType.SkinnedMeshRenderer:
                case AS.ClassIDType.MeshRenderer:
                case AS.ClassIDType.MeshFilter:
                case AS.ClassIDType.Animator:
                case AS.ClassIDType.Light:
                    comps.Add((c.type.ToString(), IdFor(ctx, sf, c), c));
                    break;
            }
        }

        // --- GameObject
        sb.Append($"--- !u!1 &{goId}\nGameObject:\n  serializedVersion: 6\n  m_ObjectHideFlags: 0\n");
        sb.Append("  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n");
        sb.Append("  m_Component:\n");
        sb.Append($"  - component: {{fileID: {trId}}}\n");
        foreach (var c in comps) sb.Append($"  - component: {{fileID: {c.id}}}\n");
        sb.Append($"  m_Layer: {go.m_Layer}\n  m_Name: {go.m_Name}\n  m_TagString: Untagged\n  m_Icon: {{fileID: 0}}\n");
        sb.Append("  m_NavMeshLayer: 0\n  m_StaticEditorFlags: 0\n");
        sb.Append($"  m_IsActive: {(go.m_IsActive ? 1 : 0)}\n");

        // --- Transform
        var father = forceFather ?? (tr.m_Father != null && !tr.m_Father.IsNull && tr.m_Father.TryGet(out AS.Transform ft) && ft != null
            ? IdFor(ctx, sf, ft) : 0);
        var childIds = new List<long>();
        foreach (var cp in tr.m_Children ?? new List<AS.PPtr<AS.Transform>>())
        {
            if (!Resolve<AS.Transform>(sf, cp, out var ct) || ct == null) continue;
            if (ct.m_GameObject.TryGet(out AS.GameObject cgo) && cgo != null) childIds.Add(IdFor(ctx, sf, ct));
        }
        sb.Append($"--- !u!4 &{trId}\nTransform:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {{fileID: 0}}\n  m_PrefabInstance: {{fileID: 0}}\n  m_PrefabAsset: {{fileID: 0}}\n");
        sb.Append($"  m_GameObject: {{fileID: {goId}}}\n");
        sb.Append($"  m_LocalRotation: {{x: {F(tr.m_LocalRotation.X)}, y: {F(tr.m_LocalRotation.Y)}, z: {F(tr.m_LocalRotation.Z)}, w: {F(tr.m_LocalRotation.W)}}}\n");
        sb.Append($"  m_LocalPosition: {{x: {F(tr.m_LocalPosition.X)}, y: {F(tr.m_LocalPosition.Y)}, z: {F(tr.m_LocalPosition.Z)}}}\n");
        sb.Append($"  m_LocalScale: {{x: {F(tr.m_LocalScale.X)}, y: {F(tr.m_LocalScale.Y)}, z: {F(tr.m_LocalScale.Z)}}}\n");
        sb.Append("  m_ConstrainProportionsScale: 0\n");
        if (childIds.Count == 0)
        {
            sb.Append("  m_Children: []\n");
        }
        else
        {
            sb.Append("  m_Children:\n");
            foreach (var cid in childIds) sb.Append($"  - {{fileID: {cid}}}\n");
        }
        sb.Append($"  m_Father: {{fileID: {father}}}\n  m_RootOrder: 0\n  m_LocalEulerAnglesHint: {{x: 0, y: 0, z: 0}}\n");

        // --- 各组件
        foreach (var (kind, id, obj) in comps)
        {
            switch (obj.type)
            {
                case AS.ClassIDType.MeshFilter:
                    {
                        var mf = (AS.MeshFilter)obj;
                        var meshRef = GuidRef(sf, mf.m_Mesh, meshGuids, 4300000, ref ctx.MissingMesh);
                        sb.Append($"--- !u!33 &{id}\nMeshFilter:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {{fileID: 0}}\n  m_PrefabInstance: {{fileID: 0}}\n  m_PrefabAsset: {{fileID: 0}}\n");
                        sb.Append($"  m_GameObject: {{fileID: {goId}}}\n  m_Mesh: {meshRef}\n");
                        break;
                    }
                case AS.ClassIDType.MeshRenderer:
                    {
                        var mr = (AS.MeshRenderer)obj;
                        EmitRenderer(sb, "23", "MeshRenderer", id, goId, sf, mr, matGuids, ctx);
                        break;
                    }
                case AS.ClassIDType.SkinnedMeshRenderer:
                    {
                        var smr = (AS.SkinnedMeshRenderer)obj;
                        ctx.SmrCount++;
                        EmitRenderer(sb, "137", "SkinnedMeshRenderer", id, goId, sf, smr, matGuids, ctx);
                        // SMR 专有字段
                        sb.Append($"  m_Quality: 0\n  m_UpdateWhenOffscreen: 1\n  m_SkinnedMotionVectors: 1\n");
                        sb.Append($"  m_Mesh: {GuidRef(sf, smr.m_Mesh, meshGuids, 4300000, ref ctx.MissingMesh)}\n");
                        sb.Append("  m_Bones:\n");
                        if (smr.m_Bones != null)
                        {
                            foreach (var bp in smr.m_Bones)
                            {
                                if (Resolve<AS.Transform>(sf, bp, out var bt) && bt != null)
                                    sb.Append($"  - {{fileID: {IdFor(ctx, sf, bt)}}}\n");
                                else
                                    sb.Append("  - {fileID: 0}\n");
                            }
                        }
                        sb.Append("  m_BlendShapeWeights: []\n");
                        long rootBoneId = 0;
                        if (Resolve<AS.Transform>(sf, smr.m_RootBone, out var rb) && rb != null) rootBoneId = IdFor(ctx, sf, rb);
                        sb.Append($"  m_RootBone: {{fileID: {rootBoneId}}}\n");
                        var a = smr.m_AABB;
                        sb.Append($"  m_AABB: {{m_Center: {{x: {F(a.m_Center.X)}, y: {F(a.m_Center.Y)}, z: {F(a.m_Center.Z)}}}, m_Extent: {{x: {F(a.m_Extent.X)}, y: {F(a.m_Extent.Y)}, z: {F(a.m_Extent.Z)}}}}}\n");
                        sb.Append($"  m_DirtyAABB: {(smr.m_DirtyAABB ? 1 : 0)}\n");
                        break;
                    }
                case AS.ClassIDType.Animator:
                    {
                        var an = (AS.Animator)obj;
                        var av = Resolve<AS.Avatar>(sf, an.m_Avatar, out var avObj) && avObj != null
                            ? AvatarRef(avObj.Name, avatarGuids) : "{fileID: 0}";
                        sb.Append($"--- !u!95 &{id}\nAnimator:\n  serializedVersion: 5\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {{fileID: 0}}\n  m_PrefabInstance: {{fileID: 0}}\n  m_PrefabAsset: {{fileID: 0}}\n");
                        sb.Append($"  m_GameObject: {{fileID: {goId}}}\n  m_Enabled: 1\n  m_Avatar: {av}\n  m_Controller: {{fileID: 0}}\n");
                        sb.Append("  m_CullingMode: 0\n  m_UpdateMode: 0\n  m_ApplyRootMotion: 0\n  m_LinearVelocityBlending: 0\n");
                        sb.Append("  m_StabilizeFeet: 0\n  m_WarningMessage: \n  m_HasTransformHierarchy: 1\n");
                        sb.Append("  m_AllowConstantClipSamplingOptimization: 1\n  m_KeepAnimatorStateOnDisable: 0\n  m_WriteDefaultValuesOnDisable: 0\n");
                        break;
                    }
                case AS.ClassIDType.Light:
                    {
                        ctx.LightCount++;
                        EmitLight(sb, id, goId, obj.GetRawData());
                        break;
                    }
            }
        }
    }

    private static void EmitRenderer(StringBuilder sb, string tag, string cls, long id, long goId, AS.SerializedFile sf,
        AS.Renderer r, Dictionary<string, string> matGuids, Ctx ctx)
    {
        sb.Append($"--- !u!{tag} &{id}\n{cls}:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {{fileID: 0}}\n  m_PrefabInstance: {{fileID: 0}}\n  m_PrefabAsset: {{fileID: 0}}\n");
        sb.Append($"  m_GameObject: {{fileID: {goId}}}\n  m_Enabled: {(r.m_Enabled ? 1 : 0)}\n");
        sb.Append("  m_CastShadows: 1\n  m_ReceiveShadows: 1\n  m_DynamicOccludee: 1\n  m_StaticShadowCaster: 0\n");
        sb.Append("  m_MotionVectors: 1\n  m_LightProbeUsage: 1\n  m_ReflectionProbeUsage: 1\n  m_RayTracingMode: 2\n  m_RayTraceProcedural: 0\n");
        sb.Append("  m_RenderingLayerMask: 1\n  m_RendererPriority: 0\n");
        if (r.m_Materials == null || r.m_Materials.Count == 0)
        {
            sb.Append("  m_Materials: []\n");
        }
        else
        {
            sb.Append("  m_Materials:\n");
            foreach (var mp in r.m_Materials)
            {
                var name = Resolve<AS.Material>(sf, mp, out var mat) && mat != null ? mat.m_Name : null;
                if (name != null && matGuids.TryGetValue(name, out var g))
                {
                    sb.Append($"  - {{fileID: 2100000, guid: {g}, type: 2}}\n");
                    ctx.MatCount++;
                }
                else
                {
                    sb.Append("  - {fileID: 0}\n");
                    ctx.MissingMat++;
                }
            }
        }
        sb.Append("  m_StaticBatchInfo:\n    firstSubMesh: 0\n    subMeshCount: 0\n");
        sb.Append("  m_StaticBatchRoot: {fileID: 0}\n  m_ProbeAnchor: {fileID: 0}\n  m_LightProbeVolumeOverride: {fileID: 0}\n");
        sb.Append("  m_ScaleInLightmap: 1\n  m_ReceiveGI: 1\n  m_PreserveUVs: 0\n  m_IgnoreNormalsForChartDetection: 0\n");
        sb.Append("  m_ImportantGI: 0\n  m_StitchLightmapSeams: 1\n  m_SelectedEditorRenderState: 3\n  m_MinimumChartSize: 4\n");
        sb.Append("  m_AutoUVMaxDistance: 0.5\n  m_AutoUVMaxAngle: 89\n  m_LightmapParameters: {fileID: 0}\n");
        sb.Append($"  m_SortingLayerID: {r.m_SortingLayerID}\n  m_SortingLayer: {r.m_SortingLayer}\n  m_SortingOrder: {r.m_SortingOrder}\n");
        sb.Append("  m_AdditionalVertexStreams: {fileID: 0}\n");
    }

    private static string GuidRef<T>(AS.SerializedFile sf, AS.PPtr<T> p, Dictionary<string, string> guids, long fileId, ref int missing) where T : AS.NamedObject
    {
        var name = Resolve(sf, p, out T obj) && obj != null ? obj.Name : null;
        if (name != null && guids.TryGetValue(name, out var g)) return $"{{fileID: {fileId}, guid: {g}, type: 2}}";
        missing++;
        return "{fileID: 0}";
    }

    private static string AvatarRef(string name, Dictionary<string, string> guids)
        => name != null && guids.TryGetValue(name, out var g) ? $"{{fileID: 9000000, guid: {g}, type: 2}}" : "{fileID: 0}";

    // ─────────────── Light：终末地的 Light 前 264 字节仍是 Unity 原版布局 ───────────────
    // 实测（45 个灯交叉比对）：
    //   0x10 int  m_Type            0=Spot 1=Directional 2=Point 3=Area
    //   0x14 int  m_Shape
    //   0x18 rgba m_Color
    //   0x28 float m_Intensity
    //   0x34 float m_SpotAngle
    //   0x74 float m_InnerSpotAngle
    private static void EmitLight(StringBuilder sb, long id, long goId, byte[] raw)
    {
        int type = 1; float r = 1, g = 1, b = 1, a = 1, intensity = 1, spot = 30, inner = 21.80208f;
        if (raw != null && raw.Length >= 0x78)
        {
            type = BitConverter.ToInt32(raw, 0x10);
            r = BitConverter.ToSingle(raw, 0x18); g = BitConverter.ToSingle(raw, 0x1c);
            b = BitConverter.ToSingle(raw, 0x20); a = BitConverter.ToSingle(raw, 0x24);
            intensity = BitConverter.ToSingle(raw, 0x28);
            spot = BitConverter.ToSingle(raw, 0x34);
            inner = BitConverter.ToSingle(raw, 0x74);
        }
        if (type < 0 || type > 3) type = 1;
        if (spot <= 0 || spot > 179) spot = 30;
        if (inner <= 0 || inner > spot) inner = Math.Max(1, spot * 0.7f);

        sb.Append($"--- !u!108 &{id}\nLight:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {{fileID: 0}}\n  m_PrefabInstance: {{fileID: 0}}\n  m_PrefabAsset: {{fileID: 0}}\n");
        sb.Append($"  m_GameObject: {{fileID: {goId}}}\n  m_Enabled: 1\n  serializedVersion: 10\n");
        sb.Append($"  m_Type: {type}\n  m_Shape: 0\n");
        sb.Append($"  m_Color: {{r: {F(r)}, g: {F(g)}, b: {F(b)}, a: {F(a)}}}\n");
        sb.Append($"  m_Intensity: {F(intensity)}\n  m_Range: {(type == 1 ? "10" : "30")}\n");
        sb.Append($"  m_SpotAngle: {F(spot)}\n  m_InnerSpotAngle: {F(inner)}\n  m_CookieSize: 10\n");
        sb.Append("  m_Shadows:\n    m_Type: 2\n    m_Resolution: -1\n    m_CustomResolution: -1\n    m_Strength: 1\n");
        sb.Append("    m_Bias: 0.05\n    m_NormalBias: 0.4\n    m_NearPlane: 0.2\n");
        sb.Append("    m_CullingMatrixOverride:\n      e00: 1\n      e01: 0\n      e02: 0\n      e03: 0\n      e10: 0\n      e11: 1\n      e12: 0\n      e13: 0\n      e20: 0\n      e21: 0\n      e22: 1\n      e23: 0\n      e30: 0\n      e31: 0\n      e32: 0\n      e33: 1\n");
        sb.Append("    m_UseCullingMatrixOverride: 0\n");
        sb.Append("  m_Cookie: {fileID: 0}\n  m_DrawHalo: 0\n  m_Flare: {fileID: 0}\n  m_RenderMode: 0\n");
        sb.Append("  m_CullingMask:\n    serializedVersion: 2\n    m_Bits: 4294967295\n");
        sb.Append("  m_RenderingLayerMask: 1\n  m_Lightmapping: 4\n  m_LightShadowCasterMode: 0\n");
        sb.Append("  m_AreaSize: {x: 1, y: 1}\n  m_BounceIntensity: 1\n  m_ColorTemperature: 6570\n  m_UseColorTemperature: 0\n");
        sb.Append("  m_BoundingSphereOverride: {x: 0, y: 0, z: 0, w: 0}\n  m_UseBoundingSphereOverride: 0\n");
        sb.Append("  m_UseViewFrustumForShadowCasterCull: 1\n  m_ShadowRadius: 0\n  m_ShadowAngle: 0\n");
    }

    // ─────────────────────────── material ───────────────────────────
    public static string BuildMaterial(AS.Material mat, AS.SerializedFile sf,
        Dictionary<string, string> texGuids, Dictionary<string, string> shaderGuids, out string shaderName)
    {
        shaderName = Resolve(sf, mat.m_Shader, out AS.Shader sh) && sh != null ? sh.Name : "";
        // Endfield keeps the character shader outside the material bundle, so the PPtr rarely
        // resolves here. Every character NPR material uses the single HGRP/CharacterNPR shader;
        // variants are driven by m_ValidKeywords, which we serialize below.
        if (string.IsNullOrEmpty(shaderName)) shaderName = "HGRP/CharacterNPR";
        var shaderGuid = shaderName != null && shaderGuids.TryGetValue(shaderName, out var sg) ? sg : "00000000000000000000000000000000";
        var sb = new StringBuilder(1 << 14);
        sb.Append("%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!21 &2100000\nMaterial:\n");
        sb.Append("  serializedVersion: 8\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n");
        sb.Append($"  m_Name: {mat.m_Name}\n");
        sb.Append($"  m_Shader: {{fileID: 4800000, guid: {shaderGuid}, type: 3}}\n");
        sb.Append("  m_Parent: {fileID: 0}\n  m_ModifiedSerializedProperties: 0\n");
        if ((mat.m_ValidKeywords ?? Array.Empty<string>()).Length == 0)
        {
            sb.Append("  m_ValidKeywords: []\n");
        }
        else
        {
            sb.Append("  m_ValidKeywords:\n");
            foreach (var k in mat.m_ValidKeywords) sb.Append($"  - {k}\n");
        }
        sb.Append("  m_InvalidKeywords: []\n");
        sb.Append($"  m_LightmapFlags: {mat.m_LightmapFlags}\n  m_EnableInstancingVariants: {(mat.m_EnableInstancingVariants ? 1 : 0)}\n");
        sb.Append("  m_DoubleSidedGI: 0\n");
        sb.Append($"  m_CustomRenderQueue: {mat.m_CustomRenderQueue}\n");
        sb.Append("  stringTagMap: {}\n  disabledShaderPasses: []\n");
        sb.Append("  m_LockedProperties: \n");
        sb.Append("  m_SavedProperties:\n    serializedVersion: 3\n");
        var texEnvs = mat.m_SavedProperties?.m_TexEnvs ?? new List<KeyValuePair<string, AS.UnityTexEnv>>();
        if (texEnvs.Count == 0) sb.Append("    m_TexEnvs: []\n");
        else sb.Append("    m_TexEnvs:\n");
        foreach (var kv in texEnvs)
        {
            var texName = Resolve(sf, kv.Value.m_Texture, out AS.Texture t) && t != null ? t.Name : null;
            var texGuid = texName != null && texGuids.TryGetValue(texName, out var tg) ? tg : null;
            var texRef = texGuid != null ? $"{{fileID: 2800000, guid: {texGuid}, type: 3}}" : "{fileID: 0}";
            sb.Append($"    - {kv.Key}:\n        m_Texture: {texRef}\n");
            sb.Append($"        m_Scale: {{x: {F(kv.Value.m_Scale.X)}, y: {F(kv.Value.m_Scale.Y)}}}\n");
            sb.Append($"        m_Offset: {{x: {F(kv.Value.m_Offset.X)}, y: {F(kv.Value.m_Offset.Y)}}}\n");
        }
        var ints = mat.m_SavedProperties?.m_Ints ?? new List<KeyValuePair<string, int>>();
        if (ints.Count == 0) sb.Append("    m_Ints: []\n");
        else
        {
            sb.Append("    m_Ints:\n");
            foreach (var kv in ints) sb.Append($"    - {kv.Key}: {kv.Value}\n");
        }
        var floats = mat.m_SavedProperties?.m_Floats ?? new List<KeyValuePair<string, float>>();
        if (floats.Count == 0) sb.Append("    m_Floats: []\n");
        else
        {
            sb.Append("    m_Floats:\n");
            foreach (var kv in floats) sb.Append($"    - {kv.Key}: {F(kv.Value)}\n");
        }
        var cols = mat.m_SavedProperties?.m_Colors ?? new List<KeyValuePair<string, AS.Color>>();
        if (cols.Count == 0) sb.Append("    m_Colors: []\n");
        else
        {
            sb.Append("    m_Colors:\n");
            foreach (var kv in cols)
                sb.Append($"    - {kv.Key}: {{r: {F(kv.Value.R)}, g: {F(kv.Value.G)}, b: {F(kv.Value.B)}, a: {F(kv.Value.A)}}}\n");
        }
        sb.Append("  m_BuildTextureStacks: []\n");
        return sb.ToString();
    }
}

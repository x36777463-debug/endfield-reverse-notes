// CharShadowAtlasBaker.cs
// ---------------------------------------------------------------------------
// 把角色的「每对象阴影图集」烘出来，喂给 BaseShader 的 SampleCharShadowMask。
//
// 为什么自己烘：游戏里这张图集是运行时 RT（_CharacterShadowmapTex, t41 space0），
// 25 个抓帧里 6144x4096 R16 的容器都分配了但内容全 0（角色阴影 pass 没跑），
// 资产包里也没有（索引 0 命中）。所以只能在 Unity 侧按下面的约定自己渲一份。
//
// 约定（两侧必须一致）：
//   图集 R 通道 = 线性深度 0..1（0 = near, 1 = far, 背景 = 1）
//   图集布局     = 4x4 tile，每 tile 512²（共 2048²），_CharShadowAtlasParams 取对应 tile
//   投影矩阵     = 正交，跟随 _CharShadowLightDir
//
// 用法：
//   1) 新建 RenderTexture（2048x2048, R16 或 RFloat, no mip）
//   2) 挂到场景，填 lightDir / 角色 renderer
//   3) Bake() → 得到 Texture2D，塞进 material.SetTexture("_CharShadowAtlas", tex)
// ---------------------------------------------------------------------------

using System.Collections.Generic;
using UnityEngine;

[ExecuteAlways]
public class CharShadowAtlasBaker : MonoBehaviour
{
    [Header("目标")]
    public Transform characterRoot;                  // 角色根（gacha_char_jsspsi）
    public Light mainLight;                           // 主光，方向取 -forward
    public Vector3 lightDirOverride = Vector3.zero;    // 非零则覆盖 mainLight

    [Header("图集")]
    public int atlasSize = 2048;                      // 4x4 tile
    public int tileSize = 512;                        // atlasSize / 4
    public float orthoSize = 1.6f;                    // 按角色包围盒给
    public float near = 0.1f, far = 6f;
    public float depthBias = 0.02f;                   // 对应 _CharShadowBiases.x
    public float normalBias = 0.01f;                  // 对应 _CharShadowBiases.y

    [Header("输出")]
    public RenderTexture atlasRT;
    public Material[] targetMaterials;                // 烘完直接喂

    static readonly int ID_Atlas = Shader.PropertyToID("_CharShadowAtlas");
    static readonly int ID_Params = Shader.PropertyToID("_CharShadowAtlasParams");
    static readonly int ID_Biases = Shader.PropertyToID("_CharShadowBiases");
    static readonly int ID_LightDir = Shader.PropertyToID("_CharShadowLightDir");
    static readonly int ID_W2S = Shader.PropertyToID("_CharShadowWorldToShadow");
    static readonly int ID_Flags = Shader.PropertyToID("_CharShadowParams");

    public void Bake()
    {
        if (characterRoot == null) { Debug.LogError("characterRoot 未设置"); return; }

        Vector3 lightDir = lightDirOverride.sqrMagnitude > 1e-6f
            ? lightDirOverride.normalized
            : -(mainLight ? mainLight.transform.forward : Vector3.down);
        lightDir = -lightDir;                          // 指向灯（shader 里 dot(N, L) 用）

        if (atlasRT == null || atlasRT.width != atlasSize)
            atlasRT = new RenderTexture(atlasSize, atlasSize, 24, RenderTextureFormat.R16, RenderTextureReadWrite.Linear);

        // 包围盒 → 正交相机
        var bounds = new Bounds(characterRoot.position, Vector3.one);
        foreach (var r in characterRoot.GetComponentsInChildren<Renderer>())
            bounds.Encapsulate(r.bounds);
        orthoSize = Mathf.Max(orthoSize, bounds.extents.magnitude * 1.05f);

        var camGo = new GameObject("__CharShadowCam");
        var cam = camGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = orthoSize;
        cam.nearClipPlane = near;
        cam.farClipPlane = far;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.white;             // 背景 = far
        cam.cullingMask = LayerMask.GetMask("Character") | 0;
        cam.targetTexture = atlasRT;
        cam.depthTextureMode = DepthTextureMode.None;

        // 灯朝角色
        cam.transform.position = bounds.center - lightDir * (far * 0.5f);
        cam.transform.rotation = Quaternion.LookRotation(lightDir, Vector3.up);

        // 深度着色器：输出 1 - 线性深度
        var shadowMat = new Material(Shader.Find("Hidden/CharDepthToLinear"));
        cam.SetReplacementShader(Shader.Find("Hidden/CharDepthToLinear"), "RenderType");

        cam.Render();

        // 矩阵必须在销毁相机前取
        var worldToShadow = GL.GetGPUProjectionMatrix(cam.projectionMatrix, false) * cam.worldToCameraMatrix;

        cam.SetReplacementShader(null, null);
        DestroyImmediate(shadowMat);
        DestroyImmediate(camGo);

        // 传给材质
        float inv = 1f / atlasSize;
        var tile = new Vector4(0, 0, tileSize * inv, tileSize * inv);   // 只用一个 tile，够验证

        if (targetMaterials != null)
            foreach (var m in targetMaterials)
            {
                if (!m) continue;
                m.SetTexture(ID_Atlas, atlasRT);
                m.SetVector(ID_Params, tile);
                m.SetVector(ID_Biases, new Vector4(depthBias, normalBias, 0, 0));
                m.SetVector(ID_LightDir, new Vector4(lightDir.x, lightDir.y, lightDir.z, 0));
                m.SetMatrix(ID_W2S, worldToShadow);
                m.SetVector(ID_Flags, new Vector4(1, 0, 1, 0));
            }

        Debug.Log($"[CharShadowAtlas] baked {atlasSize}x{atlasSize}, ortho={orthoSize:F2}, lightDir={lightDir}");
    }
}

// 配套的深度着色器（Assets/Shader/CharDepthToLinear.shader）：
//
// Shader "Hidden/CharDepthToLinear"
// {
//     SubShader
//     {
//         Tags { "RenderType"="Opaque" }
//         Pass
//         {
//             ZWrite On Cull Off
//             CGPROGRAM
//             #pragma vertex vert
//             #pragma fragment frag
//             #include "UnityCG.cginc"
//             struct v2f { float4 pos : SV_POSITION; float depth : TEXCOORD0; };
//             v2f vert(appdata_base v)
//             {
//                 v2f o;
//                 o.pos = UnityObjectToClipPos(v.vertex);
//                 COMPUTE_EYEDEPTH(o.depth);      // 视空间线性深度（负值转正）
//                 return o;
//             }
//             float frag(v2f i) : SV_Target
//             {
//                 return saturate((-i.depth - _ProjectionParams.y) / (_ProjectionParams.z - _ProjectionParams.y));
//             }
//             ENDCG
//         }
//     }
// }

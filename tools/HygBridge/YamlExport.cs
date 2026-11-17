// YamlExport.cs -- Endfield assets -> Unity YAML (!u! format)
//
// AssetRipper cannot read Endfield Mesh / Material / Light / Animator: the game changed
// those binary layouts, so AssetRipper overruns (see STATUS_YAML.md / ar.log).
// AnimeStudio parses them with Endfield-specific branches; this file re-serializes them
// into Unity-compatible YAML.
//
// Produces: !u!43 Mesh, !u!21 Material, plus .meta templates (mesh/material/avatar/prefab/texture).

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AS = AnimeStudio;

namespace HygBridge;

internal static class YamlExport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // 鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€ GUID 鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€
    public static string GuidFor(string kind, string name)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes("hygbridge|" + kind + "|" + name));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    // 鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€ 娴偣/鏁存暟鏍煎紡鍖?鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€
    private static string F(float v)
    {
        if (float.IsNaN(v) || float.IsInfinity(v)) v = 0;
        if (v == 0) return "0";
        var s = v.ToString("0.#######", Inv);
        return s == "-0" ? "0" : s;
    }

    private static string Hex(byte[] data)
    {
        var sb = new StringBuilder(data.Length * 2);
        foreach (var b in data) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    // 鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€ Mesh !u!43 鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€
    /// <summary>
    /// 鎶婁竴涓?AnimeStudio Mesh 鍐欐垚 Unity 2021.3 鐨?Mesh YAML銆?    /// 椤剁偣鎸?Float32 閫氶亾鐩存帓锛涜挋鐨蛋 m_Skin锛圔oneWeights4锛? m_BindPose锛屾彃浠舵寜杩欎釜寤洪《鐐圭粍銆?    /// </summary>
    public static (string yaml, int boneCount, int vertexCount) BuildMesh(AS.Mesh mesh)
    {
        var name = mesh.m_Name ?? "mesh";
        var verts = mesh.m_Vertices ?? Array.Empty<float>();
        var normals = mesh.m_Normals;
        var tangents = mesh.m_Tangents;
        var colors = mesh.m_Colors;
        var uv0 = mesh.m_UV0;
        var uv1 = mesh.m_UV1;
        var skin = mesh.m_Skin;
        var indices = mesh.m_Indices ?? new List<uint>();
        var subMeshes = mesh.m_SubMeshes ?? new List<AS.SubMesh>();
        var bindPose = mesh.m_BindPose;
        var boneHashes = mesh.m_BoneNameHashes;

        int vcount = verts.Length / 3;
        bool hasNormal = normals != null && normals.Length >= vcount * 3;
        bool hasTangent = tangents != null && tangents.Length >= vcount * 4;
        bool hasColor = colors != null && colors.Length >= vcount * 4;
        bool hasUV0 = uv0 != null && uv0.Length >= vcount * 2;
        bool hasUV1 = uv1 != null && uv1.Length >= vcount * 2;

        // channel layout (stream 0, interleaved)
        var channels = new (byte stream, byte offset, byte format, byte dim)[14];
        int stride = 0;
        void Put(int idx, int dim) { channels[idx] = (0, (byte)stride, 0, (byte)dim); stride += dim * 4; }

        Put(0, 3);                                            // 0 Vertex
        if (hasNormal) Put(1, 3); else channels[1] = (0, 0, 0, 0);
        if (hasTangent) Put(2, 4); else channels[2] = (0, 0, 0, 0);
        if (hasColor) Put(3, 4); else channels[3] = (0, 0, 0, 0);
        if (hasUV0) Put(4, 2); else channels[4] = (0, 0, 0, 0);
        if (hasUV1) Put(5, 2); else channels[5] = (0, 0, 0, 0);
        for (int i = 6; i < 12; i++) channels[i] = (0, 0, 0, 0);

        // 12 = BlendWeight (float4), 13 = BlendIndices (UInt8x4): Unity 自己的蒙皮只认这两个通道，
        // 插件读的是 m_Skin，两套都写，两边都能用。
        bool hasSkin = skin != null && skin.Count >= vcount && vcount > 0;
        int blendWeightOffset = 0, blendIndexOffset = 0;
        if (hasSkin)
        {
            blendWeightOffset = stride;
            channels[12] = (0, (byte)stride, 0, 4);
            stride += 16;
            blendIndexOffset = stride;
            channels[13] = (0, (byte)stride, 6, 4);
            stride += 4;
        }
        else
        {
            channels[12] = (0, 0, 0, 0);
            channels[13] = (0, 0, 0, 0);
        }

        var data = new byte[stride * vcount];
        int p = 0;
        void W(float v) { BitConverter.TryWriteBytes(data.AsSpan(p), v); p += 4; }

        for (int v = 0; v < vcount; v++)
        {
            p = v * stride;
            W(verts[v * 3]); W(verts[v * 3 + 1]); W(verts[v * 3 + 2]);
            if (hasNormal) { W(normals[v * 3]); W(normals[v * 3 + 1]); W(normals[v * 3 + 2]); }
            if (hasTangent) { W(tangents[v * 4]); W(tangents[v * 4 + 1]); W(tangents[v * 4 + 2]); W(tangents[v * 4 + 3]); }
            if (hasColor) { W(colors[v * 4]); W(colors[v * 4 + 1]); W(colors[v * 4 + 2]); W(colors[v * 4 + 3]); }
            if (hasUV0) { W(uv0[v * 2]); W(uv0[v * 2 + 1]); }
            if (hasUV1) { W(uv1[v * 2]); W(uv1[v * 2 + 1]); }

            if (hasSkin)
            {
                var bw = skin[v];
                p = v * stride + blendWeightOffset;
                W(bw.weight[0]); W(bw.weight[1]); W(bw.weight[2]); W(bw.weight[3]);
                p = v * stride + blendIndexOffset;
                for (int k = 0; k < 4; k++)
                {
                    var bi = k < bw.boneIndex.Length ? bw.boneIndex[k] : 0;
                    data[p + k] = (byte)Math.Clamp(bi, 0, 255);
                }
            }
        }

        // 绱㈠紩
        bool use16 = vcount <= 65535;
        byte[] indexBytes = new byte[indices.Count * (use16 ? 2 : 4)];
        for (int i = 0; i < indices.Count; i++)
        {
            if (use16) BitConverter.TryWriteBytes(indexBytes.AsSpan(i * 2), (ushort)indices[i]);
            else BitConverter.TryWriteBytes(indexBytes.AsSpan(i * 4), indices[i]);
        }

        // AABB
        float[] center = new float[3], extent = new float[3];
        if (vcount > 0)
        {
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            for (int v = 0; v < vcount; v++)
            {
                float x = verts[v * 3], y = verts[v * 3 + 1], z = verts[v * 3 + 2];
                if (x < minX) minX = x; if (y < minY) minY = y; if (z < minZ) minZ = z;
                if (x > maxX) maxX = x; if (y > maxY) maxY = y; if (z > maxZ) maxZ = z;
            }
            center = new[] { (minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2 };
            extent = new[] { (maxX - minX) / 2, (maxY - minY) / 2, (maxZ - minZ) / 2 };
        }

        var sb = new StringBuilder(1 << 20);
        sb.Append("%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!43 &4300000\nMesh:\n");
        sb.Append("  m_ObjectHideFlags: 0\n");
        sb.Append("  m_CorrespondingSourceObject: {fileID: 0}\n");
        sb.Append("  m_PrefabInstance: {fileID: 0}\n");
        sb.Append("  m_PrefabAsset: {fileID: 0}\n");
        sb.Append($"  m_Name: {name}\n");
        sb.Append("  serializedVersion: 10\n");

        // m_SubMeshes
        sb.Append("  m_SubMeshes:\n");
        if (subMeshes.Count == 0)
        {
            sb.Append("  - serializedVersion: 2\n    firstByte: 0\n");
            sb.Append($"    indexCount: {indices.Count}\n    topology: 0\n    baseVertex: 0\n    firstVertex: 0\n    vertexCount: {vcount}\n");
            sb.Append($"    localAABB:\n      m_Center: {{x: {F(center[0])}, y: {F(center[1])}, z: {F(center[2])}}}\n      m_Extent: {{x: {F(extent[0])}, y: {F(extent[1])}, z: {F(extent[2])}}}\n");
        }
        else
        {
            foreach (var sm in subMeshes)
            {
                sb.Append("  - serializedVersion: 2\n");
                sb.Append($"    firstByte: {sm.firstByte}\n");
                sb.Append($"    indexCount: {sm.indexCount}\n");
                sb.Append($"    topology: {(int)sm.topology}\n");
                sb.Append($"    baseVertex: {sm.baseVertex}\n");
                sb.Append($"    firstVertex: {sm.firstVertex}\n");
                sb.Append($"    vertexCount: {sm.vertexCount}\n");
                var a = sm.localAABB;
                sb.Append("    localAABB:\n");
                sb.Append($"      m_Center: {{x: {F(a.m_Center.X)}, y: {F(a.m_Center.Y)}, z: {F(a.m_Center.Z)}}}\n");
                sb.Append($"      m_Extent: {{x: {F(a.m_Extent.X)}, y: {F(a.m_Extent.Y)}, z: {F(a.m_Extent.Z)}}}\n");
            }
        }

        // m_Shapes
        sb.Append("  m_Shapes:\n    vertices: []\n    shapes: []\n    channels: []\n    fullWeights: []\n");

        // m_BindPose
        if (bindPose == null || bindPose.Length == 0)
        {
            sb.Append("  m_BindPose: []\n");
        }
        else
        {
            sb.Append("  m_BindPose:\n");
            foreach (var m in bindPose)
            {
                sb.Append("  - e00: ").Append(F(m.M00)).Append("\n    e01: ").Append(F(m.M01)).Append("\n    e02: ").Append(F(m.M02)).Append("\n    e03: ").Append(F(m.M03)).Append('\n');
                sb.Append("    e10: ").Append(F(m.M10)).Append("\n    e11: ").Append(F(m.M11)).Append("\n    e12: ").Append(F(m.M12)).Append("\n    e13: ").Append(F(m.M13)).Append('\n');
                sb.Append("    e20: ").Append(F(m.M20)).Append("\n    e21: ").Append(F(m.M21)).Append("\n    e22: ").Append(F(m.M22)).Append("\n    e23: ").Append(F(m.M23)).Append('\n');
                sb.Append("    e30: ").Append(F(m.M30)).Append("\n    e31: ").Append(F(m.M31)).Append("\n    e32: ").Append(F(m.M32)).Append("\n    e33: ").Append(F(m.M33)).Append('\n');
            }
        }

        // m_BoneNameHashes / m_RootBoneNameHash
        sb.Append("  m_BoneNameHashes: ");
        if (boneHashes != null && boneHashes.Length > 0)
            sb.Append(string.Join(",", boneHashes.Select(h => h.ToString(Inv))));
        sb.Append('\n');
        sb.Append("  m_RootBoneNameHash: 0\n");
        sb.Append("  m_BonesAABB: []\n");
        sb.Append("  m_VariableBoneCountWeights:\n    m_Data: \n");
        sb.Append("  m_MeshCompression: 0\n  m_IsReadable: 1\n  m_KeepVertices: 1\n  m_KeepIndices: 1\n");
        sb.Append($"  m_IndexFormat: {(use16 ? 0 : 1)}\n");
        sb.Append("  m_IndexBuffer: ").Append(Hex(indexBytes)).Append('\n');

        // m_VertexData
        sb.Append("  m_VertexData:\n    serializedVersion: 3\n");
        sb.Append($"    m_VertexCount: {vcount}\n");
        sb.Append("    m_Channels:\n");
        for (int i = 0; i < 14; i++)
        {
            var c = channels[i];
            sb.Append($"    - stream: {c.stream}\n      offset: {c.offset}\n      format: {c.format}\n      dimension: {c.dim}\n");
        }
        sb.Append($"    m_DataSize: {data.Length}\n");
        sb.Append("    _typelessdata: ").Append(Hex(data)).Append('\n');

        // m_CompressedMesh
        sb.Append("  m_CompressedMesh:\n");
        sb.Append("    m_Vertices:\n      m_NumItems: 0\n      m_Range: 0\n      m_Start: 0\n      m_Data: \n      m_BitSize: 0\n");
        sb.Append("    m_UV:\n      m_NumItems: 0\n      m_Range: 0\n      m_Start: 0\n      m_Data: \n      m_BitSize: 0\n");
        sb.Append("    m_Normals:\n      m_NumItems: 0\n      m_Range: 0\n      m_Start: 0\n      m_Data: \n      m_BitSize: 0\n");
        sb.Append("    m_Tangents:\n      m_NumItems: 0\n      m_Range: 0\n      m_Start: 0\n      m_Data: \n      m_BitSize: 0\n");
        sb.Append("    m_Weights:\n      m_NumItems: 0\n      m_Data: \n      m_BitSize: 0\n");
        sb.Append("    m_NormalSigns:\n      m_NumItems: 0\n      m_Data: \n      m_BitSize: 0\n");
        sb.Append("    m_TangentSigns:\n      m_NumItems: 0\n      m_Data: \n      m_BitSize: 0\n");
        sb.Append("    m_FloatColors:\n      m_NumItems: 0\n      m_Range: 0\n      m_Start: 0\n      m_Data: \n      m_BitSize: 0\n");
        sb.Append("    m_BoneIndices:\n      m_NumItems: 0\n      m_Data: \n      m_BitSize: 0\n");
        sb.Append("    m_Triangles:\n      m_NumItems: 0\n      m_Data: \n      m_BitSize: 0\n");
        sb.Append("    m_UVInfo: 0\n");

        sb.Append("  m_LocalAABB:\n");
        sb.Append($"    m_Center: {{x: {F(center[0])}, y: {F(center[1])}, z: {F(center[2])}}}\n");
        sb.Append($"    m_Extent: {{x: {F(extent[0])}, y: {F(extent[1])}, z: {F(extent[2])}}}\n");
        sb.Append("  m_MeshUsageFlags: 0\n  m_BakedConvexCollisionMesh: \n  m_BakedTriangleCollisionMesh: \n");
        sb.Append("  m_MeshMetrics[0]: 1\n  m_MeshMetrics[1]: 1\n");
        sb.Append("  m_StreamData:\n    serializedVersion: 2\n    offset: 0\n    size: 0\n    path: \n");

        // m_Skin: vertex groups. The plugin builds vgroups from this; Unity reads channels 12/13.
        if (skin == null || skin.Count == 0)
        {
            sb.Append("  m_Skin: []\n");
        }
        else
        {
            sb.Append("  m_Skin:\n");
            foreach (var bw in skin)
            {
                sb.Append("  - weight:\n      serializedVersion: 2\n");
                sb.Append($"      x: {F(bw.weight[0])}\n      y: {F(bw.weight[1])}\n      z: {F(bw.weight[2])}\n      w: {F(bw.weight[3])}\n");
                sb.Append("    boneIndex:\n");
                sb.Append($"      x: {bw.boneIndex[0]}\n      y: {bw.boneIndex[1]}\n      z: {bw.boneIndex[2]}\n      w: {bw.boneIndex[3]}\n");
            }
        }

        return (sb.ToString(), bindPose?.Length ?? 0, vcount);
    }

    public static string MeshMeta(string name) => MetaText(GuidFor("mesh", name), "ModelImporter");

    public static string MaterialMeta(string name) => MetaText(GuidFor("material", name), "NativeFormatImporter");

    public static string AvatarMeta(string name) => MetaText(GuidFor("avatar", name), "NativeFormatImporter");

    public static string PrefabMeta(string name) => MetaText(GuidFor("prefab", name), "PrefabImporter");

    public static string TextureMeta(string name)
    {
        var guid = GuidFor("texture", name);
        var sb = new StringBuilder();
        sb.Append("fileFormatVersion: 2\n");
        sb.Append("guid: ").Append(guid).Append('\n');
        sb.Append("TextureImporter:\n");
        sb.Append("  internalIDToNameTable: []\n");
        sb.Append("  externalObjects: {}\n");
        sb.Append("  serializedVersion: 12\n");
        sb.Append("  mipmaps:\n    mipMapMode: 0\n    enableMipMap: 1\n    sRGBTexture: 1\n    linearTexture: 0\n");
        sb.Append("    fadeOut: 0\n    borderMipMap: 0\n    mipMapsPreserveCoverage: 0\n    alphaTestReferenceValue: 0.5\n");
        sb.Append("  isReadable: 0\n  streamingMipmaps: 0\n  grayScaleToAlpha: 0\n  generateCubemap: 6\n");
        sb.Append("  cubemapConvolution: 0\n  seamlessCubemap: 0\n  textureFormat: 1\n  maxTextureSize: 2048\n");
        sb.Append("  textureSettings:\n    serializedVersion: 2\n    filterMode: 1\n    aniso: 1\n    mipBias: 0\n");
        sb.Append("    wrapU: 1\n    wrapV: 1\n    wrapW: 1\n");
        sb.Append("  nPOTScale: 0\n  lightmap: 0\n  compressionQuality: 50\n  spriteMode: 0\n  spriteExtrude: 1\n");
        sb.Append("  spriteMeshType: 1\n  alignment: 0\n  spritePivot: {x: 0.5, y: 0.5}\n  spritePixelsToUnits: 100\n");
        sb.Append("  spriteBorder: {x: 0, y: 0, z: 0, w: 0}\n  spriteGenerateFallbackPhysicsShape: 1\n");
        sb.Append("  alphaUsage: 1\n  alphaIsTransparency: 0\n  spriteTessellationDetail: -1\n");
        sb.Append("  textureType: 0\n  textureShape: 1\n  singleChannelComponent: 0\n  flipbookRows: 1\n  flipbookColumns: 1\n");
        sb.Append("  maxTextureSizeSet: 0\n  compressionQualitySet: 0\n  textureFormatSet: 0\n  ignorePngGamma: 0\n");
        sb.Append("  applyGammaDecoding: 0\n");
        sb.Append("  platformSettings:\n  - serializedVersion: 3\n    buildTarget: DefaultTexturePlatform\n");
        sb.Append("    maxTextureSize: 2048\n    resizeAlgorithm: 0\n    textureFormat: -1\n    textureCompression: 1\n");
        sb.Append("    compressionQuality: 50\n    crunchedCompression: 0\n    allowsAlphaSplitting: 0\n    overridden: 0\n");
        sb.Append("    androidETC2FallbackOverride: 0\n    forceMaximumCompressionQuality_BC6H_BC7: 0\n");
        sb.Append("  spriteSheet:\n    serializedVersion: 2\n    sprites: []\n    outline: []\n    physicsShape: []\n");
        sb.Append("    bones: []\n    spriteID: \n    internalID: 0\n    vertices: []\n    indices: \n    edges: []\n    weights: []\n");
        sb.Append("    secondaryTextures: []\n");
        sb.Append("  spritePackingTag: \n  pSDRemoveMatte: 0\n  pSDShowRemoveMatteOption: 0\n");
        sb.Append("  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
        return sb.ToString();
    }

    private static string MetaText(string guid, string importer)
    {
        var sb = new StringBuilder();
        sb.Append("fileFormatVersion: 2\n");
        sb.Append("guid: ").Append(guid).Append('\n');
        sb.Append(importer).Append(":\n");
        sb.Append("  externalObjects: {}\n");
        sb.Append("  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
        return sb.ToString();
    }
}


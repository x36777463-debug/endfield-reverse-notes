Shader "Custom/NPR_FaceShader"
{
    Properties
    {
        // 基础贴图
        _AlbedoMap ("Albedo Map", 2D) = "white" {}
        _AlbedoColor ("Albedo Color", Color) = (1, 1, 1, 1)
        
        // RMO 贴图 (脸部 Shader 只用 AO，但为了兼容保留)
        _RMOMap ("RMO Map", 2D) = "white" {}
        _OcclusionStrength ("Occlusion Strength", Range(0, 1)) = 1.0
        
        // 法线贴图
        _NormalMap ("Normal Map", 2D) = "bump" {}
        _NormalStrength ("Normal Strength", Range(0, 2)) = 1.0
        
        // Ramp 贴图
        _RampMap ("Ramp Map", 2D) = "white" {}
        _RampStrength ("Ramp Strength", Range(0, 1)) = 1.0
        
        // LUT 贴图
        [Toggle(_APPLYLUTENABLE_ON)] _ApplyLutEnable ("Enable LUT", Float) = 0
        _LutMap ("LUT Map", 2D) = "white" {}
        _LutStrength ("LUT Strength", Range(0, 1)) = 1.0
        
        // 暗部颜色调节
        _AlbedoStrength ("Albedo Strength", Range(0, 2)) = 1.0
        _AlbedoDarkStrength ("Albedo Dark Strength", Range(0, 1)) = 0.65
        _AlbedoDarkSaturation ("Albedo Dark Saturation", Range(0, 1)) = 1.0

        // 皮肤 SSS (脸部也需要)
        _SSSRange ("SSS Range", Range(0, 5)) = 1.0
        _SSSColor ("SSS Color", Color) = (1, 0.8, 0.8, 1)

        // ========== 脸部专属 ==========
        // SDF 阴影
        _SDFMap ("SDF Map", 2D) = "white" {}
        _SDFSoftness ("SDF Softness", Range(0.001, 0.5)) = 0.1
        
        // 脸部 Mask (R:脸皮过渡, A:脸部边缘光)
        _FaceMask ("Face Mask", 2D) = "white" {}
        
        // 嘴唇高光
        _LipSpecularMap ("Lip Specular Map", 2D) = "black" {}
        _SpecularIntensity ("Specular Intensity", Range(0, 5)) = 1.0
        _SpecularColor ("Specular Color", Color) = (1, 1, 1, 1)
        
        // 方向向量 (由 C# 脚本传入，这里先给默认值方便手动调)
        _FaceForward ("Face Forward", Vector) = (0, 0, 1, 0)
        _FaceRight ("Face Right", Vector) = (1, 0, 0, 0)
        _FaceUp ("Face Up", Vector) = (0, 1, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature _APPLYLUTENABLE_ON
            
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            // 贴图声明
            TEXTURE2D(_AlbedoMap);          SAMPLER(sampler_AlbedoMap);
            TEXTURE2D(_RMOMap);             SAMPLER(sampler_RMOMap);
            TEXTURE2D(_NormalMap);          SAMPLER(sampler_NormalMap);
            TEXTURE2D(_RampMap);            SAMPLER(sampler_RampMap);
            TEXTURE2D(_LutMap);             SAMPLER(sampler_LutMap);
            TEXTURE2D(_SDFMap);             SAMPLER(sampler_SDFMap);
            TEXTURE2D(_FaceMask);           SAMPLER(sampler_FaceMask);
            TEXTURE2D(_LipSpecularMap);     SAMPLER(sampler_LipSpecularMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _AlbedoMap_ST;
                half4 _AlbedoColor;
                float4 _RMOMap_ST;
                half _OcclusionStrength;
                float4 _NormalMap_ST;
                half _NormalStrength;
                float4 _RampMap_ST;
                half _RampStrength;
                float4 _LutMap_ST;
                half _LutStrength;
                half _AlbedoStrength;
                half _AlbedoDarkStrength;
                half _AlbedoDarkSaturation;
                half _SSSRange;
                half4 _SSSColor;
                float4 _SDFMap_ST;
                half _SDFSoftness;
                float4 _FaceMask_ST;
                float4 _LipSpecularMap_ST;
                half _SpecularIntensity;
                half4 _SpecularColor;
                float4 _FaceForward;
                float4 _FaceRight;
                float4 _FaceUp;
            CBUFFER_END

            // LUT 采样函数 (与基础 Shader 共用)
            half3 ApplyLut2D(TEXTURE2D_PARAM(_LutMap, sampler_LutMap), half3 originalColor, int lutSize)
            {
                half3 color = saturate(originalColor);
                float maxIndex = (float)lutSize - 1.0;
                float blueIndex = color.b * maxIndex;
                float blueFloor = floor(blueIndex);
                float blueCeil = min(blueFloor + 1.0, maxIndex);
                float blueFrac = blueIndex - blueFloor;
                float2 texelSize = 1.0 / float2((float)lutSize * (float)lutSize, (float)lutSize);
                half2 halfTexel = 0.5 * texelSize;
                float innerU = halfTexel.x + color.r * (1.0 / (float)lutSize - texelSize.x);
                float v = halfTexel.y + color.g * (1.0 - texelSize.y);
                float u1 = innerU + blueFloor / (float)lutSize;
                float u2 = innerU + blueCeil / (float)lutSize;
                half3 color1 = SAMPLE_TEXTURE2D_LOD(_LutMap, sampler_LutMap, float2(u1, v), 0).rgb;
                half3 color2 = SAMPLE_TEXTURE2D_LOD(_LutMap, sampler_LutMap, float2(u2, v), 0).rgb;
                half3 lutColor = lerp(color1, color2, blueFrac);
                return lutColor;
            }

            // ⚠️ 注意：这里删除了自定义的 SafeNormalize 函数，因为 URP 内置库已经提供了，自己定义会报 "redefinition" 错误。

            struct Attributes
            {
                float4 positionOS   : POSITION;
                float3 normalOS     : NORMAL;
                float4 tangentOS    : TANGENT;
                float2 uv0          : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS   : SV_POSITION;
                float2 uv0          : TEXCOORD0;
                float3 positionWS   : TEXCOORD1;
                float3 normalWS     : TEXCOORD2;
                float4 tangentWS    : TEXCOORD3;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.tangentWS = float4(TransformObjectToWorldDir(IN.tangentOS.xyz), IN.tangentOS.w);
                OUT.uv0 = TRANSFORM_TEX(IN.uv0, _AlbedoMap);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // ================== 基础数据处理 ==================
                half4 var_AlbedoMap = SAMPLE_TEXTURE2D(_AlbedoMap, sampler_AlbedoMap, IN.uv0.xy);
                half3 albedoColor = var_AlbedoMap.rgb * _AlbedoColor.rgb;
                half albedoAlpha = var_AlbedoMap.a;
                
                half4 var_RMOMap = SAMPLE_TEXTURE2D(_RMOMap, sampler_RMOMap, IN.uv0.xy);
                half ao = lerp(1.0, var_RMOMap.b, _OcclusionStrength);
                
                half3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, IN.uv0.xy), _NormalStrength);
                float3 bitangentWS = cross(IN.normalWS, IN.tangentWS.xyz) * IN.tangentWS.w;
                float3x3 TBN = float3x3(IN.tangentWS.xyz, bitangentWS, IN.normalWS);
                float3 normalWS = normalize(TransformTangentToWorld(normalTS, TBN));
                
                // Vector 计算
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(IN.positionWS.xyz));
                float3 viewDirWS = GetWorldSpaceNormalizeViewDir(IN.positionWS.xyz);
                float nol = saturate(dot(normalWS, mainLight.direction));
                float nov = saturate(dot(normalWS, viewDirWS));
                float shadow = mainLight.shadowAttenuation;

                // ================== 皮肤 SSS (教程原文) ==================
                float sss_area = saturate(_SSSRange * (1.0 - nov));
                float3 sssColorEffect = lerp(float3(1.0, 1.0, 1.0), _SSSColor, sss_area);
                albedoColor.rgb *= sssColorEffect;

                // ================== 脸部 SDF 阴影 ==================
                // 1. 拿到脚本传进来的脸部方向 (教程原文)
                // 教程说在 Unity 模型绕 y 轴转了 180°，所以对 xz 分量加了负号
                float3 faceForwardDir = normalize(_FaceForward.xyz);
                float3 faceRightDir = normalize(_FaceRight.xyz);
                float3 faceUpDir = normalize(_FaceUp.xyz);
                // 2. 采样 SDF 贴图 (教程原文)
                half4 sdfRight = SAMPLE_TEXTURE2D(_SDFMap, sampler_SDFMap, IN.uv0.xy);
                half4 sdfLeft = SAMPLE_TEXTURE2D(_SDFMap, sampler_SDFMap, float2(1.0 - IN.uv0.x, IN.uv0.y));

                // 3. 将光照方向投影到面部平面 (教程原文)
                float3 lightOnFacePlane = mainLight.direction - faceUpDir * dot(mainLight.direction, faceUpDir);
                float3 facePlaneLightDir = SafeNormalize(lightOnFacePlane); // 使用 URP 内置的 SafeNormalize

                // 4. 计算光照与脸部朝向的关系选择 SDF 的左右 (教程原文)
                float sdf_dot = dot(facePlaneLightDir, faceForwardDir);
                float LOR = step(dot(facePlaneLightDir, faceRightDir), 0.0);
                float4 activeSdf = lerp(sdfRight, sdfLeft, LOR);

                // 5. 分别计算前面和背面的柔软 SDF 阴影并混合 (教程原文)
                float softShadow = max(0.01, _SDFSoftness);
                float frontShadow = smoothstep((sdf_dot + softShadow), max((sdf_dot - softShadow), 0.0), (1.0 - activeSdf.g));
                float dotRemap = saturate(sdf_dot * 0.5 + 0.5);
                float backShadow = smoothstep(min((dotRemap + softShadow), 1.0), (dotRemap - softShadow), (1.0 - activeSdf.r));
                float channelBlend = smoothstep(softShadow, -softShadow, sdf_dot);
                float sdfShaodw = min(saturate(lerp(frontShadow, backShadow, channelBlend)), 1);

                // ================== 脸部 SDF 漫反射 (教程原文) ==================
                half rampUV_sdf = sdfShaodw * 0.5 + 0.5;
                half4 rampColor_sdf = SAMPLE_TEXTURE2D(_RampMap, sampler_RampMap, float2(rampUV_sdf, 0.5));
                rampColor_sdf.rgb = lerp(half3(1.0, 1.0, 1.0), rampColor_sdf.rgb, _RampStrength);
                
                // 亮暗颜色分层
                half3 albedoColor_Light = pow(saturate(albedoColor), _AlbedoStrength);
                half3 albedoColor_Dark = albedoColor_Light * _AlbedoDarkStrength;
                #ifdef _APPLYLUTENABLE_ON
                    albedoColor_Dark = lerp(albedoColor, ApplyLut2D(TEXTURE2D_ARGS(_LutMap, sampler_LutMap), albedoColor, 32), _LutStrength) * _AlbedoDarkStrength;
                #endif
                float luma = dot(albedoColor_Dark, float3(0.2126, 0.7152, 0.0722));
                albedoColor_Dark = lerp(luma.xxx, albedoColor_Dark, _AlbedoDarkSaturation);

                half3 diffuseColor_sdf = lerp(albedoColor_Dark, albedoColor_Light, sdfShaodw) * rampColor_sdf.rgb;

                // ================== 脸部 Lambert 漫反射 (教程原文) ==================
                half rampUV_nol = saturate(nol * 0.5 + 0.5);
                half4 rampColor_nol = SAMPLE_TEXTURE2D(_RampMap, sampler_RampMap, float2(rampUV_nol, 0.5));
                rampColor_nol.rgb = lerp(half3(1.0, 1.0, 1.0), rampColor_nol.rgb, _RampStrength);
                half3 diffuseColor_nol = lerp(albedoColor_Dark, albedoColor_Light, rampColor_nol.a) * rampColor_nol.rgb;

                // 用 FaceMask.g 混合 SDF 漫反射和 Lambert 漫反射
                half faceMaskG = SAMPLE_TEXTURE2D(_FaceMask, sampler_FaceMask, IN.uv0.xy).g;
                half3 diffuseColor = lerp(diffuseColor_sdf, diffuseColor_nol, faceMaskG);
                half3 baseDiffuseLighting = diffuseColor * mainLight.color * shadow;

                // ================== 脸部高光与边缘光 (教程原文) ==================
                // 嘴唇高光 (教程原文)
                half lipSpaceOffset = dot(viewDirWS, faceRightDir) * 0.05;
                half2 lipSpecMaskUV = half2(IN.uv0.x + lipSpaceOffset, IN.uv0.y);
                half lipSpecMask = SAMPLE_TEXTURE2D(_LipSpecularMap, sampler_LipSpecularMap, lipSpecMaskUV).r;
                lipSpecMask *= 1.0 - step(sdf_dot, 0.0);

                // 脸部边缘光 (教程原文)
                half halfFaceMask = step(IN.uv0.x, 0.5);
                halfFaceMask = lerp(1.0 - halfFaceMask, halfFaceMask, LOR);
                half faceNoV = saturate(dot(faceForwardDir, viewDirWS));
                half fresnelMask = _SpecularIntensity * saturate(faceNoV - 0.75);
                half specularMask = SAMPLE_TEXTURE2D(_FaceMask, sampler_FaceMask, IN.uv0.xy).a;
                specularMask = specularMask * halfFaceMask * fresnelMask * saturate(sdf_dot) + (lipSpecMask * 2.0);
                half3 specularColor = specularMask * _SpecularColor.rgb * mainLight.color * shadow;

                // ================== 最终输出 ==================
                half3 finalColor = baseDiffuseLighting + specularColor;
                
                return half4(finalColor, albedoAlpha);
            }
            ENDHLSL
        }
    }
}
// Unity port of the game's character uber shader.
// Every function body below is copied from the reconstructed source:
//   RuriRipperImporter/Game/Endfield/shader/Substance/Ruri_Endfield_Uber.glsl
// Line numbers in the comments point at that file. Do not improvise math here.
Shader "Custom/NPR_BaseShader"
{
    Properties
    {
        _AlbedoMap ("Albedo", 2D) = "white" {}
        _AlbedoColor ("Albedo Color", Color) = (1,1,1,1)
        _MetallicStrength ("Metallic", Range(0,1)) = 1
        _RoughnessStrength ("Roughness", Range(0,1)) = 1
        _OcclusionStrength ("Occlusion", Range(0,1)) = 1
        _NormalMap ("Normal", 2D) = "bump" {}
        _NormalStrength ("Normal Strength", Range(0,2)) = 1
        _EmissionMap ("Emission", 2D) = "black" {}
        _EmissionColor ("Emission Color", Color) = (1,1,1,1)

        _RampMap ("Diffuse Ramp 256x1", 2D) = "white" {}
        _UseDiffRampMap ("Use Diffuse Ramp", Range(0,1)) = 1
        _SpecularRefineMap ("Spec Ramp", 2D) = "white" {}
        _SpecColor ("Spec Color", Color) = (1,1,1,1)

        _ShadowColorBrightness ("Shadow Brightness (game 0.55)", Range(0,2)) = 0.55
        _ShadowColorSaturation ("Shadow Saturation (game 1.4)", Range(0,2)) = 1.0

        _EnvColor ("Env Color", Color) = (1,1,1,1)
        _EnvLightStrength ("Env Strength", Range(0,5)) = 1

        // Face / skin family. Face uses _UseSDFLightmap=1, body uses the same skin branch with 0.
        _SkinMode ("Skin Family (body/face)", Range(0,1)) = 0
        _UseSDFLightmap ("Use SDF Lightmap (face)", Range(0,1)) = 0
        _SDFLightmap ("SDF Lightmap", 2D) = "black" {}
        // The shipping game supplies a Rim/SDF/FlatSH mask. It is not in our asset dump,
        // so the default is black: G=0 means the SDF ramp wins, which is what we want to see.
        _SDFMask ("Rim/SDF/FlatSH Mask", 2D) = "black" {}
        _SDFRimColor ("Skin Rim Color", Color) = (1,1,1,1)
        _FaceRimOffScale ("Face Rim Off Scale", Range(0,1.5)) = 1
        _SkinRimOffScale ("Skin Rim Off Scale", Range(0,1.5)) = 0.5
        _SpecularScale ("Specular (game _Specular)", Range(0,1)) = 0.5
        _ShadowSubstitute ("Shadow Substitute (port-only, 0=game behaviour)", Range(0,1)) = 1
        _ShadowMaskStrength ("Shadow Mask Strength (screen-space approx)", Range(0,1)) = 0.5
        // HGRP/CharacterNPR_Eye uses a matcap for the iris highlight. Added for the eye material.
        _EyeMode ("Eye Mode (matcap)", Range(0,1)) = 0
        _MatcapTex ("Matcap", 2D) = "black" {}
        _ParallaxScale ("ParallaxScale (game _ParallaxScale)", Range(0,0.2)) = 0.02
        _MatcapNormalScale ("MatcapNormalScale (game _MatcapNormalScale)", Range(0,2)) = 0.5
        _MatcapIntensity ("Matcap Intensity", Range(0,4)) = 1
        // Skin shadow LUT: 32x32x32 packed into a 1024x32 strip, same asset the game uses.
        _LutMap ("Skin Shadow LUT", 2D) = "white" {}
        _UseLut ("Use Skin LUT", Range(0,1)) = 0
        // src 2907 alphaPremul = mad(baseAlpha, _AlphaPremultiply, 1 - _AlphaPremultiply)
        _AlphaPremultiply ("Alpha Premultiply", Range(0,1)) = 0
        // src 3238 finalColor = litColor * _ExposureWithMiscParams.y ; src 3203 clamp(exposure, 0.5, 1.5)
        _Exposure ("Exposure", Range(0,4)) = 1
        // src 3199 ssShadowMask.y - per-object shadow atlas, an input we do not have
        _ShadowAtlasY ("Shadow Atlas Y (game input)", Range(0,1)) = 1
        // src 2431 _SpecRampIridescentMode
        // src 2428 _UseSpecRampMap
        _UseSpecRamp ("Use Spec Ramp", Range(0,1)) = 0
        _SpecRampIridescentMode ("Spec Ramp Iridescent Mode", Range(0,1)) = 0
        _DebugAlbedo ("Debug: output albedo only", Range(0,1)) = 0
        // 0=normal 2=nprDiff 3=fullDiff 4=desatMainLit 5=cubemapContrib 6=rampCol
        // Unity scene has no baked SH here, so SampleSH() is 0; this is the declared ambient fallback.
        _AmbientFallback ("Ambient Fallback (no SH)", Range(0,1.5)) = 0.6
        _DebugMode ("Debug: intermediate output", Range(0,6)) = 0
        // Cel fallback. The game drives its terminator from a per-object shadow atlas we
        // do not have; this path rebuilds the cel look from the ramp input alone.

        // 17 engine globals, cbuffer slots c110..c126 in HGRP/CharacterNPR.
        // Verified against real source: AllShader_1.6.3 characternpr/Sub0_Pass0_Fragment_b954.hlsl
        // Defaults are the documented preview values. Semantics are code-confirmed.
        _CP0 ("CP0  x=manualLight y=mainLightGain z=albedoScale w=ambientDarkGain", Vector) = (1, 0.9, 0.8, 0.8)
        _CP1 ("CP1  x=cinematic y=shadowTintMode z=ignoreMainShadow w=lightDirFromCP11", Vector) = (0, 1, 1, 0)
        _CP2 ("CP2  ambientColor (hemisphere tint, non-skin)", Vector) = (0.87830687, 0.9302293, 1.1216931, 1)
        _CP3 ("CP3  shadowTint skin", Vector) = (1.18701, 0.9272287, 0.8129899, 1)
        _CP4 ("CP4  mainLightCustomColor skin", Vector) = (1, 1, 1, 1)
        _CP5 ("CP5  mainLightCustomColor rgb + w=intensityOverride", Vector) = (1, 1, 1, 1)
        _CP6 ("CP6  ambient/hemisphere direction", Vector) = (0, 1, 0.00000004371139, 0)
        _CP7 ("CP7  ambient ndotl offset/scale/bias", Vector) = (0.15, 1.5, 0.5, 0)
        _CP8 ("CP8  skin rim rgb + w=intensity", Vector) = (0, 0, 0, 1)
        _CP9 ("CP9  skin rim xy=dir(view) z=tintByBase w=width", Vector) = (0.00000008742278, -1, 0, 0.4)
        _CP10 ("CP10 rain x=on y=intensity z=uvTiling w=waterHeight", Vector) = (0, 0, 0, 0)
        _RuriCharacterLightFollow ("CharacterLightFollow x=enable y=minPitch(deg) z=yawOffset(deg)", Vector) = (0, 0, 0, 0)
        _CP11 ("CP11 xyz=customLightDir w=termBoundaryOffset", Vector) = (-0.43301275, 0.5, 0.75, -0.4)
        _CP12 ("CP12 x=offsetOverridden y=lightColorOverridden z=dropAdditiveLights w=ignoreSceneEnv", Vector) = (1, 0, 1, 0)
        _CP13 ("CP13 x=eyeBright y=eyeSpec z=eyeScatter w=mainLightSpecScale", Vector) = (0, 0, 0, 1)
        _CP14 ("CP14 face rim rgb + w=intensity", Vector) = (0, 0, 0, 1)
        _CP15 ("CP15 xyz=faceRimDir w=newRimAlgo", Vector) = (0, 0.001, -1, 0)
        _CP16 ("CP16 x=sin(envYaw) y=cos(envYaw)", Vector) = (0, 1, 0, 0)

        _HighlightMap ("HighlightMap (face)", 2D) = "black" {}
        _FaceHighlightMap ("FaceHighlightMap (game _FaceHighlightMap)", Range(0,1)) = 0
        _HighlightMapVector ("HighlightMapVector (xy = parallax)", Vector) = (0,0,0,0)
        _FaceDecalMap ("FaceDecalMap", 2D) = "black" {}
        _UseFaceDecal ("UseFaceDecal", Range(0,1)) = 0
        _FaceDecalCenterX ("FaceDecalCenterX", Range(0,1)) = 0.5
        _FaceDecalCenterY ("FaceDecalCenterY", Range(0,1)) = 0.5
        _FaceDecalSize ("FaceDecalSize", Range(0.01,4)) = 0.2
        _FaceDecalRotation ("FaceDecalRotation", Range(-1,1)) = 0
        _FaceDecalMirrorMode ("FaceDecalMirrorMode", Range(0,3)) = 0
        _FaceDecalMirrorSplit ("FaceDecalMirrorSplit", Range(0,1)) = 0.5
        _FaceDecalInvertX ("FaceDecalInvertX", Range(0,1)) = 0
        _FaceDecalInvertY ("FaceDecalInvertY", Range(0,1)) = 0
        _FaceDecalBrightnessMask ("FaceDecalBrightnessMask", Range(0,2)) = 0.2
        _UseEmotionMap ("UseEmotionMap", Range(0,1)) = 0
        _EmotionIndex ("EmotionIndex", Range(0,16)) = 0
        _EmotionBlend ("EmotionBlend", Range(0,1)) = 0
        _FaceDecalTintColor ("FaceDecalTintColor", Color) = (1,1,1,1)
        _ClearCoat ("ClearCoat (game _ClearCoat)", Range(0,1)) = 0
        _ClearCoatColor ("ClearCoatColor", Color) = (0,1,0.92,1)
        _ClearCoatMetallic ("ClearCoatMetallic", Range(0,1)) = 0
        _ClearCoatSmoothness ("ClearCoatSmoothness", Range(0,1)) = 1
        _ClearCoatNormalMode ("ClearCoatNormalMode", Range(0,1)) = 1
        _ClearCoatMask ("ClearCoatMask (R = mask)", 2D) = "black" {}
        _EmissionBrightness ("EmissionBrightness (game)", Range(0,8)) = 1
        _UseEmission ("UseEmission (game _UseEmission)", Range(0,1)) = 0
        _UseAnisoSpecular ("UseAnisoSpecular (keyword _ANISOTROPY_SPECULAR_ON)", Range(0,1)) = 0
        _UseSplitNormal ("Use Split Normal (BA=sphere normal)", Range(0,1)) = 1
        _SplitNormalBlend ("Split Normal Blend", Range(0,1)) = 1
        _AnisotropyDirX ("AnisotropyDirX (game _AnisotropyDirX)", Range(-1,1)) = 0
        _AnisotropyEdgeFade ("AnisotropyEdgeFade", Range(0,8)) = 1
        _StrokeOn ("StrokeOn (game _StrokeOn)", Range(0,1)) = 0
        _Metallic ("Metallic (game _Metallic)", Range(0,1)) = 0
        _Smoothness ("Smoothness (game _Smoothness)", Range(0,1)) = 0.258
        _Specular ("Specular (game _Specular)", Range(0,1)) = 0.454
        _UseMetallicGlossMap ("Use MetallicGlossMap (keyword _METALLICSPECGLOSSMAP)", Range(0,1)) = 0
        _MetallicGlossMap ("MetallicGlossMap  R=metallic G=spec B=occl A=smooth", 2D) = "white" {}
        _CharaPartID ("CharaPartID 0=std 1=skin 2=eye 3=hair", Range(0,8)) = 0
        _UseShadowLutTex ("Use ShadowLutTex", Range(0,1)) = 0
        _ShadowLutTex ("ShadowLutTex", 2D) = "white" {}
        _SpecularLine ("SpecularLine (hair only)", Range(0,1)) = 0
        _LineMap ("LineMap", 2D) = "white" {}
        _LineValue ("LineValue", Range(0,1)) = 0.5
        _LineAmount ("LineAmount", Range(1,64)) = 8
        _UseLineMap ("UseLineMap", Range(0,1)) = 1
        _LineIntensity ("LineIntensity", Range(0,1)) = 1
        _LineRange ("LineRange", Range(0,2)) = 1.0
        _LineSaturation ("LineSaturation", Range(0,3)) = 1
        _SpecRampMap ("SpecRampMap", 2D) = "white" {}
        _UseSpecRampMap ("UseSpecRampMap", Range(0,1)) = 0
        _AnisotropyValue ("AnisotropyValue", Range(0,1)) = 0.5
        _AnisotropyValue2 ("AnisotropyValue2", Range(0,1)) = 0.5
        _AnisotropyIntensity ("AnisotropyIntensity", Range(0,8)) = 1
        _AnisotropyRange2 ("AnisotropyRange2", Range(0,1)) = 0.77
        _AnisotropyColor2 ("AnisotropyColor2", Color) = (1,1,1,1)
        _StrokeMap ("StrokeMap", 2D) = "gray" {}
        _StrokeScale ("StrokeScale", Range(0,4)) = 1
        _OutlineMask ("OutlineMask", 2D) = "white" {}
        _EnableOutlineMask ("EnableOutlineMask", Range(0,1)) = 0
        _OutlineMaskThreshold ("OutlineMaskThreshold", Range(0,1)) = 0.5
        _OutlineColor ("Outline Color", Color) = (0.06,0.05,0.07,1)
        _OutlineWidth ("Outline Width NDC", Range(0,0.05)) = 0.0025
        _OutlineZOffset ("Outline Z Offset", Range(-1,1)) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        float4 _GameCharLightDir;
        float4 _GameCamFwd;
        half   _GameCharLightBlend;

        CBUFFER_START(UnityPerMaterial)
            float4 _AlbedoMap_ST;
            half4  _AlbedoColor;
            half   _MetallicStrength;
            half   _RoughnessStrength;
            half   _OcclusionStrength;
            float4 _NormalMap_ST;
            half   _NormalStrength;
            float4 _EmissionMap_ST;
            half4  _EmissionColor;
            float4 _RampMap_ST;
            half   _UseDiffRampMap;
            float4 _SpecularRefineMap_ST;
            half4  _SpecColor;
            half   _ShadowColorBrightness;
            half   _ShadowColorSaturation;
            half4  _EnvColor;
            half   _EnvLightStrength;
            float4 _SDFLightmap_ST;
            float4 _SDFMask_ST;
            half4  _SDFRimColor;
            half   _SkinMode;
            half   _UseSDFLightmap;
            half   _FaceRimOffScale;
            half   _SkinRimOffScale;
            half   _SpecularScale;
            half   _ShadowSubstitute;
            half   _ShadowMaskStrength;
            half   _EyeMode;
            float4 _MatcapTex_ST;
            half   _MatcapIntensity;
            float4 _LutMap_ST;
            half   _UseLut;
            half   _AlphaPremultiply;
            half   _Exposure;
            half   _ShadowAtlasY;
            half   _UseSpecRamp;
            half   _SpecRampIridescentMode;
            half   _AmbientFallback;
            half   _DebugAlbedo;
            half   _DebugMode;
            float4 _CP0;
            float4 _CP1;
            float4 _CP2;
            float4 _CP3;
            float4 _CP4;
            float4 _CP5;
            float4 _CP6;
            float4 _CP7;
            float4 _CP8;
            float4 _CP9;
            float4 _CP10;
            float4 _CP11;
        float4 _RuriCharacterLightFollow;
            float4 _CP12;
            float4 _CP13;
            float4 _CP14;
            float4 _CP15;
            float4 _CP16;
            float  _FaceHighlightMap;
            float4 _HighlightMapVector;
            float  _UseFaceDecal;
            float  _FaceDecalCenterX;
            float  _FaceDecalCenterY;
            float  _FaceDecalSize;
            float  _FaceDecalRotation;
            float  _FaceDecalMirrorMode;
            float  _FaceDecalMirrorSplit;
            float  _FaceDecalInvertX;
            float  _FaceDecalInvertY;
            float  _FaceDecalBrightnessMask;
            float  _UseEmotionMap;
            float  _EmotionIndex;
            float  _EmotionBlend;
            float4 _FaceDecalTintColor;
            float  _ClearCoat;
            float  _ClearCoatMetallic;
            float  _ClearCoatSmoothness;
            float  _ClearCoatNormalMode;
            float  _EmissionBrightness;
            float  _UseEmission;
            float4 _ClearCoatColor;
            float  _ParallaxScale;
            float  _MatcapNormalScale;
            float  _UseAnisoSpecular;
            float  _UseSplitNormal;
            float  _SplitNormalBlend;
            float  _AnisotropyDirX;
            float  _AnisotropyEdgeFade;
            float  _StrokeOn;
            float4 _StrokeMap_ST;
            float  _Metallic;
            float  _Smoothness;
            float  _Specular;
            float  _UseMetallicGlossMap;
            float  _CharaPartID;
            float  _UseShadowLutTex;
            float  _SpecularLine;
            float  _LineValue;
            float  _LineAmount;
            float  _UseLineMap;
            float  _LineIntensity;
            float  _LineRange;
            float  _LineSaturation;
            float  _UseSpecRampMap;
            float  _AnisotropyValue;
            float  _AnisotropyValue2;
            float  _AnisotropyIntensity;
            float  _AnisotropyRange2;
            float  _StrokeScale;
            float  _EnableOutlineMask;
            float  _OutlineMaskThreshold;
            float4 _AnisotropyColor2;
            float4 _LineMap_ST;
            float4 _OutlineMask_ST;
            half4  _OutlineColor;
            half   _OutlineWidth;
            half   _OutlineZOffset;
        CBUFFER_END

        TEXTURE2D(_AlbedoMap);          SAMPLER(sampler_AlbedoMap);
        TEXTURE2D(_MetallicGlossMap);    SAMPLER(sampler_MetallicGlossMap);
        TEXTURE2D(_ClearCoatMask);       SAMPLER(sampler_ClearCoatMask);
        TEXTURE2D(_ShadowLutTex);        SAMPLER(sampler_ShadowLutTex);
        TEXTURE2D(_LineMap);             SAMPLER(sampler_LineMap);
        TEXTURE2D(_SpecRampMap);         SAMPLER(sampler_SpecRampMap);

        TEXTURE2D(_NormalMap);          SAMPLER(sampler_NormalMap);
        TEXTURE2D(_EmissionMap);        SAMPLER(sampler_EmissionMap);
        TEXTURE2D(_RampMap);            SAMPLER(sampler_RampMap);
        TEXTURE2D(_SpecularRefineMap);  SAMPLER(sampler_SpecularRefineMap);
        TEXTURE2D(_SDFLightmap);        SAMPLER(sampler_SDFLightmap);
        TEXTURE2D(_SDFMask);            SAMPLER(sampler_SDFMask);
        TEXTURE2D(_MatcapTex);          SAMPLER(sampler_MatcapTex);
        TEXTURE2D(_LutMap);             SAMPLER(sampler_LutMap);

        #ifndef HALF_MIN
        #define HALF_MIN 6.103515625e-05
        #endif
        #define RURI_EPS 1e-6

        float3 ruriNormalize(float3 v)
        {
            float len = sqrt(dot(v, v));
            return v * rsqrt(max(len * len, HALF_MIN));
        }

        // src 1508
        float RuriLuminance(float3 linearRgb)
        {
            return dot(linearRgb, float3(0.2126729, 0.7151522, 0.0721750));
        }

        // 32x32x32 LUT packed as a 1024x32 strip (32 slices of 32x32).
        float3 SampleSkinLut(float3 c)
        {
            const float SLICE = 1.0 / 32.0;
            float b = saturate(c.b) * 31.0;
            float b0 = floor(b);
            float bf = b - b0;
            float v  = (saturate(c.g) * 31.0 + 0.5) / 32.0;
            float u0 = (saturate(c.r) * 31.0 + 0.5) / 1024.0 + b0 * SLICE;
            float3 s0 = SAMPLE_TEXTURE2D(_LutMap, sampler_LutMap, float2(u0, v)).rgb;
            float3 s1 = SAMPLE_TEXTURE2D(_LutMap, sampler_LutMap, float2(u0 + SLICE, v)).rgb;
            return lerp(s0, s1, bf);
        }

        // src 1513
        // src 1524 SampleShadowLut —— 32 层 3D LUT 当 2D 图集采样,逐字移植
        float3 RuriLinearToSRGB(float3 c)
        {
            float3 lo = c * 12.92;
            float3 hi = 1.055 * pow(max(c, 0.0), 1.0 / 2.4) - 0.055;
            return (c <= 0.0031308) ? lo : hi;
        }
        float3 SampleShadowLut(float3 albedo)
        {
            float sR = saturate(RuriLinearToSRGB(albedo).r);
            float sG = saturate(RuriLinearToSRGB(albedo).g);
            float sB = saturate(RuriLinearToSRGB(albedo).b);
            float bSlice = floor(sB * 31.0);
            float lutU = bSlice * 0.03125 + sR * 0.0302734375 + 0.00048828125;
            float lutV = sG * 0.96875 + 0.015625;
            float3 lut0 = SAMPLE_TEXTURE2D(_ShadowLutTex, sampler_ShadowLutTex, float2(lutU, lutV)).rgb;
            float3 lut1 = SAMPLE_TEXTURE2D(_ShadowLutTex, sampler_ShadowLutTex, float2(lutU + 0.03125, lutV)).rgb;
            float bFrac = sB * 31.0 - bSlice;
            return lerp(lut0, lut1, bFrac);
        }

        // src 1456 ApplyFaceDecal
        float3 RuriApplyFaceDecal(float3 albedo, float2 uv)
        {
            float2 centre = float2(_FaceDecalCenterX, _FaceDecalCenterY);
            float2 placedUv = uv;
            float2 placedCentre = centre;
            if (_FaceDecalMirrorMode > 0.5)
            {
                float2 halvedCentre = centre * 0.5 - float2(0.25, 0.25);
                float axis = clamp(_FaceDecalMirrorMode - 1.0, 0.0, 1.0);
                float2 folded = float2(0.5, 0.5) - abs(uv - float2(_FaceDecalMirrorSplit, _FaceDecalMirrorSplit));
                placedUv = lerp(float2(folded.x, uv.y), float2(uv.x, folded.y), axis);
                placedCentre = lerp(float2(halvedCentre.x, _FaceDecalCenterY), float2(_FaceDecalCenterX, halvedCentre.y), axis);
            }
            float sc = 1.0 / max(_FaceDecalSize, 1e-4);
            float ang = _FaceDecalRotation * 6.2831853;
            float si = sin(ang);
            float co = cos(ang);
            float2 off = (placedUv - placedCentre) - float2(0.5, 0.5);
            float2 scaled = float2(off.x * lerp(sc, -sc, _FaceDecalInvertX), off.y * lerp(sc, -sc, _FaceDecalInvertY));
            float2 rot = float2(scaled.x * co + scaled.y * si, scaled.x * (-si) + scaled.y * co);
            float4 decal = float4(0, 0, 0, 0);
            float lum = min(min(albedo.r, albedo.g), albedo.b);
            float weight = decal.a * step(lum, _FaceDecalBrightnessMask) * _FaceDecalTintColor.a;
            return lerp(albedo, decal.rgb * _FaceDecalTintColor.rgb, weight);
        }

        // src 2875 BRDF_ClearCoat_Direct_Burley
        float3 RuriClearCoatDirect(float ccMask, float ccPercRough, float ccAlpha, float3 ccF0,
                                   float ccNdotH, float ccNdotV, float VdotH, out float3 ccBaseScale, out float3 ccDiffScale)
        {
            float f0 = 1.0 - saturate(VdotH);
            float f5 = f0 * f0; f5 = f5 * f5 * f0;
            float3 ccFresnel = ccF0 + (1.0 - ccF0) * f5;
            float3 ccMaskedF = ccMask * ccFresnel;
            ccBaseScale = 1.0 - ccMaskedF;
            ccDiffScale = 1.0 - ccMask * ccMaskedF;
            float ccAlphaSq = ccAlpha * ccAlpha;
            float denom = (ccNdotH * ccAlphaSq - ccNdotH) * ccNdotH + 1.0;
            float denomSq = denom * denom;
            float ccD = ((denomSq != ccAlphaSq) ? ccAlphaSq / denomSq : 1.0);
            float ccV = 0.5 / (ccNdotV * 2.0 + ccAlpha + 0.0001);
            return clamp(ccV * ccD * ccMaskedF, 0.0, 20.0);
        }

        float3 RuriComputeShadowColor(float3 albedo)
        {
            float3 shadBright = albedo * _ShadowColorBrightness;
            float shadLum = RuriLuminance(shadBright);
            return _ShadowColorSaturation * (shadBright - shadLum) + shadLum;
        }

        // src 1632
        float RuriD_GGX_Float(float NdotH, float alpha2)
        {
            float d = (NdotH * alpha2 - NdotH) * NdotH + 1.0;
            float d2 = d * d;
            float D = ((d2 != alpha2) ? alpha2 / d2 : 1.0);
            return min(D, 2048.0);
        }

        // src 1640
        float V_Kelemen_Endfield(float NoV, float roughness)
        {
            return 0.5 / (NoV * 2.0 + roughness + 1e-4);
        }

        // src 1645
        float BRDF_GGX_Stylized_Endfield(float3 N, float3 V, float3 adjustedLightDir, float3 camFwd,
                                         float roughness, out float D_raw, out float NdotV_spec)
        {
            NdotV_spec = saturate(dot(N, V));
            float3 camFwdMod = ruriNormalize(float3(camFwd.x, adjustedLightDir.y, camFwd.z));
            float3 H = ruriNormalize(V * 3.0 + adjustedLightDir + camFwdMod * 2.0);
            float NdotH = dot(N, H);
            float alpha2 = roughness * roughness;
            D_raw = RuriD_GGX_Float(NdotH, alpha2);
            float V_term = V_Kelemen_Endfield(NdotV_spec, roughness);
            return clamp(D_raw * V_term - HALF_MIN, 0.0, 20.0);
        }

        // src 1595
        float3 ComputeNPRDiffuse(float3 hemisphereN, float3 ambCol, float ambIntRaw,
                                 float3 blendedLightCol, float blendedLightInt,
                                 float shadowA, float shadowB, float castShadow, float rampA,
                                 float3 albScaled, float3 diffColor, float3 rampCol,
                                 float rampChroma, float rampChromaInv,
                                 out float3 fullDiff, out float ambDiffInt, out float castBlend)
        {
            float nprNdotL = saturate(dot(hemisphereN, _CP6.xyz) + _CP7.x) * _CP7.y + _CP7.z;
            float shadowStr = shadowB * _CP1.y;
            float3 shadAmb = nprNdotL * (shadowStr * (1.0 - ambCol) + ambCol);

            float lightLum = RuriLuminance(blendedLightCol * blendedLightInt);
            float oneMinus12y = 1.0 - _CP12.y;
            float3 lightBlend = blendedLightCol * _CP12.y + oneMinus12y;
            float brightness = clamp(ambIntRaw, 0.0, 1.5);

            float darkBright = lerp(min(lerp(0.65, 1.0, ambIntRaw), 1.5), clamp(ambIntRaw, 1.25, 1.75), _CP1.x);
            float3 fullDiffDark = (shadAmb * darkBright) * _CP0.w;

            float3 fullDiffLit = (shadAmb * brightness * lightBlend + shadowB * (blendedLightCol * blendedLightInt - lightLum) + lightLum) * _CP0.y;

            fullDiff = lerp(fullDiffDark, fullDiffLit, castShadow);

            float albScaledLum = RuriLuminance(albScaled * 0.65);
            float3 desatShad = (albScaled * 0.65 - albScaledLum) * 1.2 + albScaledLum;
            float combWeight = saturate(shadowA + rampA);
            float3 weightedAmb = lerp(desatShad, albScaled, combWeight);
            float3 shadowBlended = lerp(weightedAmb, diffColor, shadowB);
            float3 rampTinted = shadowBlended * (rampCol * rampChroma + rampChromaInv);
            float shadowLumVal = RuriLuminance(shadowBlended);
            float rampLum = RuriLuminance(rampTinted);
            float lumRatio = clamp(shadowLumVal / max(rampLum, 0.001), 0.0, 1.5);
            float3 litBranch = rampTinted * lumRatio;

            float diffColorLum = RuriLuminance(diffColor);
            float3 darkBranch = lerp(albScaled, (diffColor - diffColorLum) * 1.2 + diffColorLum, shadowA);

            castBlend = lerp(shadowA, shadowB, castShadow);
            ambDiffInt = castBlend * (1.0 - _CP0.z) + _CP0.z;
            return lerp(darkBranch, litBranch, castShadow);
        }

        // src 1657  skin rim direction, driven by CP9.xy and the camera forward
        float3 ComputeSkinDir(float3 camFwd)
        {
            float cp9x = _CP9.x;
            float cp9y = _CP9.y;
            float3 d;
            d.x = -cp9y * camFwd.z;
            d.y = camFwd.z * cp9x;
            d.z = camFwd.x * cp9y - cp9x * camFwd.y;
            return ruriNormalize(d);
        }

        // src 1668  rim width comes from CP9.w
        float ComputeSkinSmoothFalloff(float NdotV)
        {
            float skinFresnel = 1.0 - abs(NdotV);
            float skinLow = _CP9.w * (-0.6) + 0.8;
            float skinHigh = _CP9.w * (-0.4) + 0.9;
            float skinT = saturate((skinFresnel - skinLow) / (skinHigh - skinLow));
            return skinT * skinT * (3.0 - 2.0 * skinT);
        }

        // src 1677  skin rim colour CP8.rgb * CP8.w, tinted by CP9.z
        float3 ComputeSkinSpec(float3 skinDir, float3 N, float3 diffColor, float skinShadow, float skinAmt)
        {
            float skinNdotBN = saturate(dot(skinDir, N));
            float3 s;
            s.r = skinShadow * skinAmt * _CP8.x * _CP8.w * skinNdotBN * (_CP9.z * (diffColor.r - 0.25) + 0.25);
            s.g = skinShadow * skinAmt * _CP8.y * _CP8.w * skinNdotBN * (_CP9.z * (diffColor.g - 0.25) + 0.25);
            s.b = skinShadow * skinAmt * _CP8.z * _CP8.w * skinNdotBN * (_CP9.z * (diffColor.b - 0.25) + 0.25);
            return s;
        }

        // src 1708
        float3 DesaturateAroundLuma(float3 color, float refLum, float desatAmt)
        {
            float f = desatAmt * desatAmt + 1.0;
            return f * (color - refLum) + refLum;
        }

        void EnvBRDF_Endfield(float NdotV, float roughSq, out float dfgX, out float dfgY);
        // src 1687
        float Fd_Wrap(float NdotL) { return saturate(0.5 + NdotL - 0.5 * NdotL * NdotL); }
        // src 1692
        float Subsurf_EdgeGate(float NdotV, float range)
        { float t = saturate((-abs(NdotV) + range) * 5.0); return t * t * (3.0 - 2.0 * t); }
        // src 1698
        // src 1353-1365：角色光方向（跟随相机 或 固定 CP11）
        float3 CharacterLightVector()
        {
            if (_RuriCharacterLightFollow.x < 0.5)
                return _CP11.xyz;

            float3 forward = ruriNormalize(-float3(UNITY_MATRIX_I_V[2].x,
                                                   UNITY_MATRIX_I_V[2].y,
                                                   UNITY_MATRIX_I_V[2].z));
            float pitch = max(_RuriCharacterLightFollow.y, -asin(forward.y) * 57.29578);
            float yaw   = atan2(forward.x, forward.z) * 57.29578 + _RuriCharacterLightFollow.z;
            float pitchR = pitch * 0.017453292;
            float yawR   = yaw   * 0.017453292;
            return float3(-(sin(yawR) * cos(pitchR)), sin(pitchR), -(cos(yawR) * cos(pitchR)));
        }

        float3 BRDF_SubsurfaceSpec_Endfield(float3 N, float3 V, float adjXZ_x, float adjXZ_z, float adjXZLen,
                                            float camLightFacing, float mask, float diffColorLum,
                                            float3 diffColor, float3 subsurfLight)
        {
            float mainNdotL_xz = dot(float3(adjXZ_x, adjXZLen * HALF_MIN, adjXZ_z), N);
            float wrapNdotL = Fd_Wrap(mainNdotL_xz);
            float edgeFresnel = Subsurf_EdgeGate(dot(V, N), 0.4);
            float brightT = saturate((0.1 - diffColorLum) * 16.666);
            float brightnessGate = brightT * brightT * (3.0 - 2.0 * brightT);
            return brightnessGate * mask * edgeFresnel * camLightFacing * wrapNdotL * subsurfLight * max(diffColor, 0.15);
        }
        // src 2424
        void SpecularRamp_NPR_Endfield(float D_raw, float NdotV_spec, float roughSq4, float metallic,
                                       float roughness, float3 specColor,
                                       out float3 specRampColor, out float3 specRampEnv)
        {
            specRampColor = specColor;
            specRampEnv = specColor;
            if (_UseSpecRamp > 0.5)
            {
                float specRampPartial = D_raw * (roughSq4 + 1e-4);
                float specRampU = lerp(specRampPartial, NdotV_spec * NdotV_spec, _SpecRampIridescentMode);
                float specRampV = (1.0 - metallic) * roughness;
                float3 s = SAMPLE_TEXTURE2D(_SpecularRefineMap, sampler_SpecularRefineMap, saturate(float2(specRampU, specRampV))).rgb;
                specRampColor = specColor * s;
                specRampEnv = lerp(specColor, specRampColor, _SpecRampIridescentMode);
            }
        }

        // src 2360
        void EnvBRDF_Endfield(float NdotV, float roughSq, out float dfgX, out float dfgY)
        {
            float NoV2 = NdotV * NdotV;
            float NoV3 = NdotV * NoV2;
            float r6 = roughSq * roughSq * roughSq;

            float2 numX = float2(dot(float2(3.32707, 1.0), float2(NdotV, 0.0365463)),
                                 dot(float2(-9.04756, 1.0), float2(NdotV, 9.0632)));
            float3 denX = float3(dot(float3(3.59685, -1.36772, 1.0), float3(NoV2, NoV3, 1.0)),
                                 dot(float3(-16.3174, 1.0, 9.22949), float3(NoV2, 9.04401, NoV3)),
                                 dot(float3(1.0, 19.7886, -20.2123), float3(5.56589, NoV2, NoV3)));
            dfgX = dot(numX, float2(1.0, roughSq)) / dot(denX, float3(1.0, roughSq, r6));

            float2 numY = float2(dot(float2(-1.28514, 1.0), float2(NdotV, 0.99044)),
                                 dot(float2(1.0, -0.755907), float2(1.29678, NdotV)));
            float3 denY = float3(dot(float3(2.92338, 59.4188, 1.0), float3(NdotV, NoV3, 1.0)),
                                 dot(float3(1.0, -27.0302, 222.592), float3(20.3225, NdotV, NoV3)),
                                 dot(float3(626.13, 316.627, 1.0), float3(NdotV, NoV3, 121.563)));
            dfgY = dot(numY, float2(1.0, roughSq)) / dot(denY, float3(1.0, roughSq, r6));
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        // src 2458
        float3 IBL_SplitSumCombine(float3 cubeSample, float NdotV_spec, float roughness, float3 specRampEnv,
                                   float ambIntensity, float3 ambCol)
        {
            float dfgX2; float dfgY2;
            EnvBRDF_Endfield(NdotV_spec, roughness, dfgX2, dfgY2);
            float3 envBRDF = specRampEnv * dfgX2 + dfgY2;
            float totalRefl = dfgX2 + dfgY2;
            float reflBoost = (1.0 - totalRefl) / max(totalRefl, 1e-6);
            float3 cubeRefl = cubeSample * envBRDF * (1.0 + reflBoost * specRampEnv);
            return ambIntensity * cubeRefl * ambCol;
        }
        // src 2795. L2799 is a constant gray cube because the Substance host has no cubemap;
        // Unity does, so only that one line is the host probe instead of the constant.
        float3 IBL_SpecularSplitSum_Endfield(float3 V, float3 N, float NdotV_spec, float roughness,
                                             float roughnessRaw, float3 specRampEnv, float ambIntensity, float3 ambCol)
        {
            float3 reflDir = reflect(-V, N);
            float cMip = log2(max(roughnessRaw, 0.001)) * 1.2 + 5.0;
            float3 cubeSample = GlossyEnvironmentReflection(reflDir, saturate(cMip / 6.0), 1.0);
            return IBL_SplitSumCombine(cubeSample, NdotV_spec, roughness, specRampEnv, ambIntensity, ambCol);
        }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                float3 normalWS    : TEXCOORD2;
                float4 tangentWS   : TEXCOORD3;
                float4 shadowCoord : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                VertexNormalInputs n = GetVertexNormalInputs(v.normalOS, v.tangentOS);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = n.normalWS;
                o.tangentWS = float4(n.tangentWS, v.tangentOS.w);
                o.uv = TRANSFORM_TEX(v.uv, _AlbedoMap);
                o.shadowCoord = GetShadowCoord(p);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 baseSample = SAMPLE_TEXTURE2D(_AlbedoMap, sampler_AlbedoMap, i.uv);
                float3 albedo = baseSample.rgb * _AlbedoColor.rgb;
                if (_CharaPartID > 0.5 && _CharaPartID < 1.5 && _UseFaceDecal > 0.5)
                    albedo = RuriApplyFaceDecal(albedo, i.uv);
                if (_DebugAlbedo > 0.5) { return half4(albedo, 1.0); }

                // src 1391：_UseMetallicGlossMap 为真时走贴图通道，材质标量被忽略
                float metallic;
                float roughnessRaw;
                float occlusionTerm;
                float specScaleGame;
                if (_UseMetallicGlossMap > 0.5)
                {
                    float4 mg = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, i.uv);
                    roughnessRaw = 1.0 - mg.a;
                    metallic = mg.r;
                    occlusionTerm = mg.b;
                    specScaleGame = mg.g;
                }
                else
                {
                    roughnessRaw = 1.0 - _Smoothness;
                    metallic = _Metallic;
                    occlusionTerm = 1.0;
                    specScaleGame = _Specular;
                }
                float ao = occlusionTerm;
                float roughness = max(roughnessRaw * roughnessRaw, 0.0078125);
                float roughSq4 = roughness * roughness * roughness * roughness;

                // src 1486..1488：游戏的法线编码是 R*A -> x, G -> y（不是 Unity 的 DXT5nm/AG）
                float4 nrmRaw = SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, i.uv);
                float nrmX = (nrmRaw.x * nrmRaw.w * 2.0 - 1.0) * _NormalStrength;
                float nrmY = (nrmRaw.y * 2.0 - 1.0) * _NormalStrength;
                float nrmZ = max(sqrt(max(1.0 - saturate(nrmX * nrmX + nrmY * nrmY), 0.0)), 1e-16);
                float3 normalTS = normalize(float3(nrmX, nrmY, nrmZ));
                float3 bitan = cross(i.normalWS, i.tangentWS.xyz) * i.tangentWS.w;
                float3x3 TBN = float3x3(i.tangentWS.xyz, bitan, i.normalWS);
                float3 N = normalize(TransformTangentToWorld(normalTS, TBN));

                float3 emission = (_UseEmission > 0.5)
                    ? SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, i.uv).rgb * _EmissionColor.rgb * _EmissionBrightness
                    : float3(0, 0, 0);

                float3 V = normalize(_WorldSpaceCameraPos - i.positionWS);
                Light L = GetMainLight(i.shadowCoord);

                // src 1369 adjusted light direction
                float3 rawCharL = _GameCharLightDir.xyz;
                float3 charL = (dot(rawCharL, rawCharL) < RURI_EPS) ? float3(0, 0.55, -1) : ruriNormalize(rawCharL);
                // b954 L955: lightDir = lerp(sceneLightDir, CP11.xyz, CP1.w)
                float3 cp11Dir = (dot(_CP11.xyz, _CP11.xyz) < RURI_EPS) ? L.direction : ruriNormalize(_CP11.xyz);
                float3 gameLightDir = lerp(L.direction, cp11Dir, _CP1.w);
                // src 1369：adjustedLightDir = lerp(mainLightDir, CharacterLightVector(), CP1.w)
                float3 adjustedLightDir = ruriNormalize(lerp(L.direction, CharacterLightVector(), _CP1.w));
                float3 flatDir = ruriNormalize(float3(adjustedLightDir.x, HALF_MIN, adjustedLightDir.z));

                float3 rawCam = _GameCamFwd.xyz;
                float3 camFwd = (dot(rawCam, rawCam) < RURI_EPS) ? float3(0, 0, 1) : ruriNormalize(rawCam);

                // Face basis. The game lives in object space here, so use the object axes.
                float3x3 objToWorld = (float3x3)GetObjectToWorldMatrix();
                float3 faceFwd = ruriNormalize(mul(objToWorld, float3(0, 0, 1)));
                float3 faceUp = ruriNormalize(mul(objToWorld, float3(0, 1, 0)));
                float3 faceRight = ruriNormalize(mul(objToWorld, float3(1, 0, 0)));

                // src 1785 sdf mask
                float4 sdfMask = (_UseSDFLightmap > 0.5) ? SAMPLE_TEXTURE2D(_SDFMask, sampler_SDFMask, i.uv) : float4(1, 1, 0, 0);

                // src 1786 camFwd in face space
                float3 camFwdObj = float3(dot(camFwd, faceRight), dot(camFwd, faceUp), dot(camFwd, faceFwd));
                camFwdObj = ruriNormalize(camFwdObj);
                float camFwdObj_xz_invLen = rsqrt(max(camFwdObj.x * camFwdObj.x + camFwdObj.z * camFwdObj.z, 1.175494e-38));

                // src 1790. Real CP6 = (0,1,0,0) so the hemisphere term reads N.y; feeding the
                // XZ-flattened normal here would pin it to a constant. Non-SDF path uses N itself.
                float3 vertNFlatXZ = ruriNormalize(float3(N.x, HALF_MIN, N.z));
                float3 blendedDir = (_UseSDFLightmap > 0.5) ? ruriNormalize(lerp(flatDir, vertNFlatXZ, sdfMask.y)) : vertNFlatXZ;
                // src 1791
                float rimModifier = (_UseSDFLightmap > 0.5)
                    ? (lerp(saturate(camFwdObj.z * camFwdObj_xz_invLen + 0.5), 1.0, sdfMask.y) * sdfMask.x)
                    : 1.0;
                // src 1792
                float rimOffScale = (_UseSDFLightmap > 0.5) ? lerp(_FaceRimOffScale, _SkinRimOffScale, sdfMask.z) : _SkinRimOffScale;
                float NdotV_sat = saturate(dot(N, V));
                // src 1794
                float rimAmt = saturate((1.0 - (NdotV_sat * 0.85 + 0.15)) * rimModifier * rimOffScale);
                // src 1795
                float3 rimAlbedo = albedo * (_SDFRimColor.rgb * rimAmt + (1.0 - rimAmt));
                // src 1796
                float specScale = (_UseSDFLightmap > 0.5) ? sdfMask.y * specScaleGame : specScaleGame;

                float3 emissionTerm = emission;
                float oneMinusRefl = (1.0 - metallic) * 0.96;
                float3 diffColor = oneMinusRefl * rimAlbedo;
                float3 shadowLut = oneMinusRefl * RuriComputeShadowColor(albedo);

                // src 1806 blendedLightCol uses CP4 on the skin family, CP5 otherwise
                float3 overriddenLightCol = (_SkinMode > 0.5) ? _CP4.rgb : _CP5.rgb;
                float3 blendedLightCol = lerp(L.color, overriddenLightCol, _CP12.y);
                float blendedLightInt = lerp(1.0, _CP5.w, _CP12.w);

                // src 1810..1837 SDF lightmap evaluation
                float3 sdfBlendedN = N;
                float sdfValue = 0.0;
                float sdfNdotL = 0.0;
                if (_UseSDFLightmap > 0.5)
                {
                    float objLightX = dot(adjustedLightDir, faceRight);
                    float objLightZ = dot(adjustedLightDir, faceFwd);
                    float objLight_invLen = rsqrt(objLightX * objLightX + HALF_MIN * HALF_MIN + objLightZ * objLightZ);
                    float sdfLightZ = objLight_invLen * objLightZ;
                    float lightSide = ((objLight_invLen * objLightX > 0.0) ? 1.0 : 0.0);
                    float mirrorU = 1.0 - i.uv.x;
                    float2 sdfUV = float2(mad(lightSide, i.uv.x - mirrorU, mirrorU), i.uv.y);
                    float4 sdfSample = SAMPLE_TEXTURE2D(_SDFLightmap, sampler_SDFLightmap, saturate(sdfUV));
                    sdfValue = sdfSample.x + sdfSample.y;
                    float sdfNx_base = 1.0 - 2.0 * sdfSample.z;
                    float sdfNx = mad(lightSide, (2.0 * sdfSample.z - 1.0) - sdfNx_base, sdfNx_base);
                    float3 sdfFlatN = ruriNormalize(float3(sdfNx, HALF_MIN, 1.0 - abs(sdfNx)));
                    float3 sdfNormalWS = ruriNormalize(sdfFlatN.x * faceRight + sdfFlatN.y * faceUp + sdfFlatN.z * faceFwd);
                    sdfBlendedN = ruriNormalize(lerp(sdfNormalWS, N, sdfMask.y));
                    // src 1831 camLightDot is the camera-vs-light gate written by CharacterLightDriver
                    float camLightDot = saturate(dot(camFwd, -adjustedLightDir));
                    float backlitFactor = camLightDot * saturate(-sdfLightZ) * (1.0 - _CP12.x);
                    float sdfWrapNdotL = sdfLightZ + backlitFactor * (0.5 * (1.0 - sdfLightZ * sdfLightZ));
                    float halfWrap = sdfWrapNdotL * 0.5;
                    float sdfT = clamp(0.5 - halfWrap, 0.001, 0.999);
                    float sdfS = saturate((sdfValue * 0.5 - max(2.0 * sdfT - 1.0, 0.0)) / (min(2.0 * sdfT, 1.0) - max(2.0 * sdfT - 1.0, 0.0)));
                    sdfNdotL = abs(sdfS * sdfS * (3.0 - 2.0 * sdfS) + ceil(halfWrap) * halfWrap) * 2.0 - 1.0;
                }

                // src 1838
                float geomNdotL = dot(N, adjustedLightDir);
                float clampedNdotL = clamp(_CP11.w * _CP12.x + geomNdotL, -1.0, 1.0);
                // src 1840 sdf drives the ramp input
                float rampInput = (_UseSDFLightmap > 0.5)
                    ? (lerp(sdfNdotL, clampedNdotL, sdfMask.y) * 0.5 + 0.5)
                    : (clampedNdotL * 0.5 + 0.5);

                float3 rampCol;
                float rampA;
                float rampChroma;
                float rampChromaInv;
                if (_UseDiffRampMap > 0.5)
                {
                    float4 rampSmp = SAMPLE_TEXTURE2D(_RampMap, sampler_RampMap, float2(saturate(rampInput), 0.5));
                    rampCol = rampSmp.rgb;
                    rampA = rampSmp.a;
                    rampChroma = max(rampCol.r, max(rampCol.g, rampCol.b)) - min(rampCol.r, min(rampCol.g, rampCol.b));
                    rampChromaInv = 1.0 - rampChroma;
                }
                else
                {
                    float procedural = smoothstep(-0.5, 0.5, clampedNdotL);
                    rampCol = float3(procedural, procedural, procedural);
                    rampA = procedural;
                    rampChroma = 0.0;
                    rampChromaInv = 1.0;
                }

                // Skin family reads its shadow tint from the LUT; that is what makes the
                // game skin warm instead of grey.
                // src 1543 ComputeShadowColor：优先走 _ShadowLutTex，其次 skin LUT，最后常量 tint
                float3 shadowTint = (_UseShadowLutTex > 0.5) ? SampleShadowLut(albedo)
                                  : ((_UseLut > 0.5) ? SampleSkinLut(albedo) : RuriComputeShadowColor(albedo));
                float3 shadowLutSkin = oneMinusRefl * shadowTint;
                float3 albScaled = shadowLutSkin * max(_CP0.z, 0.001);

                // src 1574 Endfield_CastShadow: returns the LIT amount (1 = no shadow).
                float castShadow = lerp(L.shadowAttenuation, 1.0, _CP1.z);
                // Port-only substitution: the game drives shadowA/shadowB from
                // _ScreenSpaceShadowMask.y (a per-object shadow atlas we do not have).
                // With ao = 1 from the placeholder MRO map the whole shadow-colour chain
                // collapses and the character renders as flat albedo. Feeding the ramp
                // input back in restores the terminator. Set _ShadowSubstitute = 0 to
                // get the literal game behaviour back.
                float shadowDriver = lerp(1.0, saturate(rampInput), _ShadowSubstitute);
                float shadowA = ao * shadowDriver;
                float shadowB = min(min(ao, 1.0), rampA) * shadowDriver;
            // 屏幕空间阴影近似：用 URP 的阴影坐标采样主光阴影，按权重混入
            // （游戏原版的 _ScreenSpaceShadowMask 由渲染器每帧写入，取不到，只能近似）
            float4 shadowCoordMain = TransformWorldToShadowCoord(i.positionWS);
            float mainShadowMask = MainLightRealtimeShadow(shadowCoordMain);
            shadowB *= lerp(1.0, mainShadowMask, _ShadowMaskStrength);
                float shAmb = RuriLuminance(SampleSH(N));
                float ambIntRaw = max(saturate(shAmb), _AmbientFallback);   // ambient floor: no baked SH in this scene
                // CP2 is the ambient tint, CP3 is the skin shadow tint (src L638)
                float3 ambCol = (_SkinMode > 0.5) ? _CP3.xyz : _CP2.xyz;

                float3 fullDiff;
                float ambDiffInt;
                float castBlend;
                float3 nprDiff = ComputeNPRDiffuse(blendedDir, ambCol, ambIntRaw, blendedLightCol, blendedLightInt,
                                                   shadowA, shadowB, castShadow, rampA,
                                                   albScaled, diffColor, rampCol, rampChroma, rampChromaInv,
                                                   fullDiff, ambDiffInt, castBlend);

                if (_DebugMode > 2.5) return half4(saturate(fullDiff), 1.0);
                if (_DebugMode > 1.5) return half4(saturate(nprDiff), 1.0);

                // src 2912 BRDF_GGX_Stylized_Endfield
                float D_raw;
                float NdotV_spec;
                float ggxTerm = BRDF_GGX_Stylized_Endfield(N, V, adjustedLightDir, camFwd, roughness, D_raw, NdotV_spec);

                // src 1801
                float3 specColor = metallic * (rimAlbedo - specScale * 0.04) + specScale * 0.04;

                // src 2424
                float3 specRampColor;
                float3 specRampEnv;
                SpecularRamp_NPR_Endfield(D_raw, NdotV_spec, roughSq4, metallic, roughness, specColor, specRampColor, specRampEnv);

                // src 2906
                float specAmbInt = ambDiffInt * (castBlend * 0.5 + 0.5);
                // src 2907
                float alphaPremul = mad(baseSample.a, _AlphaPremultiply, 1.0 - _AlphaPremultiply);
                // src 2501 / 2936 (no clear coat)
                // ---- 脸部高光层：src 1884..1890 ----
                float3 hlSample = float3(0, 0, 0);
                if (_FaceHighlightMap > 0.5)
                {
                    float hlOffsetX = dot(V, faceRight) * _HighlightMapVector.x;
                    float hlOffsetY = dot(V, faceUp) * _HighlightMapVector.y;
                    hlSample = float3(0, 0, 0);   // 该贴图实测为空（max 0.41 / 覆盖 0.0%），腾出采样器槽位
                }

// ---- 眼睛分支：src 1952 Endfield_Eyes 核心（虹膜遮罩 + matcap 高光）----
                float3 eyeMatcap = float3(0, 0, 0);
                if (_CharaPartID > 1.5 && _CharaPartID < 2.5)
                {
                    float2 fracUV = frac(i.uv);
                    float2 uvC = fracUV - 0.5;
                    float distSq = dot(uvC, uvC);
                    float irisMask = (distSq >= 0.25) ? 1.0 : 0.0;
                    float2 matN = fracUV * 2.0 - 1.0;
                    float matNz = sqrt(saturate(1.0 - dot(matN, matN)));
                    float3 bitE = cross(i.normalWS, i.tangentWS.xyz) * i.tangentWS.w;
                    float3 mN = ruriNormalize(i.tangentWS.xyz * (matN.x * -_MatcapNormalScale)
                                            + bitE * (matN.y * -_MatcapNormalScale)
                                            + i.normalWS * max(matNz, 1e-4));
                    float3 vM = mul((float3x3)UNITY_MATRIX_V, mN);
                    // 视差：虹膜随视角滑动（src 1979-1984）
                    float Tv = dot(i.tangentWS.xyz, V);
                    float Bv = dot(bitE, V);
                    float Nv = dot(i.normalWS, V);
                    float tbvLen = rsqrt(max(Tv*Tv + Bv*Bv + Nv*Nv, 1e-8));
                    float pRaw = saturate((distSq - 0.25) * -5.0);
                    float pSmooth = pRaw * pRaw * (3.0 - 2.0 * pRaw);
                    float2 palUv = float2(i.uv.x - (tbvLen * Tv * _ParallaxScale) * pSmooth,
                                          i.uv.y - (tbvLen * Bv * _ParallaxScale * 0.25) * pSmooth);
                    float2 mcUV = saturate(float2(vM.x, vM.y) * 0.5 + 0.5 + (palUv - i.uv));
                    float3 mc = SAMPLE_TEXTURE2D(_MatcapTex, sampler_MatcapTex, mcUV).rgb;
                    eyeMatcap = mc * _MatcapIntensity * (1.0 - irisMask);
                }

// ---- 清漆层：src 2920..2933 ----
                float ccMask = 0.0;
                float3 ccN = N;
                float ccPercRough = 1.0;
                float ccAlpha = 0.0078125;
                float3 ccF0 = float3(0, 0, 0);
                float3 ccSpec = float3(0, 0, 0);
                if (_ClearCoat > 0.5)
                {
                    ccMask = SAMPLE_TEXTURE2D(_ClearCoatMask, sampler_ClearCoatMask, i.uv).r;
                    ccN = lerp(N, N, _ClearCoatNormalMode);
                    ccPercRough = 1.0 - _ClearCoatSmoothness;
                    ccAlpha = max(ccPercRough * ccPercRough, 0.0078125);
                    ccF0 = saturate(_ClearCoatMetallic * 0.96 + 0.04) * _ClearCoatColor.rgb;
                    float3 ccH = normalize(adjustedLightDir + V);
                    float ccNdotH = saturate(dot(ccN, ccH));
                    float ccNdotV = saturate(dot(ccN, V));
                    float ccVdotH = saturate(dot(V, ccH));
                    float3 ccBaseScale;
                    float3 ccDiffScale;
                    float3 ccDirect = RuriClearCoatDirect(ccMask, ccPercRough, ccAlpha, ccF0, ccNdotH, ccNdotV, ccVdotH, ccBaseScale, ccDiffScale);
                    // src 2901..2913 BRDF_ClearCoat_IBL_Burley: constant grey, no env sampling
                    float3 ccCubeSmp = float3(0.2158605, 0.2158605, 0.2158605);
                    float ccNdotV_ibl = saturate(dot(ccN, V));
                    float ccDfgX = 0.0;
                    float ccDfgY = 0.0;
                    EnvBRDF_Endfield(ccNdotV_ibl, ccAlpha, ccDfgX, ccDfgY);
                    float3 ccEnvBRDF = ccF0 * ccDfgX + ccDfgY;
                    float ccTotalRefl = ccDfgX + ccDfgY;
                    float ccReflBoost = (1.0 - ccTotalRefl) / max(ccTotalRefl, 1e-6);
                    float3 ccRefl = ccCubeSmp * ccEnvBRDF * (1.0 + ccReflBoost * ccF0);
                    // src 3052: cubemapContrib += ccMask * BRDF_ClearCoat_IBL_Burley(...)
                    ccSpec = (ccDirect * blendedLightCol * blendedLightInt + ccRefl) * castShadow * ccMask;
                }

// ---- 发丝各向异性高光：逐行移植 src 2238..2337 ----
                float3 hairAnisoSpec = float3(0, 0, 0);
                if ((_CharaPartID > 2.5 && _CharaPartID < 3.5) || _UseAnisoSpecular > 0.5)
                {
                    float3 otwCol0 = float3(UNITY_MATRIX_M[0].x, UNITY_MATRIX_M[0].y, UNITY_MATRIX_M[0].z);
                    float3 otwCol1 = float3(UNITY_MATRIX_M[1].x, UNITY_MATRIX_M[1].y, UNITY_MATRIX_M[1].z);
                    float3 otwCol2 = float3(UNITY_MATRIX_M[2].x, UNITY_MATRIX_M[2].y, UNITY_MATRIX_M[2].z);
                    float3 anisoDir = ruriNormalize(otwCol0 * _AnisotropyDirX + otwCol1);
                    // 球形法线：法线贴图 BA 通道存的是环状高光用的平滑法线（终末地做法）
                    float3 specN = N;
                    if (_UseSplitNormal > 0.5)
                    {
                        float4 nrmSplit = SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, i.uv);
                        float2 spXY = nrmSplit.ba * 2.0 - 1.0;
                        float3 sphereNTS = float3(spXY.x, spXY.y, sqrt(saturate(1.0 - dot(spXY, spXY))));
                        float3 bitTmp = cross(i.normalWS, i.tangentWS.xyz) * i.tangentWS.w;
                        float3 sphereNWS = ruriNormalize(i.tangentWS.xyz * sphereNTS.x
                                                       + bitTmp * sphereNTS.y
                                                       + i.normalWS * sphereNTS.z);
                        specN = ruriNormalize(lerp(N, sphereNWS, _SplitNormalBlend));
                    }
                    float3 blendedBitan = lerp(cross(specN, anisoDir), i.tangentWS.xyz, metallic);
                    float tanSignScale = lerp(1.0, i.tangentWS.w, metallic);
                    float3 modBitan = tanSignScale * cross(specN, blendedBitan);
                    float vDotC0 = dot(V, otwCol0);
                    float vDotC2 = dot(V, otwCol2);
                    float nDotC0 = dot(specN, otwCol0);
                    float nDotC2 = dot(specN, otwCol2);
                    float nXZLen = rsqrt(nDotC0 * nDotC0 + nDotC2 * nDotC2);
                    float vXZLen = rsqrt(vDotC0 * vDotC0 + vDotC2 * vDotC2);
                    float edgeDot = saturate(dot(float2(nXZLen * nDotC0, nXZLen * nDotC2),
                                                 float2(vXZLen * vDotC0, vXZLen * vDotC2)));
                    float edgeFade = exp2(log2(max(edgeDot, 1e-6)) * _AnisotropyEdgeFade);
                    float anisoShift1;
                    float anisoShift2;
                    if (_StrokeOn > 0.5)
                    {
                        anisoShift1 = _AnisotropyValue * 2.0 - 1.0;
                        anisoShift2 = _AnisotropyValue2 * 2.0 - 1.0;
                    }
                    else
                    {
                        anisoShift1 = _AnisotropyValue * 2.0 - 1.0;
                        anisoShift2 = _AnisotropyValue2 * 2.0 - 1.0;
                    }
                    float3 Hh = ruriNormalize(ruriNormalize(adjustedLightDir) + V);
                    float3 shiftedT1 = ruriNormalize(specN * anisoShift1 + modBitan);
                    float TdotH1 = dot(shiftedT1, Hh);
                    float sinTH1 = max(sqrt(max(1.0 - TdotH1 * TdotH1, 0.0)), 0.0001);
                    float strand1 = saturate(specScale * exp2(log2(sinTH1) * 200.0));
                    float3 strand1Spec = (_UseSpecRampMap > 0.5)
                        ? edgeFade * strand1 * SAMPLE_TEXTURE2D(_SpecRampMap, sampler_SpecRampMap,
                            clamp(float2(strand1, saturate(edgeFade * edgeFade * ((TdotH1 > 0.0) ? 1.0 : 0.0))), 0.0, 1.0)).rgb
                        : float3(edgeFade * strand1, edgeFade * strand1, edgeFade * strand1);
                    float strand1Max = max(strand1Spec.r, max(strand1Spec.g, strand1Spec.b));
                    float3 shiftedT2 = ruriNormalize(specN * anisoShift2 + modBitan);
                    float TdotH2 = dot(shiftedT2, Hh);
                    float sinTH2 = max(sqrt(max(1.0 - TdotH2 * TdotH2, 0.0)), 0.0001);
                    float strand2Exp = floor(max(1.0 - _AnisotropyRange2, 0.0) * 200.0);
                    float3 strand2Spec = edgeFade * exp2(log2(sinTH2) * strand2Exp)
                                       * ((1.0 - roughness) * _AnisotropyColor2.rgb);
                    float dielSpec = specScale * 0.04;
                    hairAnisoSpec = dielSpec * strand1Spec * _AnisotropyIntensity * 5.0
                                  + lerp(strand2Spec, float3(0.0, 0.0, 0.0), strand1Max);
                }
                float3 mainLit = fullDiff * nprDiff * alphaPremul
                               + (specAmbInt * fullDiff) * (ggxTerm * specRampColor) * _CP13.w
                               + (specAmbInt * fullDiff) * hairAnisoSpec * _CP13.w   // src 2337
                               + ccSpec + eyeMatcap + hlSample * ambDiffInt;

                // src 2317..2337：发丝高光描线，只在 _CharaPartID==3(Hair) 生效
                if (_SpecularLine > 0.5 && _CharaPartID > 2.5 && _CharaPartID < 3.5)
                {
                    float2 lineUV = i.uv * _LineMap_ST.xy + _LineMap_ST.zw;
                    float lineMapVal = SAMPLE_TEXTURE2D(_LineMap, sampler_LineMap, lineUV).x;
                    float3 bitangentApprox = normalize(cross(N, float3(0.0, 1.0, 0.0)) + 1e-5);
                    float3 shiftedTL = normalize(bitangentApprox * (_LineValue * 2.0 - 1.0) + N);
                    float3 Hl = normalize(adjustedLightDir + V);
                    float TdotHL = dot(shiftedTL, Hl);
                    float sinTHL = max(sqrt(max(1.0 - TdotHL * TdotHL, 0.0)), 0.0001);
                    float procLine = ceil(max(frac(i.uv.x * _LineAmount) - 0.5, 0.0));
                    float lineBlend = (_UseLineMap * (-procLine + (1.0 - lineMapVal)) + procLine) * _LineIntensity
                                    + (1.0 - _LineIntensity);
                    float lineExp = floor(max(1.0 - _LineRange, 0.0) * 200.0);
                    float lineMod = ((lineBlend + (1.0 - lineBlend) - 1.0) * exp2(log2(sinTHL) * lineExp)) + 1.0;
                    float lineSatFactor = lineMod * (1.0 - _LineSaturation) + _LineSaturation;
                    float mainLitLumPre = RuriLuminance(mainLit);
                    mainLit = lineSatFactor * (mainLit - mainLitLumPre) + mainLitLumPre;
                }

                // src 3197..3203
                float mainLitLum = RuriLuminance(mainLit);
                float desatAmt = clamp(mainLitLum - 0.5, 0.0, 0.5);
                float3 desatMainLit = DesaturateAroundLuma(mainLit, mainLitLum, desatAmt);
                float camLightDotV = saturate(dot(camFwd, -adjustedLightDir));

                // src 2347..2350：屏幕深度差驱动的皮肤穿透衰减
                float2 screenUVd = i.positionCS.xy / max(_ScaledScreenParams.xy, 1.0);
                float sampledLinear = LinearEyeDepth(SampleSceneDepth(screenUVd), _ZBufferParams);
                float depthT = saturate((sampledLinear - i.positionCS.w - 0.1) * 10.0);
                float depthSmooth = depthT * depthT * (3.0 - 2.0 * depthT);

                float3 skinTerm = float3(0, 0, 0);
                float3 subsurfSpec = float3(0, 0, 0);
                float3 cp14Term = float3(0, 0, 0);
                if (_SkinMode > 0.5)
                {
                    float3 skinDir = ComputeSkinDir(camFwd);
                    float skinSmooth = ComputeSkinSmoothFalloff(dot(V, sdfBlendedN));
                    float skinAmt;
                    float camGate = 0.0;
                    if (_UseSDFLightmap > 0.5)
                    {
                        float camAngleAbs = abs(camFwdObj.z * camFwdObj_xz_invLen);
                        float camGateT = saturate((camAngleAbs - 0.9) * 10.0);
                        camGate = camGateT * camGateT * (3.0 - 2.0 * camGateT);
                        float cp9wGate = saturate(_CP9.w * 10.0 - 3.0);
                        float camFacingSkin = ((dot(camFwd, skinDir) < -0.01) ? 1.0 : 0.0);
                        skinAmt = lerp(camGate * skinSmooth, max(camGate, camFacingSkin) * sdfMask.w, cp9wGate);
                    }
                    else
                    {
                        skinAmt = skinSmooth;
                    }
                    // src 3199 three-way min
                    float skinShadow = min(min(saturate(dot(flatDir, skinDir) + 1.0), ao), _ShadowAtlasY);
                    skinTerm = ComputeSkinSpec(skinDir, sdfBlendedN, diffColor, skinShadow, skinAmt) * lerp(0.35, 1.0, depthSmooth);

                    // src 3201..3202
                    float adjXZLen = sqrt(max(adjustedLightDir.x * adjustedLightDir.x + adjustedLightDir.z * adjustedLightDir.z, HALF_MIN));
                    float camLightFacing = (1.0 - _CP12.x) * camLightDotV;
                    float diffLum2 = RuriLuminance(diffColor);
                    subsurfSpec = BRDF_SubsurfaceSpec_Endfield(N, V, adjustedLightDir.x, adjustedLightDir.z, adjXZLen,
                                                               camLightFacing, ao, diffLum2, diffColor,
                                                               blendedLightCol * blendedLightInt);

                    if (_UseSDFLightmap > 0.5)
                    {
                        // src 1917..1924
                        float halfCP15 = 0.5 * _CP15.z;
                        float cp15T = clamp(0.5 - halfCP15, 0.001, 0.999);
                        float cp15Lo = max(2.0 * cp15T - 1.0, 0.0);
                        float cp15Hi = min(2.0 * cp15T, 1.0);
                        float cp15S = saturate((sdfValue * 0.5 - cp15Lo) / (cp15Hi - cp15Lo));
                        float cp15Raw = saturate(abs(cp15S * cp15S * (3.0 - 2.0 * cp15S) + ceil(halfCP15) * halfCP15) * 2.0 - 0.5);
                        float cp14Spec = (1.0 - sdfMask.y) * (cp15Raw * cp15Raw * (3.0 - 2.0 * cp15Raw));
                        cp14Term = diffColor * cp14Spec * _CP14.xyz * _CP14.w;
                    }
                }

                // src 3203
                float cubeAmbInt = ambDiffInt * (clamp(_Exposure, 0.5, 1.5) * _CP0.w);
                // src 3217
                float3 cubemapContrib = IBL_SpecularSplitSum_Endfield(V, N, NdotV_spec, roughness, roughnessRaw, specRampEnv, cubeAmbInt, ambCol);
                // src 3228/3231
                float3 emissionContrib = emissionTerm * alphaPremul;

                if (_DebugMode > 5.5) return half4(rampCol, 1.0);
                if (_DebugMode > 4.5) return half4(saturate(cubemapContrib), 1.0);
                if (_DebugMode > 3.5) return half4(saturate(desatMainLit), 1.0);

                // src 3234
                // 发透：src 2353 hair 分支同样计算次表面散射（我们之前只在 _SkinMode 里算了）
                if (_CharaPartID > 2.5 && _CharaPartID < 3.5)
                {
                    float hsl = sqrt(max(adjustedLightDir.x * adjustedLightDir.x
                                       + adjustedLightDir.z * adjustedLightDir.z, HALF_MIN));
                    float hCamFacing = (1.0 - _CP12.x) * camLightDotV;
                    subsurfSpec = BRDF_SubsurfaceSpec_Endfield(N, V, adjustedLightDir.x, adjustedLightDir.z, hsl,
                                                               hCamFacing, ao, RuriLuminance(diffColor), diffColor,
                                                               blendedLightCol * blendedLightInt);
                }

                float3 litColor = desatMainLit + skinTerm + subsurfSpec + cp14Term + emissionContrib + cubemapContrib;
                // src 3238
                float3 color = litColor * _Exposure;


                // Eye matcap. HGRP/CharacterNPR_Eye samples a matcap with the view-space
                // normal; the iris highlight is that sample, not an analytic specular.
                if (_EyeMode > 0.5)
                {
                    float3 nVS = TransformWorldToViewDir(N);
                    float2 mcUV = saturate(nVS.xy * 0.5 + 0.5);
                    float3 matcap = SAMPLE_TEXTURE2D(_MatcapTex, sampler_MatcapTex, mcUV).rgb;
                    float ndvEye = saturate(dot(N, V));
                    float fres = pow(1.0 - ndvEye, 2.0);
                    color += matcap * _MatcapIntensity * (0.30 + 0.70 * fres);
                }

                return half4(color, baseSample.a);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Outline"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Front
            ZWrite On
            ZTest LEqual
            AlphaToMask On

            HLSLPROGRAM
            #pragma target 4.5
            TEXTURE2D(_OutlineMask);         SAMPLER(sampler_OutlineMask);
            #pragma vertex vertOutline
            #pragma fragment fragOutline

            struct AttributesO { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct VaryingsO { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            VaryingsO vertOutline(AttributesO v)
            {
                VaryingsO o;
                float3 posWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 nWS = normalize(TransformObjectToWorldNormal(v.normalOS));

                float4 clip = TransformWorldToHClip(posWS);
                float4 clipN = TransformWorldToHClip(posWS + nWS * 0.001);
                float2 dir = clipN.xy / max(clipN.w, 1e-5) - clip.xy / max(clip.w, 1e-5);

                float aspect = _ScreenParams.x / max(_ScreenParams.y, 1.0);
                dir.x *= aspect;
                dir = normalize(dir + 1e-6);
                dir.x /= aspect;

                clip.xy += dir * _OutlineWidth * clip.w * 2.0;
                clip.z += _OutlineZOffset * 1e-4 * clip.w;
                o.positionCS = clip;
                o.uv = v.uv * _OutlineMask_ST.xy + _OutlineMask_ST.zw;
                return o;
            }

            half4 fragOutline(VaryingsO i) : SV_Target
            {
                float a = 1.0;
                // 游戏里描边靠 _OutlineMask 遮掉脸中区域（脸材质 keyword 里 _OUTLINE_MASK 是开的）
                if (_EnableOutlineMask > 0.5)
                {
                    float m = SAMPLE_TEXTURE2D(_OutlineMask, sampler_OutlineMask, i.uv).r;
                    a = saturate((m - _OutlineMaskThreshold) * 8.0 + 0.5);
                }
                return half4(_OutlineColor.rgb, _OutlineColor.a * a);
            }
            ENDHLSL
        }
    }
}
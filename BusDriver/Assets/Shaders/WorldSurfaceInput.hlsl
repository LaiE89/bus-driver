#ifndef BUSDRIVER_WORLD_SURFACE_INPUT_INCLUDED
#define BUSDRIVER_WORLD_SURFACE_INPUT_INCLUDED

// Inputs for BusDriver/World Surface. The property names URP's own passes and the game's
// runtime code use (_BaseMap, _BaseColor, _Cutoff, _EmissionColor) keep their URP Lit meaning,
// so URP's ShadowCaster / DepthOnly / DepthNormals passes compile against this file unchanged.

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/SurfaceType.hlsl"

// Not ifdef'd: the SRP batcher needs one layout for every variant
CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    float4 _BaseMap_TexelSize;
    half4 _BaseColor;
    half4 _EmissionColor;
    half _Cutoff;
    half _Smoothness;
    half _Metallic;
    half _BumpScale;
    float _TileSize;
    half _BlendSharpness;
    half4 _Layer2Color;
    float _Layer2TileSize;
    half _Layer2BumpScale;
    half _Layer2Smoothness;
    half _Layer2Coverage;
    half _Layer2Softness;
    half _Layer2UpBias;
    float _MacroSize;
    half _MacroStrength;
    half4 _MacroTint;
    half _FarTileScale;
    half _FarBlendStart;
    half _FarBlendRange;
    UNITY_TEXTURE_STREAMING_DEBUG_VARS;
CBUFFER_END

TEXTURE2D(_Layer2Map);       SAMPLER(sampler_Layer2Map);
TEXTURE2D(_Layer2BumpMap);
TEXTURE2D(_MacroMap);        SAMPLER(sampler_MacroMap);

#ifdef UNITY_DOTS_INSTANCING_ENABLED
UNITY_DOTS_INSTANCING_START(MaterialPropertyMetadata)
    UNITY_DOTS_INSTANCED_PROP(float4, _BaseColor)
    UNITY_DOTS_INSTANCED_PROP(float4, _EmissionColor)
    UNITY_DOTS_INSTANCED_PROP(float , _Cutoff)
UNITY_DOTS_INSTANCING_END(MaterialPropertyMetadata)

static float4 unity_DOTS_Sampled_BaseColor;
static float4 unity_DOTS_Sampled_EmissionColor;
static float  unity_DOTS_Sampled_Cutoff;

void SetupDOTSWorldSurfaceMaterialPropertyCaches()
{
    unity_DOTS_Sampled_BaseColor     = UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _BaseColor);
    unity_DOTS_Sampled_EmissionColor = UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _EmissionColor);
    unity_DOTS_Sampled_Cutoff        = UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float , _Cutoff);
}

#undef UNITY_SETUP_DOTS_MATERIAL_PROPERTY_CACHES
#define UNITY_SETUP_DOTS_MATERIAL_PROPERTY_CACHES() SetupDOTSWorldSurfaceMaterialPropertyCaches()

#define _BaseColor          unity_DOTS_Sampled_BaseColor
#define _EmissionColor      unity_DOTS_Sampled_EmissionColor
#define _Cutoff             unity_DOTS_Sampled_Cutoff
#endif

// ------------------------------------------------------------------ triplanar sampling
// World-space projection along the three axes, blended by the geometric normal. The generated
// road, terrain strips, trees and rocks have no tiling UVs, so the surface is laid out in metres.

struct Triplanar {
    float2 uvX;
    float2 uvY;
    float2 uvZ;
    half3 weights;
    half3 axisSign;
};

Triplanar MakeTriplanar(float3 positionWS, half3 normalWS, float scale, half sharpness)
{
    Triplanar t;
    half3 w = pow(abs(normalWS), sharpness);
    t.weights = w / max(w.x + w.y + w.z, 1e-4h);
    t.axisSign = step(0.0h, normalWS) * 2.0h - 1.0h;
    float3 p = positionWS * scale;
    // Flipped on the negative faces so the texture isn't mirrored there
    t.uvX = float2(p.z * t.axisSign.x, p.y);
    t.uvY = float2(p.x * t.axisSign.y, p.z);
    t.uvZ = float2(-p.x * t.axisSign.z, p.y);
    return t;
}

Triplanar Rescale(Triplanar t, float factor, float2 offset)
{
    t.uvX = t.uvX * factor + offset;
    t.uvY = t.uvY * factor + offset;
    t.uvZ = t.uvZ * factor + offset;
    return t;
}

half4 SampleTriplanar(TEXTURE2D_PARAM(tex, samp), Triplanar t)
{
    // No branches around the fetches: implicit mip derivatives are undefined in divergent flow
    return SAMPLE_TEXTURE2D(tex, samp, t.uvX) * t.weights.x
         + SAMPLE_TEXTURE2D(tex, samp, t.uvY) * t.weights.y
         + SAMPLE_TEXTURE2D(tex, samp, t.uvZ) * t.weights.z;
}

// Whiteout-blended triplanar normal mapping (after Ben Golus), returned in world space
half3 SampleTriplanarNormal(TEXTURE2D_PARAM(tex, samp), Triplanar t, half3 normalWS, half bumpScale)
{
    half3 nX = UnpackNormalScale(SAMPLE_TEXTURE2D(tex, samp, t.uvX), bumpScale);
    half3 nY = UnpackNormalScale(SAMPLE_TEXTURE2D(tex, samp, t.uvY), bumpScale);
    half3 nZ = UnpackNormalScale(SAMPLE_TEXTURE2D(tex, samp, t.uvZ), bumpScale);
    nX.x *= t.axisSign.x;
    nY.x *= t.axisSign.y;
    nZ.x *= -t.axisSign.z;
    nX = half3(nX.xy + normalWS.zy, abs(nX.z) * normalWS.x);
    nY = half3(nY.xy + normalWS.xz, abs(nY.z) * normalWS.y);
    nZ = half3(nZ.xy + normalWS.xy, abs(nZ.z) * normalWS.z);
    return normalize(nX.zyx * t.weights.x + nY.xzy * t.weights.y + nZ.xyz * t.weights.z);
}

// ------------------------------------------------------------------ the surface

struct WorldSurface {
    half3 albedo;
    half3 normalWS;
    half smoothness;
    // The base texture's local brightness, so self-lit paint wears with the surface under it
    half emissionMask;
};

// Height-aware blend: where the coverage is partial, the taller texel of the two layers wins,
// so dirt fills the gaps between grass blades instead of fading over them
half HeightBlend(half h1, half h2, half t)
{
    // Heights at half range keep t = 0 and t = 1 pure: a height difference never beats the weight
    const half depth = 0.25h;
    half a = h1 * 0.5h + (1.0h - t);
    half b = h2 * 0.5h + t;
    half m = max(a, b) - depth;
    half wa = max(a - m, 0.0h);
    half wb = max(b - m, 0.0h);
    return wb / max(wa + wb, 1e-4h);
}

WorldSurface EvaluateWorldSurface(float3 positionWS, half3 normalWS, float distanceToCamera)
{
    WorldSurface s;
    half sharp = max(_BlendSharpness, 1.0h);

    // Low-frequency breakup: R drives layer 2, G brightness, B the tint
    Triplanar macroT = MakeTriplanar(positionWS, normalWS, 1.0 / max(_MacroSize, 0.01), 2.0h);
    half4 macro = SampleTriplanar(TEXTURE2D_ARGS(_MacroMap, sampler_MacroMap), macroT);

    Triplanar t = MakeTriplanar(positionWS, normalWS, 1.0 / max(_TileSize, 0.01), sharp);
    half4 base = SampleTriplanar(TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap), t);
    half3 n = SampleTriplanarNormal(TEXTURE2D_ARGS(_BumpMap, sampler_BaseMap), t, normalWS, _BumpScale);

    // Far away the same texture again at a larger scale, so the tiling grid doesn't show
    half far = saturate((distanceToCamera - _FarBlendStart) / max(_FarBlendRange, 0.01h));
    Triplanar tf = Rescale(t, _FarTileScale, float2(0.37, 0.61));
    half4 baseFar = SampleTriplanar(TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap), tf);
    base = lerp(base, (base + baseFar) * 0.5h, far);

    half3 albedo = base.rgb * _BaseColor.rgb;
    s.emissionMask = saturate(dot(base.rgb, half3(0.2126h, 0.7152h, 0.0722h)) * 2.2h);
    half smooth = _Smoothness;

    #if defined(_LAYER2)
    {
        half cover = saturate((macro.r - (1.0h - _Layer2Coverage)) / max(_Layer2Softness, 0.01h) + _Layer2UpBias * (normalWS.y - 0.5h));
        Triplanar t2 = MakeTriplanar(positionWS, normalWS, 1.0 / max(_Layer2TileSize, 0.01), sharp);
        half4 l2 = SampleTriplanar(TEXTURE2D_ARGS(_Layer2Map, sampler_Layer2Map), t2);
        half3 n2 = SampleTriplanarNormal(TEXTURE2D_ARGS(_Layer2BumpMap, sampler_Layer2Map), t2, normalWS, _Layer2BumpScale);
        half b = HeightBlend(base.a, l2.a, cover);
        albedo = lerp(albedo, l2.rgb * _Layer2Color.rgb, b);
        n = normalize(lerp(n, n2, b));
        smooth = lerp(smooth, _Layer2Smoothness, b);
    }
    #endif

    albedo *= 1.0h + (macro.g - 0.5h) * 2.0h * _MacroStrength;
    albedo = lerp(albedo, albedo * _MacroTint.rgb, saturate(macro.b * 1.6h - 0.3h) * _MacroTint.a);

    s.albedo = max(albedo, 0.0h);
    s.normalWS = n;
    s.smoothness = smooth;
    return s;
}

#endif

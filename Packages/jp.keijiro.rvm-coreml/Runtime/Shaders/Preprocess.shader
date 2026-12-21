Shader "Hidden/RVM/Preprocess"
{
    Properties
    {
        _MainTex("Source", 2D) = "white" {}
        _TargetAspect("Target Aspect", Float) = 1.7777778
    }

HLSLINCLUDE

#include "UnityCG.cginc"

sampler2D _MainTex;
float4 _MainTex_TexelSize;
float4 _SourceSize;
float _TargetAspect;

void VertBlit(float4 position : POSITION,
              float2 texCoord : TEXCOORD0,
              out float4 outPosition : SV_Position,
              out float2 outTexCoord : TEXCOORD0)
{
    outPosition = UnityObjectToClipPos(position);
    outTexCoord = texCoord;
}

float4 FragPreprocess(float4 position : SV_Position,
                      float2 texCoord : TEXCOORD0) : SV_Target
{
    texCoord.y = 1 - texCoord.y;
    float aspect = _SourceSize.x / _SourceSize.y;
    float2 cropScale = aspect > _TargetAspect ?
                       float2(_TargetAspect / aspect, 1) :
                       float2(1, aspect / _TargetAspect);
    float2 uv = (texCoord - 0.5) * cropScale + 0.5;
#if UNITY_UV_STARTS_AT_TOP
    if (_MainTex_TexelSize.y < 0) uv.y = 1 - uv.y;
#endif
    return tex2D(_MainTex, uv);
}

// RVM was trained on 8-bit encoded RGB, so the model sees sRGB-encoded values. The
// sampler decodes the sRGB normalized input in a linear-space project.
float3 EncodeSampledColor(float3 color)
{
#ifdef UNITY_COLORSPACE_GAMMA
    return color;
#else
    return float3(LinearToGammaSpaceExact(color.r),
                  LinearToGammaSpaceExact(color.g),
                  LinearToGammaSpaceExact(color.b));
#endif
}

float3 LoadEncoded(int2 texel)
{
    texel = clamp(texel, 0, (int2)_MainTex_TexelSize.zw - 1);
    float2 uv = (texel + 0.5) * _MainTex_TexelSize.xy;
    return EncodeSampledColor(tex2Dlod(_MainTex, float4(uv, 0, 0)).rgb);
}

// Reproduces upstream RVM's F.interpolate(mode="bilinear", align_corners=False) from
// the normalized input to the model resolution. Hardware filtering would interpolate
// decoded linear values, and a mip or box filter would average a wider footprint;
// either shifts the input away from what the network was trained on. Texel centers
// sampled through the bilinear sampler return their exact values.
float4 FragDownsample(float4 position : SV_Position,
                      float2 texCoord : TEXCOORD0) : SV_Target
{
    float2 source = max(texCoord * _MainTex_TexelSize.zw - 0.5, 0);
    int2 texel = (int2)floor(source);
    float2 weight = source - texel;
    float3 c00 = LoadEncoded(texel);
    float3 c10 = LoadEncoded(texel + int2(1, 0));
    float3 c01 = LoadEncoded(texel + int2(0, 1));
    float3 c11 = LoadEncoded(texel + int2(1, 1));
    float3 color = lerp(lerp(c00, c10, weight.x), lerp(c01, c11, weight.x), weight.y);
    return float4(color, 1);
}

ENDHLSL

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always
        ZWrite Off
        Cull Off

        Pass
        {
            Name "PreprocessPass"
            HLSLPROGRAM
            #pragma vertex VertBlit
            #pragma fragment FragPreprocess
            ENDHLSL
        }

        Pass
        {
            Name "DownsamplePass"
            HLSLPROGRAM
            #pragma vertex VertBlit
            #pragma fragment FragDownsample
            ENDHLSL
        }
    }
}

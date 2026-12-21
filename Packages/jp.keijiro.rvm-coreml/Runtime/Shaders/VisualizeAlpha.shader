Shader "Hidden/RVM/Output"
{
    Properties
    {
        _MainTex("Alpha Gain", 2D) = "black" {}
        _BiasTex("Alpha Bias", 2D) = "black" {}
        _ColorTex("Color", 2D) = "black" {}
        _OutputHasAlpha("Output Has Alpha", Float) = 0
    }

HLSLINCLUDE

#include "UnityCG.cginc"

sampler2D _MainTex;
sampler2D _BiasTex;
sampler2D _ColorTex;
float _OutputHasAlpha;

// The guide is the mean of the 8-bit encoded RGB the model was trained on. The
// sampler decodes the sRGB normalized input in a linear-space project.
float EncodedMean(float3 color)
{
#ifndef UNITY_COLORSPACE_GAMMA
    color = float3(LinearToGammaSpaceExact(color.r),
                   LinearToGammaSpaceExact(color.g),
                   LinearToGammaSpaceExact(color.b));
#endif
    return (color.r + color.g + color.b) / 3;
}

void VertBlit(float4 position : POSITION,
              float2 texCoord : TEXCOORD0,
              out float4 outPosition : SV_Position,
              out float2 outTexCoord : TEXCOORD0)
{
    outPosition = UnityObjectToClipPos(position);
    outTexCoord = texCoord;
}

float4 FragOutput(float4 position : SV_Position,
                  float2 texCoord : TEXCOORD0) : SV_Target
{
    texCoord.y = 1 - texCoord.y;

    // Full-resolution half of RVM's deep guided filter. Bilinear sampling of the
    // low-resolution coefficients at output pixel centers matches the upstream
    // F.interpolate(align_corners=False) upsampling.
    float3 color = tex2D(_ColorTex, texCoord).rgb;
    float gain = tex2D(_MainTex, texCoord).r;
    float bias = tex2D(_BiasTex, texCoord).r;
    float alpha = saturate(gain * EncodedMean(color) + bias);

    if (_OutputHasAlpha > 0.5) return float4(color, alpha);
    return alpha.xxxx;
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
            Name "OutputPass"
            HLSLPROGRAM
            #pragma vertex VertBlit
            #pragma fragment FragOutput
            ENDHLSL
        }
    }
}

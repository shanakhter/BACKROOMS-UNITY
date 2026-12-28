Shader "UI/UnlistedVhsOverlay"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        _Opacity ("Opacity", Range(0, 1)) = 0.146
        _NoiseAmount ("Noise Amount", Range(0, 2)) = 0.984
        _ScanlineAmount ("Scanline Amount", Range(0, 2)) = 0.59
        _ScanlineCount ("Scanline Count", Float) = 777.0
        _TearStrength ("Tear Strength", Range(0, 2)) = 0.656
        _TearSpeed ("Tear Speed", Float) = 1.39
        _TearCount ("Tear Count (Max 10)", Range(0, 10)) = 4.0
        _Flicker ("Flicker", Range(0, 1)) = 0.139
        _TimeParam ("Time Param", Float) = 0.0
        _Seed ("Seed", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "UnlistedVhsOverlayPass"

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            half4 _Color;
            float _Opacity;
            float _NoiseAmount;
            float _ScanlineAmount;
            float _ScanlineCount;
            float _TearStrength;
            float _TearSpeed;
            float _TearCount;
            float _Flicker;
            float _TimeParam;
            float _Seed;

            float OverlayHash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 34.345);
                return frac(p.x * p.y);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.uv;
                float rowJitter = OverlayHash21(float2(floor(uv.y * 1200.0), _Seed)) - 0.5;

                int tearLimit = (int)clamp(_TearCount, 0.0, 10.0);
                float tearOffset = 0.0;

                // Fixed upper bound (10) with early break: Balanced sets 4, High 6, Ultra 10
                [loop]
                for (int i = 0; i < 10; i++)
                {
                    if (i >= tearLimit) break;

                    float fi = (float)i;
                    float bandY = frac(_TimeParam * _TearSpeed + _Seed * 0.17 + fi * 0.31);
                    float dist = max(0.0, (0.02 - abs(uv.y - bandY)) * 50.0);
                    float mask = dist * dist * (3.0 - 2.0 * dist);
                    float dir = OverlayHash21(float2(fi, _Seed)) > 0.5 ? 1.0 : -1.0;
                    tearOffset += mask * dir * _TearStrength * 0.03;
                }

                float warpedX = uv.x + rowJitter * 0.003 + tearOffset;
                float scanWave = sin((uv.y * _ScanlineCount + _TimeParam * 30.0) * 6.28318548) * 0.5 + 0.5;

                float2 grainUv = float2(warpedX, uv.y) * float2(900.0, 500.0)
                               + float2(_TimeParam * 12.3, _TimeParam * 7.7)
                               + _Seed.xx;
                float grain = OverlayHash21(grainUv) - 0.5;
                float flick = OverlayHash21(float2(floor(_TimeParam * 24.0), _Seed)) - 0.5;

                half luma = (half)saturate(
                    0.45
                    + scanWave * _ScanlineAmount * 0.25
                    + grain * _NoiseAmount * 0.70
                    + flick * _Flicker * 0.50);

                half alpha = (half)saturate(_Opacity);
                return half4(luma.xxx, alpha) * _Color;
            }
            ENDHLSL
        }
    }
    Fallback Off
}

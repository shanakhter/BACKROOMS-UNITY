Shader "Unlisted/DustMotes"
{
    Properties
    {
        _BaseAlpha ("Base Alpha", Float) = 0.22
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
        }

        Pass
        {
            Name "DustMotesForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _BaseAlpha;
            CBUFFER_END

            // Globals driven by A24WorldGenerator (identical to UnlistedLiminalWorldMap.shader)
            float4 _LiminalMapBounds;    // xy = minXZ (-64, -64), zw = invSizeXZ (1/128, 1/128)
            float4 _BlackoutBandsA;      // Z-row multipliers 0..3
            float4 _BlackoutBandsB;      // Z-row multipliers 4..7
            float4 _LoneLightParams;     // xyz = exit lone square world pos, w = loneOnlyMode (0..1)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float3 moteData   : TEXCOORD1; // x = phase, y = sizeMeters, z = isExitLoneLight
                half4  color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
            };

            half SampleBlackoutRowMask(float worldZ)
            {
                float z01 = saturate((worldZ - _LiminalMapBounds.y) * _LiminalMapBounds.w);
                float rowF = clamp(z01 * 6.0 - 0.5, 0.0, 5.0);
                int r0 = (int)floor(rowF);
                int r1 = min(r0 + 1, 5);
                half t = (half)(rowF - r0);

                half b0 = (r0 == 0) ? _BlackoutBandsA.x : (r0 == 1 ? _BlackoutBandsA.y : (r0 == 2 ? _BlackoutBandsA.z : (r0 == 3 ? _BlackoutBandsA.w : (r0 == 4 ? _BlackoutBandsB.x : _BlackoutBandsB.y))));
                half b1 = (r1 == 0) ? _BlackoutBandsA.x : (r1 == 1 ? _BlackoutBandsA.y : (r1 == 2 ? _BlackoutBandsA.z : (r1 == 3 ? _BlackoutBandsA.w : (r1 == 4 ? _BlackoutBandsB.x : _BlackoutBandsB.y))));
                return lerp(b0, b1, t);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;

                float3 centerWS = TransformObjectToWorld(input.positionOS.xyz);
                float phase = input.moteData.x;
                float sizeMeters = input.moteData.y;
                float isExitLone = input.moteData.z;

                float t = _Time.y;
                float3 drift = float3(
                    sin(t * 0.73 + phase * 6.2831853) * 0.06,
                    sin(t * 0.51 + phase * 4.7123889) * 0.08,
                    cos(t * 0.67 + phase * 5.4977871) * 0.06
                );
                float3 driftedCenterWS = centerWS + drift;

                half rowMask = SampleBlackoutRowMask(centerWS.z);
                half loneMode = (half)_LoneLightParams.w;
                half lightMask = (isExitLone > 0.5) ? 1.0h : (rowMask * (1.0h - loneMode));

                half distFade = 1.0h - (half)smoothstep(11.0, 19.0, length(_WorldSpaceCameraPos - centerWS));
                half alpha = input.color.a * _BaseAlpha * distFade * lightMask;

                if (alpha <= 0.002h)
                {
                    output.positionCS = float4(0.0, 0.0, 2.0, 1.0);
                    output.uv = input.uv;
                    output.color = half4(0.0h, 0.0h, 0.0h, 0.0h);
                    return output;
                }

                float3 camRightWS = UNITY_MATRIX_V[0].xyz;
                float3 camUpWS = UNITY_MATRIX_V[1].xyz;
                float3 posWS = driftedCenterWS + (camRightWS * input.uv.x + camUpWS * input.uv.y) * sizeMeters;

                output.positionCS = TransformWorldToHClip(posWS);
                output.uv = input.uv;
                output.color = half4(input.color.rgb, alpha);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half d = (half)length(input.uv * 2.0);
                half circle = saturate(1.0h - d);
                circle *= circle;
                return half4(input.color.rgb, circle * input.color.a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}

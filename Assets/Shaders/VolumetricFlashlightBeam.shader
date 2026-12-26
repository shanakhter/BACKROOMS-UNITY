Shader "Backrooms/VolumetricFlashlightBeam"
{
    Properties
    {
        _Color ("Beam Color", Color) = (1.0, 0.96, 0.86, 0.11)
        _FresnelPower ("Edge Softness (Fresnel)", Range(0.5, 6.0)) = 2.4
        _NearFade ("Near Fade Distance", Range(0.01, 2.0)) = 0.25
        _FarFadePower ("Far Fade Power", Range(0.5, 4.0)) = 1.65
        _NoiseStrength ("Subtle Haze Noise", Range(0.0, 0.4)) = 0.10
        _NoiseScale ("Haze Noise Scale", Range(1.0, 20.0)) = 7.0
        _TimeSpeed ("Haze Drift Speed", Range(0.0, 1.0)) = 0.12
        _Intensity ("Global Intensity", Range(0.0, 2.0)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent+50"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "VolumetricBeam"
            Blend SrcAlpha One
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _FresnelPower;
                half _NearFade;
                half _FarFadePower;
                half _NoiseStrength;
                half _NoiseScale;
                half _TimeSpeed;
                half _Intensity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS    : TEXCOORD1;
                half2 uv          : TEXCOORD2;
                float localZ      : TEXCOORD3;
            };

            half Hash21(half2 p)
            {
                p = frac(p * half2(123.34h, 456.21h));
                p += dot(p, p + 45.32h);
                return frac(p.x * p.y);
            }

            half ValueNoise(half2 p)
            {
                half2 i = floor(p);
                half2 f = frac(p);
                f = f * f * (3.0h - 2.0h * f);
                half a = Hash21(i);
                half b = Hash21(i + half2(1.0h, 0.0h));
                half c = Hash21(i + half2(0.0h, 1.0h));
                half d = Hash21(i + half2(1.0h, 1.0h));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = (half3)TransformObjectToWorldNormal(input.normalOS);
                output.uv = (half2)input.uv;
                output.localZ = input.positionOS.z;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half3 N = normalize(input.normalWS);
                half3 V = normalize((half3)GetWorldSpaceViewDir(input.positionWS));

                // Smoothly fade silhouette edges to avoid sharp cone seams on mobile.
                half ndotv = saturate(abs(dot(N, V)));
                half edgeFade = pow(ndotv, _FresnelPower);

                // uv.y = 0 at lens tip, 1 at far open end of cone.
                half nearFade = smoothstep(0.0h, _NearFade, max(0.0h, (half)input.localZ));
                half distFade = pow(saturate(1.0h - input.uv.y), _FarFadePower);

                half2 drift = half2(_Time.y * _TimeSpeed, -_Time.y * _TimeSpeed * 0.65h);
                half n = ValueNoise(input.uv * _NoiseScale + drift);
                half haze = lerp(1.0h, 0.72h + 0.56h * n, _NoiseStrength);

                half alpha = saturate(_Color.a * edgeFade * nearFade * distFade * haze * _Intensity);
                return half4(_Color.rgb * alpha * 2.0h, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}

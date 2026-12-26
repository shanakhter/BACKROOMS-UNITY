Shader "Backrooms/LeanLeakDecal"
{
    Properties
    {
        _BaseMap ("Albedo + Opacity (RGBA)", 2D) = "white" {}
        _BaseColor ("Tint Color", Color) = (1, 1, 1, 1)
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0.0, 2.0)) = 0.85
        _Smoothness ("Damp Glossiness", Range(0.0, 1.0)) = 0.55
        _SpecColor ("Damp Specular Tint", Color) = (0.35, 0.35, 0.32, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent-10"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "LeanDecalForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _BumpScale;
                half _Smoothness;
                half4 _SpecColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS    : TEXCOORD2;
                half4 tangentWS   : TEXCOORD3;
                half fogFactor    : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);

                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalWS = (half3)normInputs.normalWS;
                output.tangentWS = half4((half3)normInputs.tangentWS, (half)(input.tangentOS.w * GetOddNegativeScale()));
                output.fogFactor = (half)ComputeFogFactor(posInputs.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                if (tex.a < 0.01h)
                {
                    discard;
                }

                half3 nTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                half3 N0 = normalize(input.normalWS);
                half3 T = normalize(input.tangentWS.xyz);
                half3 B = normalize(cross(N0, T) * input.tangentWS.w);
                half3 N = normalize(T * nTS.x + B * nTS.y + N0 * nTS.z);
                half3 V = normalize((half3)GetWorldSpaceViewDir(input.positionWS));

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = V;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);

                half gloss = lerp(12.0h, 64.0h, _Smoothness);
                half3 diffuse = SampleSH(N);
                half3 spec = half3(0.0h, 0.0h, 0.0h);

                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half ndotl = saturate(dot(N, mainLight.direction));
                half3 mainRad = mainLight.color * (mainLight.distanceAttenuation * mainLight.shadowAttenuation);
                diffuse += mainRad * ndotl;
                if (ndotl > 0.0h)
                {
                    half3 H = normalize(mainLight.direction + V);
                    spec += mainRad * pow(saturate(dot(N, H)), gloss) * _Smoothness;
                }

                #if defined(_ADDITIONAL_LIGHTS)
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light light = GetAdditionalLight(lightIndex, input.positionWS);
                    half lNdotL = saturate(dot(N, light.direction));
                    half3 rad = light.color * (light.distanceAttenuation * light.shadowAttenuation);
                    diffuse += rad * lNdotL;
                    if (lNdotL > 0.0h)
                    {
                        half3 H = normalize(light.direction + V);
                        spec += rad * pow(saturate(dot(N, H)), gloss) * _Smoothness;
                    }
                LIGHT_LOOP_END
                #endif

                half3 color = tex.rgb * diffuse + spec * _SpecColor.rgb;
                color = MixFog(color, input.fogFactor);
                return half4(color, tex.a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
